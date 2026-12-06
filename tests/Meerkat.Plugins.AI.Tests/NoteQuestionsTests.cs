using Meerkat.Abstractions.Notes;
using Meerkat.Plugins.AI.Chat;
using Meerkat.Plugins.AI.Notes;
using Meerkat.Plugins.AI.ViewModels;

namespace Meerkat.Plugins.AI.Tests;

public sealed class NoteQuestionsTests : IDisposable
{
    private readonly TemporaryDirectory _folder = new();
    private readonly FakeChatProvider _provider = new();
    private readonly FakeProviderSource _source;
    private readonly ChatViewModel _chat;
    private readonly NoteQuestions _questions;
    private int _shown;

    public NoteQuestionsTests()
    {
        _source = new FakeProviderSource(_provider);
        _chat = new ChatViewModel(_source);
        _questions = new NoteQuestions(_chat, _source, () => _shown++);
    }

    public void Dispose() => _folder.Dispose();

    [Fact]
    public async Task Summarize_AsksAboutTheNoteOnThePage_AndSaysWhatWasSent()
    {
        var note = Note("Release plan", "Ship on Friday.\r\nTell the team.");

        var result = await _questions.CreateSummarize().Run(note, CancellationToken.None);
        await _chat.Answer;

        Assert.True(result.Succeeded);
        Assert.Equal("Asked Fake · model", result.Message);
        Assert.Equal(1, _shown);
        var asked = Assert.Single(Assert.Single(_provider.Asked));
        Assert.Equal($"This is my note \"Release plan\":\n\nShip on Friday.\nTell the team.\n\nMy question: {ChatPrompt.SummarizeNote}", asked.Text);

        // The page shows the question as asked, and on request what went along with it.
        Assert.Equal(ChatPrompt.SummarizeNote, _chat.Messages[0].Text);
        Assert.Equal("This is my note \"Release plan\":\n\nShip on Friday.\nTell the team.", _chat.Messages[0].SentText);
        Assert.Equal("Hello there", _chat.Messages[1].Text);
        Assert.Null(_chat.Attachment);
    }

    [Fact]
    public async Task Ask_LeavesTheQuestionToTheUser_AndSendsNothingUntilThen()
    {
        var note = Note("Release plan", "Ship on Friday.");

        var result = await _questions.CreateAsk().Run(note, CancellationToken.None);

        Assert.True(result.Succeeded);
        Assert.Equal(1, _shown);
        Assert.Empty(_provider.Asked);
        Assert.Equal(new ChatAttachment("Release plan", "Ship on Friday."), _chat.Attachment);

        _chat.Ask("When do we ship?");
        await _chat.Answer;
        Assert.EndsWith("My question: When do we ship?", Assert.Single(Assert.Single(_provider.Asked)).Text, StringComparison.Ordinal);

        // The note stays in the conversation, but is not sent a second time with the next question.
        _chat.Ask("And who is told?");
        await _chat.Answer;
        Assert.Equal("And who is told?", _provider.Asked[1][^1].Text);
        Assert.StartsWith("This is my note", _provider.Asked[1][0].Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Ask_BeginsANewConversation()
    {
        _chat.Ask("Something else");
        await _chat.Answer;

        await _questions.CreateAsk().Run(Note("Release plan", "Ship on Friday."), CancellationToken.None);

        Assert.Empty(_chat.Messages);
    }

    [Fact]
    public async Task Summarize_SaysWhatIsMissing_WhileNoModelIsSetUp()
    {
        _source.SetHint("Enter an API key.");

        var result = await _questions.CreateSummarize().Run(Note("Release plan", "Ship on Friday."), CancellationToken.None);

        Assert.False(result.Succeeded);
        Assert.Equal("Enter an API key.", result.Message);
        Assert.Null(_chat.Attachment);
        Assert.Equal(0, _shown);
    }

    [Fact]
    public async Task NoteThatIsEmptyOrGone_IsSaidSo()
    {
        var empty = await _questions.CreateAsk().Run(Note("Empty", "  \n"), CancellationToken.None);
        Assert.False(empty.Succeeded);
        Assert.Equal("The note is empty", empty.Message);

        var gone = await _questions.CreateAsk().Run(new NoteContext("Gone", string.Empty, Path.Combine(_folder.Path, "Gone.md")), CancellationToken.None);
        Assert.False(gone.Succeeded);
        Assert.Equal("The note could not be read", gone.Message);
        Assert.Equal(0, _shown);
    }

    [Fact]
    public async Task LongNote_IsCutOff_AndSaysSo()
    {
        var note = Note("Long", new string('x', NoteQuestions.MaxCharacters + 500));

        await _questions.CreateAsk().Run(note, CancellationToken.None);

        var text = _chat.Attachment!.Text;
        Assert.StartsWith(new string('x', NoteQuestions.MaxCharacters) + "\n", text, StringComparison.Ordinal);
        Assert.EndsWith($"(The note goes on. It was cut off here, after {NoteQuestions.MaxCharacters} characters.)", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AnswerThatIsStillBeingWritten_IsNotThrownAway()
    {
        _provider.WaitsAfterPieces = true;
        _chat.Ask("Something else");

        var result = await _questions.CreateAsk().Run(Note("Release plan", "Ship on Friday."), CancellationToken.None);

        Assert.False(result.Succeeded);
        Assert.Equal("An answer is still being written", result.Message);
        Assert.Equal(2, _chat.Messages.Count);

        _chat.StopCommand.Execute(null);
        await _chat.Answer;
    }

    private NoteContext Note(string title, string text) => new(title, string.Empty, _folder.Write(title + ".md", text));
}
