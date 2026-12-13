using SoloScrum.Domain.Common;

namespace SoloScrum.Domain.Work;

/// <summary>Work item rules: types, statuses, hierarchy, keys, roll-ups, order.</summary>
public static class WorkItems
{
    public static readonly IReadOnlyList<string> Types = ["EPIC", "FEATURE", "STORY", "BUG", "TASK"];
    public static readonly IReadOnlyList<string> AllStatuses = ["NEW", "APPROVED", "COMMITTED", "IN_PROGRESS", "DONE"];

    public static readonly IReadOnlyDictionary<string, string> TypeLabel = new Dictionary<string, string>
    {
        ["EPIC"] = "Epic", ["FEATURE"] = "Feature", ["STORY"] = "User Story", ["BUG"] = "Bug", ["TASK"] = "Task",
    };

    public static readonly IReadOnlyDictionary<string, string> StatusLabel = new Dictionary<string, string>
    {
        ["NEW"] = "New", ["APPROVED"] = "Approved", ["COMMITTED"] = "Committed", ["IN_PROGRESS"] = "In Progress", ["DONE"] = "Done",
    };

    public static readonly IReadOnlyList<string> Priorities = ["HIGH", "MEDIUM", "LOW"];
    public static readonly IReadOnlyDictionary<string, string> PriorityLabel = new Dictionary<string, string> { ["HIGH"] = "High", ["MEDIUM"] = "Medium", ["LOW"] = "Low" };

    /// <summary>Allowed statuses per type. Epics and features have no workflow; progress comes from children.</summary>
    public static IReadOnlyList<string> StatusesFor(string type) => type switch
    {
        "STORY" or "BUG" => ["NEW", "APPROVED", "COMMITTED", "DONE"],
        "TASK" => ["NEW", "IN_PROGRESS", "DONE"],
        _ => [],
    };

    public static bool HasWorkflow(string type) => StatusesFor(type).Count > 0;

    /// <summary>Which parent types an item may have (empty = none).</summary>
    public static readonly IReadOnlyDictionary<string, IReadOnlyList<string>> ParentTypes = new Dictionary<string, IReadOnlyList<string>>
    {
        ["EPIC"] = [], ["FEATURE"] = ["EPIC"], ["STORY"] = ["FEATURE"], ["BUG"] = ["FEATURE"], ["TASK"] = ["STORY", "BUG"],
    };

    /// <summary>Whether a parent is required (true) or optional (false).</summary>
    public static readonly IReadOnlyDictionary<string, bool> ParentRequired = new Dictionary<string, bool>
    {
        ["EPIC"] = false, ["FEATURE"] = true, ["STORY"] = false, ["BUG"] = false, ["TASK"] = true,
    };

    public static IReadOnlyList<string> ChildTypesOf(string type) => Types.Where(t => ParentTypes[t].Contains(type)).ToList();

    /// <summary>An error message, or null when the parent is valid for the type.</summary>
    public static string? ValidateParent(string type, string? parentType)
    {
        if (parentType is null)
            return ParentRequired[type] ? $"A {TypeLabel[type]} must be placed under a {string.Join(" or ", ParentTypes[type].Select(t => TypeLabel[t]))}." : null;
        if (!ParentTypes[type].Contains(parentType)) return $"A {TypeLabel[type]} cannot be placed under a {TypeLabel[parentType]}.";
        return null;
    }

    public static string ItemKey(string lobKey, int number) => $"{lobKey}-{number}";

    /// <summary>Line-of-business codes: 2–6 uppercase letters or digits, starting with a letter.</summary>
    public static string NormalizeLobKey(string value) => value.Trim().ToUpperInvariant();

    public static bool IsValidLobKey(string key) => System.Text.RegularExpressions.Regex.IsMatch(key, "^[A-Z][A-Z0-9]{1,5}$");

    // ---------- roll-ups ----------

    public sealed record Node(string Type, string Status, double? EstimateHours, IReadOnlyList<Node> Children);

    public sealed record Rollup(double TotalHours, double DoneHours, int UnestimatedTasks, int Stories, int StoriesDone);

    public static Rollup RollupOf(Node node)
    {
        if (node.Type == "TASK")
        {
            var h = node.EstimateHours ?? 0;
            return new Rollup(h, node.Status == "DONE" ? h : 0, node.EstimateHours is null ? 1 : 0, 0, 0);
        }
        double total = 0, done = 0;
        int unest = 0, stories = 0, storiesDone = 0;
        foreach (var c in node.Children)
        {
            var r = RollupOf(c);
            total += r.TotalHours;
            done += r.DoneHours;
            unest += r.UnestimatedTasks;
            stories += r.Stories;
            storiesDone += r.StoriesDone;
        }
        if (node.Type is "STORY" or "BUG")
        {
            stories += 1;
            if (node.Status == "DONE") storiesDone += 1;
        }
        return new Rollup(total, done, unest, stories, storiesDone);
    }

    /// <summary>Progress %: by hours when there are estimates, otherwise by finished stories and bugs.</summary>
    public static int? ProgressPercent(Rollup r)
    {
        if (r.TotalHours > 0) return (int)Num.Round(r.DoneHours / r.TotalHours * 100);
        if (r.Stories > 0) return (int)Num.Round((double)r.StoriesDone / r.Stories * 100);
        return null;
    }

    /// <summary>Rank that places an item after its last sibling.</summary>
    public static double NextRank(IEnumerable<double> siblingRanks)
    {
        var list = siblingRanks.ToList();
        return list.Count > 0 ? list.Max() + 1 : 1;
    }
}
