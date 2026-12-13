using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SoloScrum.Api.Infrastructure;
using SoloScrum.Api.Services;
using SoloScrum.Data;
using SoloScrum.Data.Entities;
using SoloScrum.Domain.Common;
using SoloScrum.Domain.Work;

namespace SoloScrum.Api.Controllers;

/// <summary>The backlog, the item page and quick changes to work items.</summary>
[ApiController]
[Route("api")]
public sealed class WorkItemsController(SoloScrumDbContext db, CurrentUser current, AuditService audit, WorkItemService items, BacklogService backlog) : ControllerBase
{
    // ================= helpers =================

    private static string Title(string? value)
    {
        var v = (value ?? "").Trim();
        if (v.Length == 0) throw new UserException("Title is required");
        if (v.Length > 200) throw new UserException("Title is too long");
        return v;
    }

    private static double? Hours(JsonElement? value)
    {
        var n = Check.NumberOrNull(value, "Hours must be a number");
        if (n is null) return null;
        if (n < 0) throw new UserException("Hours cannot be negative");
        if (n > 1000) throw new UserException("Hours must be 1000 or less");
        return n;
    }

    private static string Priority(string? value) =>
        value is not null && WorkItems.Priorities.Contains(value) ? value : throw new UserException("Please choose a priority");

    private static string? Id(string? value) => string.IsNullOrEmpty(value) ? null : value;

    /// <summary>Reserves `count` item numbers in a line of business and returns the first one.</summary>
    private async Task<int> ReserveNumbersAsync(string lobId, int count)
    {
        var next = await db.Database
            .SqlQuery<int>($"UPDATE [LineOfBusiness] SET [nextItemNumber] = [nextItemNumber] + {count} OUTPUT inserted.[nextItemNumber] AS [Value] WHERE [id] = {lobId}")
            .ToListAsync();
        if (next.Count == 0) throw new UserException("Please choose a line of business.");
        return next[0] - count;
    }

    private sealed record TreeRow(string Id, string Type, string Status, double? EstimateHours, string? ParentId);

    private static Func<TreeRow, WorkItems.Node> NodeBuilder(IEnumerable<TreeRow> all)
    {
        var byParent = all.Where(i => i.ParentId != null).ToLookup(i => i.ParentId!);
        WorkItems.Node Build(TreeRow i) => new(i.Type, i.Status, i.EstimateHours, byParent[i.Id].Select(Build).ToList());
        return Build;
    }

    // ================= backlog =================

    [HttpGet("backlog")]
    public async Task<IActionResult> Backlog([FromQuery] BacklogFilters f)
    {
        var me = await current.RequireViewAsync("backlog.view");
        var groups = await backlog.LoadAsync(f);
        var squads = await db.Squad.AsNoTracking().OrderBy(s => s.Name).Select(s => new { s.Id, s.Name }).ToListAsync();
        var allLobs = await db.LineOfBusiness.AsNoTracking().OrderBy(l => l.Name).Select(l => new { l.Id, l.Name, key = l.Code, l.SquadId }).ToListAsync();
        var members = await db.Member.AsNoTracking().Where(m => m.Active).OrderBy(m => m.Name).Select(m => new { m.Id, m.Name }).ToListAsync();
        var options = await ItemFormOptionsAsync(Id(f.Squad), Id(f.Lob));
        return Ok(new
        {
            groups, squads, lobs = allLobs, members, options, filtering = f.HasItemFilters, hideDone = f.HideDone,
            shownCount = groups.Sum(g => g.Rows.Count(r => r.Matched)), totalCount = groups.Sum(g => g.TotalItems),
            canImportSheet = me.Permissions.Contains("sprints.import"),
        });
    }

