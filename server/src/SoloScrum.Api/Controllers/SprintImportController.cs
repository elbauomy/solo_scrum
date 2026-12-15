using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SoloScrum.Api.Infrastructure;
using SoloScrum.Api.Services;
using SoloScrum.Data;
using SoloScrum.Data.Entities;
using SoloScrum.Domain.Common;
using SoloScrum.Domain.Planning;
using static SoloScrum.Domain.Planning.SprintSheet;

namespace SoloScrum.Api.Controllers;

/// <summary>
/// The sprint planning sheet (.xlsx or .csv). "check" shows what would happen; "import" creates or updates the sprint,
/// its members' capacity, stories and tasks, all in one transaction.
/// </summary>
[ApiController]
[Route("api")]
public sealed class SprintImportController(SoloScrumDbContext db, CurrentUser current, AuditService audit, SettingsService settings) : ControllerBase
{
    private const long MaxBytes = 5 * 1024 * 1024;

    [HttpGet("import/sprints")]
    public async Task<IActionResult> Options()
    {
        await current.RequireViewAsync("sprints.import");
        var lobs = await db.LineOfBusiness.AsNoTracking().OrderBy(l => l.Name)
            .Select(l => new { l.Id, l.Name, key = l.Code, squadName = l.Squad.Name }).ToListAsync();
        return Ok(new { lobs, releasesEnabled = Domain.Security.Permissions.ReleasesEnabled });
    }

    [HttpPost("import/sprints")]
    [RequestSizeLimit(8 * 1024 * 1024)]
    public async Task<IActionResult> Import([FromForm] IFormFile? file, [FromForm] string? mode, [FromForm] string? lobId)
    {
        var me = await current.RequirePermissionAsync("sprints.import");
        if (file is null || file.Length == 0) throw new UserException("Please choose your sprint planning file (.xlsx or .csv).");
        var isCsv = file.FileName.EndsWith(".csv", StringComparison.OrdinalIgnoreCase);
        if (!isCsv && !file.FileName.EndsWith(".xlsx", StringComparison.OrdinalIgnoreCase)) throw new UserException("The file must be an Excel .xlsx file or a .csv file.");
        if (file.Length > MaxBytes) throw new UserException("The file is larger than 5 MB.");
        var doImport = mode == "import";
        var lobOverrideId = string.IsNullOrEmpty(lobId) ? null : lobId;

        List<(string Sheet, string[][] Grid)> grids;
        try
        {
            await using var stream = file.OpenReadStream();
            using var ms = new MemoryStream();
            await stream.CopyToAsync(ms);
            ms.Position = 0;
            grids = isCsv ? [("CSV", ParseCsv(new System.Text.UTF8Encoding(false).GetString(ms.ToArray())))] : Excel.ReadGrids(ms);
        }
        catch
        {
            throw new UserException("This file could not be read. Please upload the .xlsx or .csv of your sprint planning sheet.");
        }
        var found = grids.FirstOrDefault(g => LooksLikePlanningSheet(g.Grid));
        if (found.Grid is null)
        {
            var names = string.Join(", ", grids.Select(g => g.Sheet));
            throw new UserException($"No sheet with a \"Team Member\" heading was found. Sheets in the file: {(names.Length > 0 ? names : "none")}.");
        }
        var parsed = SprintSheet.Parse(found.Grid);

        var lobs = await db.LineOfBusiness.AsNoTracking()
            .Select(l => new PlanLob(l.Id, l.Name, l.Code, l.SquadId, l.Squad.Name)).ToListAsync();
        var cal = await settings.GetCalendarAsync();
        var lob = ResolveLob(parsed, lobs, lobOverrideId).Lob;

        var members = (await db.Member.AsNoTracking()
            .Select(m => new { m.Id, m.Name, m.Role, m.Active, squads = m.SquadMembership.Select(x => x.SquadId).ToList() }).ToListAsync())
            .Select(m => new PlanMember(m.Id, m.Name, m.Role, m.Active, m.squads)).ToList();
        var releases = await db.Release.AsNoTracking().Select(r => new PlanRelease(r.Id, r.LobId, r.Name)).ToListAsync();
        var sprints = await db.Sprint.AsNoTracking().Select(s => new PlanSprint(s.Id, s.LobId, s.Name, s.State, s.ReleaseId)).ToListAsync();
        var items = lob is null ? [] : await db.WorkItem.AsNoTracking()
            .Where(i => i.LobId == lob.Id && (i.Type == "STORY" || i.Type == "BUG" || i.Type == "TASK"))
            .Select(i => new PlanItem(i.Id, i.Type, i.Title, i.Status, i.SprintId, i.ParentId, i.AssigneeId, i.EstimateHours, i.Rank)).ToListAsync();

        var calendarDays = parsed.From != null && parsed.To != null ? Capacity.WorkingDaysBetween(Dates.Parse(parsed.From), Dates.Parse(parsed.To), cal) : 0;
        var plan = Plan(parsed, new PlanContext
        {
            Lobs = lobs, LobOverrideId = lobOverrideId, Members = members, Releases = releases, Sprints = sprints, Items = items,
            WorkingDaysPerWeek = cal.WorkingDays.Count, CalendarDays = calendarDays,
        });

        if (plan.Errors.Count > 0 || plan.Ops is null)
            return BadRequest(new { error = $"The sheet has {plan.Errors.Count} problem(s). Nothing was imported.", details = plan.Errors, preview = plan.Preview });
        if (!doImport) return Ok(new { ok = true, message = "The sheet is valid. Review what will happen below, then click Import.", preview = plan.Preview });

        var t = plan.Preview!.Totals;
        await using var tx = await db.Database.BeginTransactionAsync();
        var sprintId = await ApplyAsync(plan.Ops, me.Id);
        audit.Add(AuditService.For(me, "PLANNING_SHEET_IMPORTED", "Sprint", sprintId, plan.Preview.Sprint.Name,
            new { file = file.FileName, stories = t.Stories, newStories = t.NewStories, tasks = t.Tasks, newTasks = t.NewTasks, updatedTasks = t.UpdatedTasks, hours = t.Hours }));
        await db.SaveChangesAsync();
        await tx.CommitAsync();
        return Ok(new
        {
            ok = true,
            message = $"Imported {plan.Preview.Sprint.Name}: {t.Stories} stor{(t.Stories == 1 ? "y" : "ies")} ({t.NewStories} new), {t.Tasks} tasks ({t.NewTasks} new, {t.UpdatedTasks} updated), {Num.JsString(t.Hours)} hours.",
            preview = plan.Preview,
            link = new { href = $"/sprints/{sprintId}", label = $"Open {plan.Preview.Sprint.Name}" },
        });
    }

