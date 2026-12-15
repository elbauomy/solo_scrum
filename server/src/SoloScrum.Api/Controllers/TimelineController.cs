using Microsoft.AspNetCore.Mvc;
using SoloScrum.Api.Infrastructure;
using SoloScrum.Api.Services;
using SoloScrum.Domain.Common;
using SoloScrum.Domain.Planning;
using SoloScrum.Domain.Security;

namespace SoloScrum.Api.Controllers;

/// <summary>The timeline (hours per member and the task list) and the daily plan.</summary>
[ApiController]
[Route("api")]
public sealed class TimelineController(CurrentUser current, AnalyticsService analytics, TimelineService timeline) : ControllerBase
{
    private static object Common(AnalyticsResult a) => new
    {
        squads = a.Squads.Select(s => new { s.Id, s.Name }),
        lobs = a.Lobs.Select(l => new { l.Id, l.Name, l.Key, l.SquadId }),
        members = a.Members.Where(m => m.Active).Select(m => new { m.Id, m.Name, m.SquadIds }),
        sprints = a.Sprints.Where(s => s.State != "CLOSED").Select(s => new { s.Id, s.Name, s.LobKey, s.LobId, s.SquadId }),
        releases = Permissions.ReleasesEnabled ? a.Releases.Select(r => new { r.Id, r.Name }) : [],
        releasesEnabled = Permissions.ReleasesEnabled,
        today = Dates.ToIso(a.Today),
    };

    /// <summary>The status badge of a task on the timeline.</summary>
    public static (string Tone, string Label) Status(TaskView t)
    {
        if (t.SprintPaused) return ("amber", "Sprint paused");
        if (t.Issue == "unassigned") return ("amber", "Unassigned");
        if (t.Issue == "no-estimate") return ("amber", "Needs estimate");
        if (t.Issue == "no-availability") return ("red", "No availability");
        if (t.Plan?.End is null) return ("slate", "Not scheduled");
        if (t.Slipped) return ("red", $"Slips {PlanningRules.DaysBetween(t.Deadline, t.Plan.End.Value)} day(s)");
        return ("green", "On track");
    }

    [HttpGet("timeline")]
    public async Task<IActionResult> Hours([FromQuery] TimelineQuery f)
    {
        var me = await current.RequireViewAsync("timeline.view");
        var a = await analytics.LoadAsync();
        var zoom = f.Zoom == "week" ? "week" : "day";
        var from = Dates.Param(f.From) ?? (zoom == "week" ? Dates.StartOfWeek(a.Today, 0) : a.Today);
        var maxDays = zoom == "week" ? 26 * 7 : 42;
        var requestedTo = Dates.Param(f.To) ?? from.AddDays(zoom == "week" ? 12 * 7 - 1 : 27);
        var to = (requestedTo - from).TotalDays > maxDays - 1 ? from.AddDays(maxDays - 1) : requestedTo < from ? from.AddDays(27) : requestedTo;

        var (tasks, overloadRows) = Timeline.Filter(a, f.Filters());
        var days = Dates.EachDay(from, to).ToList();
        var columns = new List<(string Key, string Label, string Sub, List<DateTime> Days, bool Working)>();
        if (zoom == "day")
            columns.AddRange(days.Select(d => (Dates.ToIso(d), d.Day.ToString(), Dates.WeekdaysShort[(int)d.DayOfWeek], new List<DateTime> { d }, Capacity.IsWorkingDay(d, a.Cal))));
        else
            foreach (var d in days)
            {
                var ws = Dates.StartOfWeek(d, 0);
                var key = Dates.ToIso(ws);
                if (columns.Count > 0 && columns[^1].Key == key) columns[^1].Days.Add(d);
                else columns.Add((key, Dates.Format(ws)[..6], "week", [d], true));
            }

        var memberRows = tasks.Where(t => t.AssigneeId != null && t.Plan != null).GroupBy(t => t.AssigneeId!)
            .Select(g => (Id: g.Key, Name: g.First().AssigneeName ?? "", Tasks: g.ToList()))
            .OrderBy(r => r.Name, StringComparer.Create(System.Globalization.CultureInfo.InvariantCulture, false))
            .Select(r => new
            {
                id = r.Id, name = r.Name,
                cells = columns.Select(c =>
                {
                    var names = new List<string>();
                    double h = 0;
                    foreach (var t in r.Tasks)
                    {
                        var th = c.Days.Sum(d => t.Plan!.ByDay.GetValueOrDefault(Dates.ToIso(d)));
                        if (th > 0) { h += th; names.Add($"{t.Key} {t.Title} ({Num.JsString(Num.Round2(th))}h)"); }
                    }
                    return new { h = Num.Round2(h), names };
                }),
            }).ToList();

        var edit = me.Permissions.Contains("timeline.act");
        return Ok(new
        {
            common = Common(a),
            zoom, from = Dates.ToIso(from), to = Dates.ToIso(to),
            columns = columns.Select(c => new { c.Key, c.Label, c.Sub, c.Working }),
            memberRows,
            overloadRows,
            tasks = tasks.Select(t =>
            {
                var (tone, label) = Status(t);
                return new
                {
                    t.Id, t.Key, t.Title, t.StoryKey, t.StoryTitle, t.Blocked, t.SprintId, t.SprintName, sprintEnd = Dates.ToIso(t.SprintEnd), t.SquadId, t.AssigneeId, t.Hours,
                    planStart = t.Plan?.Start is { } ps ? Dates.ToIso(ps) : null, planEnd = t.Plan?.End is { } pe ? Dates.ToIso(pe) : null,
                    deadline = Dates.ToIso(t.Deadline), hasBaseline = t.BaselineEnd != null, t.Slipped, problem = t.Slipped || t.Issue != null, tone, label,
                };
            }),
            slippedIds = tasks.Where(t => t.Slipped && t.Plan?.End != null).Select(t => t.Id),
            totalScheduled = tasks.Sum(t => t.Plan?.ByDay.Values.Sum() ?? 0),
            canAct = edit,
        });
    }

    [HttpGet("timeline/daily")]
    public async Task<IActionResult> Daily([FromQuery] TimelineQuery f)
    {
        await current.RequireViewAsync("timeline.view");
        var r = await timeline.LoadDailyPlanAsync(f);
        return Ok(new
        {
            common = Common(r.A),
            from = Dates.ToIso(r.From), n = r.N, dayOptions = TimelineService.DayOptions,
            days = r.Days.Select(d => new { iso = Dates.ToIso(d), label = $"{Dates.WeekdaysShort[(int)d.DayOfWeek]} {Dates.Format(d)[..6]}", full = Dates.Format(d) }),
            weekStart = Dates.ToIso(Dates.StartOfWeek(r.A.Today, 0)),
            rows = r.Rows,
            pausedSprints = r.PausedSprints.Select(s => $"{s.LobKey} {s.Name}"),
        });
    }
}
