using SoloScrum.Domain.Common;
using SoloScrum.Domain.Planning;

namespace SoloScrum.Tests;

public class CapacityTests
{
    // Sunday–Thursday week with one holiday on Tuesday 2026-11-03
    private static readonly WorkCalendar Cal = new([0, 1, 2, 3, 4], new HashSet<string> { "2026-11-03" });
    private static DateTime D(string s) => Dates.Parse(s);

    [Fact]
    public void Daily_hours_split_weekly_hours_and_skip_weekends_holidays_and_leave()
    {
        Assert.Equal(8, Capacity.DailyHours(D("2026-11-01"), 40, Cal, []));
        Assert.Equal(0, Capacity.DailyHours(D("2026-11-06"), 40, Cal, []));
        Assert.Equal(0, Capacity.DailyHours(D("2026-11-03"), 40, Cal, []));
        Assert.Equal(0, Capacity.DailyHours(D("2026-11-02"), 40, Cal, [new LeaveRange(D("2026-11-02"), D("2026-11-02"))]));
        Assert.Equal(0, Capacity.DailyHours(D("2026-11-01"), 40, new WorkCalendar([], new HashSet<string>()), []));
    }

    [Fact]
    public void Capacity_between_working_days_and_sprint_length()
    {
        Assert.Equal(8, Capacity.Between(D("2026-11-01"), D("2026-11-07"), 20, Cal, [new LeaveRange(D("2026-11-04"), D("2026-11-10"))]));
        Assert.Equal(9, Capacity.WorkingDaysBetween(D("2026-11-01"), D("2026-11-14"), Cal));
        Assert.Equal(10, Capacity.EffectiveSprintLength(10, 21, 14));
        Assert.Equal(21, Capacity.EffectiveSprintLength(null, 21, 14));
        Assert.Equal(14, Capacity.EffectiveSprintLength(null, null, 14));
    }
}

public class PlanningTests
{
    private static DateTime D(string s) => Dates.Parse(s);
    // Monday–Friday week, no holidays
    private static readonly WorkCalendar Cal = new([1, 2, 3, 4, 5], new HashSet<string>());
    private static SprintSpan Span(string id, string a, string b, Dictionary<string, double>? o = null, List<PauseSpan>? pauses = null) =>
        new(id, D(a), D(b), o ?? new Dictionary<string, double>(), pauses);
    private static MemberCapacity Cap(SprintSpan s, IReadOnlyList<SprintSpan> squad, IReadOnlyList<SprintSpan>? lob = null, HourPools? pools = null, WorkCalendar? cal = null, IReadOnlyList<LeaveRange>? leaves = null) =>
        PlanningRules.SprintMemberCapacity(s, squad, lob, "m", 40, pools, cal ?? Cal, leaves ?? []);

    [Fact]
    public void Shared_capacity_between_overlapping_sprints()
    {
        var single = Span("a", "2026-11-02", "2026-11-06");
        Assert.Equal(40, Cap(single, [single]).Hours);
        var a = Span("a", "2026-11-02", "2026-11-06");
        var b = Span("b", "2026-11-02", "2026-11-06");
        Assert.Equal(20, Cap(a, [a, b]).Hours);
        var a75 = Span("a", "2026-11-02", "2026-11-06", new() { ["m"] = 75 });
        Assert.Equal(30, Cap(a75, [a75, b]).Hours);
        Assert.Equal(10, Cap(b, [a75, b]).Hours);
        var a80 = Span("a", "2026-11-02", "2026-11-06", new() { ["m"] = 80 });
        var b80 = Span("b", "2026-11-02", "2026-11-06", new() { ["m"] = 80 });
        Assert.True(Cap(a80, [a80, b80]).OverAllocated);
    }

    [Fact]
    public void Only_overlapping_days_are_shared_and_leave_and_holidays_are_removed()
    {
        var a = Span("a", "2026-11-02", "2026-11-06");
        var b = Span("b", "2026-11-05", "2026-11-13");
        Assert.Equal([new KeyValuePair<string, double>("a", 0.5), new("b", 0.5)], PlanningRules.DayShares(D("2026-11-05"), "m", [a, b]));
        Assert.Equal(32, Cap(a, [a, b]).Hours);
        var s = Span("a", "2026-11-02", "2026-11-06");
        Assert.Equal(24, Cap(s, [s], cal: Cal with { Holidays = new HashSet<string> { "2026-11-04" } }, leaves: [new LeaveRange(D("2026-11-03"), D("2026-11-03"))]).Hours);
    }