    /// <summary>Options for the "new item" form: lines of business, possible parents, and members per squad.</summary>
    private async Task<object> ItemFormOptionsAsync(string? squadId, string? lobId)
    {
        var lobQuery = db.LineOfBusiness.AsNoTracking();
        if (squadId != null) lobQuery = lobQuery.Where(l => l.SquadId == squadId);
        if (lobId != null) lobQuery = lobQuery.Where(l => l.Id == lobId);
        var lobs = await lobQuery.OrderBy(l => l.Name).Select(l => new { l.Id, l.Name, key = l.Code, l.SquadId }).ToListAsync();
        var lobIds = lobs.Select(l => l.Id).ToList();
        string[] parentTypes = ["EPIC", "FEATURE", "STORY", "BUG"];
        // Finished items are not offered as parents for new work.
        var parents = (await db.WorkItem.AsNoTracking()
            .Where(i => parentTypes.Contains(i.Type) && i.Status != "DONE" && lobIds.Contains(i.LobId))
            .OrderBy(i => i.LobId).ThenBy(i => i.Number)
            .Select(i => new { i.Id, i.Number, i.Title, i.Type, i.LobId, lobKey = i.Lob.Code }).ToListAsync())
            .Select(i => new { i.Id, key = WorkItems.ItemKey(i.lobKey, i.Number), i.Title, i.Type, i.LobId }).ToList();
        var memberships = await db.SquadMembership.AsNoTracking().Where(m => m.Member.Active).OrderBy(m => m.Member.Name)
            .Select(m => new { m.SquadId, m.Member.Id, m.Member.Name }).ToListAsync();
        var membersBySquad = memberships.GroupBy(m => m.SquadId).ToDictionary(g => g.Key, g => g.Select(m => new { m.Id, m.Name }).ToList());
        return new { lobs, parents, membersBySquad };
    }

    // ================= create =================

    public sealed record CreateRequest(string? Type, string? Title, string? LobId, string? ParentId, string? Priority, string? AssigneeId, JsonElement? EstimateHours);

    [HttpPost("items")]
    public async Task<IActionResult> Create([FromBody] CreateRequest body)
    {
        var by = (await current.RequirePermissionAsync("backlog.edit")).Id;
        var type = body.Type is not null && WorkItems.Types.Contains(body.Type) ? body.Type : throw new UserException("Please choose a type");
        var title = Title(body.Title);
        var priority = string.IsNullOrEmpty(body.Priority) ? "MEDIUM" : Priority(body.Priority);
        var estimate = Hours(body.EstimateHours);
        var parentId = Id(body.ParentId);
        var lobId = Id(body.LobId);

        await using var tx = await db.Database.BeginTransactionAsync();
        string? parentType = null, parentSprintId = null;
        if (parentId != null)
        {
            var parent = await db.WorkItem.AsNoTracking().Where(i => i.Id == parentId).Select(i => new { i.Type, i.LobId, i.SprintId }).FirstOrDefaultAsync()
                ?? throw new UserException("The chosen parent no longer exists.");
            parentType = parent.Type;
            lobId = parent.LobId;
            parentSprintId = parent.SprintId;
        }
        var parentError = WorkItems.ValidateParent(type, parentType);
        if (parentError != null) throw new UserException(parentError);
        if (lobId == null) throw new UserException("Please choose a line of business.");

        var isTask = type == "TASK";
        var assigneeId = isTask ? Id(body.AssigneeId) : null;
        await items.AssertAssigneeAsync(assigneeId, lobId);
        var number = await ReserveNumbersAsync(lobId, 1);
        var ranks = await db.WorkItem.Where(i => i.LobId == lobId && i.ParentId == parentId).Select(i => i.Rank).ToListAsync();
        var item = new WorkItem
        {
            Id = SoloScrumDbContext.NewId(), Type = type, Number = number, Title = title, Description = "", AcceptanceCriteria = "", Status = "NEW", Priority = priority,
            LobId = lobId, ParentId = parentId, AssigneeId = assigneeId, EstimateHours = isTask ? estimate : null, SprintId = isTask ? parentSprintId : null,
            Rank = WorkItems.NextRank(ranks), BlockedReason = "",
        };
        db.WorkItem.Add(item);
        items.History(item.Id, "created", null, type, by);
        if (isTask && parentSprintId != null) items.History(item.Id, "sprint", null, parentSprintId, by);
        await db.SaveChangesAsync();
        await tx.CommitAsync();
        return Ok(new { ok = true, message = "Item added.", id = item.Id });
    }

    // ================= item page =================

