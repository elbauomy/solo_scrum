using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SoloScrum.Api.Infrastructure;
using SoloScrum.Api.Services;
using SoloScrum.Data;
using SoloScrum.Domain.Common;
using SoloScrum.Domain.Planning;
using SoloScrum.Domain.Security;

namespace SoloScrum.Api.Controllers;

/// <summary>The reports page and the dashboard.</summary>
[ApiController]
[Route("api")]
public sealed class ReportsController(SoloScrumDbContext db, CurrentUser current, ReportsService reports, SettingsService settings, AnalyticsService analytics) : ControllerBase
{
    private static object Options(AnalyticsResult a) => new
    {
        squads = a.Squads.Select(s => new { s.Id, s.Name }),
        lobs = a.Lobs.Select(l => new { l.Id, l.Name, l.Key, l.SquadId }),
        sprints = a.Sprints.Select(s => new { s.Id, s.Name, s.LobKey, s.LobId, s.SquadId, s.State }),
        members = a.Members.Select(m => new { m.Id, m.Name, m.SquadIds }),
        releases = Permissions.ReleasesEnabled ? a.Releases.Select(r => new { r.Id, r.Name }) : [],
        releasesEnabled = Permissions.ReleasesEnabled,
        today = Dates.ToIso(a.Today),
    };

    [HttpGet("reports")]
    public async Task<IActionResult> Get([FromQuery] ReportFilters f)
    {
        var me = await current.RequireViewAsync("reports.view");
        var list = ReportsService.Reports;
        var report = list.Any(r => r.Id == f.Report) ? f.Report! : "health";
        var b = await reports.BuildAsync(f);
        var a = b.A;
        var scope = string.Join(" · ", new[]
        {
            !string.IsNullOrEmpty(f.Squad) ? a.Squads.FirstOrDefault(s => s.Id == f.Squad).Name : null,
            !string.IsNullOrEmpty(f.Lob) ? a.Lobs.FirstOrDefault(l => l.Id == f.Lob).Name : null,
            !string.IsNullOrEmpty(f.Member) ? a.Members.FirstOrDefault(m => m.Id == f.Member)?.Name : null,
            !string.IsNullOrEmpty(f.Release) ? a.Releases.FirstOrDefault(r => r.Id == f.Release)?.Name : null,
            !string.IsNullOrEmpty(f.From) || !string.IsNullOrEmpty(f.To) ? $"{(string.IsNullOrEmpty(f.From) ? "…" : f.From)} to {(string.IsNullOrEmpty(f.To) ? "…" : f.To)}" : null,
        }.Where(x => !string.IsNullOrEmpty(x)));
        var t = b.Tables[report];
        return Ok(new
        {
            options = Options(a),
            reports = list.Select(r => new { id = r.Id, label = r.Label }),
            report,
            canExport = me.Permissions.Contains("reports.export"),
            description = $"{b.Sprints.Count} sprint(s) included{(scope.Length > 0 ? $" · {scope}" : "")} · generated {Dates.Format(a.Today)}",
            sprintCount = b.Sprints.Count,
            table = new { t.Id, t.Title, t.Description, columns = t.Columns.Select(c => new { c.Key, c.Label, c.Numeric }), t.Rows },
            healthChart = b.Sprints.Select(s => new { label = $"{s.LobKey} {s.Name}", score = s.Summary.Health.Score }),
            burndown = b.BurndownSprint?.Summary.Burndown,
            burndownLabel = b.BurndownSprint is { } bs ? $"{bs.LobKey} {bs.Name}" : null,
            charts = b.Charts,
        });
    }