    [Fact]
    public void Paused_sprints()
    {
        var A = Span("A", "2026-11-02", "2026-11-06", pauses: [new PauseSpan(D("2026-11-04"), D("2026-11-05"))]);
        var B = Span("B", "2026-11-02", "2026-11-06");
        Assert.False(PlanningRules.IsPausedOn(A, D("2026-11-03")));
        Assert.True(PlanningRules.IsPausedOn(A, D("2026-11-04")));
        Assert.True(PlanningRules.IsPausedOn(A, D("2026-11-05")));
        Assert.False(PlanningRules.IsPausedOn(A, D("2026-11-06")));
        Assert.True(PlanningRules.IsPausedOn(B with { Pauses = [new PauseSpan(D("2026-11-04"), null)] }, D("2026-12-01")));
        Assert.Equal(["2026-11-04", "2026-11-05", "2026-11-06"], PlanningRules.PausedDayKeys([new PauseSpan(D("2026-11-04"), null)], D("2026-11-02"), D("2026-11-10"), D("2026-11-06")).Order());
        Assert.Equal(12, Cap(A, [A, B]).Hours);
        Assert.Equal(28, Cap(B, [A, B]).Hours);
        var cal2 = new WorkCalendar([1, 2, 3, 4, 5], new HashSet<string> { "2026-11-10" });
        Assert.Equal("2026-11-06", Dates.ToIso(Capacity.AddWorkingDays(D("2026-11-06"), 0, cal2)));
        Assert.Equal("2026-11-09", Dates.ToIso(Capacity.AddWorkingDays(D("2026-11-06"), 1, cal2)));
        Assert.Equal("2026-11-11", Dates.ToIso(Capacity.AddWorkingDays(D("2026-11-06"), 2, cal2)));
    }

    private static List<KeyValuePair<string, double>> Alloc(params (string, double)[] a) => a.Select(x => new KeyValuePair<string, double>(x.Item1, x.Item2)).ToList();

    [Fact]
    public void Per_line_hour_pools()
    {
        Assert.Equal(new HourPools(12, 8), PlanningRules.PoolsFor(20, Alloc(("a", 12)), "a"));
        Assert.Equal(new HourPools(0, 8), PlanningRules.PoolsFor(20, Alloc(("a", 12)), "b"));
        Assert.Equal(new HourPools(0, 20), PlanningRules.PoolsFor(20, Alloc(), "a"));
        Assert.Equal(new HourPools(2, 0), PlanningRules.PoolsFor(10, Alloc(("a", 8), ("b", 8)), "b"));
        var A = Span("A", "2026-11-02", "2026-11-06");
        var B = Span("B", "2026-11-02", "2026-11-06");
        Assert.Equal(32.5, Cap(A, [A, B], [A], PlanningRules.PoolsFor(40, Alloc(("a", 25)), "a")).Hours);
        Assert.Equal(7.5, Cap(B, [A, B], [B], PlanningRules.PoolsFor(40, Alloc(("a", 25)), "b")).Hours);
        var A1 = Span("A1", "2026-11-02", "2026-11-06");
        var A2 = Span("A2", "2026-11-02", "2026-11-06");
        Assert.Equal(20, Cap(A1, [A1, A2], [A1, A2], PlanningRules.PoolsFor(40, Alloc(("a", 40)), "a")).Hours);
        var s = Span("a", "2026-11-02", "2026-11-06");
        Assert.Equal(40, Cap(s, [s], pools: PlanningRules.PoolsFor(40, Alloc(), "a")).Hours);
    }

    private static ScheduleTask T(string id, string member, string lob, double hours, string earliest, double? eff = null) => new(id, member, "s", lob, hours, D(earliest), eff);

