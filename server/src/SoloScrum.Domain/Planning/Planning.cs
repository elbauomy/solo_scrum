using SoloScrum.Domain.Common;

namespace SoloScrum.Domain.Planning;

/// <summary>A sprint as the capacity rules see it.</summary>
/// <param name="Overrides">memberId → percent (0–100) of the member's hours this sprint gets while sprints overlap</param>
/// <param name="Pauses">Periods on hold: End is the last paused day, or null while still paused</param>
public sealed record SprintSpan(string Id, DateTime StartDate, DateTime EndDate, IReadOnlyDictionary<string, double> Overrides, IReadOnlyList<PauseSpan>? Pauses = null);

public sealed record PauseSpan(DateTime Start, DateTime? End);

public sealed record MemberCapacity(double Hours, bool OverAllocated);

/// <summary>A member's weekly hours in one squad: the part reserved for one line of business, and the shared rest.</summary>
public sealed record HourPools(double LobWeekly, double SharedWeekly);

public sealed record ScheduleTask(string Id, string MemberId, string SquadId, string LobId, double Hours, DateTime Earliest, double? Efficiency = null);

public sealed class TaskPlan
{
    public DateTime? Start { get; set; }
    public DateTime? End { get; set; }
    /// <summary>Hours that did not fit in the planning horizon</summary>
    public double UnscheduledHours { get; set; }
    public Dictionary<string, double> ByDay { get; } = new();
}

public sealed record MetricTask(string Id, double Estimate, bool Done, DateTime? DoneAt, string? AssigneeId, DateTime AddedAt, bool IsBug, bool Blocked);

public sealed record BurndownPoint(string Date, double Ideal, double? Actual);

public sealed record MemberLoad(double Assigned, double Done);

public class SprintMetrics
{
    public double CommittedHours { get; init; }
    public double CurrentHours { get; init; }
    public double DoneHours { get; init; }
    public double RemainingHours { get; init; }
    public double AddedHours { get; init; }
    public double RemovedHours { get; init; }
    public double ScopeChangePct { get; init; }
    /// <summary>Done hours / committed hours (null before the sprint starts)</summary>
    public double? ReliabilityPct { get; init; }
    public double BugHours { get; init; }
    public double BugRatioPct { get; init; }
    public IReadOnlyList<BurndownPoint> Burndown { get; init; } = [];
    public IReadOnlyDictionary<string, MemberLoad> ByMember { get; init; } = new Dictionary<string, MemberLoad>();
    public int BlockedTasks { get; init; }
    public int OpenTasks { get; init; }
}

public sealed record HealthParts(int Burndown, int Reliability, int Scope, int Load, int Blocked);

public sealed record Health(int Score, string Level, HealthParts Parts);

public sealed record HealthInput(
    double CommittedHours,
    double DoneHours,
    double RemainingHours,
    double IdealRemaining,
    double Elapsed,
    bool Closed,
    double ScopeChangePct,
    int OverloadedMembers,
    int Members,
    int BlockedOrSlipped,
    int OpenTasks);

public sealed record Velocity(double DoneHours, int LengthDays);

/// <summary>Pure planning and metric logic: capacity with overlapping sprints, scheduling, sprint metrics, health.</summary>
public static class PlanningRules
{
    // ---------- sprint capacity with overlapping sprints ----------

    public static bool IsPausedOn(SprintSpan s, DateTime day) => (s.Pauses ?? []).Any(p => p.Start <= day && (p.End is null || day <= p.End));

    /// <summary>The days of a sprint inside a pause, as ISO dates (a pause still open counts up to today).</summary>
    public static HashSet<string> PausedDayKeys(IEnumerable<PauseSpan> pauses, DateTime from, DateTime to, DateTime today)
    {
        var keys = new HashSet<string>();
        foreach (var p in pauses)
        {
            var last = p.End ?? today;
            foreach (var d in Dates.EachDay(p.Start > from ? p.Start : from, last < to ? last : to)) keys.Add(Dates.ToIso(d));
        }
        return keys;
    }

    /// <summary>Share (0–1) of a member's hours on one day that each covering sprint gets (in sprint order).</summary>
    public static List<KeyValuePair<string, double>> DayShares(DateTime day, string memberId, IReadOnlyList<SprintSpan> sprints)
    {
        // A sprint on hold that day does not take part of the member's hours.
        var covering = sprints.Where(s => s.StartDate <= day && day <= s.EndDate && !IsPausedOn(s, day)).ToList();
        var overridden = covering.Where(s => s.Overrides.ContainsKey(memberId)).ToList();
        var rest = covering.Where(s => !s.Overrides.ContainsKey(memberId)).ToList();
        var used = 0.0;
        foreach (var s in overridden) used += s.Overrides[memberId] / 100;
        var shares = new Dictionary<string, double>();
        foreach (var s in overridden) shares[s.Id] = s.Overrides[memberId] / 100;
        var each = rest.Count > 0 ? Math.Max(0, 1 - used) / rest.Count : 0;
        foreach (var s in rest) shares[s.Id] = each;
        return shares.ToList();
    }

