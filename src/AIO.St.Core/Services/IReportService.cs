using AIO.St.Core.Models;

namespace AIO.St.Core.Services;

public interface IReportService
{
    string BuildHtml(ReportData data);

    void SaveHtml(ReportData data, string path);
}
