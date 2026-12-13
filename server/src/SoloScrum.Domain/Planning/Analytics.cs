using System.Text.Json;
using SoloScrum.Domain.Common;
using SoloScrum.Domain.Work;

namespace SoloScrum.Domain.Planning;

// ---------- what the analytics needs from the database ----------

public sealed record AItem(string Id, string Type, int Number, string Title, string Status, double Rank, string LobId, string? ParentId, string? SprintId,
    string? AssigneeId, double? EstimateHours, bool Blocked, DateTime? DoneAt, DateTime CreatedAt);

public sealed record AMembership(string SquadId, double WeeklyHours, IReadOnlyList<(string LobId, double WeeklyHours)> LobAllocations);

public sealed record AMember(string Id, string Name, bool Active, IReadOnlyList<AMembership> Memberships, IReadOnlyList<LeaveRange> Leaves);

public sealed record ASprint(string Id, string LobId, string Name, string Goal, DateTime StartDate, DateTime EndDate, string State, string? ReleaseId,
    DateTime? StartedAt, DateTime? ClosedAt, string? Result, IReadOnlyList<(string MemberId, double Percent)> Shares);

public sealed record APause(string Id, string SprintId, DateTime StartDate, DateTime? ResumedOn, string Reason, int ExtendedByDays);

public sealed record AMemberPlan(string SprintId, string MemberId, double CapacityHours, double AvailabilityPct, double InitialHours, double MeetingsHours,
    double VacationHours, double ExcuseHours, double OtherHours);

public sealed record AReleaseChange(string Id, DateTime OldDate, DateTime NewDate, string Reason, DateTime ChangedAt);

public sealed record ARelease(string Id, string LobId, string Name, string Version, string Notes, DateTime TargetDate, DateTime? DeployedDate, IReadOnlyList<AReleaseChange> Changes);

public sealed record AnalyticsInput
{
    public required DateTime Today { get; init; }
    public required WorkCalendar Cal { get; init; }
    public required int DefaultSprintLength { get; init; }
    public required IReadOnlyList<(string Id, string Name, int? SprintLengthDays)> Squads { get; init; }
    public required IReadOnlyList<(string Id, string Name, string Key, string SquadId, int? SprintLengthDays)> Lobs { get; init; }
    public required IReadOnlyList<AMember> Members { get; init; }
    public required IReadOnlyList<ASprint> Sprints { get; init; }
    public required IReadOnlyList<AItem> Items { get; init; }
    public required IReadOnlyList<(string SprintId, string WorkItemId, double Hours, bool CarriedOver)> Commitments { get; init; }
    public required IReadOnlyList<(string WorkItemId, DateTime BaselineStart, DateTime BaselineEnd)> Baselines { get; init; }
    public required IReadOnlyList<ARelease> Releases { get; init; }
    public required IReadOnlyList<(string WorkItemId, string? NewValue, DateTime ChangedAt)> SprintHistory { get; init; }
    public required IReadOnlyList<AMemberPlan> MemberPlans { get; init; }
    public required IReadOnlyList<APause> Pauses { get; init; }
    public string? AsClosed { get; init; }
}

// ---------- what the analytics gives back ----------

public sealed record PlanDetail(double AvailabilityPct, double Initial, double Meetings, double Vacation, double Excuses, double Other);

/// <summary>Everything known about one sprint. Saved as JSON (camelCase) when the sprint closes.</summary>
public sealed class SprintSummary : SprintMetrics
{
    public Dictionary<string, double> CapacityByMember { get; init; } = new();
    public Dictionary<string, PlanDetail>? Plans { get; init; }
    public double TotalCapacity { get; init; }
    public bool OverAllocated { get; init; }
    public int CommittedItems { get; init; }
    public int CarriedOverItems { get; set; }
    public int OverloadedMembers { get; init; }
    public int SlippedTasks { get; init; }
    public Health Health { get; init; } = new(0, "red", new HealthParts(0, 0, 0, 0, 0));

    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public string ToJson() => JsonSerializer.Serialize(this, Json);

    /// <summary>A closed sprint's saved numbers (null when missing or unreadable).</summary>
    public static SprintSummary? FromJson(string? value)
    {
        if (string.IsNullOrEmpty(value)) return null;
        try { return JsonSerializer.Deserialize<SprintSummary>(value, Json); }
        catch (JsonException) { return null; }
    }

