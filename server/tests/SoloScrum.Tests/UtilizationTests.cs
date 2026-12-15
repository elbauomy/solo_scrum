using SoloScrum.Domain.Common;
using SoloScrum.Domain.Planning;
using SoloScrum.Domain.Utilization;
using static SoloScrum.Domain.Utilization.UtilizationRules;

namespace SoloScrum.Tests;

public class UtilizationTests
{
    // Sunday to Thursday, like ACT; 22 Nov 2026 (a Sunday) is a public holiday for the tests.
    private static readonly WorkCalendar Cal = new([0, 1, 2, 3, 4], new HashSet<string> { "2026-11-22" });
    private static DateTime D(string s) => Dates.Parse(s);

    [Fact]
    public void Counts_weekends_holidays_and_working_days()
    {
        var m = Month("2026-11", Cal)!;
        Assert.Equal(30, m.MonthlyDays);
        Assert.Equal(8, m.DaysOff);
        Assert.Equal(1, m.Holidays);
        Assert.Equal(21, m.WorkingDays);
        Assert.Equal("2026-11-01", m.WorkingDates[0]);
        Assert.DoesNotContain("2026-11-22", m.WorkingDates);
        Assert.Equal(D("2026-11-01"), m.Start);
        Assert.Equal(D("2026-12-01"), m.End);
    }

    [Fact]
    public void Matches_the_reference_workbook_for_September_2026()
    {
        var m = Month("2026-09", new([0, 1, 2, 3, 4], new HashSet<string>()))!;
        Assert.Equal((30, 8, 0, 22), (m.MonthlyDays, m.DaysOff, m.Holidays, m.WorkingDays));
    }

    [Fact]
    public void Weekend_holiday_not_counted_twice_february_and_bad_input()
    {
        var m = Month("2026-11", new([0, 1, 2, 3, 4], new HashSet<string> { "2026-11-06" }))!; // a Friday
        Assert.Equal((8, 0, 22), (m.DaysOff, m.Holidays, m.WorkingDays));
        Assert.Equal(29, Month("2028-02", Cal)!.MonthlyDays);
        foreach (var bad in new[] { "2026-13", "2026-1", "nov", "", "1999-01", null }) Assert.Null(Month(bad, Cal));
    }

    [Fact]
    public void Only_working_days_can_be_recorded()
    {
        Assert.True(CanRecord(D("2026-11-23"), Cal));
        Assert.False(CanRecord(D("2026-11-27"), Cal));
        Assert.False(CanRecord(D("2026-11-22"), Cal));
    }

    private static readonly HashSet<string> Known = ["sonata", "actpro"];

    [Fact]
    public void Selections_round_trip_and_drop_repeats()
    {
        var values = new[] { SelectionValue(new("sonata", "RND")), SelectionValue(new(null, "LEAVE")), "p:sonata:RND" };
        Assert.Equal("p:sonata:RND", values[0]);
        Assert.Equal([new Selection("sonata", "RND"), new Selection(null, "LEAVE")], ParseSelections(values, Known)!);
        Assert.Empty(ParseSelections([], Known)!);
    }

    [Theory]
    [InlineData("p:other:RND")]
    [InlineData("p:sonata:LEAVE")]
    [InlineData("m:RND")]
    [InlineData("m:HOLIDAY")]
    [InlineData("x")]
    [InlineData("p:sonata")]
    public void Refuses_unknown_products_kinds_and_shapes(string bad) => Assert.Null(ParseSelections([bad], Known));

    [Fact]
    public void Splits_a_day_equally()
    {
        Assert.Equal(1, ShareOfDay(1));
        Assert.Equal(0.5, ShareOfDay(2));
        Assert.Equal(1.0 / 3, ShareOfDay(3), 10);
        Assert.Equal(0, ShareOfDay(0));
    }

    [Fact]
    public void Month_summary_adds_up_days_with_equal_splits_totals_and_unutilized()
    {
        UtilEntry E(string m, string d, string? p, string k) => new(m, D(d), p, k);
        var entries = new[]
        {
            E("ahmed", "2026-11-01", "sonata", "RND"),
            E("ahmed", "2026-11-02", "sonata", "RND"), E("ahmed", "2026-11-02", "actpro", "SUPPORT"),
            E("ahmed", "2026-11-03", "sonata", "ADDON"), E("ahmed", "2026-11-03", "actpro", "SUPPORT"), E("ahmed", "2026-11-03", null, "TRAINING"),
            E("sara", "2026-11-01", null, "LEAVE"),
            E("ghost", "2026-11-01", "sonata", "RND"),
        };
        var s = SummarizeMonth(["ahmed", "sara", "omar"], entries, 21);
        var (ahmed, sara, omar) = (s.Rows[0], s.Rows[1], s.Rows[2]);
        Assert.Equal(1.5, ahmed.Days[CellKey("sonata", "RND")]);
        Assert.Equal(0.83, ahmed.Days[CellKey("actpro", "SUPPORT")]);
        Assert.Equal(0.33, ahmed.Days[CellKey("sonata", "ADDON")]);
        Assert.Equal(0.33, ahmed.Days[CellKey(null, "TRAINING")]);
        Assert.Equal((3, 18), (ahmed.Utilized, ahmed.Unutilized));
        Assert.Equal(1, sara.Days[CellKey(null, "LEAVE")]);
        Assert.Equal((1, 20), (sara.Utilized, sara.Unutilized));
        Assert.Equal((0, 21, 0), (omar.Utilized, omar.Unutilized, omar.Days.Count));
        Assert.Equal(1.5, s.Totals[CellKey("sonata", "RND")]);
        Assert.Equal(4, s.TotalUtilized);
        Assert.Equal(59, s.TotalUnutilized);
    }

    [Fact]
    public void Never_negative_unutilized()
    {
        var entries = Enumerable.Range(1, 3).Select(i => new UtilEntry("a", D($"2026-11-0{i}"), "p", "RND"));
        Assert.Equal(0, SummarizeMonth(["a"], entries, 2).Rows[0].Unutilized);
    }

    [Fact]
    public void Sheet_order_by_team_no_team_last_then_name()
    {
        var list = new List<(string Team, string Name)> { ("", "Omar"), ("QC", "Sara"), ("Back-End", "Hend"), ("Back-End", "Ahmed") };
        list.Sort((a, b) => ByTeamThenName(a.Team, a.Name, b.Team, b.Name));
        Assert.Equal(["Ahmed", "Hend", "Sara", "Omar"], list.Select(x => x.Name));
    }
}
