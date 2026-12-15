using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SoloScrum.Api.Infrastructure;
using SoloScrum.Api.Services;
using SoloScrum.Data;
using SoloScrum.Data.Entities;
using SoloScrum.Domain.Common;
using SoloScrum.Domain.Planning;
using SoloScrum.Domain.Security;
using SoloScrum.Domain.Work;

namespace SoloScrum.Api.Controllers;

/// <summary>Sprints: list, details, planning, start, pause, resume, close, capacity shares and task baselines.</summary>
[ApiController]
[Route("api")]
public sealed class SprintsController(SoloScrumDbContext db, CurrentUser current, AuditService audit, AnalyticsService analytics, WorkItemService items, SettingsService settings)
    : ControllerBase
{
    private static string? Id(string? value) => string.IsNullOrEmpty(value) ? null : value;

    private async Task CheckReleaseAsync(string lobId, string? releaseId)
    {
        if (releaseId is null) return;
        var r = await db.Release.AsNoTracking().Where(x => x.Id == releaseId).Select(x => new { x.LobId }).FirstOrDefaultAsync()
            ?? throw new UserException("The chosen release no longer exists.");
        if (r.LobId != lobId) throw new UserException("A sprint can only join a release of its own line of business.");
    }

    public sealed record SprintRequest(string? LobId, string? Name, string? Goal, string? StartDate, string? EndDate, string? ReleaseId);

    private static (string Name, string Goal, DateTime Start, DateTime End, string? ReleaseId) Parse(SprintRequest b)
    {
        var name = Check.Name(b.Name);
        var goal = Check.Text(b.Goal);
        var start = Check.Date(b.StartDate);
        var end = Check.Date(b.EndDate);
        if (start > end) throw new UserException("The end date must be on or after the start date");
        return (name, goal, start, end, Id(b.ReleaseId));
    }

    // ================= list =================

    [HttpGet("sprints")]
    public async Task<IActionResult> List([FromQuery] string? squad, [FromQuery] string? lob, [FromQuery] string? state, [FromQuery] string? release,
        [FromQuery] string? from, [FromQuery] string? to, [FromQuery] string? q)
    {
        var me = await current.RequireViewAsync("sprints.view");
        var a = await analytics.LoadAsync();
        DateTime? fromD = Dates.TryParse(from, out var fd) ? fd : null;
        DateTime? toD = Dates.TryParse(to, out var td) ? td : null;
        var text = q?.Trim().ToLowerInvariant();
        var sprints = a.Sprints
            .Where(s => (string.IsNullOrEmpty(squad) || s.SquadId == squad) && (string.IsNullOrEmpty(lob) || s.LobId == lob)
                && (string.IsNullOrEmpty(state) || s.State == state) && (string.IsNullOrEmpty(release) || s.ReleaseId == release))
            .Where(s => (fromD == null || s.End >= fromD) && (toD == null || s.Start <= toD))
            .Where(s => string.IsNullOrEmpty(text) || s.Name.ToLowerInvariant().Contains(text))
            .OrderByDescending(s => s.Start)
            .Select(s => new
            {
                s.Id, s.Name, s.LobId, s.LobKey, s.LobName, s.SquadName, start = Dates.ToIso(s.Start), end = Dates.ToIso(s.End), s.LengthDays, s.State, s.ReleaseId,
                committedHours = s.Summary.CommittedHours, doneHours = s.Summary.DoneHours, health = s.Summary.Health,
            }).ToList();
        var lobOptions = a.Lobs.Select(l => new
        {
            l.Id, l.Name, l.Key, squadName = a.Squads.FirstOrDefault(s => s.Id == l.SquadId).Name ?? "", lengthDays = a.SprintLengthFor(l.Id),
            nextNumber = a.Sprints.Count(s => s.LobId == l.Id) + 1,
        });
        return Ok(new
        {
            sprints,
            squads = a.Squads.Select(s => new { s.Id, s.Name }),
            lobs = a.Lobs.Select(l => new { l.Id, l.Name, l.Key, l.SquadId }),
            lobOptions,
            today = Dates.ToIso(a.Today),
            canImport = me.Permissions.Contains("sprints.import"),
            releasesEnabled = Permissions.ReleasesEnabled,
        });
    }

    [HttpPost("sprints")]
    public async Task<IActionResult> Create([FromBody] SprintRequest body)
    {
        await current.RequirePermissionAsync("sprints.manage");
        var lobId = Id(body.LobId) ?? throw new UserException("Please choose a line of business");
        var v = Parse(body);
        if (!await db.LineOfBusiness.AnyAsync(l => l.Id == lobId)) throw new UserException("Please choose a line of business");
        await CheckReleaseAsync(lobId, v.ReleaseId);
        var sprint = new Sprint { LobId = lobId, Name = v.Name, Goal = v.Goal, StartDate = v.Start, EndDate = v.End, ReleaseId = v.ReleaseId, State = "PLANNED" };
        db.Sprint.Add(sprint);
        await db.SaveChangesAsync();
        return Ok(new { ok = true, id = sprint.Id });
    }

    // ================= details =================

    [HttpGet("sprints/{id}")]
    public async Task<IActionResult> Detail(string id, [FromQuery] string? q)
    {
        var me = await current.RequireViewAsync("sprints.view");
        var a = await analytics.LoadAsync();
        var s = a.Sprints.FirstOrDefault(x => x.Id == id) ?? throw new NotFoundException();
        var sum = s.Summary;
        var edit = me.Permissions.Contains("sprints.manage");
        var editable = s.State != "CLOSED" && edit;

        static double Hours(IEnumerable<(double? Estimate, string Status)> kids, bool onlyOpen = false) =>
            kids.Where(k => !onlyOpen || k.Status != "DONE").Sum(k => k.Estimate ?? 0);

        var inSprint = (await db.WorkItem.AsNoTracking().Where(i => i.SprintId == id && (i.Type == "STORY" || i.Type == "BUG"))
                .OrderBy(i => i.Rank).ThenBy(i => i.Number)
                .Select(i => new { i.Id, i.Type, i.Number, i.Title, i.Status, i.Blocked, kids = i.InverseParent.Where(c => c.Type == "TASK").Select(c => new { c.EstimateHours, c.Status }).ToList() })
                .ToListAsync())
            .Select(i => new
            {
                i.Id, i.Type, key = WorkItems.ItemKey(s.LobKey, i.Number), i.Title, i.Status, i.Blocked,
                openHours = Hours(i.kids.Select(k => (k.EstimateHours, k.Status)), true), totalHours = Hours(i.kids.Select(k => (k.EstimateHours, k.Status))),
            }).ToList();

        var candidates = new List<object>();
        if (editable)
        {
            var query = db.WorkItem.AsNoTracking().Where(i => i.LobId == s.LobId && (i.Type == "STORY" || i.Type == "BUG") && i.SprintId == null && i.Status != "DONE");
            if (!string.IsNullOrEmpty(q)) query = query.Where(i => i.Title.Contains(q));
            // Highest priority first (High, Medium, Low), then backlog order.
            var rows = await query.OrderBy(i => i.Priority == "HIGH" ? 0 : i.Priority == "MEDIUM" ? 1 : 2).ThenBy(i => i.Rank).ThenBy(i => i.Number).Take(100)
                .Select(i => new { i.Id, i.Type, i.Number, i.Title, i.Status, i.Priority, kids = i.InverseParent.Where(c => c.Type == "TASK").Select(c => new { c.EstimateHours, c.Status }).ToList() })
                .ToListAsync();
            candidates.AddRange(rows.Select(i => new
            {
                i.Id, i.Type, key = WorkItems.ItemKey(s.LobKey, i.Number), i.Title, i.Status, priority = WorkItems.PriorityLabel[i.Priority],
                hours = Hours(i.kids.Select(k => (k.EstimateHours, k.Status))), taskCount = i.kids.Count, missing = i.kids.Count(k => k.EstimateHours == null),
            }));
        }

        var overlapping = a.Sprints.Where(x => x.SquadId == s.SquadId && x.Id != s.Id && x.Start <= s.End && x.End >= s.Start).Select(x => x.Name).ToList();
        var otherOpen = a.Sprints.Where(x => x.LobId == s.LobId && x.Id != s.Id && x.State != "CLOSED").Select(x => new { x.Id, x.Name, start = Dates.ToIso(x.Start) }).ToList();
        var releases = a.Releases.Where(r => r.LobId == s.LobId).Select(r => new { r.Id, r.Name }).ToList();
        var memberName = a.Members.ToDictionary(m => m.Id, m => m.Name);
        var memberIds = sum.CapacityByMember.Keys.Concat(sum.ByMember.Keys).Distinct();
        var capacityRows = memberIds.Select(mid => new
            {
                id = mid, name = memberName.GetValueOrDefault(mid, "Removed member"), capacity = sum.CapacityByMember.GetValueOrDefault(mid),
                assigned = sum.ByMember.TryGetValue(mid, out var l) ? l.Assigned : 0, done = sum.ByMember.TryGetValue(mid, out var l2) ? l2.Done : 0,
                plan = sum.Plans?.GetValueOrDefault(mid), share = s.Overrides.TryGetValue(mid, out var o) ? (double?)o : null,
            })
            .OrderBy(r => r.name, StringComparer.Create(System.Globalization.CultureInfo.InvariantCulture, System.Globalization.CompareOptions.None)).ToList();
        var openPause = s.Pauses.FirstOrDefault(p => p.ResumedOn == null);
        // If it resumed today, how far would the end date move?
        var pausedWorkingDays = openPause != null && a.Today > openPause.Start ? Capacity.WorkingDaysBetween(openPause.Start, a.Today.AddDays(-1), a.Cal) : 0;
        var extendedEnd = pausedWorkingDays > 0 ? Capacity.AddWorkingDays(s.End, pausedWorkingDays, a.Cal) : s.End;

        return Ok(new
        {
            sprint = new
            {
                s.Id, s.Name, s.Goal, s.LobId, s.LobKey, s.LobName, s.SquadId, s.SquadName, start = Dates.ToIso(s.Start), end = Dates.ToIso(s.End), s.LengthDays, s.State,
                s.ReleaseId, closedAt = s.ClosedAt is null ? null : Dates.ToIso(s.ClosedAt.Value),
                pauses = s.Pauses.Select(p => new { p.Id, start = Dates.ToIso(p.Start), resumedOn = p.ResumedOn is null ? null : Dates.ToIso(p.ResumedOn.Value), p.Reason, p.ExtendedByDays, p.WorkingDays }),
            },
            summary = sum,
            inSprint, candidates, overlapping, otherOpen, releases, capacity = capacityRows,
            openPause = openPause is null ? null : new { start = Dates.ToIso(openPause.Start), openPause.Reason },
            pausedWorkingDays, extendedEnd = Dates.ToIso(extendedEnd), today = Dates.ToIso(a.Today),
            canManage = edit, canRun = me.Permissions.Contains("sprints.run"), releasesEnabled = Permissions.ReleasesEnabled,
        });
    }

    [HttpPut("sprints/{id}")]
    public async Task<IActionResult> Update(string id, [FromBody] SprintRequest body)
    {
        await current.RequirePermissionAsync("sprints.manage");
        var v = Parse(body);
        var sprint = await db.Sprint.FirstOrDefaultAsync(s => s.Id == id) ?? throw new UserException("This sprint no longer exists.");
        await CheckReleaseAsync(sprint.LobId, v.ReleaseId);
        // A closed sprint keeps its dates (its results were saved), but its name, goal and release can still be corrected.
        sprint.Name = v.Name;
        sprint.Goal = v.Goal;
        sprint.ReleaseId = v.ReleaseId;
        if (sprint.State != "CLOSED")
        {
            sprint.StartDate = v.Start;
            sprint.EndDate = v.End;
        }
        await db.SaveChangesAsync();
        return Ok(new { ok = true, message = "Saved." });
    }

    public sealed record IdRequest(string? Id);

    [HttpPost("sprints/{id}/start")]
    public async Task<IActionResult> Start(string id)
    {
        await current.RequirePermissionAsync("sprints.run");
        await using var tx = await db.Database.BeginTransactionAsync();
        var sprint = await db.Sprint.Include(s => s.WorkItem).FirstOrDefaultAsync(s => s.Id == id) ?? throw new UserException("This sprint no longer exists.");
        if (sprint.State != "PLANNED") throw new UserException("Only a planned sprint can be started.");
        if (!sprint.WorkItem.Any(i => i.Type != "TASK")) throw new UserException("Add at least one user story or bug before starting the sprint.");
        // Commitment snapshot: tasks keep their hours, stories and bugs are recorded for the carry-over count.
        foreach (var i in sprint.WorkItem)
            db.SprintCommitment.Add(new SprintCommitment { SprintId = id, WorkItemId = i.Id, Hours = i.Type == "TASK" ? i.EstimateHours ?? 0 : 0 });
        sprint.State = "ACTIVE";
        sprint.StartedAt = DateTime.UtcNow;
        await db.SaveChangesAsync();
        await tx.CommitAsync();
        return Ok(new { ok = true });
    }

    public sealed record PauseRequest(string? Date, string? Reason, bool Extend);

    /// <summary>Put an active sprint on hold from a date (today or earlier).</summary>
    [HttpPost("sprints/{id}/pause")]
    public async Task<IActionResult> Pause(string id, [FromBody] PauseRequest body)
    {
        await current.RequirePermissionAsync("sprints.run");
        var from = Check.Date(body.Date);
        var reason = Check.Text(body.Reason, 500, "The reason is too long");
        await using var tx = await db.Database.BeginTransactionAsync();
        var sprint = await db.Sprint.FirstOrDefaultAsync(s => s.Id == id) ?? throw new UserException("This sprint no longer exists.");
        if (sprint.State != "ACTIVE") throw new UserException(sprint.State == "PAUSED" ? "This sprint is already paused." : "Only an active sprint can be paused.");
        if (from > Dates.TodayUtc()) throw new UserException("A sprint can be paused from today or an earlier day, not a future day.");
        if (from < sprint.StartDate) throw new UserException($"The pause cannot start before the sprint starts ({Dates.ToIso(sprint.StartDate)}).");
        var last = await db.SprintPause.Where(p => p.SprintId == id).OrderByDescending(p => p.StartDate).FirstOrDefaultAsync();
        if (last?.ResumedOn != null && from < last.ResumedOn) throw new UserException($"The sprint was paused until {Dates.ToIso(last.ResumedOn.Value)}. Choose a later day.");
        db.SprintPause.Add(new SprintPause { SprintId = id, StartDate = from, Reason = reason, CreatedAt = DateTime.UtcNow });
        sprint.State = "PAUSED";
        await db.SaveChangesAsync();
        await tx.CommitAsync();
        return Ok(new { ok = true });
    }

    /// <summary>Resume a paused sprint; with "extend" the end date moves out by the working days it was paused.</summary>
    [HttpPost("sprints/{id}/resume")]
    public async Task<IActionResult> Resume(string id, [FromBody] PauseRequest body)
    {
        await current.RequirePermissionAsync("sprints.run");
        var on = Check.Date(body.Date);
        var cal = await settings.GetCalendarAsync();
        await using var tx = await db.Database.BeginTransactionAsync();
        var sprint = await db.Sprint.FirstOrDefaultAsync(s => s.Id == id) ?? throw new UserException("This sprint no longer exists.");
        var pause = await db.SprintPause.FirstOrDefaultAsync(p => p.SprintId == id && p.ResumedOn == null);
        if (sprint.State != "PAUSED" || pause is null) throw new UserException("This sprint is not paused.");
        if (on < pause.StartDate) throw new UserException($"The sprint was paused from {Dates.ToIso(pause.StartDate)}. Choose that day or a later one.");
        if (on > Dates.TodayUtc()) throw new UserException("A sprint can be resumed from today or an earlier day, not a future day.");
        var pausedWorkingDays = on > pause.StartDate ? Capacity.WorkingDaysBetween(pause.StartDate, on.AddDays(-1), cal) : 0;
        var extendBy = body.Extend ? pausedWorkingDays : 0;
        pause.ResumedOn = on;
        pause.ExtendedByDays = extendBy;
        sprint.State = "ACTIVE";
        if (extendBy > 0) sprint.EndDate = Capacity.AddWorkingDays(sprint.EndDate, extendBy, cal);
        await db.SaveChangesAsync();
        await tx.CommitAsync();
        return Ok(new { ok = true });
    }

    public sealed record CloseRequest(string? CarryTo);

    [HttpPost("sprints/{id}/close")]
    public async Task<IActionResult> Close(string id, [FromBody] CloseRequest body)
    {
        await current.RequirePermissionAsync("sprints.run");
        var carryTo = Id(body.CarryTo);
        var sprint = await db.Sprint.AsNoTracking().FirstOrDefaultAsync(s => s.Id == id) ?? throw new UserException("This sprint no longer exists.");
        if (sprint.State is not ("ACTIVE" or "PAUSED")) throw new UserException("Only an active or paused sprint can be closed.");
        if (carryTo != null)
        {
            var target = await db.Sprint.AsNoTracking().FirstOrDefaultAsync(s => s.Id == carryTo);
            if (target is null || target.LobId != sprint.LobId || target.State == "CLOSED" || target.Id == id)
                throw new UserException("Choose another open sprint of the same line of business, or the backlog.");
        }
        // Save the final numbers before anything moves.
        var view = (await analytics.LoadAsync(asClosed: id)).Sprints.FirstOrDefault(s => s.Id == id) ?? throw new UserException("This sprint no longer exists.");

        await using var tx = await db.Database.BeginTransactionAsync();
        var carried = await db.WorkItem.Where(i => i.SprintId == id && (i.Type == "STORY" || i.Type == "BUG") && i.Status != "DONE").Select(i => i.Id).ToListAsync();
        var result = view.Summary.With(carried.Count);
        foreach (var chunk in carried.Chunk(1000))
            await db.SprintCommitment.Where(c => c.SprintId == id && chunk.Contains(c.WorkItemId)).ExecuteUpdateAsync(c => c.SetProperty(x => x.CarriedOver, true));
        // A sprint closed while paused ends its pause today.
        var today = Dates.TodayUtc();
        await db.SprintPause.Where(p => p.SprintId == id && p.ResumedOn == null).ExecuteUpdateAsync(p => p.SetProperty(x => x.ResumedOn, today));
        var entity = await db.Sprint.FirstAsync(s => s.Id == id);
        entity.State = "CLOSED";
        entity.ClosedAt = DateTime.UtcNow;
        entity.Result = result.ToJson();
        await items.MoveItemsToSprintAsync(carried, carryTo);
        await db.SaveChangesAsync();
        await tx.CommitAsync();
        return Ok(new { ok = true });
    }

    private async Task DeletePlannedAsync(List<string> ids)
    {
        var stories = await db.WorkItem.Where(i => i.SprintId != null && ids.Contains(i.SprintId) && (i.Type == "STORY" || i.Type == "BUG")).Select(i => i.Id).ToListAsync();
        await items.MoveItemsToSprintAsync(stories, null);
        await db.SaveChangesAsync();
        // Done tasks that stayed behind: the database does not clear this on delete, so the app does.
        await db.WorkItem.Where(i => i.SprintId != null && ids.Contains(i.SprintId)).ExecuteUpdateAsync(i => i.SetProperty(x => x.SprintId, (string?)null));
        await db.Sprint.Where(s => ids.Contains(s.Id)).ExecuteDeleteAsync();
    }

    [HttpDelete("sprints/{id}")]
    public async Task<IActionResult> Delete(string id)
    {
        await current.RequirePermissionAsync("sprints.manage");
        var sprint = await db.Sprint.AsNoTracking().FirstOrDefaultAsync(s => s.Id == id) ?? throw new UserException("This sprint no longer exists.");
        if (sprint.State != "PLANNED") throw new UserException("Only a planned sprint can be deleted. Active and closed sprints keep their history.");
        await using var tx = await db.Database.BeginTransactionAsync();
        await DeletePlannedAsync([id]);
        await tx.CommitAsync();
        return Ok(new { ok = true, redirect = "/sprints" });
    }

    public sealed record IdsRequest(List<string>? Ids);

    /// <summary>Delete the ticked sprints. Only planned sprints go; their items go back to the backlog.</summary>
    [HttpPost("sprints/delete")]
    public async Task<IActionResult> DeleteMany([FromBody] IdsRequest body)
    {
        var me = await current.RequirePermissionAsync("sprints.manage");
        var ids = (body.Ids ?? []).Where(x => !string.IsNullOrEmpty(x)).Distinct().ToList();
        if (ids.Count == 0) throw new UserException("Tick at least one sprint first.");
        var sprints = await db.Sprint.AsNoTracking().Where(s => ids.Contains(s.Id)).Select(s => new { s.Id, s.Name, s.State, key = s.Lob.Code }).ToListAsync();
        var deletable = sprints.Where(s => s.State == "PLANNED").ToList();
        var skipped = sprints.Where(s => s.State != "PLANNED").Select(s => $"{s.key} {s.Name} was kept: it is {s.State.ToLowerInvariant()}, and active, paused and closed sprints keep their history.").ToList();
        if (deletable.Count == 0) throw new UserException("Nothing was deleted. Only planned sprints can be deleted.", skipped);
        await using var tx = await db.Database.BeginTransactionAsync();
        await DeletePlannedAsync(deletable.Select(s => s.Id).ToList());
        audit.Add(AuditService.For(me, "BULK_DELETE", "Sprints", null, null, new { recordType = "Sprint", count = deletable.Count, sprints = deletable.Select(s => $"{s.key} {s.Name}") }));
        await db.SaveChangesAsync();
        await tx.CommitAsync();
        return Ok(new { ok = true, message = $"Deleted {deletable.Count} sprint{(deletable.Count == 1 ? "" : "s")}.", details = skipped.Count > 0 ? skipped : null });
    }

    public sealed record ShareRequest(string? MemberId, JsonElement? Percent);

    /// <summary>How much of a member's hours this sprint gets while sprints overlap. Empty = even split.</summary>
    [HttpPut("sprints/{id}/shares")]
    public async Task<IActionResult> Share(string id, [FromBody] ShareRequest body)
    {
        await current.RequirePermissionAsync("sprints.manage");
        var memberId = Id(body.MemberId) ?? throw new UserException("Please choose a member");
        var percent = Check.NumberOrNull(body.Percent, "Percent must be a number");
        if (percent < 0) throw new UserException("Percent cannot be negative");
        if (percent > 100) throw new UserException("Percent cannot exceed 100");
        var existing = await db.SprintMemberShare.FirstOrDefaultAsync(x => x.SprintId == id && x.MemberId == memberId);
        if (percent is null)
        {
            if (existing != null) db.SprintMemberShare.Remove(existing);
        }
        else if (existing != null) existing.SharePercent = percent.Value;
        else db.SprintMemberShare.Add(new SprintMemberShare { SprintId = id, MemberId = memberId, SharePercent = percent.Value });
        await db.SaveChangesAsync();
        return Ok(new { ok = true, message = "Saved." });
    }

    // ================= task baselines (timeline) =================

    public sealed record BaselineRequest(List<string>? TaskIds);

    /// <summary>Accept the current planned dates of tasks as their baseline. Dates are worked out here, never taken from the browser.</summary>
    [HttpPost("baselines/accept")]
    public async Task<IActionResult> AcceptBaseline([FromBody] BaselineRequest body)
    {
        await current.RequirePermissionAsync("timeline.act", "sprints.manage");
        var wanted = (body.TaskIds ?? []).Where(x => !string.IsNullOrEmpty(x)).ToHashSet();
        if (wanted.Count == 0) throw new UserException("Nothing to accept.");
        var a = await analytics.LoadAsync();
        var now = DateTime.UtcNow;
        var rows = a.Tasks.Where(t => wanted.Contains(t.Id) && t.Plan?.Start != null && t.Plan.End != null)
            .Select(t => new TaskBaseline { WorkItemId = t.Id, BaselineStart = t.Plan!.Start!.Value, BaselineEnd = t.Plan.End!.Value, AcceptedAt = now }).ToList();
        if (rows.Count > 0)
        {
            await using var tx = await db.Database.BeginTransactionAsync();
            var taskIds = rows.Select(r => r.WorkItemId).ToList();
            foreach (var chunk in taskIds.Chunk(1000)) await db.TaskBaseline.Where(b => chunk.Contains(b.WorkItemId)).ExecuteDeleteAsync();
            db.TaskBaseline.AddRange(rows);
            await db.SaveChangesAsync();
            await tx.CommitAsync();
        }
        return Ok(new { ok = true });
    }

    [HttpDelete("baselines/{taskId}")]
    public async Task<IActionResult> ResetBaseline(string taskId)
    {
        await current.RequirePermissionAsync("timeline.act", "sprints.manage");
        await db.TaskBaseline.Where(b => b.WorkItemId == taskId).ExecuteDeleteAsync();
        return Ok(new { ok = true });
    }
}
