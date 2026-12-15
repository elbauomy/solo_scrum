using Microsoft.EntityFrameworkCore;
using SoloScrum.Api.Infrastructure;
using SoloScrum.Data;
using SoloScrum.Data.Entities;

namespace SoloScrum.Api.Services;

/// <summary>Work item changes shared by the backlog, sprints, board and timeline. Every change is written to the item history.</summary>
public sealed class WorkItemService(SoloScrumDbContext db, CurrentUser current)
{
    public void History(string itemId, string field, string? oldValue, string? newValue, string? by) =>
        db.WorkItemHistory.Add(new WorkItemHistory { WorkItemId = itemId, Field = field, OldValue = oldValue, NewValue = newValue, ChangedById = by, ChangedAt = DateTime.UtcNow });

    /// <summary>
    /// Put stories or bugs in a sprint (or back in the backlog with sprintId = null). Their open tasks follow;
    /// tasks that are already Done stay in the sprint where they were finished. Not saved: the caller saves.
    /// </summary>
    public async Task MoveItemsToSprintAsync(IReadOnlyCollection<string> itemIds, string? sprintId)
    {
        if (itemIds.Count == 0) return;
        var ids = itemIds.Distinct().ToList();
        var items = await db.WorkItem.Where(i => ids.Contains(i.Id)).Include(i => i.InverseParent.Where(c => c.Type == "TASK")).ToListAsync();
        if (items.Count != ids.Count) throw new UserException("This item no longer exists.");
        if (items.Any(i => i.Type is not ("STORY" or "BUG"))) throw new UserException("Only user stories and bugs can be planned into a sprint.");
        if (sprintId != null)
        {
            var sprint = await db.Sprint.AsNoTracking().Where(s => s.Id == sprintId).Select(s => new { s.LobId, s.State }).FirstOrDefaultAsync()
                ?? throw new UserException("This sprint no longer exists.");
            if (items.Any(i => i.LobId != sprint.LobId)) throw new UserException("The sprint belongs to a different line of business.");
            if (sprint.State == "CLOSED") throw new UserException("A closed sprint cannot receive items.");
        }
        var by = await current.ActorIdAsync();
        foreach (var m in items.SelectMany(i => new[] { i }.Concat(i.InverseParent.Where(t => t.Status != "DONE"))))
        {
            if (m.SprintId == sprintId) continue;
            History(m.Id, "sprint", m.SprintId, sprintId, by);
            m.SprintId = sprintId;
        }
    }

    /// <summary>The assignee must belong to the squad that owns the line of business.</summary>
    public async Task AssertAssigneeAsync(string? assigneeId, string lobId)
    {
        if (assigneeId is null) return;
        var squadId = await db.LineOfBusiness.Where(l => l.Id == lobId).Select(l => l.SquadId).FirstAsync();
        if (!await db.SquadMembership.AnyAsync(m => m.MemberId == assigneeId && m.SquadId == squadId))
            throw new UserException("The assignee must be a member of the squad that owns this line of business.");
    }
}
