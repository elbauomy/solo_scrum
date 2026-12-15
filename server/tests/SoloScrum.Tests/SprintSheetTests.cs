using SoloScrum.Domain.Planning;
using static SoloScrum.Domain.Planning.SprintSheet;

namespace SoloScrum.Tests;

public class SprintSheetTests
{
    // A small sheet in the same layout as the Sonata planning sheet (names are made up).
    private static string[][] Sheet(string? title = null, bool extraNada = false)
    {
        string[][] g =
        [
            ["", title ?? "Sonata - Release 6 - Sprint 62", "From", "11/1/2026", "To", "11/12/2026", "10 Days"],
            ["", "Team Member", "Dev (1)\nAnna", "Dev (2)\nBen", "QC (1)\nCara", "", "", "Branch"],
            [" ", "", "100%", "100%", "50%"],
            ["Remaining Buffer", "", "58", "35", "24"],
            ["Initial buffer hours", "", "70", "70", "35"],
            ["Meetings", "(-) Sprint planning", "3", "3", "3"],
            ["", "(-) Retrospective", "1", "1", "1"],
            ["", "(-) Standups", "1.00", "1.00", "1.00"],
            ["", "(-) Sprint review", "2", "2", "2"],
            ["Special Leaves", "(-) Vacations (days)", "0", "2", "0"],
            ["", "(-) Excuses (hours)", "0", "0", "1"],
            ["Sprint Done Definition Tasks", "Update localization files", "0", "0", "0"],
            ["", "Integration Testing", "0", "0", "0"],
            ["Special Tasks", "Scrum master tasks", "0", "0", "0"],
            ["", "Awareness", "0", "0", "0"],
            ["Final Buffer", "", "63.00", "49.00", "27.00"],
            ["Final Score", "Total Points", "#REF!", "#REF!", "#REF!"],
            ["1", "Support"],
            ["Dev Team Tasks", "UI Task  "],
            ["", "Back End Task"],
            ["2", "Login page", "", "", "", "", "", "Auth-branch"],
            ["Dev Team Tasks", "UI Task  ", "4", "", ""],
            ["", "Back End Task", "", "6", ""],
            ["", "Test Execution", "", "", "3"],
            ["User story Done definition Tasks", "Code review", "1", "", ""],
            ["3", "Payments"],
            ["", "Back End Task", "", "8", ""],
            ["4", ""],
            ["", "UI Task"],
        ];
        if (extraNada) g[1] = ["", "Team Member", "Dev (3)\nNada", "QC (2)\nNada", "", "", "", ""];
        return g;
    }

    private static readonly List<PlanLob> Lobs = [new("lobS", "Sonata", "SON", "sq1", "Alpha")];

    private static PlanContext Ctx(List<PlanMember>? members = null, List<PlanRelease>? releases = null, List<PlanSprint>? sprints = null, List<PlanItem>? items = null, int calendarDays = 10, string? lobOverrideId = null) => new()
    {
        Lobs = Lobs,
        LobOverrideId = lobOverrideId,
        Members = members ?? [new("m1", "Anna", "Dev (1)", true, ["sq1"]), new("m2", "Ben", "Dev (2)", true, [])],
        Releases = releases ?? [new("rel6", "lobS", "Release 6")],
        Sprints = sprints ?? [],
        Items = items ?? [],
        WorkingDaysPerWeek = 5,
        CalendarDays = calendarDays,
    };

    private static PlanItem Item(string id, string type, string title, string status, string? sprintId, string? parentId, string? assigneeId, double? hours, double rank) =>
        new(id, type, title, status, sprintId, parentId, assigneeId, hours, rank);

    // ---------------- csv and dates

    [Fact]
    public void Csv_reads_quoted_fields_with_line_breaks()
    {
        var g = ParseCsv("a,\"b\nc\",d\r\n\"e \"\"q\"\"\",,f\n");
        Assert.Equal(2, g.Length);
        Assert.Equal(["a", "b\nc", "d"], g[0]);
        Assert.Equal(["e \"q\"", "", "f"], g[1]);
    }

    [Fact]
    public void Dates_month_first_and_day_first_above_twelve()
    {
        Assert.Equal(["2026-11-01", "2026-01-11"], DateCandidates("11/1/2026"));
        Assert.Equal(["2026-12-25"], DateCandidates("25/12/2026"));
        Assert.Equal(["2026-11-05"], DateCandidates("2026-11-05"));
        Assert.Equal(["2026-11-05"], DateCandidates("5 Nov 2026"));
        Assert.Empty(DateCandidates("nonsense"));
    }

