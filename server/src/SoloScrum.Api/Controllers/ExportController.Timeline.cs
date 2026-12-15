using Microsoft.AspNetCore.Mvc;
using SoloScrum.Api.Services;
using SoloScrum.Domain.Common;
using SoloScrum.Domain.Planning;

namespace SoloScrum.Api.Controllers;

public sealed partial class ExportController
{
    [HttpGet("timeline")]
    public async Task<IActionResult> TimelineExport([FromQuery] TimelineQuery f)
    {
        await current.RequireViewAsync("timeline.view");
        var a = await services.GetRequiredService<AnalyticsService>().LoadAsync();
        var (tasks, _) = Timeline.Filter(a, f.Filters());
        var rows = tasks.Select(t =>
        {
            var issue = t.Issue is { } i ? ReplaceFirst(i, "-", " ") : null;
            return R(("task", t.Key), ("title", t.Title), ("story", t.StoryKey.Length > 0 ? $"{t.StoryKey} {t.StoryTitle}" : ""), ("sprint", t.SprintName), ("assignee", t.AssigneeName ?? ""),
                ("hours", t.Hours), ("start", t.Plan?.Start is { } s ? Dates.ToIso(s) : ""), ("end", t.Plan?.End is { } e ? Dates.ToIso(e) : ""), ("deadline", Dates.ToIso(t.Deadline)),
                ("status", issue ?? (t.Slipped ? "slipped" : t.Plan?.End != null ? "on track" : "not scheduled")));
        }).ToList();
        return File(Excel.Build([new Sheet("Timeline",
        [
            new("task", "Task"), new("title", "Title"), new("story", "Story / bug"), new("sprint", "Sprint"), new("assignee", "Assignee"), new("hours", "Hours", true),
            new("start", "Planned start"), new("end", "Planned end"), new("deadline", "Deadline"), new("status", "Status"),
        ], rows, "Planned dates from each member's availability. A task slips when it ends after its deadline (the sprint end or the accepted baseline).")]), "timeline");
    }

    private static string ReplaceFirst(string s, string a, string b)
    {
        var i = s.IndexOf(a, StringComparison.Ordinal);
        return i < 0 ? s : s[..i] + b + s[(i + a.Length)..];
    }

    [HttpGet("daily-plan")]
    public async Task<IActionResult> DailyPlanExport([FromQuery] TimelineQuery f)
    {
        await current.RequireViewAsync("timeline.view");
        var r = await services.GetRequiredService<TimelineService>().LoadDailyPlanAsync(f);
        var rows = r.Rows.SelectMany(m => m.Days.SelectMany(c => c.Stories.SelectMany(st => st.Items.Select(i => R(
            ("date", c.Iso), ("day", Dates.Weekdays[(int)Dates.Parse(c.Iso).DayOfWeek]), ("member", m.Name), ("story", st.StoryKey.Length > 0 ? $"{st.StoryKey} {st.StoryTitle}" : ""),
            ("task", $"{i.Key} {i.Title}"), ("hours", i.Done ? null : i.Hours), ("total", i.TotalHours),
            ("status", i.Done ? "finished that day" : i.Status == "IN_PROGRESS" ? "in progress" : "planned"), ("blocked", i.Blocked ? "yes" : ""), ("sprint", i.SprintName)))))).ToList();
        return File(Excel.Build([new Sheet("Daily plan",
        [
            new("date", "Date"), new("day", "Day"), new("member", "Member"), new("story", "User story"), new("task", "Task"), new("hours", "Hours that day", true),
            new("total", "Task estimate h", true), new("status", "Status"), new("blocked", "Blocked"), new("sprint", "Sprint"),
        ], rows, "What each team member works on each day, planned from task hours and availability.")]), "daily-plan");
    }
}