    [Fact]
    public void Schedule_fills_days_in_order()
    {
        (double, double) Avail(string m, string s, string l, DateTime d) => (0, 8);
        var plans = PlanningRules.ScheduleTasks([T("t1", "m", "l", 12, "2026-11-02"), T("t2", "m", "l", 8, "2026-11-02")], Avail, D("2026-11-02"));
        Assert.Equal("2026-11-03", Dates.ToIso(plans["t1"].End!.Value));
        Assert.Equal(new Dictionary<string, double> { ["2026-11-02"] = 8, ["2026-11-03"] = 4 }, plans["t1"].ByDay);
        Assert.Equal("2026-11-03", Dates.ToIso(plans["t2"].Start!.Value));
        Assert.Equal("2026-11-04", Dates.ToIso(plans["t2"].End!.Value));
    }

    [Fact]
    public void Schedule_skips_weekends_never_the_past_and_respects_line_pools()
    {
        (double, double) Weekday(string m, string s, string l, DateTime d) => (0, d.DayOfWeek is DayOfWeek.Sunday or DayOfWeek.Saturday ? 0 : 8);
        var p = PlanningRules.ScheduleTasks([T("t", "m", "l", 16, "2026-10-01")], Weekday, D("2026-11-06"));
        Assert.Equal("2026-11-06", Dates.ToIso(p["t"].Start!.Value));
        Assert.Equal("2026-11-09", Dates.ToIso(p["t"].End!.Value));
        (double, double) Pools(string m, string s, string lob, DateTime d) => (lob == "a" ? 4 : 0, 4);
        var q = PlanningRules.ScheduleTasks([T("a1", "m", "a", 8, "2026-11-02"), T("b1", "m", "b", 8, "2026-11-02")], Pools, D("2026-11-02"));
        Assert.Equal(new Dictionary<string, double> { ["2026-11-02"] = 8 }, q["a1"].ByDay);
        Assert.Equal(new Dictionary<string, double> { ["2026-11-03"] = 4, ["2026-11-04"] = 4 }, q["b1"].ByDay);
    }

    [Fact]
    public void Schedule_efficiency_members_and_overflow()
    {
        (double, double) Avail(string m, string s, string l, DateTime d) => (0, 8);
        var t = PlanningRules.ScheduleTasks([T("t", "m", "l", 14, "2026-11-02", 0.7)], Avail, D("2026-11-02"))["t"];
        Assert.Equal(3, t.ByDay.Count);
        Assert.Equal(5.6, t.ByDay["2026-11-02"], 6);
        Assert.Equal(2.8, t.ByDay["2026-11-04"], 6);
        Assert.Equal(14, t.ByDay.Values.Sum(), 6);
        var two = PlanningRules.ScheduleTasks([T("a", "m1", "l", 8, "2026-11-02"), T("b", "m2", "l", 8, "2026-11-02")], Avail, D("2026-11-02"));
        Assert.Equal("2026-11-02", Dates.ToIso(two["b"].End!.Value));
        var none = PlanningRules.ScheduleTasks([T("t", "m", "l", 10, "2026-11-02")], (_, _, _, _) => (0, 0), D("2026-11-02"), 5)["t"];
        Assert.Equal(10, none.UnscheduledHours);
        Assert.Null(none.End);
    }

    private static MetricTask Task(string id, double est, bool done = false, DateTime? doneAt = null, string? assignee = "m", string added = "2026-11-02", bool bug = false) =>
        new(id, est, done, doneAt, assignee, D(added), bug, false);

    private static SprintMetrics Metrics(IReadOnlyList<MetricTask> tasks, Dictionary<string, double> committed, bool started = true) =>
        PlanningRules.ComputeSprintMetrics(D("2026-11-02"), D("2026-11-06"), started, false, D("2026-11-04"), Cal, tasks, committed);

