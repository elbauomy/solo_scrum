using System.Globalization;

namespace SoloScrum.Domain.Common;

/// <summary>
/// Date-only helpers. Calendar dates are handled as UTC midnight so that time zones never move a day
/// (the same convention as the database columns of type DATE).
/// </summary>
public static class Dates
{
    public static readonly string[] Weekdays = ["Sunday", "Monday", "Tuesday", "Wednesday", "Thursday", "Friday", "Saturday"];
    public static readonly string[] WeekdaysShort = ["Sun", "Mon", "Tue", "Wed", "Thu", "Fri", "Sat"];

    /// <summary>"2026-11-01" → UTC midnight. Throws FormatException on anything else.</summary>
    public static DateTime Parse(string value)
    {
        if (!TryParse(value, out var d)) throw new FormatException($"Invalid date: {value}");
        return d;
    }

    public static bool TryParse(string? value, out DateTime date)
    {
        date = default;
        if (value is null || value.Length != 10) return false;
        if (!DateTime.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var d)) return false;
        date = DateTime.SpecifyKind(d.Date, DateTimeKind.Utc);
        return true;
    }

    /// <summary>A date from a query string, or null when missing or invalid.</summary>
    public static DateTime? Param(string? value) => TryParse(value, out var d) ? d : null;

    public static string ToIso(DateTime d) => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    public static DateTime AddDays(DateTime d, int days) => d.AddDays(days);

    public static DateTime Utc(int year, int month, int day) => new(year, month, day, 0, 0, 0, DateTimeKind.Utc);

    /// <summary>Today as a UTC calendar date.</summary>
    public static DateTime TodayUtc() => DateTime.SpecifyKind(DateTime.UtcNow.Date, DateTimeKind.Utc);

    public static DateTime StartOfWeek(DateTime d, int weekStartsOn = 0)
    {
        var diff = ((int)d.DayOfWeek - weekStartsOn + 7) % 7;
        return d.AddDays(-diff);
    }

    /// <summary>Every date from start to end, both inclusive.</summary>
    public static IEnumerable<DateTime> EachDay(DateTime start, DateTime end)
    {
        for (var d = start; d <= end; d = d.AddDays(1)) yield return d;
    }

    /// <summary>"01 Nov 2026" (as the previous version showed dates)</summary>
    public static string Format(DateTime d) => d.ToString("dd MMM yyyy", CultureInfo.InvariantCulture);

    public static int DaysBetween(DateTime a, DateTime b) => (int)Math.Round((b - a).TotalDays);

    // ---------- Cairo time ----------

    private static readonly TimeZoneInfo CairoZone = FindCairo();

    private static TimeZoneInfo FindCairo()
    {
        foreach (var id in new[] { "Africa/Cairo", "Egypt Standard Time" })
        {
            try { return TimeZoneInfo.FindSystemTimeZoneById(id); } catch (TimeZoneNotFoundException) { } catch (InvalidTimeZoneException) { }
        }
        return TimeZoneInfo.Utc;
    }

    /// <summary>The calendar date in Cairo at that instant, "YYYY-MM-DD".</summary>
    public static string CairoDate(DateTime utcNow) => ToIso(TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utcNow, DateTimeKind.Utc), CairoZone));

    /// <summary>The UTC instant at which a Cairo calendar day starts (handles summer time).</summary>
    public static DateTime CairoDayStart(string day)
    {
        var d = Parse(day);
        var local = DateTime.SpecifyKind(d, DateTimeKind.Unspecified);
        return TimeZoneInfo.ConvertTimeToUtc(local, CairoZone);
    }

    /// <summary>"26 Nov 2026, 12:05" in Cairo time.</summary>
    public static string FormatCairo(DateTime utc)
    {
        var c = TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), CairoZone);
        return c.ToString("dd MMM yyyy, HH:mm", CultureInfo.InvariantCulture);
    }

    /// <summary>"14:05" in Cairo time.</summary>
    public static string FormatCairoTime(DateTime utc) =>
        TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), CairoZone).ToString("HH:mm", CultureInfo.InvariantCulture);
}
