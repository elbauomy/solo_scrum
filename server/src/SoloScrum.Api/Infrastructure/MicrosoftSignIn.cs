using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace SoloScrum.Api.Infrastructure;

/// <summary>The settings IT provides after registering the app in ACT's Microsoft Entra ID.</summary>
public sealed record SsoConfig(string TenantId, string ClientId, string ClientSecret, string AppUrl, string Authority);

/// <summary>Why a Microsoft sign-in did not complete; the code is shown on the sign-in page as a message.</summary>
public sealed class SsoException(string code) : Exception(code)
{
    public string Code { get; } = code;
}

/// <summary>
/// "Sign in with Microsoft" (Microsoft Entra ID, OpenID Connect, authorization code flow with PKCE).
/// Switched on only when IT has registered the app and these settings exist:
/// MS_ENTRA_TENANT_ID, MS_ENTRA_CLIENT_ID, MS_ENTRA_CLIENT_SECRET and APP_URL (the public address, for the redirect address).
/// MS_ENTRA_AUTHORITY exists only for tests (defaults to https://login.microsoftonline.com).
/// </summary>
public static class MicrosoftSignIn
{
    public const string Cookie = "act_sso";
    public const string CookiePath = "/api/auth/microsoft";
    public static readonly TimeSpan CookieLifetime = TimeSpan.FromMinutes(10);
    private const string Scope = "openid profile email";

    public static SsoConfig? Config(Func<string, string?> env)
    {
        string? Get(string k) => env(k)?.Trim() is { Length: > 0 } v ? v : null;
        var tenant = Get("MS_ENTRA_TENANT_ID");
        var client = Get("MS_ENTRA_CLIENT_ID");
        var secret = Get("MS_ENTRA_CLIENT_SECRET");
        var appUrl = Get("APP_URL")?.TrimEnd('/');
        if (tenant is null || client is null || secret is null || string.IsNullOrEmpty(appUrl)) return null;
        return new SsoConfig(tenant, client, secret, appUrl, (Get("MS_ENTRA_AUTHORITY") ?? "https://login.microsoftonline.com").TrimEnd('/'));
    }

    public static SsoConfig? Config(HttpContext ctx) => Config(ctx.RequestServices.GetRequiredService<AppConfig>().Env);

    public static bool Enabled(HttpContext ctx) => Config(ctx) != null;

    public static string RedirectUri(SsoConfig c) => $"{c.AppUrl}/api/auth/microsoft/callback";

    private static string B64Url(byte[] b) => Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    private static string Random(int bytes) => B64Url(RandomNumberGenerator.GetBytes(bytes));
    private static string Form(IEnumerable<KeyValuePair<string, string>> values) =>
        string.Join("&", values.Select(kv => $"{Uri.EscapeDataString(kv.Key)}={Uri.EscapeDataString(kv.Value)}"));

