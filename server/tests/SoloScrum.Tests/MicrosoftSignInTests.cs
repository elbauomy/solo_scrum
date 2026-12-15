using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using System.Web;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using SoloScrum.Api.Infrastructure;

namespace SoloScrum.Tests;

/// <summary>"Sign in with Microsoft" against a fake Microsoft: our own signing key and fake token / key endpoints.</summary>
public class MicrosoftSignInTests
{
    private const string Tenant = "tenant-1";
    private const string Client = "client-1";
    private static readonly DateTime Now = DateTime.UtcNow;
    private readonly SessionTokens _tokens = new(new AppConfig { ConnectionString = "x", SessionSecret = "test-secret-that-is-long-enough-for-hmac" });

    private static SsoConfig Cfg() => new(Tenant, Client, "secret", "https://scrum.act.local", $"https://login.test/{Guid.NewGuid():N}");

    private sealed class FakeMicrosoft(Func<HttpRequestMessage, HttpResponseMessage> answer) : HttpMessageHandler
    {
        public List<string> Calls { get; } = [];
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Calls.Add($"{request.Method} {request.RequestUri!.AbsolutePath}");
            return Task.FromResult(answer(request));
        }
    }

    private static string B64(byte[] b) => Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static (RsaSecurityKey Key, string Jwks) NewKey(string kid)
    {
        var rsa = RSA.Create(2048);
        var p = rsa.ExportParameters(false);
        var jwks = new JsonObject { ["keys"] = new JsonArray(new JsonObject { ["kty"] = "RSA", ["use"] = "sig", ["kid"] = kid, ["n"] = B64(p.Modulus!), ["e"] = B64(p.Exponent!) }) };
        return (new RsaSecurityKey(rsa) { KeyId = kid }, jwks.ToJsonString());
    }

    private static string IdToken(SsoConfig cfg, RsaSecurityKey key, Dictionary<string, object> claims, string? issuer = null, string? audience = null, DateTime? expires = null) =>
        new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = issuer ?? $"{cfg.Authority}/{cfg.TenantId}/v2.0",
            Audience = audience ?? cfg.ClientId,
            Claims = claims,
            IssuedAt = (expires ?? Now.AddHours(1)).AddHours(-1),
            NotBefore = (expires ?? Now.AddHours(1)).AddHours(-1),
            Expires = expires ?? Now.AddHours(1),
            SigningCredentials = new SigningCredentials(key, SecurityAlgorithms.RsaSha256),
        });

    /// <summary>Starts a sign-in and returns what the browser brings back: the query and the cookie.</summary>
    private (Func<string, string?> Query, string Cookie, string Nonce, string Verifier) Begin(SsoConfig cfg)
    {
        var (url, cookie) = MicrosoftSignIn.Start(cfg, _tokens, Now);
        var q = HttpUtility.ParseQueryString(new Uri(url).Query);
        var saved = _tokens.ReadSigned(cookie, Now)!;
        return (k => k == "code" ? "the-code" : k == "state" ? q["state"] : null, cookie, saved["nonce"]!.GetValue<string>(), saved["verifier"]!.GetValue<string>());
    }

    private static FakeMicrosoft Microsoft(SsoConfig cfg, Func<string> idToken, Func<string> jwks, HttpStatusCode tokenStatus = HttpStatusCode.OK) => new(req =>
    {
        if (req.RequestUri!.AbsolutePath.EndsWith("/oauth2/v2.0/token"))
            return new HttpResponseMessage(tokenStatus) { Content = new StringContent(new JsonObject { ["id_token"] = idToken() }.ToJsonString()) };
        if (req.RequestUri.AbsolutePath.EndsWith("/discovery/v2.0/keys")) return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(jwks()) };
        return new HttpResponseMessage(HttpStatusCode.NotFound);
    });

    [Fact]
    public void Switched_on_only_when_every_setting_is_there()
    {
        var env = new Dictionary<string, string> { ["MS_ENTRA_TENANT_ID"] = " t ", ["MS_ENTRA_CLIENT_ID"] = "c", ["MS_ENTRA_CLIENT_SECRET"] = "s", ["APP_URL"] = "https://scrum.act.local//" };
        var cfg = MicrosoftSignIn.Config(k => env.GetValueOrDefault(k))!;
        Assert.Equal(("t", "https://scrum.act.local", "https://login.microsoftonline.com"), (cfg.TenantId, cfg.AppUrl, cfg.Authority));
        Assert.Equal("https://scrum.act.local/api/auth/microsoft/callback", MicrosoftSignIn.RedirectUri(cfg));
        foreach (var missing in env.Keys)
            Assert.Null(MicrosoftSignIn.Config(k => k == missing ? "  " : env.GetValueOrDefault(k)));
    }

    [Fact]
    public void Start_sends_the_browser_to_Microsoft_with_PKCE_and_a_signed_cookie()
    {
        var cfg = Cfg();
        var (url, cookie) = MicrosoftSignIn.Start(cfg, _tokens, Now);
        Assert.StartsWith($"{cfg.Authority}/{Tenant}/oauth2/v2.0/authorize?", url);
        var q = HttpUtility.ParseQueryString(new Uri(url).Query);
        Assert.Equal((Client, "code", "query", "openid profile email", "S256", "select_account"), (q["client_id"], q["response_type"], q["response_mode"], q["scope"], q["code_challenge_method"], q["prompt"]));
        Assert.Equal(MicrosoftSignIn.RedirectUri(cfg), q["redirect_uri"]);
        var saved = _tokens.ReadSigned(cookie, Now)!;
        Assert.Equal(q["state"], saved["state"]!.GetValue<string>());
        Assert.Equal(q["nonce"], saved["nonce"]!.GetValue<string>());
        Assert.Equal(q["code_challenge"], B64(SHA256.HashData(Encoding.ASCII.GetBytes(saved["verifier"]!.GetValue<string>()))));
        Assert.Null(_tokens.ReadSigned(cookie, Now.AddMinutes(11))); // the cookie lasts 10 minutes
        Assert.Null(_tokens.ReadSigned(cookie[..^2] + "xx", Now)); // and cannot be changed
    }

    [Fact]
    public async Task Returns_the_verified_email_in_lower_case()
    {
        var cfg = Cfg();
        var (key, jwks) = NewKey("k1");
        var (query, cookie, nonce, verifier) = Begin(cfg);
        string? sentVerifier = null;
        var ms = new FakeMicrosoft(req =>
        {
            if (req.RequestUri!.AbsolutePath.EndsWith("/token"))
            {
                sentVerifier = HttpUtility.ParseQueryString(req.Content!.ReadAsStringAsync().Result)["code_verifier"];
                var t = IdToken(cfg, key, new() { ["nonce"] = nonce, ["tid"] = Tenant, ["preferred_username"] = " Khaled@ACT.com " });
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(new JsonObject { ["id_token"] = t }.ToJsonString()) };
            }
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(jwks) };
        });
        var email = await MicrosoftSignIn.FinishAsync(cfg, query, cookie, _tokens, new HttpClient(ms), Now);
        Assert.Equal("khaled@act.com", email);
        Assert.Equal(verifier, sentVerifier);
    }

    [Fact]
    public async Task Cancelled_and_expired_answers()
    {
        var cfg = Cfg();
        var (query, cookie, _, _) = Begin(cfg);
        var none = new HttpClient(new FakeMicrosoft(_ => throw new InvalidOperationException("Microsoft must not be called")));
        async Task<string> Code(Func<string, string?> q, string? c, DateTime at) =>
            (await Assert.ThrowsAsync<SsoException>(() => MicrosoftSignIn.FinishAsync(cfg, q, c, _tokens, none, at))).Code;
        Assert.Equal("cancelled", await Code(k => k == "error" ? "access_denied" : null, cookie, Now));
        Assert.Equal("expired", await Code(query, null, Now)); // opened in another browser
        Assert.Equal("expired", await Code(k => k == "state" ? "other" : query(k), cookie, Now)); // not the answer to this sign-in
        Assert.Equal("expired", await Code(query, cookie, Now.AddMinutes(11))); // took too long
        Assert.Equal("expired", await Code(k => k == "code" ? null : query(k), cookie, Now));
    }

    [Fact]
    public async Task Refuses_tokens_that_do_not_check_out()
    {
        var (key, jwks) = NewKey("k1");
        var (otherKey, _) = NewKey("k1");
        async Task<string> Try(Func<SsoConfig, string, string> token, HttpStatusCode status = HttpStatusCode.OK)
        {
            var cfg = Cfg();
            var (query, cookie, nonce, _) = Begin(cfg);
            var ms = Microsoft(cfg, () => token(cfg, nonce), () => jwks, status);
            return (await Assert.ThrowsAsync<SsoException>(() => MicrosoftSignIn.FinishAsync(cfg, query, cookie, _tokens, new HttpClient(ms), Now))).Code;
        }
        Dictionary<string, object> Good(string nonce) => new() { ["nonce"] = nonce, ["tid"] = Tenant, ["email"] = "a@act.com" };
        Assert.Equal("failed", await Try((c, n) => IdToken(c, key, Good(n)), HttpStatusCode.BadRequest)); // the code was refused
        Assert.Equal("failed", await Try((c, n) => IdToken(c, otherKey, Good(n)))); // signed by someone else
        Assert.Equal("failed", await Try((c, n) => IdToken(c, key, Good(n), audience: "another-app")));
        Assert.Equal("failed", await Try((c, n) => IdToken(c, key, Good(n), issuer: "https://evil.example/v2.0")));
        Assert.Equal("failed", await Try((c, n) => IdToken(c, key, Good(n), expires: Now.AddHours(-1))));
        Assert.Equal("failed", await Try((c, n) => IdToken(c, key, new() { ["nonce"] = "replayed", ["tid"] = Tenant, ["email"] = "a@act.com" })));
        Assert.Equal("failed", await Try((c, n) => IdToken(c, key, new() { ["nonce"] = n, ["tid"] = "another-tenant", ["email"] = "a@act.com" })));
        Assert.Equal("no-email", await Try((c, n) => IdToken(c, key, new() { ["nonce"] = n, ["tid"] = Tenant, ["name"] = "No Email" })));
    }

    [Fact]
    public async Task Fetches_Microsofts_keys_again_after_a_key_change()
    {
        var cfg = Cfg();
        var (oldKey, oldJwks) = NewKey("old");
        var (newKey, newJwks) = NewKey("new");
        var current = oldJwks;
        // First sign-in caches the old key list.
        var (q1, c1, n1, _) = Begin(cfg);
        Assert.Equal("a@act.com", await MicrosoftSignIn.FinishAsync(cfg, q1, c1, _tokens,
            new HttpClient(Microsoft(cfg, () => IdToken(cfg, oldKey, new() { ["nonce"] = n1, ["email"] = "a@act.com" }), () => current)), Now));
        // Microsoft now signs with a new key: the cached list does not have it, so it is fetched again.
        current = newJwks;
        var (q2, c2, n2, _) = Begin(cfg);
        var ms = Microsoft(cfg, () => IdToken(cfg, newKey, new() { ["nonce"] = n2, ["email"] = "b@act.com" }), () => current);
        Assert.Equal("b@act.com", await MicrosoftSignIn.FinishAsync(cfg, q2, c2, _tokens, new HttpClient(ms), Now));
        Assert.Equal(1, ms.Calls.Count(c => c.EndsWith("/keys"))); // the old list came from the cache; one fetch for the new key
    }
}
