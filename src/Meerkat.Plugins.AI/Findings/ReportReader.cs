using Meerkat.Abstractions;
using Meerkat.Plugins.AI.Settings;

namespace Meerkat.Plugins.AI.Findings;

/// <summary>
/// Reads a report for the model, without the sections the settings keep back. A widget that names the
/// sections its report is made of lets the user decide which of them leave it: the log of a job may
/// hold what a model of somebody else is not to see.
/// </summary>
public sealed class ReportReader(Func<AISettings> settings)
{
    /// <summary>What a section is called in the settings: the kind of its report and its id.</summary>
    public static string Key(string kind, string sectionId) => $"{kind}/{sectionId}";

    /// <summary>
    /// The text of the report. Where a section was kept back, the text says so at its end, for the model
    /// to tell "not sent" from "not there".
    /// </summary>
    public async Task<string> ReadAsync(WidgetReport report, CancellationToken cancellationToken)
    {
        var leftOut = settings().LeftOutSections;
        var kept = report.Sections
            .Where(section => !leftOut.Contains(Key(report.Kind, section.Id), StringComparer.OrdinalIgnoreCase))
            .ToList();

        // A report without sections is one text, and nothing of it can be kept back.
        if (kept.Count == report.Sections.Count)
        {
            return await report.Read(cancellationToken);
        }

        var text = (await WidgetReport.ReadSectionsAsync(kept, cancellationToken)).TrimEnd();
        var names = string.Join(", ", report.Sections.Except(kept).Select(section => section.Title));
        var note = $"Not sent, because the settings of the AI plugin of Meerkat keep it back: {names}.";
        return text.Length == 0 ? note : $"{text}\n\n{note}";
    }
}