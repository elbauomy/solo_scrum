using System.Globalization;

namespace SoloScrum.Domain.Work;

/// <summary>Excel work-item import: validation and planning. Pure logic, no database access.</summary>
public static class ItemImport
{
    public static readonly IReadOnlyList<string> Columns = ["Type", "LOB Code", "Title", "Parent", "Priority", "Assignee", "Estimate (h)", "Description"];

    public sealed record LobRef(string Id, string SquadId);
    public sealed record MemberRef(string Id, IReadOnlySet<string> SquadIds);
    public sealed record ExistingRef(string Id, string Type, string LobId);

    public sealed class Context
    {
        public Dictionary<string, LobRef> LobsByKey { get; } = new();
        /// <summary>Lower-case trimmed name → members with that name.</summary>
        public Dictionary<string, List<MemberRef>> MembersByName { get; } = new();
        /// <summary>Upper-case key (RB-12) → item.</summary>
        public Dictionary<string, ExistingRef> ExistingByKey { get; } = new();
        /// <summary>"lobId|lower-case title" → items.</summary>
        public Dictionary<string, List<ExistingRef>> ExistingByTitle { get; } = new();
    }

    /// <summary>The parent of a planned row: an existing item, or an earlier row of the file (index into Items).</summary>
    public sealed record ParentRef(string? ExistingId, int? Index);

    public sealed record PlannedItem(int Row, string Type, string LobId, string Title, ParentRef? Parent, string Priority, string? AssigneeId, double? Estimate, string Description);

    public sealed record RowError(int Row, string Message);

    public sealed record Plan(List<PlannedItem> Items, List<RowError> Errors);

    private static readonly Dictionary<string, string> TypeAliases = new()
    {
        ["epic"] = "EPIC", ["feature"] = "FEATURE", ["story"] = "STORY", ["user story"] = "STORY", ["userstory"] = "STORY", ["bug"] = "BUG", ["task"] = "TASK",
    };

    private static readonly Dictionary<string, string> PriorityAliases = new()
    {
        ["high"] = "HIGH", ["medium"] = "MEDIUM", ["med"] = "MEDIUM", ["low"] = "LOW", [""] = "MEDIUM",
    };

    private static string Get(IReadOnlyDictionary<string, string> r, params string[] names)
    {
        foreach (var n in names)
        {
            foreach (var k in r.Keys)
                if (string.Equals(k, n, StringComparison.OrdinalIgnoreCase)) return (r[k] ?? "").Trim();
        }
        return "";
    }

    public static Plan PlanImport(IReadOnlyList<IReadOnlyDictionary<string, string>> rows, Context ctx)
    {
        var items = new List<PlannedItem>();
        var errors = new List<RowError>();
        var byTitle = new Dictionary<string, List<int>>(); // lobId|title -> indexes of earlier planned rows

        for (var i = 0; i < rows.Count; i++)
        {
            var error = PlanRow(rows[i], i + 2, ctx, items, byTitle, out var planned);
            if (error is not null)
            {
                errors.Add(new RowError(i + 2, error));
                continue;
            }
            items.Add(planned!);
            var k = $"{planned!.LobId}|{planned.Title.ToLowerInvariant()}";
            if (!byTitle.TryGetValue(k, out var list)) byTitle[k] = list = [];
            list.Add(items.Count - 1);
        }
        return new Plan(items, errors);
    }

    private static string? PlanRow(IReadOnlyDictionary<string, string> r, int row, Context ctx, List<PlannedItem> items, Dictionary<string, List<int>> byTitle, out PlannedItem? planned)
    {
        planned = null;
        if (!TypeAliases.TryGetValue(Get(r, "Type").ToLowerInvariant(), out var type))
            return $"Type must be one of: {string.Join(", ", WorkItems.Types.Select(t => WorkItems.TypeLabel[t]))}.";
        var lobCode = Get(r, "LOB Code", "LOB").ToUpperInvariant();
        if (!WorkItems.IsValidLobKey(lobCode)) return "LOB Code is missing or not a valid code.";
        if (!ctx.LobsByKey.TryGetValue(lobCode, out var lob)) return $"There is no line of business with code {lobCode}.";
        var title = Get(r, "Title");
        if (title.Length == 0) return "Title is required.";
        if (title.Length > 200) return "Title is longer than 200 characters.";
        if (!PriorityAliases.TryGetValue(Get(r, "Priority").ToLowerInvariant(), out var priority)) return "Priority must be High, Medium or Low.";

        var parentText = Get(r, "Parent");
        ParentRef? parent = null;
        string? parentType = null;
        if (parentText.Length > 0)
        {
            var allowed = WorkItems.ParentTypes[type];
            if (allowed.Count == 0) return $"{WorkItems.TypeLabel[type]} items cannot have a parent.";
            var asKey = parentText.ToUpperInvariant();
            if (ctx.ExistingByKey.TryGetValue(asKey, out var existing))
            {
                if (existing.LobId != lob.Id) return $"{asKey} belongs to a different line of business.";
                parent = new ParentRef(existing.Id, null);
                parentType = existing.Type;
            }
            else
            {
                var k = $"{lob.Id}|{parentText.ToLowerInvariant()}";
                var fromFile = (byTitle.GetValueOrDefault(k) ?? []).Where(idx => allowed.Contains(items[idx].Type)).ToList();
                var fromDb = (ctx.ExistingByTitle.GetValueOrDefault(k) ?? []).Where(x => allowed.Contains(x.Type)).ToList();
                if (fromFile.Count + fromDb.Count > 1)
                    return $"\"{parentText}\" matches more than one possible parent. Use the item ID (e.g. {lobCode}-12) instead.";
                if (fromFile.Count == 1)
                {
                    parent = new ParentRef(null, fromFile[0]);
                    parentType = items[fromFile[0]].Type;
                }
                else if (fromDb.Count == 1)
                {
                    parent = new ParentRef(fromDb[0].Id, null);
                    parentType = fromDb[0].Type;
                }
                else return $"Parent \"{parentText}\" was not found. Put it in an earlier row or use an existing item ID.";
            }
        }
        var parentError = WorkItems.ValidateParent(type, parentType);
        if (parentError is not null) return parentError;

        string? assigneeId = null;
        double? estimate = null;
        var assignee = Get(r, "Assignee");
        var estimateText = Get(r, "Estimate (h)", "Estimate", "Hours");
        if (type == "TASK")
        {
            if (assignee.Length > 0)
            {
                var matches = ctx.MembersByName.GetValueOrDefault(assignee.ToLowerInvariant()) ?? [];
                var inSquad = matches.Where(m => m.SquadIds.Contains(lob.SquadId)).ToList();
                if (matches.Count == 0) return $"There is no member named \"{assignee}\".";
                if (inSquad.Count == 0) return $"{assignee} is not a member of the squad that owns {lobCode}.";
                if (inSquad.Count > 1) return $"More than one member is named \"{assignee}\".";
                assigneeId = inSquad[0].Id;
            }
            if (estimateText.Length > 0)
            {
                if (!double.TryParse(estimateText.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var n) || !double.IsFinite(n) || n < 0 || n > 1000)
                    return "Estimate must be a number between 0 and 1000.";
                estimate = n;
            }
        }
        else if (assignee.Length > 0 || estimateText.Length > 0)
        {
            return "Assignee and Estimate can only be set on tasks.";
        }

        planned = new PlannedItem(row, type, lob.Id, title, parent, priority, assigneeId, estimate, Get(r, "Description"));
        return null;
    }
}
