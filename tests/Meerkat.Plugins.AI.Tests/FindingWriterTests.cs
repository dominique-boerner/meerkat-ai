using Meerkat.Abstractions;
using Meerkat.Plugins.AI.Chat;
using Meerkat.Plugins.AI.Findings;

namespace Meerkat.Plugins.AI.Tests;

/// <summary>What the model is asked about a single report, and what becomes of its answer.</summary>
public class FindingWriterTests
{
    private const string Log =
        "Pipeline #11 of shop on main failed.\n" +
        "Job test:integration failed. The end of its log:\n" +
        "  OrderImportIT > importsOrdersFromQueue() FAILED\n" +
        "  reply-code=404, reply-text=NOT_FOUND - no queue 'orders.import'\n" +
        "  ERROR: Job failed: exit code 1";

    private readonly FakeChatProvider _provider = new();
    private readonly FakeProviderSource _source;
    private readonly FindingWriter _writer;
    private readonly WidgetReportContext _failed = new("git", "Git", FakeWidgetReports.Report("pipeline:1", "Failed pipeline · shop · main · #11", WidgetSeverity.Error, Log));

    public FindingWriterTests()
    {
        _source = new FakeProviderSource(_provider);
        _writer = new FindingWriter(_source);
    }

    [Fact]
    public void TheAction_IsOfferedWhereSomethingWentWrong()
    {
        var action = _writer.CreateAction();

        Assert.Equal(("why", "Why did it fail?"), (action.Id, action.Label));
        Assert.True(action.AppliesTo!(_failed));
        Assert.False(action.AppliesTo(new WidgetReportContext("git", "Git", FakeWidgetReports.Report("pipelines", "Pipelines", WidgetSeverity.Ok, "all fine"))));
    }

    [Fact]
    public async Task Explain_SendsTheReportAndAnswersWithTheCauseAndWhatShowsIt()
    {
        _provider.Pieces =
        [
            "CAUSE: The test looks for the queue orders.import,\nwhich does not exist.\n",
            "EVIDENCE:\n- reply-code=404, reply-text=NOT_FOUND - no queue 'orders.import'\n- OrderImportIT > importsOrdersFromQueue() FAILED\n",
            "NEXT: Declare the queue in the test environment.",
        ];

        var result = await _writer.CreateAction().Run(_failed, CancellationToken.None);

        var turn = Assert.Single(Assert.Single(_provider.Asked));
        Assert.StartsWith(FindingWriter.Request, turn.Text);
        Assert.EndsWith($"[Git] Failed pipeline · shop · main · #11\n{Log}", turn.Text);

        Assert.True(result.Succeeded);
        Assert.Equal("The test looks for the queue orders.import, which does not exist.", result.Message);

        // The lines in the order of the report and with their numbers, whatever order the model chose;
        // then what to do, and what was sent where.
        var detail = result.Detail!.ReplaceLineEndings("\n").Split('\n');
        Assert.Equal("   3  OrderImportIT > importsOrdersFromQueue() FAILED", detail[0]);
        Assert.Equal("   4  reply-code=404, reply-text=NOT_FOUND - no queue 'orders.import'", detail[1]);
        Assert.Equal(string.Empty, detail[2]);
        Assert.Equal("Next: Declare the queue in the test environment.", detail[3]);
        Assert.Equal(string.Empty, detail[4]);
        Assert.StartsWith("Fake · model · ", detail[5]);
        Assert.EndsWith($"sent: 5 lines, {Log.Length} characters of what Git reports.", detail[5]);
        Assert.Equal(6, detail.Length);
    }

    [Fact]
    public async Task Explain_LeavesOutEvidenceThatIsNotInTheReport()
    {
        _provider.Pieces = ["CAUSE: The database was down.\nEVIDENCE:\nConnection to db:5432 refused\nNEXT: Start it."];

        var result = await _writer.ExplainAsync(_failed, CancellationToken.None);

        Assert.Equal("The database was down.", result.Message);
        Assert.DoesNotContain("refused", result.Detail);
        Assert.StartsWith("Next: Start it.", result.Detail);
    }

    [Fact]
    public async Task Explain_ShowsAnAnswerThatDoesNotKeepToTheShapeAsItIs()
    {
        _provider.Pieces = ["The queue is missing.\nDeclare it."];

        var result = await _writer.ExplainAsync(_failed, CancellationToken.None);

        Assert.Equal("The queue is missing.\nDeclare it.", result.Message);

        // Nothing but the line that says what was sent.
        Assert.StartsWith("Fake · model · ", result.Detail);
    }

    [Fact]
    public async Task Explain_WithoutAnAnswer_SaysSo()
    {
        _provider.Pieces = [];

        var result = await _writer.ExplainAsync(_failed, CancellationToken.None);

        Assert.Equal((false, "Fake · model gave no answer."), (result.Succeeded, result.Message));
    }

    [Fact]
    public async Task Explain_BeforeAModelIsSetUp_SaysWhatIsMissingAndSendsNothing()
    {
        _source.SetHint("Enter an API key.");

        var result = await _writer.ExplainAsync(_failed, CancellationToken.None);

        Assert.Equal((false, "Enter an API key."), (result.Succeeded, result.Message));
        Assert.Empty(_provider.Asked);
    }

    [Fact]
    public async Task Explain_WhenTheModelCannotBeReached_SaysWhyInsteadOfThrowing()
    {
        _provider.Failure = new ChatException("Claude cannot be reached.");

        var result = await _writer.ExplainAsync(_failed, CancellationToken.None);

        Assert.Equal((false, "Claude cannot be reached."), (result.Succeeded, result.Message));
    }
}