    [HttpGet("dashboard")]
    public async Task<IActionResult> Dashboard([FromQuery] string? squad, [FromQuery] string? lob, [FromQuery] string? sprint, [FromQuery] string? release, [FromQuery] string? from, [FromQuery] string? to)
    {
        await current.RequireViewAsync("dashboard.view");
        static bool Has(string? s) => !string.IsNullOrEmpty(s);
        var a = await analytics.LoadAsync();
        var cal = await settings.GetCalendarAsync();
        var lobF = Has(lob) ? lob : null;
        var squadF = Has(squad) ? squad : null;
        var blocked = await db.WorkItem.AsNoTracking()
            .Where(i => i.Blocked && i.Status != "DONE" && (lobF == null || i.LobId == lobF) && (squadF == null || i.Lob.SquadId == squadF))
            .OrderByDescending(i => i.UpdatedAt).ThenBy(i => i.Id).Take(15)
            .Select(i => new { i.Id, i.Number, i.Title, i.BlockedReason, LobKey = i.Lob.Code, Assignee = i.Assignee == null ? null : i.Assignee.Name }).ToListAsync();
        var squadRows = await db.Squad.AsNoTracking().OrderBy(s => s.Name)
            .Select(s => new
            {
                s.Id, s.Name, Lobs = s.LineOfBusiness.Count,
                Memberships = s.SquadMembership.Where(m => m.Member.Active).Select(m => new { m.WeeklyHours, Leaves = m.Member.Leave.Select(l => new LeaveRange(l.StartDate, l.EndDate)).ToList() }).ToList(),
            }).ToListAsync();

        var f = Dates.Param(from);
        var t = Dates.Param(to);
        bool InScope(SprintView s) => (!Has(squad) || s.SquadId == squad) && (!Has(lob) || s.LobId == lob) && (!Has(release) || s.ReleaseId == release)
            && (!Has(sprint) || s.Id == sprint) && (f == null || s.End >= f) && (t == null || s.Start <= t);
        var scoped = a.Sprints.Where(InScope).ToList();
        var active = scoped.Where(s => s.State is "ACTIVE" or "PAUSED" || (Has(sprint) && s.Id == sprint && s.State != "PLANNED")).ToList();
        var pausedCount = active.Count(s => s.State == "PAUSED");
        var releases = a.Releases.Where(r => (!Has(squad) || r.SquadId == squad) && (!Has(lob) || r.LobId == lob) && (!Has(release) || r.Id == release) && r.DeployedDate == null
            && (f == null || r.TargetDate >= f) && (t == null || r.TargetDate <= t)).ToList();
        var memberName = a.Members.ToDictionary(m => m.Id, m => m.Name);
        var overloaded = scoped.Where(s => s.State != "CLOSED").SelectMany(s => s.Summary.ByMember
            .Where(kv => kv.Value.Assigned > s.Summary.CapacityByMember.GetValueOrDefault(kv.Key) + 0.01)
            .Select(kv => new { sprintId = s.Id, sprintLabel = $"{s.LobKey} {s.Name}", name = memberName.GetValueOrDefault(kv.Key) ?? "Removed member", assigned = kv.Value.Assigned, capacity = s.Summary.CapacityByMember.GetValueOrDefault(kv.Key) })).ToList();
        var slipped = a.Tasks.Count(x => x.Slipped && (!Has(squad) || x.SquadId == squad) && (!Has(lob) || x.LobId == lob) && (!Has(sprint) || x.SprintId == sprint));
        int? avgHealth = active.Count > 0 ? (int)Num.Round(active.Sum(x => (double)x.Summary.Health.Score) / active.Count) : null;
        var lateReleases = releases.Count(r => r.TargetDate < a.Today || (r.ForecastDelayDays ?? 0) > 0);

        // Capacity this week per squad
        var weekStart = Dates.StartOfWeek(a.Today, 0);
        var weekEnd = weekStart.AddDays(6);
        var capRows = squadRows.Where(s => !Has(squad) || s.Id == squad).Select(s => new
        {
            s.Id, s.Name, members = s.Memberships.Count, lobs = s.Lobs,
            nominal = s.Memberships.Sum(m => m.WeeklyHours),
            capacity = s.Memberships.Sum(m => Capacity.Between(weekStart, weekEnd, m.WeeklyHours, cal, m.Leaves)),
            onLeave = s.Memberships.Count(m => m.Leaves.Any(l => l.StartDate <= weekEnd && l.EndDate >= weekStart)),
        }).ToList();

        return Ok(new
        {
            options = Options(a),
            today = Dates.ToIso(a.Today),
            stats = new { active = active.Count - pausedCount, paused = pausedCount, avgHealth, overloaded = overloaded.Count, blocked = blocked.Count, slipped, lateReleases, openReleases = releases.Count },
            sprints = active.Select(s => new
            {
                s.Id, s.Name, s.LobKey, s.SquadName, s.State, health = s.Summary.Health,
                daysLeft = Math.Max(0, (int)Num.Round((s.End - a.Today).TotalDays)),
                pausedSince = s.State == "PAUSED" ? Dates.ToIso(s.Pauses.FirstOrDefault(p => p.ResumedOn == null)?.Start ?? s.Start) : null,
                s.Summary.DoneHours, s.Summary.RemainingHours, s.Summary.CommittedHours,
            }),
            releases = Permissions.ReleasesEnabled ? releases.Select(r => new { r.Id, r.Name, r.LobKey, target = Dates.ToIso(r.TargetDate), forecast = r.Forecast is { } fc ? Dates.ToIso(fc) : null, r.ForecastDelayDays, late = r.TargetDate < a.Today }) : null,
            overloaded,
            blockedItems = blocked.Select(i => new { i.Id, key = Domain.Work.WorkItems.ItemKey(i.LobKey, i.Number), i.Title, i.Assignee, i.BlockedReason }),
            week = new { start = Dates.ToIso(weekStart), end = Dates.ToIso(weekEnd) },
            capacity = capRows,
        });
    }
}
