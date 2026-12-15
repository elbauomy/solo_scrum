using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SoloScrum.Api.Infrastructure;
using SoloScrum.Api.Services;
using SoloScrum.Data;
using SoloScrum.Domain.Security;

namespace SoloScrum.Api.Controllers;

/// <summary>"Sign in with Microsoft": the browser is sent to Microsoft and comes back to the callback.</summary>
[ApiController]
[Route("api/auth/microsoft")]
public sealed class MicrosoftAuthController(SoloScrumDbContext db, SessionTokens tokens, AuditService audit, IHttpClientFactory httpFactory) : ControllerBase
{
    private CookieOptions SsoCookie() => new()
    {
        HttpOnly = true, Secure = Request.IsHttps, SameSite = SameSiteMode.Lax, Path = MicrosoftSignIn.CookiePath, MaxAge = MicrosoftSignIn.CookieLifetime,
    };

    [HttpGet("start")]
    public IActionResult Start()
    {
        var cfg = MicrosoftSignIn.Config(HttpContext);
        if (cfg is null) return Redirect("/login?sso=off");
        var (url, cookie) = MicrosoftSignIn.Start(cfg, tokens, DateTime.UtcNow);
        Response.Cookies.Append(MicrosoftSignIn.Cookie, cookie, SsoCookie());
        return Redirect(url);
    }

    [HttpGet("callback")]
    public async Task<IActionResult> Callback()
    {
        var cfg = MicrosoftSignIn.Config(HttpContext);
        IActionResult Back(string code)
        {
            Response.Cookies.Delete(MicrosoftSignIn.Cookie, new CookieOptions { Path = MicrosoftSignIn.CookiePath });
            return Redirect($"{cfg?.AppUrl ?? ""}/login?sso={code}");
        }
        if (cfg is null) return Back("off");
        var now = DateTime.UtcNow;
        string email;
        try
        {
            using var http = httpFactory.CreateClient("microsoft");
            email = await MicrosoftSignIn.FinishAsync(cfg, k => Request.Query[k].FirstOrDefault(), Request.Cookies[MicrosoftSignIn.Cookie], tokens, http, now);
        }
        catch (SsoException e)
        {
            if (e.Code != "cancelled") await audit.RecordAsync(new AuditEntry.Input("SIGN_IN_FAILED", Details: new { method = "microsoft", reason = e.Code }));
            return Back(e.Code);
        }
        var user = await db.User.FirstOrDefaultAsync(u => u.Email == email);
        if (user is null || !user.Active)
        {
            await audit.RecordAsync(new AuditEntry.Input("SIGN_IN_FAILED", TypedUsername: email, RecordType: user != null ? "User" : null, RecordId: user?.Id, RecordName: user?.DisplayName,
                Details: new { method = "microsoft", reason = user != null ? "account disabled" : "no user with this email" }));
            return Back("no-account");
        }
        // Someone given a temporary password who signs in with Microsoft does not need it: it is removed, so nobody else can use it.
        user.LastLoginAt = now;
        if (user.MustChangePassword)
        {
            user.PasswordHash = null;
            user.MustChangePassword = false;
            user.SessionVersion += 1;
        }
        audit.Add(new AuditEntry.Input("SIGN_IN_SUCCESS", user.Id, user.DisplayName, RecordType: "User", RecordId: user.Id, RecordName: user.DisplayName, Details: new { method = "microsoft" }));
        await db.SaveChangesAsync();
        var opts = SessionTokens.CookieOptions(Request);
        Response.Cookies.Append(SessionTokens.SessionCookie, tokens.CreateSession(user.Id, user.SessionVersion, now), opts);
        Response.Cookies.Append(SessionTokens.ActivityCookie, tokens.CreateActivity(user.Id, now, now), opts);
        HttpContext.Items["signed-out"] = true; // the fresh activity cookie above wins over the middleware's renewal
        Response.Cookies.Delete(MicrosoftSignIn.Cookie, new CookieOptions { Path = MicrosoftSignIn.CookiePath });
        return Redirect($"{cfg.AppUrl}/");
    }
}
