using System.Globalization;
using SoloScrum.Domain.Common;

namespace SoloScrum.Domain.Planning;

/// <summary>Timeline filters and the daily plan (who works on what each day). Pure logic.</summary>
public static class Timeline
{
    public sealed record Filters(string? Squad = null, string? Lob = null, string? Member = null, string? Sprint = null, string? Release = null, string? Only = null);

    public sealed record OverloadRow(string SprintName, string SprintId, string MemberId, string Name, double Assigned, double Capacity);

    private static bool Has(string? s) => !string.IsNullOrEmpty(s);

    /// <summary>Tasks and overloaded members that match the timeline filters (shared by the page and the Excel export).</summary>
    public static (List<TaskView> Tasks, List<OverloadRow> OverloadRows) Filter(AnalyticsResult a, Filters f)
    {
        var memberName = a.Members.ToDictionary(m => m.Id, m => m.Name);
        var sprintRelease = a.Sprints.ToDictionary(s => s.Id, s => s.ReleaseId);
        var overloaded = new HashSet<string>();
        var overloadRows = new List<OverloadRow>();
        foreach (var s in a.Sprints)
        {
            if (s.State == "CLOSED") continue;
            if ((Has(f.Squad) && s.SquadId != f.Squad) || (Has(f.Lob) && s.LobId != f.Lob) || (Has(f.Sprint) && s.Id != f.Sprint)) continue;
            foreach (var (mid, v) in s.Summary.ByMember)
            {
                var capacity = s.Summary.CapacityByMember.GetValueOrDefault(mid);
                if (v.Assigned > capacity + 0.01)
                {
                    overloaded.Add($"{s.Id}|{mid}");
                    overloadRows.Add(new OverloadRow(s.Name, s.Id, mid, memberName.GetValueOrDefault(mid, "Removed member"), v.Assigned, capacity));
                }
            }
        }
        var compare = CultureInfo.InvariantCulture.CompareInfo;
        var tasks = a.Tasks
            .Where(t => (!Has(f.Squad) || t.SquadId == f.Squad) && (!Has(f.Lob) || t.LobId == f.Lob) && (!Has(f.Sprint) || t.SprintId == f.Sprint))
            .Where(t => !Has(f.Member) || t.AssigneeId == f.Member)
            .Where(t => !Has(f.Release) || sprintRelease.GetValueOrDefault(t.SprintId) == f.Release)
            .Where(t => f.Only switch
            {
                "slipped" => t.Slipped || t.Issue != null,
                "overloaded" => t.AssigneeId != null && overloaded.Contains($"{t.SprintId}|{t.AssigneeId}"),
                _ => true,
            })
            .OrderBy(t => t.AssigneeName ?? "~", Comparer<string>.Create((x, y) => compare.Compare(x, y, CompareOptions.None)))
            .ThenBy(t => t.Plan?.Start ?? DateTime.MaxValue)
            .ToList();
        return (tasks, overloadRows);
    }

    // ------------------------------------------------------------------ daily plan

    public sealed record DoneTask(string Id, string Key, string Title, string AssigneeId, DateTime DoneAt, double? Hours, string? StoryId, string StoryKey, string StoryTitle, string SprintName);

    /// <summary>One task on one day. Hours = planned that day (or the task's hours when it was finished that day).</summary>
    public sealed record DayItem(string Id, string Key, string Title, double Hours, double? TotalHours, string Status, bool Blocked, bool Done, string SprintName);

    public sealed class DayStory
    {
        public string? StoryId { get; init; }
        public string StoryKey { get; init; } = "";
        public string StoryTitle { get; init; } = "";
        public List<DayItem> Items { get; } = [];
        public double Hours { get; set; }
    }

    /// <summary>Off = why the member is not working that day: weekend, holiday or leave.</summary>
    public sealed record DayCell(string Iso, List<DayStory> Stories, double Hours, string? Off);

    public sealed record MemberDays(string MemberId, string Name, List<DayCell> Days, double Hours, int TaskCount);

    public static string? OffReason(DateTime day, WorkCalendar cal, IEnumerable<LeavePeriod>? leaves = null)
    {
        if (!cal.WorkingDays.Contains((int)day.DayOfWeek)) return "weekend";
        if (cal.Holidays.Contains(Dates.ToIso(day))) return "holiday";
        if (leaves != null && leaves.Any(l => l.Start <= day && day <= l.End)) return "leave";
        return null;
    }

    /// <summary>
    /// Group the planned tasks (and the tasks finished that day) by member, day and user story.
    /// Members without any work in the range are left out unless they are in includeMembers.
    /// </summary>
    public static List<MemberDays> BuildDailyPlan(IReadOnlyList<TaskView> tasks, IReadOnlyList<DoneTask> doneTasks, IReadOnlyList<DateTime> days, WorkCalendar cal,
        IReadOnlyDictionary<string, List<LeavePeriod>> leaves, IReadOnlyList<(string Id, string Name)> members, IReadOnlyCollection<string>? includeMembers = null)
    {
        var keys = days.Select(Dates.ToIso).ToList();
        var rows = new List<MemberDays>();
        foreach (var m in members)
        {
            var mine = tasks.Where(t => t.AssigneeId == m.Id && t.Plan != null).OrderBy(t => t.Order).ToList();
            var finished = doneTasks.Where(t => t.AssigneeId == m.Id).ToList();
            var cells = new List<DayCell>();
            for (var i = 0; i < days.Count; i++)
            {
                var iso = keys[i];
                var groups = new List<DayStory>();
                void Add(string? storyId, string storyKey, string storyTitle, DayItem item)
                {
                    var g = groups.FirstOrDefault(x => x.StoryId == storyId);
                    if (g is null) groups.Add(g = new DayStory { StoryId = storyId, StoryKey = storyKey, StoryTitle = storyTitle });
                    g.Items.Add(item);
                    if (!item.Done) g.Hours = Num.Round2(g.Hours + item.Hours);
                }
                foreach (var t in finished.Where(x => Dates.ToIso(x.DoneAt) == iso))
                    Add(t.StoryId, t.StoryKey, t.StoryTitle, new DayItem(t.Id, t.Key, t.Title, t.Hours ?? 0, t.Hours, "DONE", false, true, t.SprintName));
                foreach (var t in mine)
                {
                    var h = t.Plan!.ByDay.GetValueOrDefault(iso);
                    if (h <= 0) continue;
                    Add(t.StoryId, t.StoryKey, t.StoryTitle, new DayItem(t.Id, t.Key, t.Title, Num.Round2(h), t.Hours, t.Status, t.Blocked, false, t.SprintName));
                }
                cells.Add(new DayCell(iso, groups, Num.Round2(groups.Sum(g => g.Hours)), OffReason(days[i], cal, leaves.GetValueOrDefault(m.Id))));
            }
            var taskCount = cells.SelectMany(c => c.Stories.SelectMany(s => s.Items.Select(x => x.Id))).Distinct().Count();
            if (taskCount == 0 && (includeMembers is null || !includeMembers.Contains(m.Id))) continue;
            rows.Add(new MemberDays(m.Id, m.Name, cells, Num.Round2(cells.Sum(c => c.Hours)), taskCount));
        }
        return rows;
    }

    /// <summary>Days of the range that are working days for the whole calendar (weekends and holidays dropped).</summary>
    public static List<DateTime> WorkingColumns(IEnumerable<DateTime> days, WorkCalendar cal) => days.Where(d => Capacity.IsWorkingDay(d, cal)).ToList();
}