    public SprintSummary With(int carriedOverItems) =>
        new()
        {
            CommittedHours = CommittedHours, CurrentHours = CurrentHours, DoneHours = DoneHours, RemainingHours = RemainingHours, AddedHours = AddedHours,
            RemovedHours = RemovedHours, ScopeChangePct = ScopeChangePct, ReliabilityPct = ReliabilityPct, BugHours = BugHours, BugRatioPct = BugRatioPct,
            Burndown = Burndown, ByMember = ByMember, BlockedTasks = BlockedTasks, OpenTasks = OpenTasks, CapacityByMember = CapacityByMember, Plans = Plans,
            TotalCapacity = TotalCapacity, OverAllocated = OverAllocated, CommittedItems = CommittedItems, CarriedOverItems = carriedOverItems,
            OverloadedMembers = OverloadedMembers, SlippedTasks = SlippedTasks, Health = Health,
        };
}

public sealed record PauseView(string Id, DateTime Start, DateTime? ResumedOn, string Reason, int ExtendedByDays, int WorkingDays);

public sealed record SprintView(string Id, string Name, string Goal, string LobId, string LobName, string LobKey, string SquadId, string SquadName,
    DateTime Start, DateTime End, int LengthDays, string State, string? ReleaseId, DateTime? StartedAt, DateTime? ClosedAt, SprintSummary Summary,
    IReadOnlyDictionary<string, double> Overrides, IReadOnlyList<PauseView> Pauses);

public sealed record TaskView(string Id, string Key, string Title, string Status, bool Blocked, string LobId, string LobName, string SquadId, string SquadName,
    string SprintId, string SprintName, DateTime SprintStart, DateTime SprintEnd, string? StoryId, string StoryKey, string StoryTitle, string? AssigneeId,
    string? AssigneeName, double? Hours, TaskPlan? Plan, DateTime Deadline, DateTime? BaselineEnd, bool Slipped, string? Issue, bool SprintPaused, int Order);

public sealed record ReleaseView(string Id, string Name, string Version, string Notes, string LobId, string LobName, string LobKey, string SquadId, string SquadName,
    DateTime TargetDate, DateTime? DeployedDate, IReadOnlyList<string> SprintIds, double TotalHours, double DoneHours, double RemainingHours, DateTime? Forecast,
    int? ForecastDelayDays, IReadOnlyList<AReleaseChange> Changes);

public sealed record LeavePeriod(DateTime Start, DateTime End);

public sealed record VelocityPoint(string SprintId, double DoneHours, int LengthDays);

public sealed record AnalyticsMember(string Id, string Name, bool Active, IReadOnlyList<string> SquadIds);

public sealed record AnalyticsResult
{
    public required DateTime Today { get; init; }
    public required WorkCalendar Cal { get; init; }
    public required int DefaultSprintLength { get; init; }
    public required IReadOnlyList<(string Id, string Name, int? SprintLengthDays)> Squads { get; init; }
    public required IReadOnlyList<(string Id, string Name, string Key, string SquadId, int? SprintLengthDays)> Lobs { get; init; }
    public required IReadOnlyList<AnalyticsMember> Members { get; init; }
    public required IReadOnlyList<SprintView> Sprints { get; init; }
    public required IReadOnlyList<TaskView> Tasks { get; init; }
    public required IReadOnlyList<ReleaseView> Releases { get; init; }
    /// <summary>Closed sprints per line of business, oldest first</summary>
    public required IReadOnlyDictionary<string, List<VelocityPoint>> Velocity { get; init; }
    public required IReadOnlyDictionary<string, List<LeavePeriod>> Leaves { get; init; }

    /// <summary>Default sprint length for a line (line → squad → system default).</summary>
    public int SprintLengthFor(string lobId)
    {
        var lob = Lobs.FirstOrDefault(l => l.Id == lobId);
        var squad = lob.Id is null ? default : Squads.FirstOrDefault(s => s.Id == lob.SquadId);
        return Capacity.EffectiveSprintLength(lob.SprintLengthDays, squad.SprintLengthDays, DefaultSprintLength);
    }

    /// <summary>The last n closed sprints of a line, newest last.</summary>
    public IReadOnlyList<VelocityPoint> RecentVelocity(string lobId, int n = 3) =>
        Velocity.TryGetValue(lobId, out var v) ? v.Skip(Math.Max(0, v.Count - n)).ToList() : [];
}