    private static double Sum(List<KeyValuePair<string, double>> shares)
    {
        var total = 0.0;
        foreach (var kv in shares) total += kv.Value;
        return total;
    }

    private static double ShareOf(List<KeyValuePair<string, double>> shares, string id)
    {
        foreach (var kv in shares) if (kv.Key == id) return kv.Value;
        return 0;
    }

    /// <summary>
    /// Split a membership's hours into the pool of one line of business and the shared pool.
    /// allocations: lobId → reserved hours per week (only lines of this squad, in order). Reserved never exceeds the total.
    /// </summary>
    public static HourPools PoolsFor(double weeklyHours, IEnumerable<KeyValuePair<string, double>> allocations, string lobId)
    {
        var left = Math.Max(0, weeklyHours);
        var lobWeekly = 0.0;
        var reserved = 0.0;
        foreach (var (id, hours) in allocations)
        {
            var h = Math.Min(Math.Max(0, hours), left);
            left -= h;
            reserved += h;
            if (id == lobId) lobWeekly = h;
        }
        return new HourPools(lobWeekly, Math.Max(0, weeklyHours - reserved));
    }

    /// <summary>
    /// Hours one member can give one sprint, after weekends, holidays, leave and sharing with overlapping sprints.
    /// The line's reserved hours are shared only with sprints of the same line; the rest with every sprint of the squad.
    /// </summary>
    public static MemberCapacity SprintMemberCapacity(SprintSpan sprint, IReadOnlyList<SprintSpan> squadSprints, IReadOnlyList<SprintSpan>? lobSprints,
        string memberId, double weeklyHours, HourPools? pools, WorkCalendar cal, IReadOnlyList<LeaveRange> leaves)
    {
        var p = pools ?? new HourPools(0, weeklyHours);
        var own = lobSprints ?? squadSprints;
        var hours = 0.0;
        var over = false;
        foreach (var day in Dates.EachDay(sprint.StartDate, sprint.EndDate))
        {
            var shared = DayShares(day, memberId, squadSprints);
            if (Sum(shared) > 1.0001) over = true;
            hours += Capacity.DailyHours(day, p.SharedWeekly, cal, leaves) * ShareOf(shared, sprint.Id);
            if (p.LobWeekly > 0)
            {
                var mine = DayShares(day, memberId, own);
                if (Sum(mine) > 1.0001) over = true;
                hours += Capacity.DailyHours(day, p.LobWeekly, cal, leaves) * ShareOf(mine, sprint.Id);
            }
        }
        return new MemberCapacity(Num.Round2(hours), over);
    }

    // ---------- timeline scheduling (availability only, no dependencies) ----------

    /// <summary>
    /// Fill each member's days with their tasks, in the order given. A task first uses the hours the member reserved
    /// for its line of business, then the squad's shared hours.
    /// </summary>
    public static Dictionary<string, TaskPlan> ScheduleTasks(IReadOnlyList<ScheduleTask> orderedTasks,
        Func<string, string, string, DateTime, (double Lob, double Shared)> availability, DateTime today, int horizonDays = 400)
    {
        var left = new Dictionary<string, double>();
        var plans = new Dictionary<string, TaskPlan>();
        foreach (var t in orderedTasks)
        {
            var plan = new TaskPlan();
            var need = t.Hours;
            var day = t.Earliest > today ? t.Earliest : today;
            var last = day.AddDays(horizonDays);
            var efficiency = t.Efficiency is > 0 ? Math.Min(1, t.Efficiency.Value) : 1;
            while (need > 1e-9 && day <= last)
            {
                var iso = Dates.ToIso(day);
                var lobKey = $"{t.MemberId}|{t.SquadId}|L{t.LobId}|{iso}";
                var sharedKey = $"{t.MemberId}|{t.SquadId}|S|{iso}";
                (double Lob, double Shared)? pools = null;
                var d = day;
                (double Lob, double Shared) Pool() => pools ??= availability(t.MemberId, t.SquadId, t.LobId, d);
                var needRaw = need / efficiency;
                var freeLob = left.TryGetValue(lobKey, out var fl) ? fl : Pool().Lob;
                var fromLob = Math.Min(freeLob, needRaw);
                left[lobKey] = freeLob - fromLob;
                var freeShared = left.TryGetValue(sharedKey, out var fs) ? fs : Pool().Shared;
                var fromShared = Math.Min(freeShared, needRaw - fromLob);
                left[sharedKey] = freeShared - fromShared;
                var take = (fromLob + fromShared) * efficiency;
                if (take > 1e-9)
                {
                    plan.ByDay[iso] = (plan.ByDay.TryGetValue(iso, out var b) ? b : 0) + take;
                    plan.Start ??= day;
                    plan.End = day;
                    need -= take;
                }
                day = day.AddDays(1);
            }
            plan.UnscheduledHours = Math.Max(0, Num.Round2(need));
            plans[t.Id] = plan;
        }
        return plans;
    }

