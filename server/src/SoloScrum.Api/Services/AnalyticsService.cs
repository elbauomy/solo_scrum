using Microsoft.EntityFrameworkCore;
using SoloScrum.Data;
using SoloScrum.Domain.Common;
using SoloScrum.Domain.Planning;
using SoloScrum.Domain.Security;

namespace SoloScrum.Api.Services;

/// <summary>
/// Reads what the analytics engine needs. Closed sprints use the numbers saved when they closed, so only the open
/// sprints' work items, commitments, plans, baselines and history are read: pages stay as fast in year three as in week one.
/// </summary>
public sealed class AnalyticsService(SoloScrumDbContext db, SettingsService settings)
{
    public async Task<AnalyticsResult> LoadAsync(string? asClosed = null)
    {
        var today = Dates.TodayUtc();
        var setting = await settings.GetAsync();
        var cal = await settings.GetCalendarAsync();
        var squads = await db.Squad.AsNoTracking().OrderBy(s => s.Name).Select(s => new { s.Id, s.Name, s.SprintLengthDays }).ToListAsync();
        var lobs = await db.LineOfBusiness.AsNoTracking().OrderBy(l => l.Name).Select(l => new { l.Id, l.Name, l.Code, l.SquadId, l.SprintLengthDays }).ToListAsync();
        var members = await db.Member.AsNoTracking().OrderBy(m => m.Name)
            .Select(m => new
            {
                m.Id, m.Name, m.Active,
                Memberships = m.SquadMembership.OrderBy(x => x.Id).Select(x => new { x.SquadId, x.WeeklyHours, Alloc = x.MemberLobAllocation.OrderBy(a => a.Id).Select(a => new { a.LobId, a.WeeklyHours }).ToList() }).ToList(),
                Leaves = m.Leave.OrderBy(l => l.Id).Select(l => new { l.StartDate, l.EndDate }).ToList(),
            }).ToListAsync();
        var sprintRows = await db.Sprint.AsNoTracking().OrderBy(s => s.StartDate).ThenBy(s => s.Name).ThenBy(s => s.Id)
            .Select(s => new { s.Id, s.LobId, s.Name, s.Goal, s.StartDate, s.EndDate, s.State, s.ReleaseId, s.StartedAt, s.ClosedAt, s.Result,
                Shares = s.SprintMemberShare.OrderBy(x => x.Id).Select(x => new { x.MemberId, x.SharePercent }).ToList() }).ToListAsync();

        var live = sprintRows.Where(s => s.State != "CLOSED" || s.Id == asClosed).Select(s => s.Id).ToList();
        var liveItems = await db.WorkItem.AsNoTracking().Where(i => i.SprintId != null && live.Contains(i.SprintId))
            .Select(i => new AItem(i.Id, i.Type, i.Number, i.Title, i.Status, i.Rank, i.LobId, i.ParentId, i.SprintId, i.AssigneeId, i.EstimateHours, i.Blocked, i.DoneAt, i.CreatedAt))
            .ToListAsync();
        var commitments = await db.SprintCommitment.AsNoTracking().Where(c => live.Contains(c.SprintId)).OrderBy(c => c.Id)
            .Select(c => new { c.SprintId, c.WorkItemId, c.Hours, c.CarriedOver }).ToListAsync();
        var loaded = new HashSet<string>(liveItems.Select(i => i.Id));
        var missing = liveItems.Select(i => i.ParentId).Concat(commitments.Select(c => c.WorkItemId)).Where(id => id != null && !loaded.Contains(id)).Distinct().ToList();
        var items = liveItems;
        if (missing.Count > 0)
        {
            var extra = new List<AItem>();
            foreach (var chunk in missing.Chunk(1000))
                extra.AddRange(await db.WorkItem.AsNoTracking().Where(i => chunk.Contains(i.Id))
                    .Select(i => new AItem(i.Id, i.Type, i.Number, i.Title, i.Status, i.Rank, i.LobId, i.ParentId, i.SprintId, i.AssigneeId, i.EstimateHours, i.Blocked, i.DoneAt, i.CreatedAt))
                    .ToListAsync());
            items = [.. liveItems, .. extra];
        }
        var baselines = await db.TaskBaseline.AsNoTracking().Where(b => b.WorkItem.SprintId != null && live.Contains(b.WorkItem.SprintId))
            .Select(b => new { b.WorkItemId, b.BaselineStart, b.BaselineEnd }).ToListAsync();
        var history = await db.WorkItemHistory.AsNoTracking().Where(h => h.Field == "sprint" && h.WorkItem.SprintId != null && live.Contains(h.WorkItem.SprintId))
            .OrderBy(h => h.ChangedAt).Select(h => new { h.WorkItemId, h.NewValue, h.ChangedAt }).ToListAsync();
        var plans = await db.SprintMemberPlan.AsNoTracking().Where(p => live.Contains(p.SprintId)).OrderBy(p => p.Id).ToListAsync();
        var pauses = await db.SprintPause.AsNoTracking().OrderBy(p => p.StartDate).ToListAsync();
        var releases = Permissions.ReleasesEnabled
            ? await db.Release.AsNoTracking().OrderBy(r => r.TargetDate).Include(r => r.ReleaseDateChange).ToListAsync()
            : [];

        return AnalyticsEngine.Compute(new AnalyticsInput
        {
            Today = today,
            Cal = cal,
            DefaultSprintLength = setting.DefaultSprintLengthDays,
            Squads = squads.Select(s => (s.Id, s.Name, s.SprintLengthDays)).ToList(),
            Lobs = lobs.Select(l => (l.Id, l.Name, l.Code, l.SquadId, l.SprintLengthDays)).ToList(),
            Members = members.Select(m => new AMember(m.Id, m.Name, m.Active,
                m.Memberships.Select(x => new AMembership(x.SquadId, x.WeeklyHours, x.Alloc.Select(a => (a.LobId, a.WeeklyHours)).ToList())).ToList(),
                m.Leaves.Select(l => new LeaveRange(l.StartDate, l.EndDate)).ToList())).ToList(),
            Sprints = sprintRows.Select(s => new ASprint(s.Id, s.LobId, s.Name, s.Goal, s.StartDate, s.EndDate, s.State, s.ReleaseId, s.StartedAt, s.ClosedAt, s.Result,
                s.Shares.Select(x => (x.MemberId, x.SharePercent)).ToList())).ToList(),
            Items = items,
            Commitments = commitments.Select(c => (c.SprintId, c.WorkItemId, c.Hours, c.CarriedOver)).ToList(),
            Baselines = baselines.Select(b => (b.WorkItemId, b.BaselineStart, b.BaselineEnd)).ToList(),
            Releases = releases.Select(r => new ARelease(r.Id, r.LobId, r.Name, r.Version, r.Notes, r.TargetDate, r.DeployedDate,
                r.ReleaseDateChange.OrderByDescending(c => c.ChangedAt).Select(c => new AReleaseChange(c.Id, c.OldDate, c.NewDate, c.Reason, c.ChangedAt)).ToList())).ToList(),
            SprintHistory = history.Select(h => (h.WorkItemId, h.NewValue, h.ChangedAt)).ToList(),
            MemberPlans = plans.Select(p => new AMemberPlan(p.SprintId, p.MemberId, p.CapacityHours, p.AvailabilityPct, p.InitialHours, p.MeetingsHours,
                p.VacationHours, p.ExcuseHours, p.OtherHours)).ToList(),
            Pauses = pauses.Select(p => new APause(p.Id, p.SprintId, p.StartDate, p.ResumedOn, p.Reason, p.ExtendedByDays)).ToList(),
            AsClosed = asClosed,
        });
    }
}
