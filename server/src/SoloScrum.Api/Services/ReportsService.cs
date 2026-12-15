using System.Globalization;
using Microsoft.EntityFrameworkCore;
using SoloScrum.Data;
using SoloScrum.Domain.Common;
using SoloScrum.Domain.Planning;
using SoloScrum.Domain.Security;
using SoloScrum.Domain.Work;

namespace SoloScrum.Api.Services;

public sealed record ReportFilters(string? Squad, string? Lob, string? Sprint, string? Last, string? From, string? To, string? Member, string? Release, string? Type, string? Report);

public sealed record ReportTable(string Id, string Title, string Description, IReadOnlyList<Col> Columns, IReadOnlyList<IReadOnlyDictionary<string, object?>> Rows);

public sealed record ReportCharts(
    List<Dictionary<string, object?>> Velocity,
    List<Dictionary<string, object?>> Load,
    List<Dictionary<string, object?>> Productivity,
    List<Dictionary<string, object?>> Quality);

public sealed record ReportBundle(AnalyticsResult A, List<SprintView> Sprints, SprintView? BurndownSprint, Dictionary<string, ReportTable> Tables, ReportCharts Charts);

/// <summary>The reports: sprint health, velocity, burndown, capacity, productivity, quality, cycle time and release forecast.</summary>
public sealed class ReportsService(SoloScrumDbContext db, AnalyticsService analytics)
{
    private static readonly (string Id, string Label)[] AllReports =
    [
        ("health", "Sprint health"), ("velocity", "Velocity"), ("burndown", "Burndown"), ("capacity", "Capacity & load"),
        ("productivity", "Productivity"), ("quality", "Commitment, scope & bugs"), ("cycle", "Cycle time"), ("releases", "Release forecast"),
    ];

    /// <summary>The report tabs that are switched on (the release forecast follows the Releases switch).</summary>
    public static IReadOnlyList<(string Id, string Label)> Reports => AllReports.Where(r => Permissions.ReleasesEnabled || r.Id != "releases").ToList();

    private static bool Has(string? s) => !string.IsNullOrEmpty(s);
    private static double? PctOf(double a, double b) => b > 0 ? Num.Round1(a / b * 100) : null;
    private static readonly CompareInfo Compare = CultureInfo.InvariantCulture.CompareInfo;
    private static IReadOnlyDictionary<string, object?> R(params (string K, object? V)[] values) => values.ToDictionary(v => v.K, v => v.V);
    private static Dictionary<string, object?> D(params (string K, object? V)[] values) => values.ToDictionary(v => v.K, v => v.V);

    /// <summary>"6" → 6; nothing or not a number → 6; kept between 1 and 52 (like Math.max(1, Math.min(52, Number(x) || 6))).</summary>
    public static int LastN(string? last)
    {
        var s = (last ?? "").Trim();
        double n = s.Length == 0 ? 0 : double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : double.NaN;
        if (double.IsNaN(n) || n == 0) n = 6;
        n = Math.Max(1, Math.Min(52, n));
        return (int)Math.Truncate(n);
    }

    /// <summary>Pick the sprints a report covers from the filters.</summary>
    public static List<SprintView> SelectSprints(AnalyticsResult a, ReportFilters f)
    {
        if (Has(f.Sprint)) return a.Sprints.Where(s => s.Id == f.Sprint).ToList();
        var from = Dates.Param(f.From);
        var to = Dates.Param(f.To);
        var lastN = LastN(f.Last);
        var list = a.Sprints.Where(s => s.State != "PLANNED")
            .Where(s => (!Has(f.Squad) || s.SquadId == f.Squad) && (!Has(f.Lob) || s.LobId == f.Lob) && (!Has(f.Release) || s.ReleaseId == f.Release)).ToList();
        if (from != null || to != null) return list.Where(s => (from == null || s.End >= from) && (to == null || s.Start <= to)).ToList();
        // Last N sprints of each line of business
        return list.GroupBy(s => s.LobId).SelectMany(g => g.Skip(Math.Max(0, g.Count() - lastN))).ToList();
    }

