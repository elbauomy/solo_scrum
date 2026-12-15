using System.Globalization;
using System.Text.Json;
using SoloScrum.Domain.Common;

namespace SoloScrum.Api.Infrastructure;

/// <summary>
/// Input checks with the same messages as the previous version's forms. Each throws UserException (shown on the form).
/// Values arrive as JSON; numbers may come as numbers or as text typed in a box.
/// </summary>
public static class Check
{
    public static string Name(string? value, string label = "Name", int max = 100)
    {
        var v = (value ?? "").Trim();
        if (v.Length == 0) throw new UserException($"{label} is required");
        if (v.Length > max) throw new UserException($"{label} is too long");
        return v;
    }

    public static string Text(string? value, int max = 1000, string message = "Text is too long")
    {
        var v = (value ?? "").Trim();
        if (v.Length > max) throw new UserException(message);
        return v;
    }

    public static DateTime Date(string? value, string message = "Please pick a valid date")
    {
        if (!Dates.TryParse(value, out var d)) throw new UserException(message);
        return d;
    }

    public static DateTime? OptionalDate(string? value, string message = "Please pick a valid date") =>
        string.IsNullOrWhiteSpace(value) ? null : Date(value, message);

    /// <summary>A number from a JSON value (number or text); null when empty.</summary>
    public static double? NumberOrNull(JsonElement? value, string notNumber)
    {
        if (value is null || value.Value.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined) return null;
        var e = value.Value;
        if (e.ValueKind == JsonValueKind.Number) return e.GetDouble();
        if (e.ValueKind == JsonValueKind.String)
        {
            var s = e.GetString()!.Trim();
            if (s.Length == 0) return null;
            if (double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) && double.IsFinite(d)) return d;
        }
        throw new UserException(notNumber);
    }

    public static double Number(JsonElement? value, string notNumber, double? min = null, string? minMessage = null, double? max = null, string? maxMessage = null)
    {
        var n = NumberOrNull(value, notNumber) ?? throw new UserException(notNumber);
        if (min is { } lo && n < lo) throw new UserException(minMessage ?? notNumber);
        if (max is { } hi && n > hi) throw new UserException(maxMessage ?? notNumber);
        return n;
    }

    public static int WholeNumber(JsonElement? value, string notNumber, string notWhole, int? min = null, string? minMessage = null, int? max = null, string? maxMessage = null)
    {
        var n = Number(value, notNumber);
        if (n != Math.Floor(n)) throw new UserException(notWhole);
        if (min is { } lo && n < lo) throw new UserException(minMessage ?? notNumber);
        if (max is { } hi && n > hi) throw new UserException(maxMessage ?? notNumber);
        return (int)n;
    }

    /// <summary>Hours per week (0–168).</summary>
    public static double WeeklyHours(JsonElement? value, string? prefix = null)
    {
        string P(string m) => prefix is null ? m : $"{prefix}: {m}.";
        return Number(value, P("Hours per week must be a number"), 0, P("Hours per week cannot be negative"), 168, P("Hours per week cannot exceed 168"));
    }
}
