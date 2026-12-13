using SoloScrum.Domain.Common;

namespace SoloScrum.Domain.Planning;

/// <summary>Working days (0 = Sunday … 6 = Saturday) and public holidays ("YYYY-MM-DD").</summary>
public sealed record WorkCalendar(IReadOnlyList<int> WorkingDays, IReadOnlySet<string> Holidays);

public sealed record LeaveRange(DateTime StartDate, DateTime EndDate);

/// <summary>Pure capacity calculations.</summary>
public static class Capacity
{
    public static bool IsWorkingDay(DateTime d, WorkCalendar cal) =>
        cal.WorkingDays.Contains((int)d.DayOfWeek) && !cal.Holidays.Contains(Dates.ToIso(d));

    public static bool IsOnLeave(DateTime d, IEnumerable<LeaveRange> leaves) => leaves.Any(l => l.StartDate <= d && d <= l.EndDate);

    /// <summary>Hours a member gives a squad on one day.</summary>
    public static double DailyHours(DateTime d, double weeklyHours, WorkCalendar cal, IEnumerable<LeaveRange> leaves)
    {
        if (cal.WorkingDays.Count == 0) return 0;
        if (!IsWorkingDay(d, cal) || IsOnLeave(d, leaves)) return 0;
        return weeklyHours / cal.WorkingDays.Count;
    }

    /// <summary>Hours a member gives a squad between two dates (inclusive).</summary>
    public static double Between(DateTime start, DateTime end, double weeklyHours, WorkCalendar cal, IReadOnlyList<LeaveRange> leaves) =>
        Num.Round2(Dates.EachDay(start, end).Sum(d => DailyHours(d, weeklyHours, cal, leaves)));

    /// <summary>Number of working days (ignoring personal leave) between two dates (inclusive).</summary>
    public static int WorkingDaysBetween(DateTime start, DateTime end, WorkCalendar cal) => Dates.EachDay(start, end).Count(d => IsWorkingDay(d, cal));

    /// <summary>LOB value → squad value → system default.</summary>
    public static int EffectiveSprintLength(int? lobDays, int? squadDays, int defaultDays) => lobDays ?? squadDays ?? defaultDays;

    /// <summary>The date that is n working days after `from` (n = 0 returns `from`). Gives up after about two years.</summary>
    public static DateTime AddWorkingDays(DateTime from, int n, WorkCalendar cal)
    {
        var d = from;
        var left = n;
        for (var guard = 0; left > 0 && guard < 800; guard++)
        {
            d = d.AddDays(1);
            if (IsWorkingDay(d, cal)) left -= 1;
        }
        return d;
    }
}
