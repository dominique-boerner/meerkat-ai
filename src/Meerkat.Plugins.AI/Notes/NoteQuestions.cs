using Meerkat.Abstractions;
using Meerkat.Abstractions.Notes;
using Meerkat.Plugins.AI.Chat;
using Meerkat.Plugins.AI.ViewModels;

namespace Meerkat.Plugins.AI.Notes;

/// <summary>
/// What the plugin adds to the menu of a note: a summary, and a question about it. Both begin a
/// conversation on the page of the widget, where the answer can be read and followed up; the note is
/// read and sent only once the user chose the entry on that very note.
/// </summary>
/// <param name="show">Brings the page of the widget to the front, with the cursor in its input.</param>
public sealed class NoteQuestions(ChatViewModel chat, IChatProviderSource providers, Action show)
{
    public const string SummarizeId = "summarize";

    public const string AskId = "ask";

    /// <summary>More than a note usually holds, and still what every model takes in at once.</summary>
    public const int MaxCharacters = 40_000;

    public Contribution<NoteContext> CreateSummarize() => new()
    {
        Id = SummarizeId,
        Label = "Summarize with AI",
        Run = (note, cancellationToken) => BeginAsync(note, ChatPrompt.SummarizeNote, cancellationToken),
    };

    public Contribution<NoteContext> CreateAsk() => new()
    {
        Id = AskId,
        Label = "Ask AI about this note",
        Run = (note, cancellationToken) => BeginAsync(note, question: null, cancellationToken),
    };

    /// <param name="question">What is asked right away; null leaves the question to the user.</param>
    public async Task<WidgetActionResult> BeginAsync(NoteContext note, string? question, CancellationToken cancellationToken)
    {
        // Before the note is read: without a model nothing would come of it.
        if (question is not null && providers.SetupHint is { } hint)
        {
            return WidgetActionResult.Failure(hint);
        }

        string text;
        try
        {
            text = (await File.ReadAllTextAsync(note.FilePath, cancellationToken)).ReplaceLineEndings("\n").Trim();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return WidgetActionResult.Failure("The note could not be read", exception.Message);
        }

        if (text.Length == 0)
        {
            return WidgetActionResult.Failure("The note is empty");
        }

        if (text.Length > MaxCharacters)
        {
            text = $"{text[..MaxCharacters]}\n\n(The note goes on. It was cut off here, after {MaxCharacters} characters.)";
        }

        if (!chat.Attach(new ChatAttachment(note.Title, text)))
        {
            return WidgetActionResult.Failure("An answer is still being written", "Stop it on the page of AI or wait for it, then choose the entry again.");
        }

        if (question is not null)
        {
            chat.Ask(question);
        }

        show();
        return WidgetActionResult.Success(question is null ? "Ask on the page of AI" : $"Asked {providers.Title}");
    }
}
