using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SoloScrum.Api.Infrastructure;
using SoloScrum.Api.Services;
using SoloScrum.Data;
using SoloScrum.Domain.Security;

namespace SoloScrum.Api.Controllers;

[ApiController]
[Route("api/auth")]
public sealed class AuthController(
    SoloScrumDbContext db,
    CurrentUser current,
    SessionTokens tokens,
    AuditService audit,
    SettingsService settings,
    UserBootstrap users) : ControllerBase
{
    public sealed record LoginRequest(string? Username, string? Password);

    /// <summary>Sign in with user name (or e-mail) and password. Every failure gives the same message.</summary>
    [HttpPost("login")]
    public async Task<IActionResult> Login([FromBody] LoginRequest body)
    {
        var identifier = (body.Username ?? "").Length > 200 ? body.Username![..200] : body.Username ?? "";
        var password = (body.Password ?? "").Length > 500 ? body.Password![..500] : body.Password ?? "";
        await users.BootstrapAsync();
        var sec = await settings.GetSecurityAsync();
        var user = await users.FindByLoginAsync(identifier);
        // Always checked (against a dummy when the user does not exist), so timing does not reveal user names.
        var passwordOk = Passwords.Verify(password, user?.PasswordHash) && password.Length > 0;
        var now = DateTime.UtcNow;

        async Task<IActionResult> Failed(string reason)
        {
            await audit.RecordAsync(new AuditEntry.Input("SIGN_IN_FAILED", TypedUsername: identifier,
                RecordType: user is null ? null : "User", RecordId: user?.Id, RecordName: user?.DisplayName, Details: new { reason }));
            await Task.Delay(800);
            return BadRequest(new { error = SignInSecurity.SignInFailedMessage(sec) });
        }

        if (user is null) return await Failed("unknown user name");
        if (SignInSecurity.IsLocked(user.LockedUntil, now)) return await Failed("account locked");
        if (!user.Active) return await Failed("account disabled");
        if (!passwordOk)
        {
            var (next, lockedNow) = SignInSecurity.AfterFailedSignIn(new(user.FailedSignIns, user.LockedUntil), sec, now);
            user.FailedSignIns = next.FailedSignIns;
            user.LockedUntil = next.LockedUntil;
            await db.SaveChangesAsync();
            if (lockedNow)
            {
                await audit.RecordAsync(new AuditEntry.Input("ACCOUNT_LOCKED", RecordType: "User", RecordId: user.Id, RecordName: user.DisplayName,
                    Details: new { failedSignIns = sec.MaxFailedSignIns, lockedUntil = next.LockedUntil, lockMinutes = sec.LockMinutes }));
            }
            return await Failed("wrong password");
        }

        user.LastLoginAt = now;
        user.FailedSignIns = 0;
        user.LockedUntil = null;
        audit.Add(new AuditEntry.Input("SIGN_IN_SUCCESS", user.Id, user.DisplayName, RecordType: "User", RecordId: user.Id, RecordName: user.DisplayName, Details: new { method = "password" }));
        await db.SaveChangesAsync();
        StartSession(user.Id, user.SessionVersion, now);
        return Ok(new { redirect = user.MustChangePassword ? "/profile" : "/" });
    }

    [HttpPost("logout")]
    public async Task<IActionResult> Logout()
    {
        var me = await current.GetAsync();
        if (me is not null) await audit.RecordAsync(AuditService.For(me, "SIGN_OUT", "User", me.Id, me.DisplayName));
        EndSession();
        return Ok(new { ok = true });
    }

    /// <summary>Who is signed in, with their permissions and the menu pages they may open.</summary>
    [HttpGet("me")]
    public async Task<IActionResult> Me()
    {
        var me = await current.RequireAsync();
        var sec = await settings.GetSecurityAsync();
        var allowed = me.MustChangePassword ? [] : Permissions.Pages.Where(p => Permissions.HasAny(me.Permissions, p.AnyOf)).Select(p => p.Path).ToList();
        return Ok(new
        {
            user = new
            {
                me.Id, me.Username, me.DisplayName, me.Email, me.RoleName, me.IsAdmin,
                permissions = Permissions.All.Where(me.Permissions.Contains).ToList(),
                me.MustChangePassword, me.HasPassword, me.MemberId,
            },
            allowedPages = allowed,
            firstPage = me.MustChangePassword ? "/profile" : Permissions.FirstAllowedPath(me.Permissions),
            passwordRule = SignInSecurity.PasswordRuleText(sec.MinPasswordLength),
            minPasswordLength = sec.MinPasswordLength,
            features = new { releases = Permissions.ReleasesEnabled, microsoft = MicrosoftSignIn.Enabled(HttpContext) },
        });
    }

    /// <summary>For the sign-in page: whether "Sign in with Microsoft" is offered.</summary>
    [HttpGet("options")]
    public async Task<IActionResult> Options() =>
        Ok(new { microsoft = MicrosoftSignIn.Enabled(HttpContext), idleMinutes = (await settings.GetSecurityAsync()).IdleMinutes });

    internal void StartSession(string userId, int version, DateTime now)
    {
        var opts = SessionTokens.CookieOptions(Request);
        Response.Cookies.Append(SessionTokens.SessionCookie, tokens.CreateSession(userId, version, now), opts);
        Response.Cookies.Append(SessionTokens.ActivityCookie, tokens.CreateActivity(userId, now, now), opts);
        HttpContext.Items["signed-out"] = true; // the fresh activity cookie above wins over the middleware's renewal
    }

    internal void EndSession()
    {
        Response.Cookies.Delete(SessionTokens.SessionCookie);
        Response.Cookies.Delete(SessionTokens.ActivityCookie);
        HttpContext.Items["signed-out"] = true;
    }
}

/// <summary>Microsoft sign-in (Entra ID) is offered only when its three settings are present.</summary>
public static class MicrosoftSignIn
{
    public static bool Enabled(HttpContext ctx)
    {
        var cfg = ctx.RequestServices.GetRequiredService<AppConfig>();
        return !string.IsNullOrEmpty(cfg.Env("MS_ENTRA_TENANT_ID")) && !string.IsNullOrEmpty(cfg.Env("MS_ENTRA_CLIENT_ID")) && !string.IsNullOrEmpty(cfg.Env("MS_ENTRA_CLIENT_SECRET"));
    }
}