    public async Task<ReportBundle> BuildAsync(ReportFilters f)
    {
        var a = await analytics.LoadAsync();
        var sprints = SelectSprints(a, f).OrderBy(s => s.LobName, Comparer<string>.Create((x, y) => Compare.Compare(x, y))).ThenBy(s => s.Start).ToList();
        var memberName = a.Members.ToDictionary(m => m.Id, m => m.Name);
        string Name(string id) => memberName.GetValueOrDefault(id) ?? "Removed member";
        static string Label(SprintView s) => $"{s.LobKey} {s.Name}";

        // ---- sprint health ----
        var health = new ReportTable("health", "Sprint health",
            "Score out of 100: 30% burndown on track, 25% commitment reliability, 15% scope stability, 15% load balance, 15% blocked or slipped tasks. Green 80+, amber 60–79, red below 60.",
            [
                new("sprint", "Sprint"), new("lob", "Line of Business"), new("squad", "Squad"), new("state", "State"), new("score", "Score", true), new("level", "Level"),
                new("burndown", "Burndown %", true), new("reliability", "Reliability %", true), new("scope", "Scope %", true), new("load", "Load %", true), new("blocked", "Blocked/slipped %", true),
            ],
            sprints.Select(s => R(("sprint", s.Name), ("lob", s.LobName), ("squad", s.SquadName), ("state", s.State.ToLowerInvariant()),
                ("score", s.Summary.Health.Score), ("level", s.Summary.Health.Level), ("burndown", s.Summary.Health.Parts.Burndown), ("reliability", s.Summary.Health.Parts.Reliability),
                ("scope", s.Summary.Health.Parts.Scope), ("load", s.Summary.Health.Parts.Load), ("blocked", s.Summary.Health.Parts.Blocked))).ToList());

        // ---- velocity (trailing 3-sprint average within the same line of business) ----
        var doneByLob = a.Sprints.Where(x => x.State != "PLANNED").GroupBy(x => x.LobId).ToDictionary(g => g.Key, g => g.Select(x => (x.Id, Done: x.Summary.DoneHours)).ToList());
        double? Average(SprintView s)
        {
            var list = doneByLob.GetValueOrDefault(s.LobId) ?? [];
            var idx = list.FindIndex(x => x.Id == s.Id);
            return idx < 0 ? null : PlanningRules.MovingAverage(list.Take(idx + 1).Select(x => x.Done).ToList(), 3);
        }
        double? Avg1(SprintView s) => Average(s) is { } v ? Num.Round1(v) : null;
        var velocity = new ReportTable("velocity", "Velocity", "Hours of tasks marked Done in each sprint. The average is over the last 3 sprints of the same line of business.",
            [
                new("sprint", "Sprint"), new("lob", "Line of Business"), new("squad", "Squad"), new("state", "State"),
                new("committed", "Committed h", true), new("done", "Done h (velocity)", true), new("average", "Average of last 3 h", true), new("reliability", "Done / committed %", true),
            ],
            sprints.Select(s => R(("sprint", s.Name), ("lob", s.LobName), ("squad", s.SquadName), ("state", s.State.ToLowerInvariant()),
                ("committed", s.Summary.CommittedHours), ("done", s.Summary.DoneHours), ("average", Avg1(s)),
                ("reliability", s.Summary.ReliabilityPct is { } rp ? Num.Round1(rp) : null))).ToList());

        // ---- burndown of one sprint ----
        var burndownSprint = sprints.FirstOrDefault(s => s.Id == f.Sprint) ?? Enumerable.Reverse(sprints).FirstOrDefault(s => s.State == "ACTIVE") ?? sprints.LastOrDefault();
        var burndown = new ReportTable("burndown", burndownSprint != null ? $"Burndown — {burndownSprint.LobKey} {burndownSprint.Name}" : "Burndown",
            "Remaining hours at the end of each day. Hours burn only when a task is marked Done. The ideal line falls over working days.",
            [new("date", "Date"), new("ideal", "Ideal h", true), new("actual", "Remaining h", true)],
            (burndownSprint?.Summary.Burndown ?? []).Select(p => R(("date", p.Date), ("ideal", p.Ideal), ("actual", p.Actual))).ToList());

        // ---- capacity & load per member per sprint ----
        static IEnumerable<string> MemberIds(SprintView s) => s.Summary.CapacityByMember.Keys.Concat(s.Summary.ByMember.Keys).Distinct();
        var capacityRows = new List<IReadOnlyDictionary<string, object?>>();
        var load = new List<Dictionary<string, object?>>();
        foreach (var s in sprints)
        {
            foreach (var id in MemberIds(s))
            {
                if (Has(f.Member) && f.Member != id) continue;
                var cap = s.Summary.CapacityByMember.GetValueOrDefault(id);
                var bm = s.Summary.ByMember.GetValueOrDefault(id);
                var assigned = bm?.Assigned ?? 0;
                var done = bm?.Done ?? 0;
                capacityRows.Add(R(("sprint", s.Name), ("lob", s.LobName), ("member", Name(id)), ("capacity", Num.Round1(cap)), ("assigned", Num.Round1(assigned)), ("load", PctOf(assigned, cap)), ("done", Num.Round1(done))));
                if (sprints.Count == 1 || s.Id == burndownSprint?.Id) load.Add(D(("label", Name(id)), ("capacity", Num.Round1(cap)), ("assigned", Num.Round1(assigned)), ("done", Num.Round1(done))));
            }
        }
        var capacity = new ReportTable("capacity", "Capacity and load",
            "Capacity = hours the member has for the sprint after weekends, holidays, leave and sharing with overlapping sprints. Load = assigned task hours ÷ capacity (aim for 70–100%).",
            [
                new("sprint", "Sprint"), new("lob", "Line of Business"), new("member", "Member"),
                new("capacity", "Capacity h", true), new("assigned", "Assigned h", true), new("load", "Load %", true), new("done", "Done h", true),
            ], capacityRows);

        // ---- productivity per member across the selected sprints ----
        var perMember = new Dictionary<string, (int Sprints, double Capacity, double Done)>();
        foreach (var s in sprints)
            foreach (var id in MemberIds(s))
            {
                if (Has(f.Member) && f.Member != id) continue;
                var m = perMember.GetValueOrDefault(id);
                perMember[id] = (m.Sprints + 1, m.Capacity + s.Summary.CapacityByMember.GetValueOrDefault(id), m.Done + (s.Summary.ByMember.GetValueOrDefault(id)?.Done ?? 0));
            }
        var prodRows = perMember.Select(kv => (Member: Name(kv.Key), kv.Value.Sprints, Capacity: Num.Round1(kv.Value.Capacity), Done: Num.Round1(kv.Value.Done), Productivity: PctOf(kv.Value.Done, kv.Value.Capacity)))
            .OrderBy(x => x.Member, Comparer<string>.Create((x, y) => Compare.Compare(x, y))).ToList();
        var productivity = new ReportTable("productivity", "Productivity",
            "Done hours ÷ the member's available hours in the selected sprints. Use it for coaching and planning, not for ranking people.",
            [new("member", "Member"), new("sprints", "Sprints", true), new("capacity", "Capacity h", true), new("done", "Done h", true), new("productivity", "Productivity %", true)],
            prodRows.Select(p => R(("member", p.Member), ("sprints", p.Sprints), ("capacity", p.Capacity), ("done", p.Done), ("productivity", p.Productivity))).ToList());

        // ---- commitment, scope, carry-over, bugs ----
        var quality = new ReportTable("quality", "Commitment, scope change, carry-over and bugs",
            "Reliability = done ÷ committed hours (target 80%+). Scope change = hours added or removed after start ÷ committed (target 10% or less). Carry-over = committed stories/bugs not finished (target 15% or less). Bug ratio = bug task hours ÷ all task hours.",
            [
                new("sprint", "Sprint"), new("lob", "Line of Business"), new("reliability", "Reliability %", true), new("added", "Added h", true), new("removed", "Removed h", true),
                new("scope", "Scope change %", true), new("committedItems", "Committed items", true), new("carried", "Carried over", true),
                new("carry", "Carry-over %", true), new("bugHours", "Bug h", true), new("bugRatio", "Bug ratio %", true),
            ],
            sprints.Select(s => R(("sprint", s.Name), ("lob", s.LobName), ("reliability", s.Summary.ReliabilityPct is { } rp ? Num.Round1(rp) : null),
                ("added", s.Summary.AddedHours), ("removed", s.Summary.RemovedHours), ("scope", Num.Round1(s.Summary.ScopeChangePct)),
                ("committedItems", s.Summary.CommittedItems), ("carried", s.Summary.CarriedOverItems), ("carry", PctOf(s.Summary.CarriedOverItems, s.Summary.CommittedItems)),
                ("bugHours", s.Summary.BugHours), ("bugRatio", Num.Round1(s.Summary.BugRatioPct)))).ToList());

        var cycle = await BuildCycleTableAsync(a, f, sprints);

        // ---- release forecast ----
        var from = Dates.Param(f.From);
        var to = Dates.Param(f.To);
        var releases = new ReportTable("releases", "Release forecast",
            "Forecast = today + remaining hours of the release's open sprints ÷ average hours done per day over the line's last 3 closed sprints. Delay is measured against the current target date.",
            [
                new("release", "Release"), new("lob", "Line of Business"), new("target", "Target"), new("moved", "Date changes", true),
                new("forecast", "Forecast"), new("delay", "Delay days", true), new("done", "Done h", true), new("remaining", "Remaining h", true), new("deployed", "Deployed"),
            ],
            a.Releases.Where(r => (!Has(f.Squad) || r.SquadId == f.Squad) && (!Has(f.Lob) || r.LobId == f.Lob) && (!Has(f.Release) || r.Id == f.Release) && (from == null || r.TargetDate >= from) && (to == null || r.TargetDate <= to))
                .Select(r => R(("release", r.Version.Length > 0 ? $"{r.Name} v{r.Version}" : r.Name), ("lob", r.LobName), ("target", Dates.Format(r.TargetDate)), ("moved", r.Changes.Count),
                    ("forecast", r.DeployedDate != null ? "Deployed" : r.Forecast is { } fc ? Dates.Format(fc) : "No forecast"), ("delay", r.ForecastDelayDays), ("done", r.DoneHours),
                    ("remaining", r.RemainingHours), ("deployed", r.DeployedDate is { } dd ? Dates.Format(dd) : ""))).ToList());

        var charts = new ReportCharts(
            sprints.Select(s => D(("label", Label(s)), ("committed", s.Summary.CommittedHours), ("done", s.Summary.DoneHours), ("average", Avg1(s)))).ToList(),
            load,
            prodRows.Select(p => D(("label", p.Member), ("productivity", p.Productivity ?? 0))).ToList(),
            sprints.Select(s => D(("label", Label(s)), ("reliability", Num.Round1(s.Summary.ReliabilityPct ?? 0)), ("scope", Num.Round1(s.Summary.ScopeChangePct)),
                ("carry", PctOf(s.Summary.CarriedOverItems, s.Summary.CommittedItems) ?? 0))).ToList());

        return new ReportBundle(a, sprints, burndownSprint, new()
        {
            ["health"] = health, ["velocity"] = velocity, ["burndown"] = burndown, ["capacity"] = capacity,
            ["productivity"] = productivity, ["quality"] = quality, ["cycle"] = cycle, ["releases"] = releases,
        }, charts);
    }