    [HttpGet("items/{id}")]
    public async Task<IActionResult> Item(string id)
    {
        var me = await current.RequireViewAsync("backlog.view");
        var item = await db.WorkItem.AsNoTracking().Include(i => i.Lob).ThenInclude(l => l.Squad).FirstOrDefaultAsync(i => i.Id == id) ?? throw new NotFoundException();
        var lobKey = item.Lob.Code;
        var lobItems = await db.WorkItem.AsNoTracking().Where(i => i.LobId == item.LobId)
            .Select(i => new { i.Id, i.Number, i.Title, i.Type, i.Status, i.EstimateHours, i.ParentId }).ToListAsync();
        var tree = lobItems.Select(i => new TreeRow(i.Id, i.Type, i.Status, i.EstimateHours, i.ParentId)).ToList();
        var node = NodeBuilder(tree);
        var treeById = tree.ToDictionary(t => t.Id);
        var byId = lobItems.ToDictionary(i => i.Id);
        var r = WorkItems.RollupOf(node(treeById[item.Id]));

        var crumbs = new List<object>();
        var cur = item.ParentId != null ? byId.GetValueOrDefault(item.ParentId) : null;
        while (cur != null)
        {
            crumbs.Insert(0, new { cur.Id, label = $"{WorkItems.ItemKey(lobKey, cur.Number)} {cur.Title}" });
            cur = cur.ParentId != null ? byId.GetValueOrDefault(cur.ParentId) : null;
        }

        // Parent choices: same line of business, allowed types, not itself or its own descendants.
        var childrenOf = lobItems.Where(i => i.ParentId != null).ToLookup(i => i.ParentId!);
        var descendants = new HashSet<string>();
        void Collect(string pid) { foreach (var c in childrenOf[pid]) { descendants.Add(c.Id); Collect(c.Id); } }
        Collect(item.Id);
        var allowedParents = WorkItems.ParentTypes[item.Type];
        var parentChoices = lobItems.Where(i => allowedParents.Contains(i.Type) && i.Id != item.Id && !descendants.Contains(i.Id))
            .Select(i => new { i.Id, key = WorkItems.ItemKey(lobKey, i.Number), i.Title }).ToList();

        var children = await db.WorkItem.AsNoTracking().Where(i => i.ParentId == item.Id).OrderBy(i => i.Rank).ThenBy(i => i.Number)
            .Select(i => new { i.Id, i.Type, i.Number, i.Title, i.Blocked, i.Priority, i.Status, i.EstimateHours, assigneeName = i.Assignee == null ? null : i.Assignee.Name }).ToListAsync();
        var squadMembers = await db.SquadMembership.AsNoTracking().Where(m => m.SquadId == item.Lob.SquadId && m.Member.Active).OrderBy(m => m.Member.Name)
            .Select(m => new { m.Member.Id, m.Member.Name }).ToListAsync();
        var memberName = await db.Member.AsNoTracking().ToDictionaryAsync(m => m.Id, m => m.Name);
        var sprintChoices = await db.Sprint.AsNoTracking().Where(s => s.LobId == item.LobId && (s.State != "CLOSED" || s.Id == item.SprintId)).OrderBy(s => s.StartDate)
            .Select(s => new { s.Id, s.Name, s.State }).ToListAsync();
        var history = await db.WorkItemHistory.AsNoTracking().Where(h => h.WorkItemId == item.Id).OrderByDescending(h => h.ChangedAt).Take(100).ToListAsync();
        var editorIds = history.Select(h => h.ChangedById).Where(x => x != null).Distinct().ToList();
        var editors = editorIds.Count == 0 ? [] : await db.User.AsNoTracking().Where(u => editorIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.DisplayName);
        var sprintNames = await db.Sprint.AsNoTracking().Where(s => s.LobId == item.LobId).ToDictionaryAsync(s => s.Id, s => s.Name);

        string Describe(string field, string? v)
        {
            if (v == null) return "—";
            return field switch
            {
                "status" => WorkItems.StatusLabel.GetValueOrDefault(v, v),
                "priority" => WorkItems.PriorityLabel.GetValueOrDefault(v, v),
                "assignee" => memberName.GetValueOrDefault(v, "(removed member)"),
                "estimate" => $"{v}h",
                "parent" => byId.TryGetValue(v, out var p) ? $"{WorkItems.ItemKey(lobKey, p.Number)} {p.Title}" : "(deleted item)",
                "sprint" => sprintNames.GetValueOrDefault(v, v),
                "created" => WorkItems.TypeLabel.GetValueOrDefault(v, v),
                _ => v,
            };
        }

        return Ok(new
        {
            item = new
            {
                item.Id, item.Type, key = WorkItems.ItemKey(lobKey, item.Number), item.Title, item.Description, item.AcceptanceCriteria, item.Status, item.Priority,
                item.ParentId, item.AssigneeId, item.EstimateHours, item.Blocked, item.BlockedReason, item.SprintId, item.UpdatedAt,
                created = Dates.FormatCairo(item.CreatedAt), done = item.DoneAt == null ? null : Dates.FormatCairo(item.DoneAt.Value),
            },
            lob = new { item.Lob.Id, item.Lob.Name, key = lobKey, item.Lob.SquadId, squadName = item.Lob.Squad.Name },
            crumbs,
            rollup = new { r.TotalHours, r.DoneHours, r.UnestimatedTasks, progress = WorkItems.ProgressPercent(r) },
            statuses = WorkItems.StatusesFor(item.Type),
            childTypes = WorkItems.ChildTypesOf(item.Type),
            parentRequired = WorkItems.ParentRequired[item.Type],
            canHaveParent = allowedParents.Count > 0,
            parentChoices,
            squadMembers,
            assigneeOutsideSquad = item.AssigneeId != null && !squadMembers.Any(m => m.Id == item.AssigneeId)
                ? new { id = item.AssigneeId, name = memberName.GetValueOrDefault(item.AssigneeId, "Removed member") } : null,
            sprintChoices = sprintChoices.Select(s => new { s.Id, name = s.State == "CLOSED" ? $"{s.Name} (closed)" : s.Name }),
            sprintName = item.SprintId == null ? null : sprintNames.GetValueOrDefault(item.SprintId, "Sprint"),
            children = children.Select(c => new
            {
                c.Id, c.Type, key = WorkItems.ItemKey(lobKey, c.Number), c.Title, c.Blocked, c.Priority, c.Status, c.EstimateHours, c.assigneeName,
                progress = c.Type == "TASK" ? null : WorkItems.ProgressPercent(WorkItems.RollupOf(node(treeById[c.Id]))),
                statuses = WorkItems.StatusesFor(c.Type),
            }),
            history = history.Select(h => new
            {
                h.Id, at = Dates.FormatCairo(h.ChangedAt), by = h.ChangedById != null ? editors.GetValueOrDefault(h.ChangedById) : null,
                h.Field, oldValue = Describe(h.Field, h.OldValue), newValue = Describe(h.Field, h.NewValue),
            }),
            canManageSprints = me.Permissions.Contains("sprints.manage"),
        });
    }

