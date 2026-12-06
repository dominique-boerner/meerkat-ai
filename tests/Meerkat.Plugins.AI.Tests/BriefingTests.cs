using Meerkat.Abstractions;
using Meerkat.Plugins.AI.Chat;
using Meerkat.Plugins.AI.ViewModels;

namespace Meerkat.Plugins.AI.Tests;

/// <summary>What the widget reads of other widgets, what it sends for a briefing, and when.</summary>
public class BriefingTests
{
    private readonly FakeChatProvider _provider = new() { Pieces = ["The registry is down."] };
    private readonly FakeProviderSource _source;
    private readonly FakeWidgetReports _reports = new();
    private readonly ChatViewModel _viewModel;

    public BriefingTests()
    {
        _source = new FakeProviderSource(_provider);
        _viewModel = new ChatViewModel(_source, _reports);
    }

    [Fact]
    public void WithoutWidgetsThatShare_ThePageSaysWhereToAllowIt()
    {
        _reports.Sources.Add(new WidgetReportSource("git", "Git", "Failed pipelines.", IsShared: false, []));

        _viewModel.RefreshReports();

        Assert.True(_viewModel.ShowsQuiet);
        Assert.Equal("Nothing to read yet", _viewModel.QuietTitle);
        Assert.Contains("Share with other widgets", _viewModel.QuietText);
        Assert.Equal("Git · not shared", Assert.Single(_viewModel.Sources).Text);
        Assert.False(_viewModel.WriteBriefingCommand.CanExecute(null));
        Assert.False(_viewModel.Brief());
    }

    [Fact]
    public void WhileNothingIsWrong_NoModelIsAsked()
    {
        _source.BriefsAutomatically = true;
        _reports.Sources.Add(Git(FakeWidgetReports.Report("pipelines", "Pipelines · 2 of 2 not failed", WidgetSeverity.Ok, "all fine")));

        _viewModel.RefreshReports();
        _reports.RaiseChanged();

        Assert.True(_viewModel.ShowsQuiet);
        Assert.Equal("Nothing to report", _viewModel.QuietTitle);
        Assert.StartsWith("1 widget is quiet.", _viewModel.QuietText);
        Assert.False(_viewModel.HasAttention);
        Assert.Empty(_provider.Asked);
        Assert.Empty(_viewModel.Messages);
    }

    [Fact]
    public void WhenSomethingIsWrong_ThePageOffersABriefingAndSaysWhatItWouldSend()
    {
        _reports.Sources.Add(Git(Failed()));
        _reports.Sources.Add(new WidgetReportSource("docker", "Docker", "Containers.", IsShared: false, []));

        _viewModel.RefreshReports();

        Assert.True(_viewModel.ShowsOffer);
        Assert.False(_viewModel.ShowsQuiet);
        Assert.Equal("1 thing needs attention", _viewModel.AttentionTitle);
        Assert.Equal(["Git: Failed pipeline · shop · main · #11"], _viewModel.Attention);
        Assert.Equal("Reads Git and sends it to Fake · model. Not shared: Docker.", _viewModel.OfferFinePrint);

        // On request means on request.
        Assert.Empty(_provider.Asked);
    }

    [Fact]
    public async Task Brief_SendsTheReportsAndShowsWhatWasSent()
    {
        var since = new DateTimeOffset(2026, 12, 2, 14, 2, 0, TimeZoneInfo.Local.GetUtcOffset(new DateTime(2026, 12, 2)));
        _reports.Sources.Add(Git(
            FakeWidgetReports.Report("pipelines", "Pipelines · 1 of 2 not failed", WidgetSeverity.Ok, "- shop · main · #11: failed"),
            Failed(since)));
        _reports.Sources.Add(new WidgetReportSource("docker", "Docker", "Containers.", IsShared: false, []));
        _viewModel.RefreshReports();

        Assert.True(_viewModel.Brief());
        await _viewModel.Answer;

        var sent = """
            [Git] Failed pipeline · shop · main · #11 · error · since 2026-12-02 14:02
              Pipeline #11 failed.
              error: failed to push: 503

            [Git] Pipelines · 1 of 2 not failed
              - shop · main · #11: failed

            Not shared, so nothing is known about: Docker.
            """.ReplaceLineEndings("\n");
        var turn = Assert.Single(Assert.Single(_provider.Asked));
        Assert.Equal(ChatRole.User, turn.Role);
        Assert.Equal(ChatPrompt.BriefingRequest + sent, turn.Text);

        // The request behind the briefing is not shown as a question; the briefing says what it is and from what.
        Assert.True(_viewModel.Messages[0].IsHidden);
        var briefing = _viewModel.Messages[1];
        Assert.Equal("The registry is down.", briefing.Text);
        Assert.True(briefing.IsBriefing);
        Assert.Matches(@"^Briefing · \d\d:\d\d · from Git$", briefing.Caption);
        Assert.Equal(sent, briefing.SentText);
        Assert.Equal($"What was sent · {sent.Length} characters", briefing.SentSummary);
        Assert.Same(briefing, _viewModel.LastAnswer);
        Assert.False(_viewModel.ShowsOffer);
    }

    [Fact]
    public async Task Brief_CanBeFollowedUp_WithTheReportsStillInTheConversation()
    {
        _reports.Sources.Add(Git(Failed()));
        _viewModel.RefreshReports();
        _viewModel.Brief();
        await _viewModel.Answer;

        _viewModel.Ask("Is my commit involved?");
        await _viewModel.Answer;

        var conversation = _provider.Asked[1];
        Assert.Equal(3, conversation.Count);
        Assert.StartsWith(ChatPrompt.BriefingRequest, conversation[0].Text);
        Assert.Equal(new ChatTurn(ChatRole.Assistant, "The registry is down."), conversation[1]);
        Assert.Equal(new ChatTurn(ChatRole.User, "Is my commit involved?"), conversation[2]);
    }