    [Fact]
    public void Picks_the_range_that_fits_the_days()
    {
        Assert.Equal(new DateRange("2026-11-01", "2026-11-12"), PickDateRange("11/1/2026", "11/12/2026", 10));
        Assert.Equal(new DateRange("2026-12-25", "2027-01-05"), PickDateRange("25/12/2026", "5/1/2027", null));
        Assert.Null(PickDateRange("12/11/2026", "1/11/2026", null)); // To is before From in every reading
        Assert.Null(PickDateRange("x", "y", null));
    }

    [Fact]
    public void Splits_member_headers()
    {
        Assert.Equal(("Dev (1)", "Anna"), SplitMemberHeader("Dev (1)\nAnna"));
        Assert.Equal(("", "Dina"), SplitMemberHeader("Dina"));
        Assert.Equal(("QC (3)", "Cara"), SplitMemberHeader("QC (3) Cara"));
    }

    // ---------------- parsing

    [Fact]
    public void Reads_title_dates_and_days()
    {
        var p = Parse(Sheet());
        Assert.Empty(p.Errors);
        Assert.Equal("Sprint 62", p.SprintName);
        Assert.Equal("Sonata", p.LobText);
        Assert.Equal("Release 6", p.ReleaseText);
        Assert.Equal("2026-11-01", p.From);
        Assert.Equal("2026-11-12", p.To);
        Assert.Equal(10, p.Days);
    }

    [Fact]
    public void Reads_members_and_capacity()
    {
        var p = Parse(Sheet());
        Assert.Equal(["Anna|Dev (1)", "Ben|Dev (2)", "Cara|QC (1)"], p.Members.Select(m => $"{m.Name}|{m.Role}"));
        var a = p.Capacity[2];
        Assert.Equal((100, 70, 7, 0, 63.0), (a.AvailabilityPct, a.InitialHours, a.MeetingsHours, a.VacationDays, a.SheetFinal!.Value));
        Assert.Equal((2, 49.0), (p.Capacity[3].VacationDays, p.Capacity[3].SheetFinal!.Value));
        var c = p.Capacity[4];
        Assert.Equal((50, 35, 1, 27.0), (c.AvailabilityPct, c.InitialHours, c.ExcuseHours, c.SheetFinal!.Value));
    }

    [Fact]
    public void Reads_stories_tasks_and_extra_columns()
    {
        var p = Parse(Sheet());
        Assert.Equal(["Support", "Login page", "Payments", ""], p.Stories.Select(s => s.Title));
        var login = p.Stories[1];
        Assert.Equal(new Dictionary<string, string> { ["Branch"] = "Auth-branch" }, login.Attributes);
        Assert.Equal(["UI Task|2|4", "Back End Task|3|6", "Test Execution|4|3", "Code review|2|1"], login.Tasks.Select(t => $"{t.TaskType}|{t.Col}|{t.Hours}"));
    }

    [Fact]
    public void Reports_a_sheet_that_is_not_a_planning_sheet() => Assert.NotEmpty(Parse([["a", "b"]]).Errors);

    [Fact]
    public void Warns_about_text_in_an_hours_cell()
    {
        var g = Sheet();
        g[21][2] = "x";
        Assert.Contains("not a number of hours", string.Join(" ", Parse(g).Warnings));
    }

    // ---------------- planning

    [Fact]
    public void Plans_a_new_sprint_with_new_and_existing_members()
    {
        var plan = Plan(Parse(Sheet()), Ctx());
        Assert.Empty(plan.Errors);
        var ops = plan.Ops!;
        Assert.Equal(new SprintOp(null, "Sprint 62", "2026-11-01", "2026-11-12", "rel6"), ops.Sprint);
        Assert.Equal([new NewMemberOp("Cara", "QC (1)")], ops.NewMembers);
        // Ben exists but is not in the squad: added with 70h / 10 days x 5 days per week
        Assert.Equal([new MembershipOp(Ref.Existing("m2"), 35), new MembershipOp(Ref.New(0), 17.5)], ops.Memberships);
        Assert.Equal([63.0, 49, 27], ops.Plans.Select(x => x.CapacityHours));
        Assert.Equal(14, ops.Plans[1].VacationHours);
        Assert.Equal([new NewStoryOp("Login page", "Branch: Auth-branch"), new NewStoryOp("Payments", "")], ops.NewStories);
        Assert.Equal(5, ops.NewTasks.Count);
        Assert.Equal(["Support"], plan.Preview!.Skipped);
        Assert.Equal(new PreviewTotals(2, 2, 5, 5, 0, 22, 1, 1), plan.Preview.Totals);
        var anna = plan.Preview.Members[0];
        Assert.Equal(("matched", 63.0, 5.0, 58.0), (anna.Status, anna.Capacity, anna.Assigned, anna.Remaining));
        Assert.Equal("added-to-squad", plan.Preview.Members[1].Status);
        Assert.Equal("new", plan.Preview.Members[2].Status);
    }