    public sealed record UpdateRequest(string? Title, string? Description, string? AcceptanceCriteria, string? Priority, string? Status, string? ParentId,
        string? AssigneeId, JsonElement? EstimateHours, bool Blocked, string? BlockedReason);

    [HttpPut("items/{id}")]
    public async Task<IActionResult> Update(string id, [FromBody] UpdateRequest body)
    {
        var by = (await current.RequirePermissionAsync("backlog.edit")).Id;
        var title = Title(body.Title);
        var description = Check.Text(body.Description, 10000, "Description is too long");
        var criteria = Check.Text(body.AcceptanceCriteria, 10000, "Acceptance criteria are too long");
        var priority = Priority(body.Priority);
        var estimateIn = Hours(body.EstimateHours);
        var blockedReasonIn = Check.Text(body.BlockedReason, 500, "Blocked reason is too long");
        var newParentId = Id(body.ParentId);

        await using var tx = await db.Database.BeginTransactionAsync();
        var item = await db.WorkItem.FirstOrDefaultAsync(i => i.Id == id) ?? throw new UserException("This item no longer exists.");
        var isTask = item.Type == "TASK";

        // Parent: may move within the same line of business only.
        var parentId = item.ParentId;
        var sprintId = item.SprintId;
        if (WorkItems.ParentTypes[item.Type].Count > 0 && newParentId != item.ParentId)
        {
            string? parentType = null;
            if (newParentId != null)
            {
                if (newParentId == item.Id) throw new UserException("An item cannot be its own parent.");
                var parent = await db.WorkItem.AsNoTracking().Where(i => i.Id == newParentId).Select(i => new { i.Type, i.LobId, i.SprintId }).FirstOrDefaultAsync()
                    ?? throw new UserException("The chosen parent no longer exists.");
                if (parent.LobId != item.LobId) throw new UserException("The parent must be in the same line of business.");
                parentType = parent.Type;
                // An open task follows its new story into that story's sprint.
                if (isTask && item.Status != "DONE") sprintId = parent.SprintId;
            }
            var parentError = WorkItems.ValidateParent(item.Type, parentType);
            if (parentError != null) throw new UserException(parentError);
            parentId = newParentId;
        }

        var status = !string.IsNullOrEmpty(body.Status) && WorkItems.StatusesFor(item.Type).Contains(body.Status) ? body.Status : item.Status;
        var assigneeId = isTask ? Id(body.AssigneeId) : null;
        if (assigneeId != item.AssigneeId) await items.AssertAssigneeAsync(assigneeId, item.LobId);
        var estimate = isTask ? estimateIn : null;
        var blockedReason = body.Blocked ? blockedReasonIn : "";

        static string? S(object? v) => v switch { null => null, string s when s.Length == 0 => null, double d => Num.JsString(d), _ => v.ToString() };
        void Track(string field, object? a, object? b)
        {
            var (o, n) = (S(a), S(b));
            if (o != n) items.History(item.Id, field, o, n, by);
        }
        Track("title", item.Title, title);
        Track("status", item.Status, status);
        Track("priority", item.Priority, priority);
        Track("assignee", item.AssigneeId, assigneeId);
        Track("estimate", item.EstimateHours, estimate);
        Track("blocked", item.Blocked ? (item.BlockedReason.Length > 0 ? item.BlockedReason : "yes") : null, body.Blocked ? (blockedReason.Length > 0 ? blockedReason : "yes") : null);
        Track("parent", item.ParentId, parentId);
        Track("sprint", item.SprintId, sprintId);

        if (parentId != item.ParentId)
        {
            var ranks = await db.WorkItem.Where(i => i.LobId == item.LobId && i.ParentId == parentId).Select(i => i.Rank).ToListAsync();
            item.Rank = WorkItems.NextRank(ranks);
        }
        item.DoneAt = status == "DONE" ? (item.Status == "DONE" ? item.DoneAt : DateTime.UtcNow) : null;
        item.Title = title;
        item.Description = description;
        item.AcceptanceCriteria = criteria;
        item.Priority = priority;
        item.Status = status;
        item.ParentId = parentId;
        item.SprintId = sprintId;
        item.AssigneeId = assigneeId;
        item.EstimateHours = estimate;
        item.Blocked = body.Blocked;
        item.BlockedReason = blockedReason;
        await db.SaveChangesAsync();
        await tx.CommitAsync();
        return Ok(new { ok = true, message = "Saved." });
    }

