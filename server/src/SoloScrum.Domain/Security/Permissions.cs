namespace SoloScrum.Domain.Security;

/// <summary>Every permission, grouped by page or feature. A role is a name plus a list of these keys.</summary>
public static class Permissions
{
    public sealed record Def(string Key, string Label, string? Hint = null);
    public sealed record Group(string Key, string Label, string? Path, IReadOnlyList<Def> Items);
    public sealed record Page(string Path, IReadOnlyList<string> AnyOf);

    /// <summary>Releases are switched off for now: hidden, but roles keep their permissions.</summary>
    public const bool ReleasesEnabled = false;

    public static readonly IReadOnlyList<Group> Groups =
    [
        new("dashboard", "Dashboard", "/", [new("dashboard.view", "View")]),
        new("squads", "Squads", "/squads", [new("squads.view", "View"), new("squads.manage", "Add, edit and delete")]),
        new("lobs", "Lines of Business", "/lobs", [new("lobs.view", "View"), new("lobs.manage", "Add, edit and delete")]),
        new("members", "Members", "/members", [new("members.view", "View"), new("members.manage", "Add, edit and delete", "Also squad hours, leave and shared hours")]),
        new("backlog", "Backlog and work items", "/backlog",
        [
            new("backlog.view", "View"),
            new("backlog.edit", "Add and edit items", "Title, status, estimate, assignee, order"),
            new("backlog.delete", "Delete items"),
        ]),
        new("sprints", "Sprints", "/sprints",
        [
            new("sprints.view", "View"),
            new("sprints.manage", "Plan sprints", "Create, edit, delete, add and remove items, capacity shares"),
            new("sprints.run", "Start, pause, resume and close"),
            new("sprints.import", "Import sprint planning sheets"),
        ]),
        new("board", "Sprint Board", "/board", [new("board.view", "View"), new("board.move", "Move cards (change status)")]),
        new("releases", "Releases", "/releases", [new("releases.view", "View"), new("releases.manage", "Add, edit, deploy and delete")]),
        new("timeline", "Timeline", "/timeline",
        [
            new("timeline.view", "View"),
            new("timeline.act", "Act on slips", "Reassign, re-estimate, move to next sprint, accept dates"),
        ]),
        new("standup", "Daily Standup", "/standup", [new("standup.view", "View"), new("standup.edit", "Write statuses")]),
        new("utilization", "Utilization", "/utilization",
        [
            new("utilization.view", "View and export", "The monthly days per product, and its Excel sheet"),
            new("utilization.edit", "Record days", "Which products each member worked on each day"),
        ]),
        new("reports", "Reports", "/reports", [new("reports.view", "View"), new("reports.export", "Export to Excel")]),
        new("settings", "Settings", "/settings", [new("settings.view", "View"), new("settings.manage", "Change settings and holidays")]),
        new("data", "Import & Backup", "/data",
        [
            new("data.import", "Import work items from Excel"),
            new("data.backup", "Download the full backup", "Contains every table"),
        ]),
        new("users", "Users", "/users", [new("users.manage", "Manage users", "Add users, change roles, reset passwords")]),
        new("roles", "Roles", "/roles", [new("roles.manage", "Manage roles and permissions")]),
        new("audit", "Audit log", "/audit", [new("audit.view", "View and export", "Sign-ins, user and role changes, settings, backups, imports")]),
    ];

    public static readonly IReadOnlyList<string> All = Groups.SelectMany(g => g.Items.Select(p => p.Key)).ToList();
    private static readonly HashSet<string> Known = new(All);

    /// <summary>Groups of switched-off features: hidden on the Roles page, but a role keeps their permissions.</summary>
    public static readonly IReadOnlyList<string> HiddenGroups = ReleasesEnabled ? [] : ["releases"];
    public static readonly IReadOnlyList<Group> VisibleGroups = Groups.Where(g => !HiddenGroups.Contains(g.Key)).ToList();
    private static readonly HashSet<string> HiddenKeys = new(Groups.Where(g => HiddenGroups.Contains(g.Key)).SelectMany(g => g.Items.Select(i => i.Key)));
    public static bool IsHidden(string key) => HiddenKeys.Contains(key);

    /// <summary>The starting "Viewer" role: every page except the audit log, nothing changed; report and backup downloads.</summary>
    public static readonly IReadOnlyList<string> ViewerPermissions =
        All.Where(k => k.EndsWith(".view", StringComparison.Ordinal) && k != "audit.view").Concat(["reports.export", "data.backup"]).ToList();

    /// <summary>Unknown keys are dropped; any permission in a group brings that group's "View" with it.</summary>
    public static IReadOnlyList<string> Normalize(IEnumerable<string> keys)
    {
        var set = new HashSet<string>();
        foreach (var k in keys)
        {
            if (!Known.Contains(k)) continue;
            set.Add(k);
            var view = $"{k.Split('.')[0]}.view";
            if (Known.Contains(view)) set.Add(view);
        }
        return All.Where(set.Contains).ToList();
    }

    private static readonly IReadOnlyList<Page> AllPages =
    [
        new("/", ["dashboard.view"]),
        new("/squads", ["squads.view"]),
        new("/lobs", ["lobs.view"]),
        new("/members", ["members.view"]),
        new("/backlog", ["backlog.view"]),
        new("/sprints", ["sprints.view"]),
        new("/board", ["board.view"]),
        new("/releases", ["releases.view"]),
        new("/timeline", ["timeline.view"]),
        new("/standup", ["standup.view"]),
        new("/utilization", ["utilization.view"]),
        new("/reports", ["reports.view"]),
        new("/settings", ["settings.view"]),
        new("/data", ["data.import", "data.backup"]),
        new("/users", ["users.manage"]),
        new("/roles", ["roles.manage"]),
        new("/audit", ["audit.view"]),
    ];

    /// <summary>The pages that are switched on, in menu order, with the permissions that open each.</summary>
    public static readonly IReadOnlyList<Page> Pages = AllPages.Where(p => ReleasesEnabled || p.Path != "/releases").ToList();

    public static Page? PageFor(string path) =>
        Pages.FirstOrDefault(p => p.Path == "/" ? path == "/" : path == p.Path || path.StartsWith(p.Path + "/", StringComparison.Ordinal));

    public static bool HasAny(IReadOnlySet<string> granted, IEnumerable<string> anyOf) => anyOf.Any(granted.Contains);

    /// <summary>Where to send someone after sign-in, or when they open a page they may not see.</summary>
    public static string FirstAllowedPath(IReadOnlySet<string> granted) => Pages.FirstOrDefault(p => HasAny(granted, p.AnyOf))?.Path ?? "/profile";
}
