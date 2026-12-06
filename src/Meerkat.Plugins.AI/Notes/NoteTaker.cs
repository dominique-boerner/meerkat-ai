using System.Text.RegularExpressions;
using Meerkat.Abstractions.Notes;
using Meerkat.Plugins.AI.Settings;

namespace Meerkat.Plugins.AI.Notes;

/// <summary>A note the model asked for in its answer.</summary>
/// <param name="Title">The title of a note of its own; null for a line in the scratchpad.</param>
public sealed record NoteRequest(string? Title, string Text);

/// <summary>
/// Finds the notes in an answer. No provider is asked for tools: the model is told to end its answer
/// with a block, <c>&lt;note title="…"&gt;</c> to <c>&lt;/note&gt;</c>, which every model that writes text
/// can do. The block is taken out of what the page shows.
/// </summary>
public static partial class NoteBlocks
{
    private const string Opening = "<note";

    /// <summary>What of an answer is shown while it is still being written: nothing of a block, begun or complete.</summary>
    public static string Visible(string answer) => Visible(answer, stillWritten: true);

    private static string Visible(string answer, bool stillWritten)
    {
        var text = Block().Replace(answer, string.Empty);

        // A block that was begun and not closed yet: all of it is still to come.
        if (Begun().Match(text) is { Success: true } begun)
        {
            text = text[..begun.Index];
        }

        // And the first characters of one, which may turn out to be something else with the next piece.
        var lastLine = text[(text.LastIndexOf('\n') + 1)..];
        var start = lastLine.TrimStart();
        if (stillWritten && start.Length > 0 && Opening.StartsWith(start, StringComparison.Ordinal))
        {
            text = text[..^lastLine.Length];
        }

        return text.TrimEnd();
    }

    /// <summary>
    /// The answer as it is shown once it is complete, and the notes it asks for. A block that was not
    /// closed is no note: the answer was cut off, and half a note is not written.
    /// </summary>
    public static (string Text, IReadOnlyList<NoteRequest> Notes) Parse(string answer)
    {
        var notes = new List<NoteRequest>();
        foreach (Match block in Block().Matches(answer))
        {
            var text = block.Groups["text"].Value.ReplaceLineEndings("\n").Trim();
            if (text.Length == 0)
            {
                continue;
            }

            var title = block.Groups["title"].Value.Trim();
            notes.Add(new NoteRequest(title.Length == 0 ? null : title, text));
        }

        return (Visible(answer, stillWritten: false), notes);
    }

    [GeneratedRegex("""^[ \t]*<note(?:[ \t]+title="(?<title>[^"\n]*)")?[ \t]*>(?<text>.*?)</note>[ \t]*\n?""", RegexOptions.Multiline | RegexOptions.Singleline)]
    private static partial Regex Block();

    [GeneratedRegex("""^[ \t]*<note(?=[ \t>]|$)""", RegexOptions.Multiline)]
    private static partial Regex Begun();
}

/// <summary>
/// Writes what the model asked to be noted into the notes of the user, through the Notes widget of
/// Meerkat, and says in a line where it went.
/// </summary>
/// <param name="settings">The settings as they are right now: whether notes are written, and into which folder.</param>
public sealed class NoteTaker(IMeerkatNotes notes, Func<AISettings> settings)
{
    /// <summary>True if the user allows it and the Notes widget runs: only then the model is told that it can write notes.</summary>
    public bool IsOffered => settings().WritesNotes && notes.CanWrite;

    /// <returns>A line for the page: "Noted in AI/Release status.md", or why nothing was noted.</returns>
    public string Write(NoteRequest request)
    {
        var result = request.Title is { } title
            ? notes.CreateNote(title, request.Text, settings().NotesFolder.Trim())
            : notes.AddQuickNote(request.Text);
        if (result.Note is not { } note)
        {
            return $"Not noted: {result.Error}";
        }

        var file = Path.GetFileName(note.FilePath);
        return $"Noted in {(note.Folder.Length == 0 ? file : $"{note.Folder}/{file}")}";
    }
}