    [Fact]
    public async Task Brief_StartsANewConversation()
    {
        _reports.Sources.Add(Git(Failed()));
        _viewModel.RefreshReports();
        _viewModel.Ask("Something else");
        await _viewModel.Answer;

        _viewModel.Brief();
        await _viewModel.Answer;

        Assert.Equal(2, _viewModel.Messages.Count);
        Assert.Single(_provider.Asked[1]);
    }

    [Fact]
    public async Task Brief_GoesOnWhenAReportCannotBeRead()
    {
        _reports.Sources.Add(Git(
            new WidgetReport
            {
                Id = "pipeline:1",
                Kind = "pipeline-failed",
                Title = "Failed pipeline · shop · main · #11",
                Severity = WidgetSeverity.Error,
                Read = _ => throw new InvalidOperationException("The token expired."),
            },
            FakeWidgetReports.Report("pipelines", "Pipelines", WidgetSeverity.Ok, "- shop · main · #11: failed")));
        _viewModel.RefreshReports();

        _viewModel.Brief();
        await _viewModel.Answer;

        var sent = _viewModel.Messages[1].SentText!;
        Assert.Contains("  (This report could not be read: The token expired.)", sent);
        Assert.Contains("  - shop · main · #11: failed", sent);
        Assert.Null(_viewModel.Messages[1].Error);
    }

    [Fact]
    public async Task Brief_ReadsWhatIsWorstFirstAndSaysWhatWasLeftOut()
    {
        var reports = Enumerable.Range(1, 9).Select(number => FakeWidgetReports.Report($"ok:{number}", $"Fine {number}", WidgetSeverity.Ok, "ok")).ToList();
        reports.Add(FakeWidgetReports.Report("warn", "Almost full", WidgetSeverity.Warning, "92 %"));
        reports.Add(Failed());
        _reports.Sources.Add(Git([.. reports]));
        _viewModel.RefreshReports();

        _viewModel.Brief();
        await _viewModel.Answer;

        var sent = _viewModel.Messages[1].SentText!;
        Assert.StartsWith("[Git] Failed pipeline · shop · main · #11 · error", sent);
        Assert.True(sent.IndexOf("Almost full · warning", StringComparison.Ordinal) < sent.IndexOf("Fine 1", StringComparison.Ordinal));
        Assert.Contains("Fine 6", sent);
        Assert.DoesNotContain("Fine 7", sent);
        Assert.EndsWith("3 further reports were left out.", sent);
    }

    [Fact]
    public async Task Brief_ThatFails_SaysWhy()
    {
        _provider.Pieces = [];
        _provider.Failure = new ChatException("Ollama does not answer.");
        _reports.Sources.Add(Git(Failed()));
        _viewModel.RefreshReports();

        _viewModel.Brief();
        await _viewModel.Answer;

        Assert.Equal("Ollama does not answer.", _viewModel.Messages[1].Error);
        Assert.False(_viewModel.IsAnswering);
    }

    [Fact]
    public async Task Automatically_ABriefingIsWrittenOncePerFailure()
    {
        _source.BriefsAutomatically = true;
        _reports.Sources.Add(Git(Failed()));

        _viewModel.RefreshReports();
        await _viewModel.Answer;
        Assert.Single(_provider.Asked);

        // Widgets report all the time; the same failure is not explained again.
        _reports.RaiseChanged();
        _reports.RaiseChanged();
        await _viewModel.Answer;
        Assert.Single(_provider.Asked);

        // Something else broke.
        _reports.Sources[0] = Git(Failed(), FakeWidgetReports.Report("pipeline:2", "Failed pipeline · docs", WidgetSeverity.Error, "broken link"));
        _reports.RaiseChanged();
        await _viewModel.Answer;
        Assert.Equal(2, _provider.Asked.Count);

        // All is well again, and then the first failure returns: that is news.
        _reports.Sources[0] = Git();
        _reports.RaiseChanged();
        _reports.Sources[0] = Git(Failed());
        _reports.RaiseChanged();
        await _viewModel.Answer;
        Assert.Equal(3, _provider.Asked.Count);
    }

    [Fact]
    public void Automatically_NothingIsSentBeforeAModelIsSetUp()
    {
        _source.BriefsAutomatically = true;
        _source.SetHint("Enter an API key.");
        _reports.Sources.Add(Git(Failed()));

        _viewModel.RefreshReports();

        Assert.Empty(_viewModel.Messages);
        Assert.True(_viewModel.ShowsOffer);
    }

    [Fact]
    public void WithoutReportsOfTheShell_ThePageIsAPlainChat()
    {
        var viewModel = new ChatViewModel(_source);

        viewModel.RefreshReports();

        Assert.True(viewModel.ShowsQuiet);
        Assert.False(viewModel.Brief());
        Assert.StartsWith("Ask a question below", viewModel.QuietText);
    }

    private static WidgetReport Failed(DateTimeOffset? since = null) => FakeWidgetReports.Report(
        "pipeline:1",
        "Failed pipeline · shop · main · #11",
        WidgetSeverity.Error,
        "Pipeline #11 failed.\r\nerror: failed to push: 503",
        since);

    private static WidgetReportSource Git(params WidgetReport[] reports) => new("git", "Git", "Failed pipelines.", IsShared: true, reports);
}
