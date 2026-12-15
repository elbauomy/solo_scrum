using Microsoft.EntityFrameworkCore;
using SoloScrum.Data;
using SoloScrum.Domain.Common;
using SoloScrum.Domain.Planning;
using SoloScrum.Domain.Work;

namespace SoloScrum.Api.Services;

/// <summary>Query-string filters of the timeline and the daily plan.</summary>
public sealed record TimelineQuery(string? Squad, string? Lob, string? Member, string? Sprint, string? Release, string? Only, string? From, string? To, string? Zoom,
    string? Days, string? All, string? ShowOff)
{
    public Timeline.Filters Filters(bool withOnly = true) => new(Squad, Lob, Member, Sprint, Release, withOnly ? Only : null);
}

public sealed record DailyPlanResult(AnalyticsResult A, DateTime From, int N, List<DateTime> Days, List<Timeline.MemberDays> Rows, List<SprintView> PausedSprints);

/// <summary>Loads the daily plan (shared by the page and the Excel export).</summary>
public sealed class TimelineService(SoloScrumDbContext db, AnalyticsService analytics)
{
    public static readonly int[] DayOptions = [1, 3, 7, 14, 28];

    public async Task<DailyPlanResult> LoadDailyPlanAsync(TimelineQuery f)
    {
        var from = Dates.Param(f.From) ?? Dates.TodayUtc();
        var n = int.TryParse(f.Days, out var nd) && DayOptions.Contains(nd) ? nd : 7;
        var allDays = Dates.EachDay(from, from.AddDays(n - 1)).ToList();
        var a = await analytics.LoadAsync();
        var until = allDays[^1].AddDays(1);
        bool Has(string? s) => !string.IsNullOrEmpty(s);
        var q = db.WorkItem.AsNoTracking().Where(t => t.Type == "TASK" && t.Status == "DONE" && t.AssigneeId != null && t.DoneAt >= from && t.DoneAt < until);
        if (Has(f.Member)) q = q.Where(t => t.AssigneeId == f.Member);
        if (Has(f.Lob)) q = q.Where(t => t.LobId == f.Lob);
        if (Has(f.Squad)) q = q.Where(t => t.Lob.SquadId == f.Squad);
        if (Has(f.Sprint)) q = q.Where(t => t.SprintId == f.Sprint);
        if (Has(f.Release)) q = q.Where(t => t.Sprint != null && t.Sprint.ReleaseId == f.Release);
        var done = await q.OrderBy(t => t.DoneAt).ThenBy(t => t.Number)
            .Select(t => new
            {
                t.Id, t.Number, t.Title, t.AssigneeId, t.DoneAt, t.EstimateHours, lobKey = t.Lob.Code,
                parentId = t.Parent != null ? t.Parent.Id : null, parentNumber = t.Parent != null ? (int?)t.Parent.Number : null, parentTitle = t.Parent != null ? t.Parent.Title : null,
                sprintName = t.Sprint != null ? t.Sprint.Name : null,
            }).ToListAsync();

        var working = Timeline.WorkingColumns(allDays, a.Cal);
        var days = Has(f.ShowOff) || working.Count == 0 ? allDays : working;
        var (tasks, _) = Timeline.Filter(a, f.Filters(withOnly: false));
        var doneTasks = done.Select(t => new Timeline.DoneTask(t.Id, WorkItems.ItemKey(t.lobKey, t.Number), t.Title, t.AssigneeId!, t.DoneAt!.Value, t.EstimateHours,
            t.parentId, t.parentNumber != null ? WorkItems.ItemKey(t.lobKey, t.parentNumber.Value) : "", t.parentTitle ?? "", t.sprintName ?? "")).ToList();
        var members = a.Members.Where(m => m.Active && (!Has(f.Squad) || m.SquadIds.Contains(f.Squad!)) && (!Has(f.Member) || m.Id == f.Member)).ToList();
        var rows = Timeline.BuildDailyPlan(tasks, doneTasks, days, a.Cal, a.Leaves, members.Select(m => (m.Id, m.Name)).ToList(), Has(f.All) ? members.Select(m => m.Id).ToList() : null);
        var paused = a.Sprints.Where(s => s.State == "PAUSED" && (!Has(f.Squad) || s.SquadId == f.Squad) && (!Has(f.Lob) || s.LobId == f.Lob) && (!Has(f.Sprint) || s.Id == f.Sprint)).ToList();
        return new DailyPlanResult(a, from, n, days, rows, paused);
    }
}
