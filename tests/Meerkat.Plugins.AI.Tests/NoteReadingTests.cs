using Meerkat.Abstractions.Notes;
using Meerkat.Plugins.AI.Chat;
using Meerkat.Plugins.AI.Notes;
using Meerkat.Plugins.AI.Settings;
using Meerkat.Plugins.AI.ViewModels;

namespace Meerkat.Plugins.AI.Tests;

/// <summary>The model reads notes to answer a question: which it is told about, which it gets, and what the page says of it.</summary>
public sealed class NoteReadingTests : IDisposable
{
    private readonly TemporaryDirectory _folder = new();
    private readonly FakeNotes _notes = new() { CanRead = true };
    private readonly AISettings _settings = new() { ReadsNotes = true, WritesNotes = false };
    private readonly ScriptedProvider _provider = new();
    private readonly ChatViewModel _viewModel;

    public NoteReadingTests()
    {
        Add("Release 2.10", "Work", "Decided on 2026-12-01: the release waits for the fix of the child pipelines.", day: 9);
        Add("Standup", string.Empty, "Nothing about releases.", day: 8);
        _viewModel = new ChatViewModel(
            new FakeProviderSource(_provider),
            notes: new NoteTaker(_notes, () => _settings),
            library: new NoteLibrary(_notes, () => _settings));
    }

    public void Dispose() => _folder.Dispose();

    [Fact]
    public async Task AQuestion_TakesTheNamesOfTheNotesAlong_AndNoNote()
    {
        _provider.Answers.Enqueue("A rebase replays commits.");

        _viewModel.Ask("What is a rebase?");
        await _viewModel.Answer;

        var sent = "These are my notes, the newest first. You only see their names until you ask to read one:\n\n- Work/Release 2.10 · 2026-12-09\n- Standup · 2026-12-08";
        Assert.Equal($"{sent}\n\nMy question: What is a rebase?", Assert.Single(_provider.Asked[0]).Text);
        Assert.Equal(sent, _viewModel.Messages[0].SentText);
        Assert.Equal(ChatPrompt.ReadingNotes, _provider.Instructions[0]);
        Assert.Equal("A rebase replays commits.", _viewModel.Messages[1].Text);
        Assert.Null(_viewModel.Messages[1].Noted);

        // The list stays in the conversation and is not sent again while it did not change.
        _provider.Answers.Enqueue("Yes.");
        _viewModel.Ask("Really?");
        await _viewModel.Answer;
        Assert.Equal("Really?", _provider.Asked[1][^1].Text);
    }

    [Fact]
    public async Task TheNotesTheModelAsksFor_AreRead_AndItIsAskedAgain()
    {
        _provider.Answers.Enqueue("<read-notes>\nWork/Release 2.10 · 2026-12-09\nNo such note\n</read-notes>");
        _provider.Answers.Enqueue("It waits for the fix of the child pipelines.");

        _viewModel.Ask("What did we decide about the release?");
        await _viewModel.Answer;

        // The second time the note stands in front of the question, and reading is not offered again.
        Assert.Equal(2, _provider.Asked.Count);
        var again = Assert.Single(_provider.Asked[1]).Text;
        Assert.Contains("This is my note \"Work/Release 2.10\":\n\nDecided on 2026-12-01: the release waits for the fix of the child pipelines.", again);
        Assert.Contains("Of what you asked for among my notes: no note is called \"No such note\".", again);
        Assert.EndsWith("My question: What did we decide about the release?", again);
        Assert.Null(_provider.Instructions[1]);

        var answer = _viewModel.Messages[1];
        Assert.Equal("It waits for the fix of the child pipelines.", answer.Text);
        Assert.Equal("Read in your notes: Work/Release 2.10", answer.Noted);

        // What was read left the notes, so it can be read behind "What was sent".
        Assert.Contains("the release waits for the fix", _viewModel.Messages[0].SentText);
        Assert.DoesNotContain("Nothing about releases.", _viewModel.Messages[0].SentText);
    }

    [Fact]
    public async Task ASearch_ReadsWhatItFinds()
    {
        _notes.Matches.Add(new NoteMatch(_notes.Listed[1].Note, "Nothing about releases."));
        _provider.Answers.Enqueue("<read-notes>\nsearch: releases\n</read-notes>");
        _provider.Answers.Enqueue("The standup says nothing about it.");

        _viewModel.Ask("What did the standup say about releases?");
        await _viewModel.Answer;

        Assert.Equal(["releases"], _notes.Searched);
        Assert.Contains("This is my note \"Standup\":\n\nNothing about releases.", _provider.Asked[1][0].Text);
        Assert.Equal("Read in your notes: Standup", _viewModel.Messages[1].Noted);
    }