    private async Task<string> ApplyAsync(ImportOps ops, string by)
    {
        var now = DateTime.UtcNow;

        // ---- members and squad membership
        var newMemberIds = ops.NewMembers.Select(_ => SoloScrumDbContext.NewId()).ToList();
        for (var i = 0; i < ops.NewMembers.Count; i++)
            db.Member.Add(new Member { Id = newMemberIds[i], Name = ops.NewMembers[i].Name, Role = ops.NewMembers[i].Role, Active = true, EmployeeCode = "", Company = "", Team = "" });
        string MemberId(Ref r) => r.ExistingId ?? newMemberIds[r.NewIndex!.Value];
        if (ops.Memberships.Count > 0)
        {
            // Members already in the squad keep their hours.
            var wanted = ops.Memberships.Select(m => (MemberId: MemberId(m.Member), m.WeeklyHours)).ToList();
            var ids = wanted.Select(w => w.MemberId).ToList();
            var have = (await db.SquadMembership.Where(x => x.SquadId == ops.SquadId && ids.Contains(x.MemberId)).Select(x => x.MemberId).ToListAsync()).ToHashSet();
            foreach (var w in wanted.Where(w => !have.Contains(w.MemberId)).DistinctBy(w => w.MemberId))
                db.SquadMembership.Add(new SquadMembership { MemberId = w.MemberId, SquadId = ops.SquadId, WeeklyHours = w.WeeklyHours });
        }

        // ---- sprint
        var s = ops.Sprint;
        Sprint sprint;
        if (s.ExistingId != null)
        {
            sprint = await db.Sprint.FirstAsync(x => x.Id == s.ExistingId);
            sprint.StartDate = Dates.Parse(s.StartDate);
            sprint.EndDate = Dates.Parse(s.EndDate);
            sprint.ReleaseId = s.ReleaseId;
        }
        else
        {
            sprint = new Sprint { Id = SoloScrumDbContext.NewId(), LobId = ops.LobId, Name = s.Name, Goal = "", State = "PLANNED", StartDate = Dates.Parse(s.StartDate), EndDate = Dates.Parse(s.EndDate), ReleaseId = s.ReleaseId };
            db.Sprint.Add(sprint);
        }
        var sprintId = sprint.Id;

        // ---- each member's capacity for this sprint
        db.SprintMemberPlan.RemoveRange(await db.SprintMemberPlan.Where(p => p.SprintId == sprintId).ToListAsync());
        foreach (var p in ops.Plans)
            db.SprintMemberPlan.Add(new SprintMemberPlan
            {
                SprintId = sprintId, MemberId = MemberId(p.Member), AvailabilityPct = p.AvailabilityPct, InitialHours = p.InitialHours, MeetingsHours = p.MeetingsHours,
                VacationHours = p.VacationHours, ExcuseHours = p.ExcuseHours, OtherHours = p.OtherHours, CapacityHours = p.CapacityHours,
            });

        // ---- numbering and ranks
        var count = ops.NewStories.Count + ops.NewTasks.Count;
        var number = (await db.Database
            .SqlQuery<int>($"UPDATE [LineOfBusiness] SET [nextItemNumber] = [nextItemNumber] + {count} OUTPUT inserted.[nextItemNumber] AS [Value] WHERE [id] = {ops.LobId}")
            .ToListAsync())[0] - count;
        var topRank = await db.WorkItem.Where(i => i.LobId == ops.LobId && i.ParentId == null).MaxAsync(i => (double?)i.Rank) ?? 0;
        var existingStoryIds = ops.NewTasks.Where(x => x.Story.ExistingId != null).Select(x => x.Story.ExistingId!).Distinct().ToList();
        var nextChildRank = (await db.WorkItem.Where(i => i.ParentId != null && existingStoryIds.Contains(i.ParentId))
                .GroupBy(i => i.ParentId!).Select(g => new { g.Key, max = g.Max(i => i.Rank) }).ToListAsync())
            .ToDictionary(x => x.Key, x => x.max);

        var history = new List<WorkItemHistory>();
        void Track(string id, string field, string? oldValue, string? newValue) =>
            history.Add(new WorkItemHistory { WorkItemId = id, Field = field, OldValue = oldValue, NewValue = newValue, ChangedById = by, ChangedAt = now });
        var newRows = new List<WorkItem>();
        WorkItem NewItem(string type, string title, string description, string? parentId, string? assigneeId, double? hours, double rank) => new()
        {
            Id = SoloScrumDbContext.NewId(), Type = type, Number = number++, Title = title, Description = description, AcceptanceCriteria = "", Status = "NEW", Priority = "MEDIUM",
            LobId = ops.LobId, ParentId = parentId, AssigneeId = assigneeId, EstimateHours = hours, Rank = rank, SprintId = sprintId, BlockedReason = "",
        };
        void AddTask(string parentId, NewTaskOp t)
        {
            var rank = nextChildRank.GetValueOrDefault(parentId) + 1;
            nextChildRank[parentId] = rank;
            var task = NewItem("TASK", t.Title, "", parentId, MemberId(t.Member), t.Hours, rank);
            newRows.Add(task);
            Track(task.Id, "created", null, "TASK");
            Track(task.Id, "sprint", null, sprintId);
        }

        for (var i = 0; i < ops.NewStories.Count; i++)
        {
            var st = NewItem("STORY", ops.NewStories[i].Title, ops.NewStories[i].Description, null, null, null, topRank + i + 1);
            newRows.Add(st);
            Track(st.Id, "created", null, "STORY");
            Track(st.Id, "sprint", null, sprintId);
            // tasks of this new story, directly after it so the numbers read in order
            foreach (var t in ops.NewTasks.Where(x => x.Story.NewIndex == i)) AddTask(st.Id, t);
        }
        foreach (var t in ops.NewTasks.Where(x => x.Story.ExistingId != null)) AddTask(t.Story.ExistingId!, t);

        // ---- existing stories: plan them into the sprint, their open tasks follow
        if (ops.MoveStories.Count > 0)
        {
            var ids = ops.MoveStories;
            var moving = await db.WorkItem.Where(i => ids.Contains(i.Id) || (i.ParentId != null && ids.Contains(i.ParentId) && i.Type == "TASK" && i.Status != "DONE")).ToListAsync();
            foreach (var m in moving.Where(m => m.SprintId != sprintId))
            {
                Track(m.Id, "sprint", m.SprintId, sprintId);
                m.SprintId = sprintId;
            }
        }

        db.WorkItem.AddRange(newRows);
        if (ops.UpdateTasks.Count > 0)
        {
            var ids = ops.UpdateTasks.Select(u => u.Id).ToList();
            var tasks = await db.WorkItem.Where(i => ids.Contains(i.Id)).ToDictionaryAsync(i => i.Id);
            foreach (var u in ops.UpdateTasks)
            {
                tasks[u.Id].EstimateHours = u.Hours;
                Track(u.Id, "estimate", u.OldHours is null ? null : Num.JsString(u.OldHours.Value), Num.JsString(u.Hours));
            }
        }
        db.WorkItemHistory.AddRange(history);
        await db.SaveChangesAsync();
        return sprintId;
    }
}