    // ================= quick changes =================

    public sealed record StatusRequest(string? Status);

    /// <summary>Quick status change from lists and boards.</summary>
    [HttpPut("items/{id}/status")]
    public async Task<IActionResult> SetStatus(string id, [FromBody] StatusRequest body)
    {
        var me = await current.RequirePermissionAsync("backlog.edit", "board.move");
        var item = await db.WorkItem.FirstOrDefaultAsync(i => i.Id == id) ?? throw new UserException("This item no longer exists.");
        if (body.Status is null || !WorkItems.StatusesFor(item.Type).Contains(body.Status))
            throw new UserException($"{WorkItems.TypeLabel[item.Type]} cannot have that status.");
        if (item.Status == body.Status) return Ok(new { ok = true });
        items.History(id, "status", item.Status, body.Status, me.Id);
        item.Status = body.Status;
        item.DoneAt = body.Status == "DONE" ? DateTime.UtcNow : null;
        await db.SaveChangesAsync();
        return Ok(new { ok = true });
    }

    public sealed record IdsRequest(List<string>? Ids);

    /// <summary>A new order for items that share the same parent (or are top level in the same line of business).</summary>
    [HttpPost("items/reorder")]
    public async Task<IActionResult> Reorder([FromBody] IdsRequest body)
    {
        await current.RequirePermissionAsync("backlog.edit");
        var ids = body.Ids ?? [];
        if (ids.Count is 0 or > 1000 || ids.Any(string.IsNullOrEmpty)) throw new UserException("Please reload the page and try again.");
        var found = await db.WorkItem.Where(i => ids.Contains(i.Id)).ToListAsync();
        if (found.Count != ids.Distinct().Count()) throw new UserException("Some items no longer exist. Please reload the page.");
        var first = found[0];
        if (!found.All(i => i.ParentId == first.ParentId && i.LobId == first.LobId)) throw new UserException("Items can only be re-ordered within the same parent.");
        var byId = found.ToDictionary(i => i.Id);
        for (var i = 0; i < ids.Count; i++) byId[ids[i]].Rank = i + 1;
        await db.SaveChangesAsync();
        return Ok(new { ok = true });
    }

