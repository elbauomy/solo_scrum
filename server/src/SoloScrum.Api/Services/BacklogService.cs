using Microsoft.EntityFrameworkCore;
using SoloScrum.Data;
using SoloScrum.Domain.Common;
using SoloScrum.Domain.Work;

namespace SoloScrum.Api.Services;

public sealed record BacklogFilters(string? Squad, string? Lob, string? Type, string? Status, string? Assignee, string? Priority, string? Blocked, string? NoEstimate, string? Q, string? From, string? To, string? Done)
{
    /// <summary>Filters that hide some items (squad and line of business only narrow the scope).</summary>
    public bool HasItemFilters => !string.IsNullOrEmpty(Type) || !string.IsNullOrEmpty(Status) || !string.IsNullOrEmpty(Assignee) || !string.IsNullOrEmpty(Priority)
        || !string.IsNullOrEmpty(Blocked) || !string.IsNullOrEmpty(NoEstimate) || !string.IsNullOrEmpty(Q) || !string.IsNullOrEmpty(From) || !string.IsNullOrEmpty(To);

    /// <summary>Finished items are hidden unless asked for.</summary>
    public bool HideDone => Done != "1" && Status != "DONE";
}

public sealed record BacklogRow(string Id, string Key, string Type, string Title, string Status, string Priority, string? AssigneeName, double? EstimateHours,
    double TotalHours, double DoneHours, int? Progress, int UnestimatedTasks, bool Blocked, string BlockedReason, int Depth, string? ParentId, int ChildCount,
    /// <summary>false = shown only because a child matches the filters</summary>
    bool Matched);

public sealed record BacklogLob(string Id, string Name, string Key, string SquadName);

public sealed record BacklogGroup(BacklogLob Lob, List<BacklogRow> Rows, int TotalItems);

/// <summary>The backlog tree per line of business, with filters and roll-ups (shared by the page and its Excel export).</summary>
public sealed class BacklogService(SoloScrumDbContext db)
{
    private sealed record Item(string Id, string Type, int Number, string Title, string Status, string Priority, string LobId, string? ParentId,
        string? AssigneeId, double? EstimateHours, bool Blocked, string BlockedReason, DateTime CreatedAt, string? AssigneeName);

    public async Task<List<BacklogGroup>> LoadAsync(BacklogFilters f)
    {
        var lobQuery = db.LineOfBusiness.AsNoTracking();
        if (!string.IsNullOrEmpty(f.Squad)) lobQuery = lobQuery.Where(l => l.SquadId == f.Squad);
        if (!string.IsNullOrEmpty(f.Lob)) lobQuery = lobQuery.Where(l => l.Id == f.Lob);
        var lobs = await lobQuery.OrderBy(l => l.Name).Select(l => new BacklogLob(l.Id, l.Name, l.Code, l.Squad.Name)).ToListAsync();
        if (lobs.Count == 0) return [];
        var lobIds = lobs.Select(l => l.Id).ToList();
        // Only what the backlog shows (descriptions and other long text stay in the database).
        var all = await db.WorkItem.AsNoTracking().Where(i => lobIds.Contains(i.LobId))
            .OrderBy(i => i.Rank).ThenBy(i => i.Number)
            .Select(i => new Item(i.Id, i.Type, i.Number, i.Title, i.Status, i.Priority, i.LobId, i.ParentId, i.AssigneeId, i.EstimateHours, i.Blocked, i.BlockedReason, i.CreatedAt,
                i.Assignee == null ? null : i.Assignee.Name))
            .ToListAsync();

        DateTime? from = Dates.TryParse(f.From, out var fd) ? fd : null;
        DateTime? toExclusive = Dates.TryParse(f.To, out var td) ? td.AddDays(1) : null;
        var q = f.Q?.Trim().ToLowerInvariant();
        var lobKey = lobs.ToDictionary(l => l.Id, l => l.Key);
        bool Matches(Item i)
        {
            if (!string.IsNullOrEmpty(f.Type) && i.Type != f.Type) return false;
            if (!string.IsNullOrEmpty(f.Status) && i.Status != f.Status) return false;
            if (!string.IsNullOrEmpty(f.Priority) && i.Priority != f.Priority) return false;
            if (f.Assignee == "none" && (i.Type != "TASK" || i.AssigneeId != null)) return false;
            if (!string.IsNullOrEmpty(f.Assignee) && f.Assignee != "none" && i.AssigneeId != f.Assignee) return false;
            if (!string.IsNullOrEmpty(f.Blocked) && !i.Blocked) return false;
            if (!string.IsNullOrEmpty(f.NoEstimate) && (i.Type != "TASK" || i.EstimateHours != null)) return false;
            if (from != null && i.CreatedAt < from) return false;
            if (toExclusive != null && i.CreatedAt >= toExclusive) return false;
            if (!string.IsNullOrEmpty(q))
            {
                var key = WorkItems.ItemKey(lobKey[i.LobId], i.Number).ToLowerInvariant();
                if (!i.Title.ToLowerInvariant().Contains(q) && !key.StartsWith(q)) return false;
            }
            return true;
        }

        var ids = all.Select(i => i.Id).ToHashSet();
        var kids = all.Where(i => i.ParentId != null).ToLookup(i => i.ParentId!);
        WorkItems.Node ToNode(Item n) => new(n.Type, n.Status, n.EstimateHours, kids[n.Id].Select(ToNode).ToList());
        var filtering = f.HasItemFilters;
        var hideDone = f.HideDone;

        return lobs.Select(lob =>
        {
            var rows = new List<BacklogRow>();
            // True when this node or a descendant is shown.
            bool Visit(Item n, int depth, List<BacklogRow> output)
            {
                var childRows = new List<BacklogRow>();
                var childMatched = false;
                foreach (var k in kids[n.Id]) childMatched = Visit(k, depth + 1, childRows) || childMatched;
                // A finished parent of open work is shown greyed for context.
                var self = (!filtering || Matches(n)) && !(hideDone && n.Status == "DONE");
                if (!self && !childMatched) return false;
                var r = WorkItems.RollupOf(ToNode(n));
                output.Add(new BacklogRow(n.Id, WorkItems.ItemKey(lob.Key, n.Number), n.Type, n.Title, n.Status, n.Priority, n.AssigneeName, n.EstimateHours,
                    r.TotalHours, r.DoneHours, WorkItems.ProgressPercent(r), r.UnestimatedTasks, n.Blocked, n.BlockedReason, depth, n.ParentId, kids[n.Id].Count(), self));
                output.AddRange(childRows);
                return true;
            }
            foreach (var root in all.Where(i => i.LobId == lob.Id && (i.ParentId == null || !ids.Contains(i.ParentId)))) Visit(root, 0, rows);
            return new BacklogGroup(lob, rows, all.Count(i => i.LobId == lob.Id));
        }).ToList();
    }
}