    private async Task<ReportTable> BuildCycleTableAsync(AnalyticsResult a, ReportFilters f, List<SprintView> sprints)
    {
        string[] types = f.Type is "STORY" or "BUG" or "TASK" ? [f.Type] : ["STORY", "BUG", "TASK"];
        var from = Dates.Param(f.From);
        var to = Dates.Param(f.To);
        var restrictToSprints = Has(f.Sprint) || Has(f.Release);
        var lobIds = a.Lobs.Where(l => (!Has(f.Squad) || l.SquadId == f.Squad) && (!Has(f.Lob) || l.Id == f.Lob)).Select(l => l.Id).ToList();
        var since = from ?? (restrictToSprints ? null : a.Today.AddDays(-90));
        var until = to?.AddDays(1);
        var sprintIds = sprints.Select(s => s.Id).ToList();
        var q = db.WorkItem.AsNoTracking().Where(i => types.Contains(i.Type) && i.Status == "DONE" && i.DoneAt != null && lobIds.Contains(i.LobId));
        if (since != null) q = q.Where(i => i.DoneAt >= since);
        if (until != null) q = q.Where(i => i.DoneAt < until);
        if (Has(f.Member)) q = q.Where(i => i.AssigneeId == f.Member);
        if (restrictToSprints) q = q.Where(i => i.SprintId != null && sprintIds.Contains(i.SprintId));
        var items = await q.OrderByDescending(i => i.DoneAt).ThenBy(i => i.Id).Take(500)
            .Select(i => new { i.Id, i.Type, i.Number, i.Title, i.CreatedAt, i.DoneAt, LobKey = i.Lob.Code, Assignee = i.Assignee == null ? null : i.Assignee.Name }).ToListAsync();
        var ids = items.Select(i => i.Id).ToList();
        var history = await db.WorkItemHistory.AsNoTracking().Where(h => h.Field == "status" && ids.Contains(h.WorkItemId)).Select(h => new { h.WorkItemId, h.NewValue, h.ChangedAt }).ToListAsync();
        var byItem = history.GroupBy(h => h.WorkItemId).ToDictionary(g => g.Key, g => g.Select(h => (h.NewValue, h.ChangedAt)).ToList());

        var rows = new List<IReadOnlyDictionary<string, object?>>();
        var totals = new Dictionary<string, List<double>>();
        foreach (var i in items)
        {
            // Stories and bugs: Committed -> Done. Tasks: In Progress -> Done.
            var days = PlanningRules.CycleTimeDays(byItem.GetValueOrDefault(i.Id) ?? [], i.Type == "TASK" ? "IN_PROGRESS" : "COMMITTED", i.CreatedAt);
            if (days is null) continue;
            (totals.TryGetValue(i.Type, out var l) ? l : totals[i.Type] = []).Add(days.Value);
            rows.Add(R(("id", WorkItems.ItemKey(i.LobKey, i.Number)), ("title", i.Title), ("type", WorkItems.TypeLabel[i.Type]), ("assignee", i.Assignee ?? ""), ("done", Dates.ToIso(i.DoneAt!.Value)), ("days", days.Value)));
        }
        string Avg(string t) => totals.TryGetValue(t, out var l) && l.Count > 0 ? $"{Num.JsString(Num.Round1(l.Sum() / l.Count))} days ({l.Count})" : "n/a";
        return new ReportTable("cycle", "Cycle time",
            $"Days from Committed to Done (stories and bugs) or In Progress to Done (tasks). Items finished {(since != null ? $"since {Dates.Format(since.Value)}" : "in the selected sprints")}{(to != null ? $" until {Dates.Format(to.Value)}" : "")}. Average — stories: {Avg("STORY")}, bugs: {Avg("BUG")}, tasks: {Avg("TASK")}. If an item skipped the start status, the days run from when it was created.",
            [new("id", "ID"), new("title", "Title"), new("type", "Type"), new("assignee", "Assignee"), new("done", "Done on"), new("days", "Cycle days", true)],
            rows);
    }
}