    public sealed record SprintRequest(string? SprintId);

    /// <summary>Plan a story or bug into a sprint, or take it out (no sprint).</summary>
    [HttpPut("items/{id}/sprint")]
    public async Task<IActionResult> SetSprint(string id, [FromBody] SprintRequest body)
    {
        await current.RequirePermissionAsync("sprints.manage");
        await using var tx = await db.Database.BeginTransactionAsync();
        await items.MoveItemsToSprintAsync([id], Id(body.SprintId));
        await db.SaveChangesAsync();
        await tx.CommitAsync();
        return Ok(new { ok = true });
    }

    /// <summary>Move a story or bug (or a task's story) to the next planned sprint of its line of business.</summary>
    [HttpPost("items/{id}/next-sprint")]
    public async Task<IActionResult> NextSprint(string id)
    {
        await current.RequirePermissionAsync("timeline.act", "sprints.manage");
        await using var tx = await db.Database.BeginTransactionAsync();
        var item = await db.WorkItem.AsNoTracking().Include(i => i.Parent).FirstOrDefaultAsync(i => i.Id == id) ?? throw new UserException("This item no longer exists.");
        var story = item.Type == "TASK" ? item.Parent : item;
        if (story?.SprintId == null) throw new UserException("This item is not planned in a sprint.");
        var currentSprint = await db.Sprint.AsNoTracking().FirstAsync(s => s.Id == story.SprintId);
        var next = await db.Sprint.AsNoTracking()
            .Where(s => s.LobId == currentSprint.LobId && s.State == "PLANNED" && s.Id != currentSprint.Id && s.StartDate > currentSprint.StartDate)
            .OrderBy(s => s.StartDate).FirstOrDefaultAsync()
            ?? throw new UserException("There is no later planned sprint. Create the next sprint first.");
        await items.MoveItemsToSprintAsync([story.Id], next.Id);
        await db.SaveChangesAsync();
        await tx.CommitAsync();
        return Ok(new { ok = true });
    }

    public sealed record AssigneeRequest(string? MemberId);

    /// <summary>Change the assignee of a task from the timeline or board.</summary>
    [HttpPut("items/{id}/assignee")]
    public async Task<IActionResult> SetAssignee(string id, [FromBody] AssigneeRequest body)
    {
        var me = await current.RequirePermissionAsync("timeline.act", "sprints.manage", "backlog.edit");
        var task = await db.WorkItem.FirstOrDefaultAsync(i => i.Id == id);
        if (task is null || task.Type != "TASK") throw new UserException("This task no longer exists.");
        var memberId = Id(body.MemberId);
        await items.AssertAssigneeAsync(memberId, task.LobId);
        if (task.AssigneeId == memberId) return Ok(new { ok = true });
        items.History(id, "assignee", task.AssigneeId, memberId, me.Id);
        task.AssigneeId = memberId;
        await db.SaveChangesAsync();
        return Ok(new { ok = true });
    }

    public sealed record EstimateRequest(JsonElement? Hours);

    /// <summary>Change a task's hour estimate (the timeline's re-estimate action).</summary>
    [HttpPut("items/{id}/estimate")]
    public async Task<IActionResult> SetEstimate(string id, [FromBody] EstimateRequest body)
    {
        var me = await current.RequirePermissionAsync("timeline.act", "sprints.manage", "backlog.edit");
        var h = Hours(body.Hours);
        var task = await db.WorkItem.FirstOrDefaultAsync(i => i.Id == id);
        if (task is null || task.Type != "TASK") throw new UserException("This task no longer exists.");
        if (task.EstimateHours == h) return Ok(new { ok = true });
        items.History(id, "estimate", task.EstimateHours is null ? null : Num.JsString(task.EstimateHours.Value), h is null ? null : Num.JsString(h.Value), me.Id);
        task.EstimateHours = h;
        await db.SaveChangesAsync();
        return Ok(new { ok = true });
    }