    private static readonly DateTime Nov3 = new(2026, 11, 3, 10, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void Sprint_metrics_done_remaining_reliability_and_burndown()
    {
        var m = Metrics([Task("a", 10, true, Nov3), Task("b", 10), Task("c", 20, bug: true)], new() { ["a"] = 10, ["b"] = 10, ["c"] = 20 });
        Assert.Equal((40, 10, 30, 25.0, 50, 0), (m.CommittedHours, m.DoneHours, m.RemainingHours, m.ReliabilityPct!.Value, m.BugRatioPct, m.ScopeChangePct));
        var b = Metrics([Task("a", 10, true, Nov3), Task("b", 10)], new() { ["a"] = 10, ["b"] = 10 }).Burndown.ToDictionary(p => p.Date);
        Assert.Equal(20, b["2026-11-02"].Actual);
        Assert.Equal(10, b["2026-11-03"].Actual);
        Assert.Equal(10, b["2026-11-04"].Actual);
        Assert.Null(b["2026-11-05"].Actual);
        Assert.Equal(16, b["2026-11-02"].Ideal);
        Assert.Equal(0, b["2026-11-06"].Ideal);
    }

    [Fact]
    public void Sprint_metrics_scope_members_and_before_start()
    {
        var m = Metrics([Task("a", 14), Task("d", 6, added: "2026-11-04")], new() { ["a"] = 10, ["b"] = 8 });
        Assert.Equal((10, 8, 100), (m.AddedHours, m.RemovedHours, m.ScopeChangePct));
        var b = m.Burndown.ToDictionary(p => p.Date);
        Assert.Equal(14, b["2026-11-03"].Actual);
        Assert.Equal(20, b["2026-11-04"].Actual);
        var who = Metrics([Task("a", 5, true, Nov3), Task("b", 5, assignee: "x")], new());
        Assert.Equal(new MemberLoad(5, 5), who.ByMember["m"]);
        Assert.Equal(new MemberLoad(5, 0), who.ByMember["x"]);
        var before = Metrics([Task("a", 12)], new(), started: false);
        Assert.Equal(12, before.CommittedHours);
        Assert.Null(before.ReliabilityPct);
        Assert.Equal(0, before.ScopeChangePct);
    }

    private static readonly HealthInput Healthy = new(100, 50, 50, 50, 0.5, false, 5, 0, 4, 0, 10);

    [Fact]
    public void Sprint_health()
    {
        var h = PlanningRules.SprintHealth(Healthy);
        Assert.Equal((100, "green"), (h.Score, h.Level));
        var bad = PlanningRules.SprintHealth(Healthy with { DoneHours = 10, RemainingHours = 90, ScopeChangePct = 40, OverloadedMembers = 2, BlockedOrSlipped = 5 });
        Assert.Equal((0, 50, 50, "red"), (bad.Parts.Scope, bad.Parts.Load, bad.Parts.Blocked, bad.Level));
        Assert.Equal("green", PlanningRules.HealthLevel(80));
        Assert.Equal("amber", PlanningRules.HealthLevel(79));
        Assert.Equal("amber", PlanningRules.HealthLevel(60));
        Assert.Equal("red", PlanningRules.HealthLevel(59));
    }

    [Fact]
    public void Velocity_forecast_and_cycle_time()
    {
        Assert.Equal(30, PlanningRules.MovingAverage([10, 20, 30, 40]));
        Assert.Null(PlanningRules.MovingAverage([]));
        Assert.Equal("2026-11-14", Dates.ToIso(PlanningRules.ForecastFinish(60, [new(70, 14), new(70, 14)], D("2026-11-02"))!.Value));
        Assert.Null(PlanningRules.ForecastFinish(10, [], D("2026-11-02")));
        Assert.Equal("2026-11-02", Dates.ToIso(PlanningRules.ForecastFinish(0, [], D("2026-11-02"))!.Value));
        var ev = new List<(string?, DateTime)> { ("IN_PROGRESS", new DateTime(2026, 11, 2, 8, 0, 0, DateTimeKind.Utc)), ("DONE", new DateTime(2026, 11, 5, 8, 0, 0, DateTimeKind.Utc)) };
        Assert.Equal(3, PlanningRules.CycleTimeDays(ev, "IN_PROGRESS", new DateTime(2026, 10, 1, 0, 0, 0, DateTimeKind.Utc)));
        Assert.Equal(2, PlanningRules.CycleTimeDays([("DONE", new DateTime(2026, 11, 5, 8, 0, 0, DateTimeKind.Utc))], "IN_PROGRESS", new DateTime(2026, 11, 3, 8, 0, 0, DateTimeKind.Utc)));
        Assert.Null(PlanningRules.CycleTimeDays([], "COMMITTED", DateTime.UtcNow));
    }
}
