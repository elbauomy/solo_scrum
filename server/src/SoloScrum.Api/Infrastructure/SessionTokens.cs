using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace SoloScrum.Api.Infrastructure;

/// <summary>
/// The sign-in cookie ("act_session") and the last-activity cookie ("act_seen"): HS256-signed tokens with
/// SESSION_SECRET, the same format as the previous version, so signed-in users stay signed in across the switch.
/// The session token only says WHO is signed in (user id + session version); permissions are read from the database
/// on every request, so a role change applies at once.
/// </summary>
public sealed class SessionTokens(AppConfig config)
{
    public const string SessionCookie = "act_session";
    public const string ActivityCookie = "act_seen";
    public static readonly TimeSpan MaxAge = TimeSpan.FromDays(30);

    private readonly byte[] _key = Encoding.UTF8.GetBytes(config.SessionSecret);

    public string CreateSession(string userId, int version, DateTime now) =>
        Sign(new JsonObject { ["uid"] = userId, ["v"] = version, ["iat"] = Unix(now), ["exp"] = Unix(now + MaxAge) });

    public (string UserId, int Version)? ReadSession(string? token, DateTime now)
    {
        var p = Verify(token, now);
        if (p?["uid"] is not JsonValue uidV || !uidV.TryGetValue<string>(out var uid) || string.IsNullOrEmpty(uid)) return null;
        if (p["v"] is not JsonValue vV || !vV.TryGetValue<double>(out var v)) return null;
        return (uid, (int)v);
    }

    public string CreateActivity(string userId, DateTime at, DateTime now) =>
        Sign(new JsonObject { ["uid"] = userId, ["la"] = Unix(at), ["exp"] = Unix(now + MaxAge) });

    public (string UserId, DateTime At)? ReadActivity(string? token, DateTime now)
    {
        var p = Verify(token, now);
        if (p?["uid"] is not JsonValue uidV || !uidV.TryGetValue<string>(out var uid)) return null;
        if (p["la"] is not JsonValue laV || !laV.TryGetValue<double>(out var la)) return null;
        return (uid, DateTime.UnixEpoch.AddSeconds(la));
    }

    /// <summary>A short-lived signed value (for example the Microsoft sign-in state), checked with <see cref="ReadSigned"/>.</summary>
    public string CreateSigned(JsonObject payload, DateTime now, TimeSpan lifetime)
    {
        payload["iat"] = Unix(now);
        payload["exp"] = Unix(now + lifetime);
        return Sign(payload);
    }

    public JsonObject? ReadSigned(string? token, DateTime now) => Verify(token, now);

    private static long Unix(DateTime d) => (long)Math.Floor((d - DateTime.UnixEpoch).TotalSeconds);

    private string Sign(JsonObject payload)
    {
        var header = B64(Encoding.UTF8.GetBytes("{\"alg\":\"HS256\"}"));
        var body = B64(Encoding.UTF8.GetBytes(payload.ToJsonString()));
        var sig = B64(HMACSHA256.HashData(_key, Encoding.ASCII.GetBytes($"{header}.{body}")));
        return $"{header}.{body}.{sig}";
    }

    private JsonObject? Verify(string? token, DateTime now)
    {
        if (string.IsNullOrEmpty(token)) return null;
        var parts = token.Split('.');
        if (parts.Length != 3) return null;
        try
        {
            var head = JsonNode.Parse(FromB64(parts[0])) as JsonObject;
            if (head?["alg"]?.GetValue<string>() != "HS256") return null;
            var expected = HMACSHA256.HashData(_key, Encoding.ASCII.GetBytes($"{parts[0]}.{parts[1]}"));
            if (!CryptographicOperations.FixedTimeEquals(expected, FromB64(parts[2]))) return null;
            var payload = JsonNode.Parse(FromB64(parts[1])) as JsonObject;
            if (payload?["exp"] is JsonValue e && e.TryGetValue<double>(out var exp) && DateTime.UnixEpoch.AddSeconds(exp) <= now) return null;
            return payload;
        }
        catch (Exception ex) when (ex is FormatException or JsonException or InvalidOperationException)
        {
            return null;
        }
    }

    private static string B64(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static byte[] FromB64(string s)
    {
        s = s.Replace('-', '+').Replace('_', '/');
        return Convert.FromBase64String(s.PadRight(s.Length + (4 - s.Length % 4) % 4, '='));
    }

    public static CookieOptions CookieOptions(HttpRequest request) => new()
    {
        HttpOnly = true,
        Secure = request.IsHttps,
        SameSite = SameSiteMode.Lax,
        Path = "/",
        MaxAge = MaxAge,
    };
}
