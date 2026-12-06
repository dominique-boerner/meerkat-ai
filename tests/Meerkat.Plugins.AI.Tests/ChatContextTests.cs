using Meerkat.Abstractions;
using Meerkat.Plugins.AI.Chat;
using Meerkat.Plugins.AI.ViewModels;

namespace Meerkat.Plugins.AI.Tests;

/// <summary>What a question takes along: the reports of the widgets, a note, or both.</summary>
public class ChatContextTests
{
    private readonly FakeChatProvider _provider = new();
    private readonly FakeProviderSource _source;
    private readonly FakeWidgetReports _reports = new();
    private readonly ChatViewModel _viewModel;

    public ChatContextTests()
    {
        _source = new FakeProviderSource(_provider);
        _viewModel = new ChatViewModel(_source, _reports);
    }

    [Fact]
    public void Reports_CanOnlyGoAlong_WhenAWidgetShares()
    {
        _reports.Sources.Add(new WidgetReportSource("git", "Git", "Pipelines", false, []));
        _viewModel.RefreshReports();
        Assert.False(_viewModel.CanIncludeReports);
        Assert.False(_viewModel.ShowsContext);

        _reports.Sources.Add(new WidgetReportSource("docker", "Docker", "Containers", true, []));
        _reports.RaiseChanged();

        Assert.True(_viewModel.CanIncludeReports);
        Assert.True(_viewModel.ShowsContext);
        Assert.Equal("Reads what Docker reports and sends it to Fake · model with the next question.", _viewModel.IncludeReportsTip);
    }

    [Fact]
    public async Task Question_TakesTheReportsAlong_Once()
    {
        Share("git", "Git", FakeWidgetReports.Report("p1", "Failed pipeline · shop · main · #11", WidgetSeverity.Error, "npm ERR! missing script: build"));
        _viewModel.IncludesReports = true;

        _viewModel.Ask("Why is main red?");
        await _viewModel.Answer;

        var sent = "These are the reports of the widgets of Meerkat right now:\n\n[Git] Failed pipeline · shop · main · #11 · error\n  npm ERR! missing script: build";
        Assert.Equal($"{sent}\n\nMy question: Why is main red?", Assert.Single(Assert.Single(_provider.Asked)).Text);
        Assert.Equal("Why is main red?", _viewModel.Messages[0].Text);
        Assert.Equal(sent, _viewModel.Messages[0].SentText);

        // Switched off again: the reports stay in the conversation and are not read for every question.
        Assert.False(_viewModel.IncludesReports);
        _viewModel.Ask("And how do I fix it?");
        await _viewModel.Answer;
        Assert.Equal("And how do I fix it?", _provider.Asked[1][^1].Text);
        Assert.Null(_viewModel.Messages[2].SentText);
    }

    [Fact]
    public async Task Question_WithoutBeingAsked_TakesNothingAlong()
    {
        Share("git", "Git", FakeWidgetReports.Report("p1", "Failed pipeline", WidgetSeverity.Error, "secret log"));

        _viewModel.Ask("What is a rebase?");
        await _viewModel.Answer;

        Assert.Equal("What is a rebase?", Assert.Single(Assert.Single(_provider.Asked)).Text);
        Assert.Null(_viewModel.Messages[0].SentText);
    }

    [Fact]
    public async Task Question_TakesReportsAndNoteAlong_TheReportsFirst()
    {
        Share("git", "Git", FakeWidgetReports.Report("p1", "Failed pipeline", WidgetSeverity.Error, "boom"));
        _viewModel.Attach(new ChatAttachment("Release plan", "Ship on Friday."));
        _viewModel.IncludesReports = true;

        _viewModel.Ask("Can we still ship?");
        await _viewModel.Answer;

        Assert.Equal(
            "These are the reports of the widgets of Meerkat right now:\n\n[Git] Failed pipeline · error\n  boom\n\n" +
            "This is my note \"Release plan\":\n\nShip on Friday.\n\nMy question: Can we still ship?",
            Assert.Single(Assert.Single(_provider.Asked)).Text);
    }

    [Fact]
    public async Task WhatWentAlong_IsOfferedAgain_WhenTheQuestionGotNoAnswer()
    {
        Share("git", "Git", FakeWidgetReports.Report("p1", "Failed pipeline", WidgetSeverity.Error, "boom"));
        var note = new ChatAttachment("Release plan", "Ship on Friday.");
        _viewModel.Attach(note);
        _viewModel.IncludesReports = true;
        _provider.Pieces = [];
        _provider.Failure = new ChatException("Ollama does not answer.");

        _viewModel.Ask("Can we still ship?");
        await _viewModel.Answer;

        Assert.Equal("Ollama does not answer.", _viewModel.Messages[1].Error);
        Assert.Same(note, _viewModel.Attachment);
        Assert.True(_viewModel.IncludesReports);
    }

    [Fact]
    public async Task NewChat_BeginsWithNothingAttached_EvenIfTheStoppedQuestionHadSomething()
    {
        _viewModel.Attach(new ChatAttachment("Release plan", "Ship on Friday."));
        _provider.Pieces = [];
        _provider.WaitsAfterPieces = true;
        _viewModel.Ask("When?");

        _viewModel.NewChatCommand.Execute(null);
        await _viewModel.Answer;

        Assert.Null(_viewModel.Attachment);
        Assert.Empty(_viewModel.Messages);
    }

    [Fact]
    public void RemovingTheNote_LeavesAPlainQuestion()
    {
        _viewModel.Attach(new ChatAttachment("Release plan", "Ship on Friday."));
        Assert.Equal("Ask about the note …", _viewModel.InputHint);

        _viewModel.RemoveAttachmentCommand.Execute(null);

        Assert.False(_viewModel.HasAttachment);
        Assert.False(_viewModel.RemoveAttachmentCommand.CanExecute(null));
        Assert.Equal(string.Empty, _viewModel.AttachmentText);
    }

    private void Share(string id, string title, params WidgetReport[] reports)
    {
        _reports.Sources.Add(new WidgetReportSource(id, title, "What it shares", true, reports));
        _viewModel.RefreshReports();
    }
}
