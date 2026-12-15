using Microsoft.AspNetCore.Mvc;
using SoloScrum.Api.Services;

namespace SoloScrum.Api.Controllers;

public sealed partial class ExportController
{
    [HttpGet("report")]
    public async Task<IActionResult> ReportExport([FromQuery] ReportFilters f)
    {
        await current.RequireViewAsync("reports.export");
        var bundle = await services.GetRequiredService<ReportsService>().BuildAsync(f);
        var all = string.IsNullOrEmpty(f.Report) || f.Report == "all";
        var wanted = all ? ReportsService.Reports.Select(r => r.Id) : ReportsService.Reports.Where(r => r.Id == f.Report).Select(r => r.Id);
        var sheets = wanted.Select(id => bundle.Tables[id]).Select(t => new Sheet(t.Title, t.Columns, t.Rows, t.Description)).ToList();
        if (sheets.Count == 0) return NotFound(new { error = "Unknown report" });
        return File(Excel.Build(sheets), all ? "reports" : f.Report!);
    }
}
