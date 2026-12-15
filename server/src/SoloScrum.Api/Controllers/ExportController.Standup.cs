using Microsoft.AspNetCore.Mvc;
using SoloScrum.Api.Services;
using SoloScrum.Domain.Common;

namespace SoloScrum.Api.Controllers;

public sealed partial class ExportController
{
    [HttpGet("standup")]
    public async Task<IActionResult> StandupExport([FromQuery] string? squad, [FromQuery] string? member, [FromQuery] string? from, [FromQuery] string? to)
    {
        await current.RequireViewAsync("standup.view");
        var f = Dates.Param(from) ?? Dates.TodayUtc().AddDays(-13);
        var t = Dates.Param(to) ?? Dates.TodayUtc();
        var entries = await Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.ToListAsync(StandupController.HistoryQuery(db, f, t, squad, member));
        var rows = entries.Select(e => R(("date", Dates.ToIso(e.Date)), ("squad", e.Squad.Name), ("member", e.Member.Name),
            ("status", e.IsOff ? $"OFF{(e.OffReason.Length > 0 ? $": {e.OffReason}" : "")}" : e.Status.Length > 0 ? e.Status : StandupController.LegacyStatus(e)),
            ("blockers", e.Blockers))).ToList();
        return File(Excel.Build([new Sheet("Standup",
            [new("date", "Date"), new("squad", "Squad"), new("member", "Member"), new("status", "Status"), new("blockers", "Blockers")],
            rows, $"Daily standup notes {Dates.Format(f)} – {Dates.Format(t)}")]), "standup");
    }
}
