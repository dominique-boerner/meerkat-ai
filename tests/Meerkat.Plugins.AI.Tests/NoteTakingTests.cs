using Meerkat.Plugins.AI.Chat;
using Meerkat.Plugins.AI.Notes;
using Meerkat.Plugins.AI.Settings;
using Meerkat.Plugins.AI.ViewModels;

namespace Meerkat.Plugins.AI.Tests;

/// <summary>
/// The model writes a note by ending its answer with a block. What is tested here is what the plugin
/// makes of it; whether a model writes the block when it should is its own matter.
/// </summary>
public class NoteTakingTests
{
    private readonly FakeChatProvider _provider = new();
    private readonly FakeNotes _notes = new() { CanWrite = true };
    private readonly AISettings _settings = new();
    private readonly ChatViewModel _viewModel;

    public NoteTakingTests()
    {
        _viewModel = new ChatViewModel(new FakeProviderSource(_provider), time: new SixthOfDecember(), notes: new NoteTaker(_notes, () => _settings));
    }

    private sealed class SixthOfDecember : TimeProvider
    {
        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;

        public override DateTimeOffset GetUtcNow() => new(2026, 12, 6, 12, 0, 0, TimeSpan.Zero);
    }

    [Fact]
    public async Task A_note_with_a_title_becomes_a_note_of_its_own_and_its_block_is_not_shown()
    {
        _provider.Pieces = ["Not yet: the pipeline of main is red.\n\n<no", "te title=\"Release status\">\n# Release status\n\nNot releasable", ".\n</note>\n"];

        _viewModel.Ask("Can we release? Write it down.");
        await _viewModel.Answer;

        var answer = _viewModel.Messages[1];
        Assert.Equal("Not yet: the pipeline of main is red.", answer.Text);
        Assert.Equal("Noted in AI/Release status.md", answer.Noted);
        Assert.Equal(("Release status", "# Release status\n\nNot releasable.", "AI"), Assert.Single(_notes.Created));
        Assert.Empty(_notes.QuickNotes);
    }

    [Fact]
    public async Task A_note_without_a_title_becomes_a_line_in_the_scratchpad()
    {
        _provider.Pieces = ["Done.\n<note>Ask Niko about the certificate.</note>"];

        _viewModel.Ask("Remind me to ask Niko about the certificate.");
        await _viewModel.Answer;

        Assert.Equal("Done.", _viewModel.Messages[1].Text);
        Assert.Equal("Noted in scratchpad.md", _viewModel.Messages[1].Noted);
        Assert.Equal(["Ask Niko about the certificate."], _notes.QuickNotes);
        Assert.Empty(_notes.Created);
    }

    [Fact]
    public async Task The_model_is_told_that_it_can_write_notes_and_what_day_it_is()
    {
        _viewModel.Ask("Hi");
        await _viewModel.Answer;

        var instructions = Assert.Single(_provider.Instructions);
        Assert.Contains("<note title=", instructions);
        Assert.Contains("Today is 2026-12-06.", instructions);

        // An answer without a block is an answer as before.
        Assert.Equal("Hello there", _viewModel.Messages[1].Text);
        Assert.Null(_viewModel.Messages[1].Noted);
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public async Task The_model_is_not_told_about_notes_that_cannot_be_written(bool allowed, bool widgetRuns)
    {
        _settings.WritesNotes = allowed;
        _notes.CanWrite = widgetRuns;
        _provider.Pieces = ["Sure.\n<note>Something.</note>"];

        _viewModel.Ask("Hi");
        await _viewModel.Answer;

        Assert.Null(Assert.Single(_provider.Instructions));

        // What looks like a block is then text like any other, and nothing is written.
        Assert.Equal("Sure.\n<note>Something.</note>", _viewModel.Messages[1].Text);
        Assert.Empty(_notes.QuickNotes);
    }

    [Fact]
    public async Task The_folder_of_the_settings_is_where_a_note_is_created()
    {
        _settings.NotesFolder = " Work/Answers ";
        _provider.Pieces = ["<note title=\"Plan\">\nFirst this.\n</note>"];

        _viewModel.Ask("Keep the plan.");
        await _viewModel.Answer;

        Assert.Equal("Work/Answers", Assert.Single(_notes.Created).Folder);
    }

    [Fact]
    public async Task A_note_that_could_not_be_written_is_said_so()
    {
        _notes.Failure = "The disk is full.";
        _provider.Pieces = ["Noted it.\n<note>Something.</note>"];

        _viewModel.Ask("Note something.");
        await _viewModel.Answer;

        Assert.Equal("Not noted: The disk is full.", _viewModel.Messages[1].Noted);
    }

    [Fact]
    public async Task An_answer_that_is_only_a_note_still_counts_as_an_answer()
    {
        _provider.Pieces = ["<note>Milk.</note>"];

        _viewModel.Ask("Note: milk.");
        await _viewModel.Answer;
        _provider.Pieces = ["Yes."];
        _viewModel.Ask("Did you?");
        await _viewModel.Answer;

        Assert.Equal(string.Empty, _viewModel.Messages[1].Text);
        Assert.Equal("Noted in scratchpad.md", _viewModel.Messages[1].Noted);

        // The model is told its own answer with the block, so it knows what it noted.
        Assert.Equal(
            [new ChatTurn(ChatRole.User, "Note: milk."), new ChatTurn(ChatRole.Assistant, "<note>Milk.</note>"), new ChatTurn(ChatRole.User, "Did you?")],
            _provider.Asked[1]);
    }

    [Fact]
    public async Task An_answer_that_was_stopped_writes_no_note()
    {
        _provider.Pieces = ["Here it is.\n<note>Half of", " it.</note>"];
        _provider.WaitsAfterPieces = true;

        _viewModel.Ask("Note it.");
        _viewModel.StopCommand.Execute(null);
        await _viewModel.Answer;

        Assert.Equal("Here it is.", _viewModel.Messages[1].Text);
        Assert.Null(_viewModel.Messages[1].Noted);
        Assert.Empty(_notes.QuickNotes);
    }

    [Fact]
    public async Task A_block_that_was_never_closed_is_no_note_and_not_shown()
    {
        _provider.Pieces = ["Here it is.\n<note title=\"Plan\">\nFirst"];

        _viewModel.Ask("Note it.");
        await _viewModel.Answer;

        Assert.Equal("Here it is.", _viewModel.Messages[1].Text);
        Assert.Null(_viewModel.Messages[1].Noted);
        Assert.Empty(_notes.Created);
    }

    [Theory]
    [InlineData("Use <note> in XML like this.", "Use <note> in XML like this.")]
    [InlineData("A < B\n<", "A < B")]
    [InlineData("Text\n  <note", "Text")]
    [InlineData("Text\n<notes>are no block</notes>", "Text\n<notes>are no block</notes>")]
    [InlineData("Before\n<note>one</note>\nAfter", "Before\nAfter")]
    public void While_an_answer_is_written_nothing_of_a_block_is_shown(string written, string shown)
    {
        Assert.Equal(shown, NoteBlocks.Visible(written));
    }

    [Fact]
    public void A_complete_answer_keeps_what_only_looked_like_the_start_of_a_block()
    {
        var (text, notes) = NoteBlocks.Parse("A < B\n<");

        Assert.Equal("A < B\n<", text);
        Assert.Empty(notes);
    }

    [Fact]
    public void An_empty_block_asks_for_nothing()
    {
        var (text, notes) = NoteBlocks.Parse("Fine.\n<note title=\"Empty\">\n\n</note>");

        Assert.Equal("Fine.", text);
        Assert.Empty(notes);
    }
}
