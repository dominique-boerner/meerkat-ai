using Meerkat.Abstractions;
using Meerkat.Plugins.AI.Findings;
using Meerkat.Plugins.AI.Settings;

namespace Meerkat.Plugins.AI.Tests;

/// <summary>What of a report is read for the model, once the settings keep a part of it back.</summary>
public class ReportReaderTests
{
    private readonly AISettings _settings = new();
    private readonly ReportReader _reader;
    private readonly List<string> _read = [];

    public ReportReaderTests() => _reader = new ReportReader(() => _settings);

    [Fact]
    public async Task AReport_IsReadAsAWhole_WhileNothingIsKeptBack()
    {
        var text = await _reader.ReadAsync(Failed(), CancellationToken.None);

        Assert.Equal("whole report", text);
        Assert.Empty(_read);
    }

    [Fact]
    public async Task ASectionTheSettingsKeepBack_IsNotRead_AndTheTextSaysSo()
    {
        _settings.LeftOutSections.Add("pipeline-failed/log");
        _settings.LeftOutSections.Add("Pipeline-Failed/LOG-ERRORS");

        var text = (await _reader.ReadAsync(Failed(), CancellationToken.None)).ReplaceLineEndings("\n");

        Assert.Equal(
            "Pipeline #11 failed.\n\nJobs that failed:\n- test (script failure)\n\n" +
            "Not sent, because the settings of the AI plugin of Meerkat keep it back: The end of the logs, Errors further up in the logs.",
            text);

        // A log that is not sent is not fetched either.
        Assert.Equal(["summary", "jobs"], _read);
    }

    [Fact]
    public async Task WhatIsKeptBack_HoldsForTheKindOfReportItNames()
    {
        _settings.LeftOutSections.Add("deployment-failed/log");

        Assert.Equal("whole report", await _reader.ReadAsync(Failed(), CancellationToken.None));
    }

    [Fact]
    public async Task AReportWithoutSections_IsReadAsItIs()
    {
        _settings.LeftOutSections.Add("pipeline-failed/log");

        Assert.Equal("secret log", await _reader.ReadAsync(FakeWidgetReports.Report("p1", "Failed pipeline", WidgetSeverity.Error, "secret log"), CancellationToken.None));
    }

    [Fact]
    public void TheSettings_OfferASwitchForEachPartOfAFailedPipeline()
    {
        var source = new AISettingsSource(new FakeSettingsStore(), new FakeSecretStore(), () => null);
        var options = new AIWidgetSettings(source).Options.OfType<WidgetToggleOption>().Where(option => option.IsAdvanced).ToList();

        Assert.Equal(
            ["Failed pipeline: send its stages", "Failed pipeline: send the jobs that failed", "Failed pipeline: send the end of the logs", "Failed pipeline: send the errors further up in the logs"],
            options.Select(option => option.Title));
        Assert.All(options, option => Assert.True(option.Get()));

        options[2].Set(false);
        Assert.Equal(["pipeline-failed/log"], source.Current.LeftOutSections);
        Assert.False(options[2].Get());
        Assert.True(options[3].Get());

        // Switched on again, nothing is left of it.
        options[2].Set(false);
        options[2].Set(true);
        Assert.Empty(source.Current.LeftOutSections);
    }

    private WidgetReport Failed() => new()
    {
        Id = "pipeline:1",
        Kind = "pipeline-failed",
        Title = "Failed pipeline · shop · main · #11",
        Severity = WidgetSeverity.Error,
        Read = _ => Task.FromResult("whole report"),
        Sections =
        [
            Section("summary", "How it went", "Pipeline #11 failed."),
            Section("jobs", "Jobs that failed", "Jobs that failed:\n- test (script failure)"),
            Section("log", "The end of the logs", "Job test, the end of its log:\n  token=abc"),
            Section("log-errors", "Errors further up in the logs", "Job test, lines further up"),
        ],
    };

    private WidgetReportSection Section(string id, string title, string text) => new()
    {
        Id = id,
        Title = title,
        Read = _ =>
        {
            _read.Add(id);
            return Task.FromResult(text);
        },
    };
}