    [Fact]
    public async Task TheBlock_IsNeverShown_WhileItIsWritten()
    {
        _provider.Answers.Enqueue("<read-notes>\nStandup\n</read-notes>");
        _provider.Answers.Enqueue("Nothing.");
        var shown = new List<string>();
        _viewModel.Messages.CollectionChanged += (_, change) =>
        {
            if (change.NewItems?[0] is MessageViewModel { IsUser: false } answer)
            {
                answer.PropertyChanged += (_, _) => shown.Add(answer.Text);
            }
        };

        _viewModel.Ask("What is in the standup?");
        await _viewModel.Answer;

        Assert.DoesNotContain(shown, text => text.Contains('<', StringComparison.Ordinal) || text.Contains("Standup", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public async Task Nothing_IsReadOrListed_WhileTheSettingsOrTheNotesWidgetDoNotAllowIt(bool allowed, bool canRead)
    {
        _settings.ReadsNotes = allowed;
        _notes.CanRead = canRead;
        _provider.Answers.Enqueue("<read-notes>\nStandup\n</read-notes>");

        _viewModel.Ask("What is in the standup?");
        await _viewModel.Answer;

        Assert.Equal("What is in the standup?", Assert.Single(Assert.Single(_provider.Asked)).Text);
        Assert.Null(_provider.Instructions[0]);
        Assert.Null(_viewModel.Messages[0].SentText);
    }

    [Fact]
    public async Task ABriefing_DoesNotReadNotes()
    {
        var reports = new FakeWidgetReports();
        reports.Sources.Add(new Meerkat.Abstractions.WidgetReportSource("git", "Git", "Pipelines", true, [FakeWidgetReports.Report("p1", "Failed pipeline", Meerkat.Abstractions.WidgetSeverity.Error, "boom")]));
        var viewModel = new ChatViewModel(new FakeProviderSource(_provider), reports, library: new NoteLibrary(_notes, () => _settings));
        _provider.Answers.Enqueue("The pipeline is red.");

        Assert.True(viewModel.Brief());
        await viewModel.Answer;

        Assert.Null(_provider.Instructions[0]);
        Assert.DoesNotContain("These are my notes", _provider.Asked[0][0].Text);
    }

    [Fact]
    public void ReadBlocks_FindTheLines_AndHideABlockThatIsBegun()
    {
        Assert.Equal(["Work/Release 2.10", "search: release"], ReadBlocks.Parse("<read-notes>\n- Work/Release 2.10\n\nsearch: release\n</read-notes>"));
        Assert.Empty(ReadBlocks.Parse("<read-notes>\nStandup"));
        Assert.Equal("One moment.", ReadBlocks.Visible("One moment.\n<read-no"));
        Assert.Equal("One moment.", ReadBlocks.Visible("One moment.\n<read-notes>\nStand"));
        Assert.Equal("a < b", ReadBlocks.Visible("a < b"));
    }

    private void Add(string title, string folder, string text, int day)
    {
        var path = _folder.Write($"{title}.md", text);
        _notes.Listed.Add(new NoteSummary(new NoteContext(title, folder, path), new DateTimeOffset(2026, 12, day, 12, 0, 0, TimeSpan.Zero)));
    }

    /// <summary>Answers with one text after the other, and remembers what it was asked and told.</summary>
    private sealed class ScriptedProvider : IChatProvider
    {
        public Queue<string> Answers { get; } = new();

        public List<IReadOnlyList<ChatTurn>> Asked { get; } = [];

        public List<string?> Instructions { get; } = [];

        public IAsyncEnumerable<string> AnswerAsync(IReadOnlyList<ChatTurn> conversation, CancellationToken cancellationToken) =>
            AnswerAsync(conversation, instructions: null, cancellationToken);

        public async IAsyncEnumerable<string> AnswerAsync(IReadOnlyList<ChatTurn> conversation, string? instructions, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken)
        {
            Asked.Add(conversation);
            Instructions.Add(instructions);
            var answer = Answers.Dequeue();

            // In pieces, as a model writes: a block arrives a few characters at a time.
            for (var index = 0; index < answer.Length; index += 7)
            {
                await Task.Yield();
                yield return answer.Substring(index, Math.Min(7, answer.Length - index));
            }
        }

        public Task<IReadOnlyList<string>> ListModelsAsync(CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<string>>([]);
    }
}