    // ================= delete =================

    [HttpDelete("items/{id}")]
    public async Task<IActionResult> Delete(string id)
    {
        await current.RequirePermissionAsync("backlog.delete");
        var item = await db.WorkItem.AsNoTracking().Where(i => i.Id == id).Select(i => new { i.ParentId, children = i.InverseParent.Count }).FirstOrDefaultAsync()
            ?? throw new UserException("This item no longer exists.");
        if (item.children > 0) throw new UserException($"Cannot delete: this item has {item.children} child item(s). Delete or move them first.");
        await db.WorkItem.Where(i => i.Id == id).ExecuteDeleteAsync();
        return Ok(new { ok = true, redirect = item.ParentId != null ? $"/items/{item.ParentId}" : "/backlog" });
    }

    /// <summary>
    /// Delete the selected items. An item with children is only deleted when all of its children are selected too.
    /// Anything else is kept and listed.
    /// </summary>
    [HttpPost("items/delete")]
    public async Task<IActionResult> DeleteMany([FromBody] IdsRequest body)
    {
        var me = await current.RequirePermissionAsync("backlog.delete");
        var wanted = (body.Ids ?? []).Where(x => !string.IsNullOrEmpty(x)).Distinct().ToList();
        if (wanted.Count > 3000) throw new UserException("Please select at most 3000 items at a time.");
        if (wanted.Count == 0) throw new UserException("Tick at least one item first.");
        var found = new List<(string Id, int Number, string Title, string LobKey, List<string> Children)>();
        foreach (var chunk in wanted.Chunk(1000))
        {
            var part = await db.WorkItem.AsNoTracking().Where(i => chunk.Contains(i.Id))
                .Select(i => new { i.Id, i.Number, i.Title, lobKey = i.Lob.Code, children = i.InverseParent.Select(c => c.Id).ToList() }).ToListAsync();
            found.AddRange(part.Select(p => (p.Id, p.Number, p.Title, p.lobKey, p.children)));
        }
        // Keep only items whose children are all going too.
        var going = found.Select(i => i.Id).ToHashSet();
        for (var changed = true; changed;)
        {
            changed = false;
            foreach (var i in found)
                if (going.Contains(i.Id) && i.Children.Any(c => !going.Contains(c))) { going.Remove(i.Id); changed = true; }
        }
        if (going.Count > 0)
        {
            await using var tx = await db.Database.BeginTransactionAsync();
            // Children before parents, one level at a time.
            var remaining = new HashSet<string>(going);
            while (remaining.Count > 0)
            {
                var leaves = found.Where(i => remaining.Contains(i.Id) && i.Children.All(c => !remaining.Contains(c))).Select(i => i.Id).ToList();
                if (leaves.Count == 0) break;
                foreach (var chunk in leaves.Chunk(1000)) await db.WorkItem.Where(i => chunk.Contains(i.Id)).ExecuteDeleteAsync();
                remaining.ExceptWith(leaves);
            }
            audit.Add(AuditService.For(me, "BULK_DELETE", "Work items", null, null, new
            {
                recordType = "Work item", count = going.Count,
                items = found.Where(i => going.Contains(i.Id)).Select(i => $"{WorkItems.ItemKey(i.LobKey, i.Number)} {i.Title}"),
            }));
            await db.SaveChangesAsync();
            await tx.CommitAsync();
        }
        var kept = found.Where(i => !going.Contains(i.Id)).Select(i => $"{WorkItems.ItemKey(i.LobKey, i.Number)} {i.Title} was kept: it has children that were not selected.").ToList();
        if (going.Count == 0) throw new UserException("Nothing was deleted: the selected items have children that were not selected.", kept.Count > 0 ? kept : null);
        return Ok(new { ok = true, message = $"Deleted {going.Count} item{(going.Count == 1 ? "" : "s")}.", details = kept.Count > 0 ? kept : null });
    }
}
