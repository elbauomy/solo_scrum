using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SoloScrum.Api.Infrastructure;
using SoloScrum.Api.Services;
using SoloScrum.Data;
using SoloScrum.Domain.Common;
using SoloScrum.Domain.Work;

namespace SoloScrum.Api.Controllers;

/// <summary>The sprint board: cards of one sprint in columns by status or by member.</summary>
[ApiController]
[Route("api")]
public sealed class BoardController(SoloScrumDbContext db, CurrentUser current, AnalyticsService analytics) : ControllerBase
{
    public sealed record BoardQuery(string? Squad, string? Lob, string? Sprint, string? Assignee, string? ParentType, string? Scope, string? Blocked, string? Q, string? Level, string? Group);

    private static string Fmt(double h) => $"{(h == Math.Floor(h) ? Num.JsString(h) : h.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture))}h";

    [HttpGet("board")]
    public async Task<IActionResult> Board([FromQuery] BoardQuery f)
    {
        await current.RequireViewAsync("board.view");
        var a = await analytics.LoadAsync();
        var level = f.Level == "stories" ? "stories" : "tasks";
        var group = level == "tasks" && f.Group == "member" ? "member" : "status";
        bool InScope(Domain.Planning.SprintView s) => (string.IsNullOrEmpty(f.Squad) || s.SquadId == f.Squad) && (string.IsNullOrEmpty(f.Lob) || s.LobId == f.Lob);
        var choices = a.Sprints.Where(s => s.State != "CLOSED" || s.Id == f.Sprint).Where(InScope).ToList();
        var sprint = a.Sprints.FirstOrDefault(s => s.Id == f.Sprint) ?? choices.FirstOrDefault(s => s.State == "ACTIVE") ?? choices.FirstOrDefault();

        var common = new
        {
            squads = a.Squads.Select(s => new { s.Id, s.Name }),
            lobs = a.Lobs.Select(l => new { l.Id, l.Name, l.Key, l.SquadId }),
            sprintOptions = a.Sprints.Where(InScope).Reverse().Select(s => new { s.Id, label = $"{s.LobKey} · {s.Name} ({s.State.ToLowerInvariant()})" }),
            members = a.Members.Where(m => m.Active).Select(m => new { m.Id, m.Name }),
            level, group,
        };
        if (sprint is null) return Ok(new { common, sprint = (object?)null });

        // The line's epics and features, and the stories and bugs of this sprint (or that own a task in it).
        var lobItems = await db.WorkItem.AsNoTracking()
            .Where(i => i.LobId == sprint.LobId && ((i.Type == "EPIC" || i.Type == "FEATURE")
                || ((i.Type == "STORY" || i.Type == "BUG") && (i.SprintId == sprint.Id || i.InverseParent.Any(c => c.SprintId == sprint.Id)))))
            .Select(i => new { i.Id, i.Number, i.Title, i.Type, i.ParentId }).ToListAsync();
        var rows = await db.WorkItem.AsNoTracking()
            .Where(i => i.SprintId == sprint.Id && (level == "tasks" ? i.Type == "TASK" : (i.Type == "STORY" || i.Type == "BUG")))
            .OrderBy(i => i.Rank).ThenBy(i => i.Number)
            .Select(i => new { i.Id, i.Number, i.Title, i.Type, i.Status, i.Priority, i.AssigneeId, i.EstimateHours, i.Blocked, i.ParentId }).ToListAsync();
        var byId = lobItems.ToDictionary(i => i.Id);
        var scopeOptions = lobItems.Where(i => i.Type is "EPIC" or "FEATURE")
            .Select(i => new { i.Id, label = $"{WorkItems.ItemKey(sprint.LobKey, i.Number)} {(i.Type == "EPIC" ? "Epic" : "Feature")}: {i.Title}" }).ToList();
        IEnumerable<string> Ancestors(string? id)
        {
            for (var cur = id != null ? byId.GetValueOrDefault(id) : null; cur != null; cur = cur.ParentId != null ? byId.GetValueOrDefault(cur.ParentId) : null) yield return cur.Id;
        }

        var q = f.Q?.Trim().ToLowerInvariant();
        var filtered = rows.Where(r =>
        {
            var parent = r.ParentId != null ? byId.GetValueOrDefault(r.ParentId) : null;
            var storyType = level == "tasks" ? parent?.Type : r.Type;
            if (!string.IsNullOrEmpty(f.ParentType) && storyType != f.ParentType) return false;
            if (!string.IsNullOrEmpty(f.Blocked) && !r.Blocked) return false;
            if (f.Assignee == "none" && r.AssigneeId != null) return false;
            if (!string.IsNullOrEmpty(f.Assignee) && f.Assignee != "none" && r.AssigneeId != f.Assignee) return false;
            if (!string.IsNullOrEmpty(f.Scope) && r.Id != f.Scope && !Ancestors(r.ParentId).Contains(f.Scope)) return false;
            if (!string.IsNullOrEmpty(q) && !r.Title.ToLowerInvariant().Contains(q) && !WorkItems.ItemKey(sprint.LobKey, r.Number).ToLowerInvariant().StartsWith(q)) return false;
            return true;
        }).ToList();
        var memberName = a.Members.ToDictionary(m => m.Id, m => m.Name);
        var cards = filtered.Select(r =>
        {
            var parent = r.ParentId != null ? byId.GetValueOrDefault(r.ParentId) : null;
            return new
            {
                r.Id, key = WorkItems.ItemKey(sprint.LobKey, r.Number), r.Title, r.Type, r.Status, r.Priority, r.AssigneeId,
                assigneeName = r.AssigneeId != null ? memberName.GetValueOrDefault(r.AssigneeId) : null,
                hours = r.Type == "TASK" ? r.EstimateHours : null, r.Blocked,
                parentLabel = level == "tasks" && parent != null ? $"{WorkItems.ItemKey(sprint.LobKey, parent.Number)} {parent.Title}" : "",
                statuses = WorkItems.StatusesFor(r.Type),
            };
        }).ToList();

        var sum = sprint.Summary;
        List<object> columns;
        if (group == "member")
        {
            var squadMembers = a.Members.Where(m => m.Active && m.SquadIds.Contains(sprint.SquadId)).ToList();
            var withTasks = cards.Select(c => c.AssigneeId).Where(x => x != null).Select(x => x!).Distinct().ToList();
            var shown = f.Assignee == "none" ? [] : squadMembers.Where(m => string.IsNullOrEmpty(f.Assignee) || f.Assignee == m.Id).ToList();
            var extra = withTasks.Where(id => !squadMembers.Any(m => m.Id == id));
            columns = [new { id = "none", title = "Unassigned", sub = (string?)null }];
            columns.AddRange(shown.Select(m => (object)new
            {
                id = m.Id, title = m.Name,
                sub = $"{Fmt(sum.ByMember.TryGetValue(m.Id, out var l) ? l.Assigned : 0)} of {Fmt(sum.CapacityByMember.GetValueOrDefault(m.Id))}",
            }));
            columns.AddRange(extra.Select(id => (object)new { id, title = memberName.GetValueOrDefault(id, "Removed member"), sub = (string?)null }));
        }
        else
        {
            var list = level == "tasks" ? WorkItems.StatusesFor("TASK") : WorkItems.StatusesFor("STORY");
            columns = list.Select(s => (object)new { id = s, title = WorkItems.StatusLabel[s], sub = (string?)null }).ToList();
        }

        return Ok(new
        {
            common,
            sprint = new
            {
                sprint.Id, sprint.Name, sprint.LobKey, sprint.SquadName, sprint.State, health = sum.Health,
                pauseReason = sprint.Pauses.FirstOrDefault(p => p.ResumedOn == null)?.Reason,
                doneHours = sum.DoneHours, currentHours = sum.CurrentHours, totalCapacity = sum.TotalCapacity, remainingHours = sum.RemainingHours, blockedTasks = sum.BlockedTasks,
            },
            scopeOptions, cards, columns, totalRows = rows.Count,
        });
    }
}
