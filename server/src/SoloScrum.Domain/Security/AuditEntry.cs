using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using SoloScrum.Domain.Common;

namespace SoloScrum.Domain.Security;

/// <summary>Audit log rules (BR-57): action codes, secret scrubbing, filters in Cairo time.</summary>
public static partial class AuditEntry
{
    public static readonly IReadOnlyDictionary<string, string> Actions = new Dictionary<string, string>
    {
        ["SIGN_IN_SUCCESS"] = "Signed in",
        ["SIGN_IN_FAILED"] = "Sign-in failed",
        ["ACCOUNT_LOCKED"] = "Account locked",
        ["ACCOUNT_UNLOCKED"] = "Account unlocked",
        ["SIGN_OUT"] = "Signed out",
        ["SESSION_EXPIRED"] = "Session ended (idle)",
        ["PASSWORD_CHANGED"] = "Password changed",
        ["PASSWORD_RESET"] = "Temporary password set",
        ["USER_CREATED"] = "User created",
        ["USER_UPDATED"] = "User updated",
        ["USER_DISABLED"] = "User disabled",
        ["USER_ENABLED"] = "User enabled",
        ["USER_DELETED"] = "User deleted",
        ["ROLE_CREATED"] = "Role created",
        ["ROLE_UPDATED"] = "Role updated",
        ["ROLE_DELETED"] = "Role deleted",
        ["ROLE_PERMISSIONS_CHANGED"] = "Role permissions changed",
        ["SETTINGS_CHANGED"] = "Settings changed",
        ["BACKUP_DOWNLOADED"] = "Full backup downloaded",
        ["WORK_ITEMS_IMPORTED"] = "Work items imported",
        ["PLANNING_SHEET_IMPORTED"] = "Planning sheet imported",
        ["BULK_DELETE"] = "Bulk delete",
        ["STANDUP_FILLED_FROM_TEAMS"] = "Standup filled from Teams",
        ["TEAMS_FETCH_FAILED"] = "Teams fetch failed",
        ["AUDIT_LOG_EXPORTED"] = "Audit log exported",
    };

    public sealed record Input(
        string Action,
        string? UserId = null,
        string? UserName = null,
        string? TypedUsername = null,
        string? RecordType = null,
        string? RecordId = null,
        string? RecordName = null,
        object? Details = null,
        string? Ip = null);

    public sealed record Row(string? UserId, string? UserName, string? TypedUsername, string Action, string? RecordType, string? RecordId, string? RecordName, string? Details, string? Ip);

    public const string Redacted = "[removed]";

    [GeneratedRegex("pass(word)?|hash|token|secret|cookie|session|credential|authorization|api[_-]?key", RegexOptions.IgnoreCase)]
    private static partial Regex SecretKey();

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>Removes every value whose key looks like a secret, at any depth. Never throws.</summary>
    public static JsonNode? Scrub(JsonNode? node, int depth = 0)
    {
        if (depth > 8 || node is null) return null;
        switch (node)
        {
            case JsonObject o:
                var outObj = new JsonObject();
                foreach (var (k, v) in o) outObj[k] = SecretKey().IsMatch(k) ? JsonValue.Create(Redacted) : Scrub(v?.DeepClone(), depth + 1);
                return outObj;
            case JsonArray a:
                var outArr = new JsonArray();
                foreach (var v in a) outArr.Add(Scrub(v?.DeepClone(), depth + 1));
                return outArr;
            default:
                return node.DeepClone();
        }
    }

    private static string? Cut(string? v, int n) => v is null ? null : v.Length <= n ? v : v[..n];

    /// <summary>The row to store for one action.</summary>
    public static Row Build(Input input)
    {
        if (!Actions.ContainsKey(input.Action)) throw new ArgumentException($"Unknown audit action: {input.Action}");
        string? details = null;
        if (input.Details is not null)
        {
            var node = input.Details as JsonNode ?? JsonSerializer.SerializeToNode(input.Details, Json);
            details = Scrub(node)?.ToJsonString();
            if (details is { Length: > 100_000 }) details = "{\"note\":\"Details were too long to keep.\"}";
        }
        return new Row(input.UserId, Cut(input.UserName, 200), Cut(input.TypedUsername, 100), input.Action,
            Cut(input.RecordType, 50), Cut(input.RecordId, 100), Cut(input.RecordName, 300), details, Cut(input.Ip, 100));
    }

    /// <summary>The first address in X-Forwarded-For, else X-Real-IP.</summary>
    public static string? ClientIp(Func<string, string?> get)
    {
        var fwd = get("x-forwarded-for");
        if (!string.IsNullOrEmpty(fwd)) return fwd.Split(',')[0].Trim() is { Length: > 0 } f ? f : null;
        var real = get("x-real-ip")?.Trim();
        return string.IsNullOrEmpty(real) ? null : real;
    }

    /// <summary>Only the fields that changed, as { before, after }; null when nothing changed.</summary>
    public static object? ChangedFields(IReadOnlyDictionary<string, object?> before, IReadOnlyDictionary<string, object?> after)
    {
        var b = new Dictionary<string, object?>();
        var a = new Dictionary<string, object?>();
        foreach (var (key, y) in after)
        {
            before.TryGetValue(key, out var x);
            if (JsonSerializer.Serialize(x, Json) != JsonSerializer.Serialize(y, Json))
            {
                b[key] = x;
                a[key] = y;
            }
        }
        return a.Count > 0 ? new { before = b, after = a } : null;
    }

    // ---------- reading ----------

    public const int PageSize = 50;

    public sealed record Query(string From, string To, int Page, DateTime Start, DateTime End, string? UserId, string? Action);

    /// <summary>The page's filters as a date range (default: the last 7 days in Cairo time) plus user and action.</summary>
    public static Query BuildQuery(string? from, string? to, string? user, string? action, string? page, DateTime utcNow)
    {
        var today = Dates.CairoDate(utcNow);
        var toDay = to is not null && Dates.TryParse(to, out _) ? to : today;
        var defaultFrom = Dates.CairoDate(Dates.CairoDayStart(toDay).AddDays(-6).AddHours(12));
        var fromDay = from is not null && Dates.TryParse(from, out _) ? from : defaultFrom;
        var start = Dates.CairoDayStart(fromDay);
        var end = Dates.CairoDayStart(Dates.CairoDate(Dates.CairoDayStart(toDay).AddHours(36)));
        var act = action is not null && Actions.ContainsKey(action) ? action : null;
        var usr = user is { Length: > 0 and <= 100 } ? user : null;
        var p = int.TryParse(page, out var n) ? Math.Clamp(n, 1, 100_000) : 1;
        return new Query(fromDay, toDay, p, start, end, usr, act);
    }
}
