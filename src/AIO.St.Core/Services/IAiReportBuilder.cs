using AIO.St.Core.Models;

namespace AIO.St.Core.Services;

/// <summary>
/// Builds an AI-oriented diagnostic report: a Markdown document with a built-in
/// prompt for an AI assistant, or a compact machine-readable JSON snapshot.
/// </summary>
public interface IAiReportBuilder
{
    /// <summary>Human-readable Markdown report with instructions for an AI assistant.</summary>
    string BuildMarkdown(ReportData data);

    /// <summary>Compact valid JSON representation of the report.</summary>
    string BuildJson(ReportData data);

    /// <summary>
    /// Saves the report to <paramref name="path"/>. Format is chosen by the
    /// <paramref name="json"/> flag or a <c>.json</c> extension, otherwise Markdown.
    /// </summary>
    void Save(ReportData data, string path, bool json = false);
}
