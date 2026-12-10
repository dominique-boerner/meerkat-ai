using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Meerkat.Abstractions.Notes;
using Meerkat.Plugins.AI.Chat;
using Meerkat.Plugins.AI.Settings;

namespace Meerkat.Plugins.AI.Notes;

/// <summary>
/// Finds in an answer which notes the model wants to read. As with the notes it writes, no provider is
/// asked for tools: the model answers with a block, <c>&lt;read-notes&gt;</c> to <c>&lt;/read-notes&gt;</c>,
/// with a note or a search per line. The block is never shown.
/// </summary>
public static partial class ReadBlocks
{
    private const string Opening = "<read-notes>";

    /// <summary>What of an answer is shown: nothing of a block, begun or complete.</summary>
    /// <param name="stillWritten">While the answer is being written, the first characters of a block are held back too.</param>
    public static string Visible(string answer, bool stillWritten = true)
    {
        var text = Block().Replace(answer, string.Empty);
        if (Begun().Match(text) is { Success: true } begun)
        {
            text = text[..begun.Index];
        }

        var lastLine = text[(text.LastIndexOf('\n') + 1)..];
        var start = lastLine.TrimStart();
        if (stillWritten && start.Length > 0 && Opening.StartsWith(start, StringComparison.Ordinal))
        {
            text = text[..^lastLine.Length];
        }

        return text.TrimEnd();
    }

    /// <summary>The lines of the blocks of a complete answer: the notes and searches asked for. A block that was not closed asks for nothing.</summary>
    public static IReadOnlyList<string> Parse(string answer) =>
    [
        .. Block().Matches(answer)
            .SelectMany(block => block.Groups["text"].Value.ReplaceLineEndings("\n").Split('\n'))
            .Select(line => line.Trim().TrimStart('-', '*').Trim())
            .Where(line => line.Length > 0),
    ];

    [GeneratedRegex("""^[ \t]*<read-notes>(?<text>.*?)</read-notes>[ \t]*\n?""", RegexOptions.Multiline | RegexOptions.Singleline)]
    private static partial Regex Block();

    [GeneratedRegex("""^[ \t]*<read-notes(?=[ \t>]|$)""", RegexOptions.Multiline)]
    private static partial Regex Begun();
}

/// <summary>What was read of the notes for one question.</summary>
/// <param name="Text">What the model is sent, word for word.</param>
/// <param name="Summary">A line for the page: which notes were read, or why none was.</param>
public sealed record NotesRead(string Text, string Summary);

/// <summary>
/// Reads the notes of the user for the model, through the Notes widget of Meerkat: first what notes
/// there are, then the few the model names for a question.
/// </summary>
/// <param name="settings">The settings as they are right now: whether notes are read at all.</param>
public sealed class NoteLibrary(IMeerkatNotes notes, Func<AISettings> settings)
{
    /// <summary>More titles than this would crowd out the question; the newest are listed, a search finds the rest.</summary>
    public const int MaxListed = 150;

    /// <summary>How many notes are read for one question.</summary>
    public const int MaxRead = 5;

    /// <summary>How many of the notes a search finds are read.</summary>
    public const int MaxMatches = 3;

    /// <summary>What is read of one note; five of them still fit what every model takes in at once.</summary>
    public const int MaxCharacters = 20_000;

    private const string SearchPrefix = "search:";

    /// <summary>True if the user allows it and the Notes widget runs: only then anything of the notes is read.</summary>
    public bool IsOffered => settings().ReadsNotes && notes.CanRead;

    /// <summary>What notes there are, a line each with the folder and the day of the last change; null if there is none.</summary>
    public string? List()
    {
        var all = notes.ListNotes();
        if (all.Count == 0)
        {
            return null;
        }

        var text = new StringBuilder();
        foreach (var entry in all.OrderByDescending(entry => entry.LastModified).Take(MaxListed))
        {
            text.Append(CultureInfo.InvariantCulture, $"- {Name(entry.Note)} · {entry.LastModified.ToLocalTime():yyyy-MM-dd}\n");
        }

        if (all.Count > MaxListed)
        {
            text.Append(CultureInfo.InvariantCulture, $"{all.Count - MaxListed} older notes are not listed. A search finds them.\n");
        }

        return text.ToString().TrimEnd();
    }

    /// <summary>Reads the notes the model asked for: by name, or whatever a search finds.</summary>
    public async Task<NotesRead> ReadAsync(IReadOnlyList<string> wanted, CancellationToken cancellationToken)
    {
        var all = notes.ListNotes();
        var chosen = new List<NoteContext>();
        var missing = new List<string>();
        foreach (var line in wanted)
        {
            if (line.StartsWith(SearchPrefix, StringComparison.OrdinalIgnoreCase))
            {
                var words = line[SearchPrefix.Length..].Trim().Trim('"');
                var matches = words.Length == 0 ? [] : notes.SearchNotes(words);
                chosen.AddRange(matches.Take(MaxMatches).Select(match => match.Note));
                if (matches.Count == 0)
                {
                    missing.Add($"nothing matches \"{words}\"");
                }
            }
            else if (Find(all, line) is { } note)
            {
                chosen.Add(note);
            }
            else
            {
                missing.Add($"no note is called \"{line}\"");
            }
        }

        var text = new StringBuilder();
        var read = new List<string>();
        foreach (var note in chosen.DistinctBy(note => note.FilePath, StringComparer.OrdinalIgnoreCase).Take(MaxRead))
        {
            string content;
            try
            {
                content = (await File.ReadAllTextAsync(note.FilePath, cancellationToken)).ReplaceLineEndings("\n").Trim();
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                missing.Add($"\"{Name(note)}\" could not be read ({exception.Message})");
                continue;
            }

            if (content.Length > MaxCharacters)
            {
                content = $"{content[..MaxCharacters]}\n\n(The note goes on. It was cut off here, after {MaxCharacters} characters.)";
            }

            read.Add(Name(note));
            text.Append(ChatPrompt.NoteIntro(Name(note))).Append(content.Length == 0 ? "(The note is empty.)" : content).Append("\n\n");
        }

        if (missing.Count > 0)
        {
            text.Append(CultureInfo.InvariantCulture, $"Of what you asked for among my notes: {string.Join("; ", missing)}.");
        }

        var summary = read.Count > 0
            ? $"Read in your notes: {string.Join(", ", read)}"
            : "Looked in your notes and read none";
        return new NotesRead(text.ToString().TrimEnd(), summary);
    }

    /// <summary>What a note is called for the model and for the user: its folder and its title.</summary>
    public static string Name(NoteContext note) => note.Folder.Length == 0 ? note.Title : $"{note.Folder.Replace('\\', '/')}/{note.Title}";

    // The model copies the name from the list, and now and then with the date or the ending of the file.
    private static NoteContext? Find(IReadOnlyList<NoteSummary> all, string line)
    {
        var name = line.Split(" · ")[0].Trim().Trim('"').Replace('\\', '/');
        if (name.EndsWith(".md", StringComparison.OrdinalIgnoreCase))
        {
            name = name[..^3];
        }

        return all.FirstOrDefault(entry => string.Equals(Name(entry.Note), name, StringComparison.OrdinalIgnoreCase))?.Note
            ?? all.FirstOrDefault(entry => string.Equals(entry.Note.Title, name, StringComparison.OrdinalIgnoreCase))?.Note;
    }
}