/// <summary>
/// Builds sprint summaries, the timeline schedule and release forecasts from the data of the open sprints
/// (closed sprints use the numbers saved when they closed). The C# twin of the previous version's loadAnalytics.
/// </summary>
public static class AnalyticsEngine
{
    public static AnalyticsResult Compute(AnalyticsInput input)
    {
        var today = input.Today;
        var cal = input.Cal;
        var items = input.Items;
        var lobById = input.Lobs.ToDictionary(l => l.Id);
        var squadById = input.Squads.ToDictionary(s => s.Id);
        var memberById = input.Members.ToDictionary(m => m.Id);
        var itemById = items.GroupBy(i => i.Id).ToDictionary(g => g.Key, g => g.First());
        var baselineByTask = input.Baselines.GroupBy(b => b.WorkItemId).ToDictionary(g => g.Key, g => g.Last());
        string KeyOf(AItem i) => WorkItems.ItemKey(lobById[i.LobId].Key, i.Number);

        var commitmentsBySprint = input.Commitments.GroupBy(c => c.SprintId).ToDictionary(g => g.Key, g => g.ToList());
        var tasksBySprint = items.Where(i => i.Type == "TASK" && i.SprintId != null).GroupBy(i => i.SprintId!).ToDictionary(g => g.Key, g => g.ToList());
        var plansBySprint = input.MemberPlans.GroupBy(p => p.SprintId).ToDictionary(g => g.Key, g => g.ToList());

        // When did each task enter each sprint? (latest history row pointing at that sprint)
        var enteredAt = new Dictionary<string, DateTime>();
        foreach (var h in input.SprintHistory) if (h.NewValue != null) enteredAt[$"{h.WorkItemId}|{h.NewValue}"] = h.ChangedAt;

        var pausesBySprint = input.Pauses.GroupBy(p => p.SprintId).ToDictionary(g => g.Key, g => g.ToList());
        IReadOnlyList<APause> PausesOf(string sprintId) => pausesBySprint.TryGetValue(sprintId, out var l) ? l : [];

        SprintSpan SpanOf(ASprint s) => new(s.Id, s.StartDate, s.EndDate,
            s.Shares.GroupBy(x => x.MemberId).ToDictionary(g => g.Key, g => g.Last().Percent),
            PausesOf(s.Id).Select(p => new PauseSpan(p.StartDate, p.ResumedOn?.AddDays(-1))).ToList());
        var spansBySquad = new Dictionary<string, List<SprintSpan>>();
        var spansByLob = new Dictionary<string, List<SprintSpan>>();
        foreach (var s in input.Sprints)
        {
            var squadId = lobById[s.LobId].SquadId;
            var span = SpanOf(s);
            (spansBySquad.TryGetValue(squadId, out var a) ? a : spansBySquad[squadId] = []).Add(span);
            (spansByLob.TryGetValue(s.LobId, out var b) ? b : spansByLob[s.LobId] = []).Add(span);
        }

        IReadOnlyList<LeaveRange> LeavesOf(string memberId) => memberById.TryGetValue(memberId, out var m) ? m.Leaves : [];
        var poolCache = new Dictionary<string, HourPools>();
        HourPools PoolsOf(string memberId, string squadId, string lobId)
        {
            var key = $"{memberId}|{squadId}|{lobId}";
            if (poolCache.TryGetValue(key, out var hit)) return hit;
            var ms = memberById.TryGetValue(memberId, out var m) ? m.Memberships.FirstOrDefault(x => x.SquadId == squadId) : null;
            var pools = ms is null ? new HourPools(0, 0)
                : PlanningRules.PoolsFor(ms.WeeklyHours,
                    ms.LobAllocations.Where(x => lobById.TryGetValue(x.LobId, out var l) && l.SquadId == squadId)
                        .GroupBy(x => x.LobId).Select(g => new KeyValuePair<string, double>(g.Key, g.Last().WeeklyHours)), lobId);
            poolCache[key] = pools;
            return pools;
        }

        // ---- capacity of each member in each open sprint (the planning sheet's numbers win over the calculation) ----
        var planOf = input.MemberPlans.GroupBy(p => $"{p.SprintId}|{p.MemberId}").ToDictionary(g => g.Key, g => g.Last());
        var calculated = new Dictionary<string, (Dictionary<string, double> ByMember, bool OverAllocated)>();
        foreach (var s in input.Sprints)
        {
            if (s.State == "CLOSED" && s.Id != input.AsClosed) continue; // saved when it closed
            var lob = lobById[s.LobId];
            var squadSpans = spansBySquad.TryGetValue(lob.SquadId, out var ss) ? ss : [];
            var span = squadSpans.First(x => x.Id == s.Id);
            var byMember = new Dictionary<string, double>();
            var over = false;
            foreach (var m in input.Members)
            {
                var ms = m.Memberships.FirstOrDefault(x => x.SquadId == lob.SquadId);
                if (ms is null || !m.Active) continue;
                var c = PlanningRules.SprintMemberCapacity(span, squadSpans, spansByLob.TryGetValue(lob.Id, out var ls) ? ls : [], m.Id, ms.WeeklyHours,
                    PoolsOf(m.Id, lob.SquadId, lob.Id), cal, m.Leaves);
                byMember[m.Id] = c.Hours;
                over |= c.OverAllocated;
            }
            calculated[s.Id] = (byMember, over);
        }
        double EfficiencyOf(string sprintId, string memberId)
        {
            planOf.TryGetValue($"{sprintId}|{memberId}", out var plan);
            var b = calculated.TryGetValue(sprintId, out var c) && c.ByMember.TryGetValue(memberId, out var h) ? h : 0;
            return plan != null && b > 0 ? Math.Min(1, Math.Max(0.05, plan.CapacityHours / b)) : 1;
        }

        // ---- timeline schedule for open tasks in planned and active sprints ----
        var sprintById = input.Sprints.ToDictionary(s => s.Id);
        var openTasks = items.Where(i =>
        {
            if (i.Type != "TASK" || i.Status == "DONE" || i.SprintId is null) return false;
            return sprintById.TryGetValue(i.SprintId, out var sp) && (sp.State != "CLOSED" || sp.Id == input.AsClosed);
        }).ToList();
        var schedulable = openTasks
            .Where(t => sprintById[t.SprintId!].State != "PAUSED")
            .Where(t => t.AssigneeId != null && (t.EstimateHours ?? 0) > 0 && memberById.TryGetValue(t.AssigneeId, out var m) && m.Active)
            .OrderBy(t => sprintById[t.SprintId!].StartDate)
            .ThenBy(t => t.ParentId != null && itemById.TryGetValue(t.ParentId, out var p) ? p.Rank : 0)
            .ThenBy(t => t.Rank)
            .ThenBy(t => t.Number)
            .ToList();
        var orderOf = new Dictionary<string, int>();
        for (var i = 0; i < schedulable.Count; i++) orderOf[schedulable[i].Id] = i;
        var plans = PlanningRules.ScheduleTasks(
            schedulable.Select(t => new ScheduleTask(t.Id, t.AssigneeId!, lobById[t.LobId].SquadId, t.LobId, t.EstimateHours!.Value,
                sprintById[t.SprintId!].StartDate, EfficiencyOf(t.SprintId!, t.AssigneeId!))).ToList(),
            (memberId, squadId, lobId, day) =>
            {
                var pools = PoolsOf(memberId, squadId, lobId);
                var leaves = LeavesOf(memberId);
                return (Capacity.DailyHours(day, pools.LobWeekly, cal, leaves), Capacity.DailyHours(day, pools.SharedWeekly, cal, leaves));
            },
            today);

        var tasks = openTasks.Select(t =>
        {
            var sp = sprintById[t.SprintId!];
            var lob = lobById[t.LobId];
            var squad = squadById[lob.SquadId];
            AItem? story = t.ParentId != null && itemById.TryGetValue(t.ParentId, out var p) ? p : null;
            var hasBase = baselineByTask.TryGetValue(t.Id, out var b);
            var plan = plans.TryGetValue(t.Id, out var pl) ? pl : null;
            var deadline = hasBase ? b.BaselineEnd : sp.EndDate;
            var paused = sp.State == "PAUSED";
            string? issue = paused ? null
                : t.AssigneeId is null ? "unassigned"
                : (t.EstimateHours ?? 0) <= 0 ? "no-estimate"
                : plan is { UnscheduledHours: > 0, End: null } ? "no-availability"
                : null;
            return new TaskView(t.Id, KeyOf(t), t.Title, t.Status, t.Blocked, lob.Id, lob.Name, squad.Id, squad.Name, sp.Id, sp.Name, sp.StartDate, sp.EndDate,
                story?.Id, story is null ? "" : KeyOf(story), story?.Title ?? "", t.AssigneeId,
                t.AssigneeId != null && memberById.TryGetValue(t.AssigneeId, out var am) ? am.Name : null, t.EstimateHours, plan, deadline,
                hasBase ? b.BaselineEnd : null, plan != null && PlanningRules.IsSlipped(plan.End, deadline), issue, paused,
                orderOf.TryGetValue(t.Id, out var o) ? o : int.MaxValue);
        }).ToList();
        var taskView = tasks.ToDictionary(t => t.Id);

        // ---- sprint summaries ----
        var velocity = new Dictionary<string, List<VelocityPoint>>();
        var sprints = new List<SprintView>();
        foreach (var s in input.Sprints)
        {
            var lob = lobById[s.LobId];
            var squad = squadById[lob.SquadId];
            var lengthDays = PlanningRules.DaysBetween(s.StartDate, s.EndDate) + 1;
            var pauses = PausesOf(s.Id).Select(p =>
            {
                // For a pause still open, count the days before today (resuming today would not lose today).
                var lastPausedDay = (p.ResumedOn ?? today).AddDays(-1);
                return new PauseView(p.Id, p.StartDate, p.ResumedOn, p.Reason, p.ExtendedByDays,
                    lastPausedDay >= p.StartDate ? Capacity.WorkingDaysBetween(p.StartDate, lastPausedDay, cal) : 0);
            }).ToList();
            var overrides = s.Shares.GroupBy(x => x.MemberId).ToDictionary(g => g.Key, g => g.Last().Percent);
            SprintView View(SprintSummary sum) => new(s.Id, s.Name, s.Goal, lob.Id, lob.Name, lob.Key, squad.Id, squad.Name, s.StartDate, s.EndDate, lengthDays,
                s.State, s.ReleaseId, s.StartedAt, s.ClosedAt, sum, overrides, pauses);

            var stored = s.State == "CLOSED" && s.Id != input.AsClosed ? SprintSummary.FromJson(s.Result) : null;
            if (stored != null)
            {
                (velocity.TryGetValue(lob.Id, out var vl) ? vl : velocity[lob.Id] = []).Add(new VelocityPoint(s.Id, stored.DoneHours, lengthDays));
                sprints.Add(View(stored));
                continue;
            }

            var closing = s.Id == input.AsClosed;
            var started = s.State != "PLANNED";
            // Paused days do not count as working days of this sprint (burndown ideal line, time elapsed).
            var pausedKeys = PlanningRules.PausedDayKeys(PausesOf(s.Id).Select(p => new PauseSpan(p.StartDate, p.ResumedOn?.AddDays(-1))), s.StartDate, s.EndDate, today);
            var sprintCal = pausedKeys.Count > 0 ? cal with { Holidays = new HashSet<string>(cal.Holidays.Concat(pausedKeys)) } : cal;
            var sprintTasks = tasksBySprint.TryGetValue(s.Id, out var st) ? st : [];
            var committed = new Dictionary<string, double>();
            int committedItems = 0, carriedOverItems = 0;
            foreach (var c in commitmentsBySprint.TryGetValue(s.Id, out var cl) ? cl : [])
            {
                if (!itemById.TryGetValue(c.WorkItemId, out var it)) continue;
                if (it.Type == "TASK") committed[c.WorkItemId] = c.Hours;
                else
                {
                    committedItems += 1;
                    if (c.CarriedOver) carriedOverItems += 1;
                }
            }
            var metrics = PlanningRules.ComputeSprintMetrics(s.StartDate, s.EndDate, started, closing, today, sprintCal,
                sprintTasks.Select(t =>
                {
                    AItem? parent = t.ParentId != null && itemById.TryGetValue(t.ParentId, out var pp) ? pp : null;
                    return new MetricTask(t.Id, t.EstimateHours ?? 0, t.Status == "DONE", t.DoneAt, t.AssigneeId,
                        enteredAt.TryGetValue($"{t.Id}|{s.Id}", out var ea) ? ea : t.CreatedAt, parent?.Type == "BUG", t.Blocked);
                }).ToList(), committed);

            var calc = calculated[s.Id];
            var capacityByMember = new Dictionary<string, double>(calc.ByMember);
            var planDetails = new Dictionary<string, PlanDetail>();
            foreach (var p in plansBySprint.TryGetValue(s.Id, out var pls) ? pls : [])
            {
                capacityByMember[p.MemberId] = p.CapacityHours;
                planDetails[p.MemberId] = new PlanDetail(p.AvailabilityPct, p.InitialHours, p.MeetingsHours, p.VacationHours, p.ExcuseHours, p.OtherHours);
            }
            var totalCapacity = 0.0;
            foreach (var v in capacityByMember.Values) totalCapacity += v;
            var memberIds = new HashSet<string>(capacityByMember.Keys.Concat(metrics.ByMember.Keys));
            var overloaded = 0;
            foreach (var id in memberIds)
            {
                var assigned = metrics.ByMember.TryGetValue(id, out var ml) ? ml.Assigned : 0;
                var cap = capacityByMember.TryGetValue(id, out var cp) ? cp : 0;
                if (assigned > cap + 0.01) overloaded += 1;
            }
            var slipped = sprintTasks.Count(t => taskView.TryGetValue(t.Id, out var tv) && tv.Slipped);
            var health = PlanningRules.SprintHealth(new HealthInput(metrics.CommittedHours, metrics.DoneHours, metrics.RemainingHours,
                PlanningRules.IdealRemainingOn(metrics.Burndown, today, metrics.CommittedHours),
                started ? PlanningRules.ElapsedFraction(s.StartDate, s.EndDate, today, sprintCal) : 0, closing, metrics.ScopeChangePct, overloaded,
                memberIds.Count, sprintTasks.Count(t => t.Status != "DONE" && (t.Blocked || (taskView.TryGetValue(t.Id, out var tv) && tv.Slipped))), metrics.OpenTasks));
            sprints.Add(View(new SprintSummary
            {
                CommittedHours = metrics.CommittedHours, CurrentHours = metrics.CurrentHours, DoneHours = metrics.DoneHours, RemainingHours = metrics.RemainingHours,
                AddedHours = metrics.AddedHours, RemovedHours = metrics.RemovedHours, ScopeChangePct = metrics.ScopeChangePct, ReliabilityPct = metrics.ReliabilityPct,
                BugHours = metrics.BugHours, BugRatioPct = metrics.BugRatioPct, Burndown = metrics.Burndown, ByMember = metrics.ByMember,
                BlockedTasks = metrics.BlockedTasks, OpenTasks = metrics.OpenTasks,
                CapacityByMember = capacityByMember, Plans = planDetails, TotalCapacity = Num.Round2(totalCapacity), OverAllocated = calc.OverAllocated,
                CommittedItems = committedItems, CarriedOverItems = carriedOverItems, OverloadedMembers = overloaded, SlippedTasks = slipped, Health = health,
            }));
        }

        // ---- releases ----
        var releases = input.Releases.Select(r =>
        {
            var lob = lobById[r.LobId];
            var squad = squadById[lob.SquadId];
            var rs = sprints.Where(s => s.ReleaseId == r.Id).ToList();
            var doneHours = 0.0;
            foreach (var s in rs) doneHours += s.Summary.DoneHours;
            var remaining = 0.0;
            foreach (var s in rs.Where(s => s.State != "CLOSED")) remaining += s.Summary.RemainingHours;
            var recent = (velocity.TryGetValue(lob.Id, out var v) ? v : []).TakeLast(3).Select(x => new Velocity(x.DoneHours, x.LengthDays)).ToList();
            DateTime? forecast = r.DeployedDate != null ? null : PlanningRules.ForecastFinish(remaining, recent, today);
            return new ReleaseView(r.Id, r.Name, r.Version, r.Notes, lob.Id, lob.Name, lob.Key, squad.Id, squad.Name, r.TargetDate, r.DeployedDate,
                rs.Select(s => s.Id).ToList(), Num.Round2(doneHours + remaining), Num.Round2(doneHours), Num.Round2(remaining), forecast,
                forecast is null ? null : PlanningRules.DaysBetween(r.TargetDate, forecast.Value), r.Changes);
        }).ToList();

        return new AnalyticsResult
        {
            Today = today,
            Cal = cal,
            DefaultSprintLength = input.DefaultSprintLength,
            Squads = input.Squads,
            Lobs = input.Lobs,
            Members = input.Members.Select(m => new AnalyticsMember(m.Id, m.Name, m.Active, m.Memberships.Select(x => x.SquadId).ToList())).ToList(),
            Sprints = sprints,
            Tasks = tasks,
            Releases = releases,
            Velocity = velocity,
            Leaves = input.Members.ToDictionary(m => m.Id, m => m.Leaves.Select(l => new LeavePeriod(l.StartDate, l.EndDate)).ToList()),
        };
    }
}