    [Fact]
    public void Reuses_existing_stories_and_tasks_and_updates_changed_hours()
    {
        var items = new List<PlanItem>
        {
            Item("s2", "STORY", "payments ", "NEW", null, null, null, null, 1),
            Item("t1", "TASK", "Back End Task", "NEW", null, "s2", "m2", 5, 1),
        };
        var ops = Plan(Parse(Sheet()), Ctx(items: items)).Ops!;
        Assert.Equal(["Login page"], ops.NewStories.Select(s => s.Title));
        Assert.Equal(["s2"], ops.MoveStories);
        Assert.Equal([new UpdateTaskOp("t1", 8, 5)], ops.UpdateTasks);
        Assert.Equal(4, ops.NewTasks.Count);
    }

    [Fact]
    public void Leaves_unchanged_tasks_alone_and_skips_done_stories()
    {
        var sprints = new List<PlanSprint> { new("sp", "lobS", "Sprint 62", "PLANNED", null) };
        var items = new List<PlanItem>
        {
            Item("s2", "STORY", "Payments", "NEW", "sp", null, null, null, 1),
            Item("t1", "TASK", "Back End Task", "NEW", "sp", "s2", "m2", 8, 1),
            Item("s1", "STORY", "Login page", "DONE", null, null, null, null, 2),
        };
        var plan = Plan(Parse(Sheet()), Ctx(sprints: sprints, items: items));
        Assert.Equal("sp", plan.Ops!.Sprint.ExistingId);
        Assert.Empty(plan.Ops.MoveStories);
        Assert.Empty(plan.Ops.UpdateTasks);
        Assert.Empty(plan.Ops.NewTasks);
        Assert.Contains("already exists and is Done", string.Join(" ", plan.Warnings));
    }

    [Fact]
    public void Refuses_a_closed_sprint()
    {
        var plan = Plan(Parse(Sheet()), Ctx(sprints: [new("sp", "lobS", "Sprint 62", "CLOSED", null)]));
        Assert.Null(plan.Ops);
        Assert.Contains("already closed", string.Join(" ", plan.Errors));
    }

    [Fact]
    public void Needs_a_line_of_business_that_can_be_found()
    {
        Assert.Contains("Choose one in the form", string.Join(" ", Plan(Parse(Sheet("Unknown - Release 1 - Sprint 5")), Ctx()).Errors));
        Assert.Empty(Plan(Parse(Sheet("Unknown - Release 1 - Sprint 5")), Ctx(lobOverrideId: "lobS")).Errors);
        Assert.Equal("lobS", ResolveLob(Parse(Sheet()), Lobs, null).Lob?.Id);
    }

    [Fact]
    public void Warns_when_release_or_working_days_do_not_match()
    {
        var plan = Plan(Parse(Sheet()), Ctx(releases: [], calendarDays: 9));
        var w = string.Join(" ", plan.Warnings);
        Assert.Contains("Release \"Release 6\" was not found", w);
        Assert.Matches("Settings .* give 9 working days", w);
        Assert.Null(plan.Ops!.Sprint.ReleaseId);
    }

    [Fact]
    public void Tells_two_members_with_the_same_name_apart_by_role()
    {
        var members = new List<PlanMember> { new("n1", "Nada", "Dev (3)", true, ["sq1"]), new("n2", "Nada", "QC (2)", true, ["sq1"]) };
        var g = Sheet(extraNada: true);
        var ok = Plan(Parse(g), Ctx(members: members));
        Assert.Empty(ok.Errors);
        Assert.Equal(["matched", "matched"], ok.Preview!.Members.Select(m => m.Status));
        Assert.Equal(["n1", "n2"], ok.Ops!.Plans.Select(p => p.Member.ExistingId));
        // same role twice: cannot tell them apart
        var same = Plan(Parse(g), Ctx(members: members.Select(m => m with { Role = "Dev" }).ToList()));
        Assert.Contains("More than one member is named \"Nada\"", string.Join(" ", same.Errors));
    }

    [Fact]
    public void Warns_when_a_member_is_over_capacity()
    {
        var g = Sheet();
        g[22][3] = "60";
        Assert.Contains("Ben is assigned 68h but has only 49h", string.Join(" ", Plan(Parse(g), Ctx()).Warnings));
    }
}