    /// <summary>A task slips when its planned end is after the date it was supposed to finish.</summary>
    public static bool IsSlipped(DateTime? plannedEnd, DateTime deadline) => plannedEnd is null || plannedEnd > deadline;

    // ---------- sprint metrics ----------

    public static SprintMetrics ComputeSprintMetrics(DateTime start, DateTime end, bool started, bool closed, DateTime today, WorkCalendar cal,
        IReadOnlyList<MetricTask> tasks, IReadOnlyDictionary<string, double> committed)
    {
        var currentHours = 0.0;
        foreach (var t in tasks) currentHours += t.Estimate;
        var doneHours = 0.0;
        foreach (var t in tasks) if (t.Done) doneHours += t.Estimate;
        var committedSum = 0.0;
        foreach (var v in committed.Values) committedSum += v;
        var committedHours = started ? committedSum : currentHours;

        double added = 0, removed = 0;
        if (started)
        {
            var present = new HashSet<string>(tasks.Select(t => t.Id));
            foreach (var t in tasks)
            {
                var snap = committed.TryGetValue(t.Id, out var c) ? c : 0;
                added += Math.Max(0, t.Estimate - snap);
                removed += Math.Max(0, snap - t.Estimate);
            }
            foreach (var (id, hours) in committed) if (!present.Contains(id)) removed += hours;
        }
        var scopeChangePct = committedHours > 0 ? (added + removed) / committedHours * 100 : 0;
        double? reliabilityPct = started && committedHours > 0 ? Math.Min(100, doneHours / committedHours * 100) : null;
        var bugHours = 0.0;
        foreach (var t in tasks) if (t.IsBug) bugHours += t.Estimate;
        var bugRatioPct = currentHours > 0 ? bugHours / currentHours * 100 : 0;

        // Burndown: hours of not-done tasks at the end of each day; the ideal line falls over working days.
        var days = Dates.EachDay(start, end).ToList();
        var totalWorking = days.Count(d => Capacity.IsWorkingDay(d, cal));
        var workedSoFar = 0;
        var burndown = new List<BurndownPoint>();
        foreach (var d in days)
        {
            if (Capacity.IsWorkingDay(d, cal)) workedSoFar += 1;
            var ideal = totalWorking > 0 ? committedHours * (1 - (double)workedSoFar / totalWorking) : 0;
            var dayEnd = d.AddDays(1).AddMilliseconds(-1);
            double? actual = null;
            if (closed || d <= today)
            {
                var a = 0.0;
                foreach (var t in tasks)
                    if ((committed.ContainsKey(t.Id) || t.AddedAt <= dayEnd) && !(t.Done && t.DoneAt is { } da && da <= dayEnd)) a += t.Estimate;
                actual = a;
            }
            burndown.Add(new BurndownPoint(Dates.ToIso(d), Num.Round2(ideal), actual is null ? null : Num.Round2(actual.Value)));
        }

        var byMember = new Dictionary<string, (double Assigned, double Done)>();
        foreach (var t in tasks)
        {
            if (t.AssigneeId is null) continue;
            var m = byMember.TryGetValue(t.AssigneeId, out var x) ? x : (0, 0);
            m.Assigned += t.Estimate;
            if (t.Done) m.Done += t.Estimate;
            byMember[t.AssigneeId] = m;
        }

        return new SprintMetrics
        {
            CommittedHours = Num.Round2(committedHours),
            CurrentHours = Num.Round2(currentHours),
            DoneHours = Num.Round2(doneHours),
            RemainingHours = Num.Round2(currentHours - doneHours),
            AddedHours = Num.Round2(added),
            RemovedHours = Num.Round2(removed),
            ScopeChangePct = Num.Round2(scopeChangePct),
            ReliabilityPct = reliabilityPct is null ? null : Num.Round2(reliabilityPct.Value),
            BugHours = Num.Round2(bugHours),
            BugRatioPct = Num.Round2(bugRatioPct),
            Burndown = burndown,
            ByMember = byMember.ToDictionary(kv => kv.Key, kv => new MemberLoad(Num.Round2(kv.Value.Assigned), Num.Round2(kv.Value.Done))),
            BlockedTasks = tasks.Count(t => t.Blocked && !t.Done),
            OpenTasks = tasks.Count(t => !t.Done),
        };
    }