    /// <summary>The address to send the browser to, and a short-lived signed cookie that ties the answer to this browser.</summary>
    public static (string Url, string Cookie) Start(SsoConfig cfg, SessionTokens tokens, DateTime now)
    {
        var state = Random(24);
        var nonce = Random(24);
        var verifier = Random(48);
        var challenge = B64Url(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));
        var query = Form(new Dictionary<string, string>
        {
            ["client_id"] = cfg.ClientId, ["response_type"] = "code", ["redirect_uri"] = RedirectUri(cfg), ["response_mode"] = "query",
            ["scope"] = Scope, ["state"] = state, ["nonce"] = nonce, ["code_challenge"] = challenge, ["code_challenge_method"] = "S256",
            ["prompt"] = "select_account",
        });
        var cookie = tokens.CreateSigned(new JsonObject { ["state"] = state, ["nonce"] = nonce, ["verifier"] = verifier }, now, CookieLifetime);
        return ($"{cfg.Authority}/{Uri.EscapeDataString(cfg.TenantId)}/oauth2/v2.0/authorize?{query}", cookie);
    }

    private static readonly ConcurrentDictionary<string, (JsonWebKeySet Keys, DateTime At)> Jwks = new();

    private static async Task<JsonWebKeySet?> KeysAsync(HttpClient http, string url, bool refresh)
    {
        if (!refresh && Jwks.TryGetValue(url, out var hit) && DateTime.UtcNow - hit.At < TimeSpan.FromHours(12)) return hit.Keys;
        try
        {
            var json = await http.GetStringAsync(url);
            var keys = new JsonWebKeySet(json);
            Jwks[url] = (keys, DateTime.UtcNow);
            return keys;
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or ArgumentException or System.Text.Json.JsonException)
        {
            return null;
        }
    }

    /// <summary>Checks the answer from Microsoft and returns the verified e-mail of the person who signed in (lower case).</summary>
    public static async Task<string> FinishAsync(SsoConfig cfg, Func<string, string?> query, string? cookieValue, SessionTokens tokens, HttpClient http, DateTime now)
    {
        if (!string.IsNullOrEmpty(query("error"))) throw new SsoException("cancelled");
        var code = query("code");
        var state = query("state");
        if (string.IsNullOrEmpty(code) || string.IsNullOrEmpty(state) || string.IsNullOrEmpty(cookieValue)) throw new SsoException("expired");
        var saved = tokens.ReadSigned(cookieValue, now) ?? throw new SsoException("expired");
        string? Saved(string k) => saved[k] is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;
        if (Saved("state") != state || Saved("verifier") is not { } verifier || Saved("nonce") is not { } nonce) throw new SsoException("expired");

        var tenantPath = $"{cfg.Authority}/{Uri.EscapeDataString(cfg.TenantId)}";
        string? idToken;
        try
        {
            using var content = new StringContent(Form(new Dictionary<string, string>
            {
                ["client_id"] = cfg.ClientId, ["client_secret"] = cfg.ClientSecret, ["grant_type"] = "authorization_code", ["code"] = code,
                ["redirect_uri"] = RedirectUri(cfg), ["code_verifier"] = verifier, ["scope"] = Scope,
            }), Encoding.UTF8, "application/x-www-form-urlencoded");
            using var res = await http.PostAsync($"{tenantPath}/oauth2/v2.0/token", content);
            if (!res.IsSuccessStatusCode) throw new SsoException("failed");
            idToken = (JsonNode.Parse(await res.Content.ReadAsStringAsync()) as JsonObject)?["id_token"]?.GetValue<string>();
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException or InvalidOperationException)
        {
            throw new SsoException("failed");
        }
        if (string.IsNullOrEmpty(idToken)) throw new SsoException("failed");

        var jwksUrl = $"{tenantPath}/discovery/v2.0/keys";
        var handler = new JsonWebTokenHandler();
        TokenValidationResult? result = null;
        foreach (var refresh in new[] { false, true })
        {
            var keys = await KeysAsync(http, jwksUrl, refresh);
            if (keys is null) continue;
            result = await handler.ValidateTokenAsync(idToken, new TokenValidationParameters
            {
                ValidIssuer = $"{cfg.Authority}/{cfg.TenantId}/v2.0",
                ValidAudience = cfg.ClientId,
                IssuerSigningKeys = keys.GetSigningKeys(),
                ValidAlgorithms = [SecurityAlgorithms.RsaSha256],
                ValidateLifetime = true,
                LifetimeValidator = (nb, exp, _, _) => (nb is null || nb.Value <= now.AddMinutes(5)) && (exp is null || exp.Value > now.AddMinutes(-5)),
            });
            // A key Microsoft has just rolled over is not in the cached list yet: fetch the list again once.
            if (result.IsValid || result.Exception is not SecurityTokenSignatureKeyNotFoundException) break;
        }
        if (result is not { IsValid: true }) throw new SsoException("failed");
        string? Claim(string k) => result.Claims.TryGetValue(k, out var v) ? v as string : null;
        if (Claim("nonce") != nonce) throw new SsoException("failed");
        if (Claim("tid") is { } tid && tid != cfg.TenantId) throw new SsoException("failed");
        var email = new[] { Claim("email"), Claim("preferred_username"), Claim("upn") }.FirstOrDefault(v => v != null && v.Contains('@'));
        if (email is null) throw new SsoException("no-email");
        return email.Trim().ToLowerInvariant();
    }
}
