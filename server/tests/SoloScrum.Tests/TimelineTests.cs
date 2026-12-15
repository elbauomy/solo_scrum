using SoloScrum.Domain.Common;
using SoloScrum.Domain.Planning;
using static SoloScrum.Domain.Planning.Timeline;

namespace SoloScrum.Tests;

public class TimelineTests
{
    private static DateTime D(string s) => Dates.Parse(s);
    private static readonly WorkCalendar Cal = new([0, 1, 2, 3, 4], new HashSet<string> { "2026-11-05" }); // Sun-Thu, holiday on Thursday 5th

    private static TaskView Task(string id, int order, Dictionary<string, double> byDay, string storyId = "st1", string storyKey = "SON-1", string storyTitle = "Story one",
        string status = "NEW", bool blocked = false)
    {
        var plan = new TaskPlan { Start = D("2026-11-02"), End = D("2026-11-03") };
        foreach (var (k, v) in byDay) plan.ByDay[k] = v;
        return new TaskView(id, $"SON-{id}", $"Task {id}", status, blocked, "l", "L", "s", "S", "sp", "Sprint 1", D("2026-11-01"), D("2026-11-12"), storyId, storyKey, storyTitle,
            "m1", "Anna", 10, plan, D("2026-11-12"), null, false, null, false, order);
    }

    private static readonly List<DateTime> Days = new[] { "2026-11-01", "2026-11-02", "2026-11-03", "2026-11-05", "2026-11-06" }.Select(D).ToList();
    private static readonly List<(string, string)> Members = [("m1", "Anna"), ("m2", "Ben")];
    private static readonly Dictionary<string, List<LeavePeriod>> NoLeave = new();

    private static readonly List<TaskView> Tasks =
    [
        Task("a", 0, new() { ["2026-11-02"] = 6, ["2026-11-03"] = 4 }),
        Task("b", 1, new() { ["2026-11-03"] = 2 }, "st2", "SON-2", "Story two", "IN_PROGRESS", true),
        Task("c", 2, new() { ["2026-11-03"] = 1.5 }), // same story as a
    ];
    private static readonly List<DoneTask> Done = [new("z", "SON-9", "Finished one", "m1", new DateTime(2026, 11, 2, 9, 0, 0, DateTimeKind.Utc), 3, "st1", "SON-1", "Story one", "Sprint 1")];

    [Fact]
    public void Lists_stories_and_tasks_per_day_grouped_and_in_order()
    {
        var plan = BuildDailyPlan(Tasks, Done, Days, Cal, NoLeave, Members);
        Assert.Equal(["Anna"], plan.Select(p => p.Name)); // Ben has no work
        var tue = plan[0].Days.First(c => c.Iso == "2026-11-03");
        Assert.Equal(["SON-1:SON-a,SON-c", "SON-2:SON-b"], tue.Stories.Select(s => $"{s.StoryKey}:{string.Join(",", s.Items.Select(i => i.Key))}"));
        Assert.Equal(7.5, tue.Hours);
        Assert.Equal(5.5, tue.Stories[0].Hours);
    }

    [Fact]
    public void Shows_finished_work_without_counting_it_as_planned()
    {
        var mon = BuildDailyPlan(Tasks, Done, Days, Cal, NoLeave, Members)[0].Days.First(c => c.Iso == "2026-11-02");
        Assert.Equal(["SON-9:True", "SON-a:False"], mon.Stories[0].Items.Select(i => $"{i.Key}:{i.Done}"));
        Assert.Equal(6, mon.Hours);
    }

    [Fact]
    public void Carries_status_and_blocked()
    {
        var item = BuildDailyPlan(Tasks, Done, Days, Cal, NoLeave, Members)[0].Days.First(c => c.Iso == "2026-11-03").Stories[1].Items[0];
        Assert.Equal(("IN_PROGRESS", true, 2.0, (double?)10), (item.Status, item.Blocked, item.Hours, item.TotalHours));
    }

    [Fact]
    public void Marks_weekends_holidays_and_leave()
    {
        Assert.Equal("weekend", OffReason(D("2026-11-06"), Cal)); // Friday
        Assert.Equal("holiday", OffReason(D("2026-11-05"), Cal));
        Assert.Equal("leave", OffReason(D("2026-11-03"), Cal, [new LeavePeriod(D("2026-11-03"), D("2026-11-03"))]));
        Assert.Null(OffReason(D("2026-11-02"), Cal));
        var withLeave = BuildDailyPlan(Tasks, [], Days, Cal, new Dictionary<string, List<LeavePeriod>> { ["m1"] = [new(D("2026-11-03"), D("2026-11-03"))] }, Members);
        Assert.Equal("leave", withLeave[0].Days.First(c => c.Iso == "2026-11-03").Off);
    }

    [Fact]
    public void Can_include_members_with_no_work()
    {
        var all = BuildDailyPlan(Tasks, [], Days, Cal, NoLeave, Members, ["m2"]);
        Assert.Equal(["Anna", "Ben"], all.Select(p => p.Name));
        Assert.Equal(0, all[1].TaskCount);
    }

    [Fact]
    public void Drops_weekend_and_holiday_columns() =>
        Assert.Equal(["2026-11-01", "2026-11-02", "2026-11-03"], WorkingColumns(Days, Cal).Select(Dates.ToIso));
}