    // ---------- sprint health score ----------

    public const double WBurndown = 0.3, WReliability = 0.25, WScope = 0.15, WLoad = 0.15, WBlocked = 0.15;

    private static double Clamp01(double n) => Math.Max(0, Math.Min(1, n));

    public static string HealthLevel(int score) => score >= 80 ? "green" : score >= 60 ? "amber" : "red";

    public static Health SprintHealth(HealthInput a)
    {
        var burndown = a.CommittedHours > 0 ? Clamp01(1 - Math.Max(0, a.RemainingHours - a.IdealRemaining) / a.CommittedHours) : 1;
        var reliability = a.CommittedHours <= 0 ? 1
            : a.Closed ? Clamp01(a.DoneHours / a.CommittedHours)
            : a.Elapsed > 0 ? Clamp01(a.DoneHours / (a.CommittedHours * a.Elapsed)) : 1;
        var scope = a.ScopeChangePct <= 10 ? 1 : a.ScopeChangePct >= 40 ? 0 : 1 - (a.ScopeChangePct - 10) / 30;
        var load = a.Members > 0 ? Clamp01(1 - (double)a.OverloadedMembers / a.Members) : 1;
        var blocked = a.OpenTasks > 0 ? Clamp01(1 - (double)a.BlockedOrSlipped / a.OpenTasks) : 1;
        var score = (int)Num.Round(100 * (WBurndown * burndown + WReliability * reliability + WScope * scope + WLoad * load + WBlocked * blocked));
        static int Pct(double n) => (int)Num.Round(n * 100);
        return new Health(score, HealthLevel(score), new HealthParts(Pct(burndown), Pct(reliability), Pct(scope), Pct(load), Pct(blocked)));
    }

    /// <summary>Share of the sprint's working days that have passed as of today (0–1).</summary>
    public static double ElapsedFraction(DateTime start, DateTime end, DateTime today, WorkCalendar cal)
    {
        var days = Dates.EachDay(start, end).Where(d => Capacity.IsWorkingDay(d, cal)).ToList();
        if (days.Count == 0) return 0;
        return (double)days.Count(d => d <= today) / days.Count;
    }

    /// <summary>Hours the ideal line says should remain today.</summary>
    public static double IdealRemainingOn(IReadOnlyList<BurndownPoint> burndown, DateTime today, double committed)
    {
        var iso = Dates.ToIso(today);
        if (burndown.Count == 0) return committed;
        if (string.CompareOrdinal(iso, burndown[0].Date) < 0) return committed;
        for (var i = burndown.Count - 1; i >= 0; i--) if (string.CompareOrdinal(burndown[i].Date, iso) <= 0) return burndown[i].Ideal;
        return 0;
    }

    // ---------- velocity, forecast, cycle time ----------

    public static double? Average(IReadOnlyList<double> nums)
    {
        if (nums.Count == 0) return null;
        var s = 0.0;
        foreach (var n in nums) s += n;
        return s / nums.Count;
    }

    /// <summary>Average of the last n values (most recent last).</summary>
    public static double? MovingAverage(IReadOnlyList<double> values, int n = 3) => Average(values.Skip(Math.Max(0, values.Count - n)).ToList());

    /// <summary>Finish date: remaining hours at the average velocity per calendar day of recent closed sprints.</summary>
    public static DateTime? ForecastFinish(double remainingHours, IReadOnlyList<Velocity> velocities, DateTime today)
    {
        if (remainingHours <= 0) return today;
        var usable = velocities.Where(v => v.LengthDays > 0).ToList();
        var totalDone = 0.0;
        foreach (var v in usable) totalDone += v.DoneHours;
        var totalDays = usable.Sum(v => v.LengthDays);
        if (totalDays == 0 || totalDone <= 0) return null;
        var perDay = totalDone / totalDays;
        return today.AddDays(Math.Ceiling(remainingHours / perDay));
    }

    /// <summary>Days between the first time a status was reached and the last time Done was reached.</summary>
    public static double? CycleTimeDays(IReadOnlyList<(string? NewValue, DateTime ChangedAt)> events, string from, DateTime fallbackStart, string to = "DONE")
    {
        var sorted = events.OrderBy(e => e.ChangedAt).ToList();
        var done = sorted.LastOrDefault(e => e.NewValue == to);
        if (done.NewValue is null) return null;
        var started = sorted.FirstOrDefault(e => e.NewValue == from && e.ChangedAt <= done.ChangedAt);
        var t0 = started.NewValue is null ? fallbackStart : started.ChangedAt;
        return Math.Max(0, Num.Round1((done.ChangedAt - t0).TotalMilliseconds / 86_400_000));
    }

    public static int DaysBetween(DateTime a, DateTime b) => (int)Num.Round((b - a).TotalMilliseconds / 86_400_000);
}
