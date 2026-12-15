using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using SoloScrum.Api.Services;
using SoloScrum.Domain.Security;

namespace SoloScrum.Api.Infrastructure;

/// <summary>
/// Runs on every API request: ends a session that has been idle too long (with an audit entry), and renews the
/// last-activity cookie of a signed-in user.
/// </summary>
public sealed class SessionMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext ctx, CurrentUser current, SessionTokens tokens, AuditService audit)
    {
        if (!ctx.Request.Path.StartsWithSegments("/api"))
        {
            await next(ctx);
            return;
        }
        var user = await current.GetAsync();
        if (await current.WentIdleAsync() && current.IdleUser is { } idle)
        {
            await audit.RecordAsync(new AuditEntry.Input("SESSION_EXPIRED", idle.Id, idle.DisplayName, RecordType: "User", RecordId: idle.Id, RecordName: idle.DisplayName,
                Details: new { idleMinutes = idle.IdleMinutes, lastActivity = current.PreviousActivity }));
            ctx.Response.Cookies.Delete(SessionTokens.SessionCookie);
            ctx.Response.Cookies.Delete(SessionTokens.ActivityCookie);
            ctx.Response.StatusCode = StatusCodes.Status401Unauthorized;
            await ctx.Response.WriteAsJsonAsync(new { error = SignInSecurity.IdleEndedMessage(idle.IdleMinutes), reason = "idle" });
            return;
        }
        if (user is not null)
        {
            var now = DateTime.UtcNow;
            ctx.Response.OnStarting(() =>
            {
                // Not after sign-out, which deletes the cookie.
                if (!ctx.Items.ContainsKey("signed-out"))
                    ctx.Response.Cookies.Append(SessionTokens.ActivityCookie, tokens.CreateActivity(user.Id, now, now), SessionTokens.CookieOptions(ctx.Request));
                return Task.CompletedTask;
            });
        }
        await next(ctx);
    }
}

/// <summary>Turns known errors into the JSON the screens show: { error, details? } with the right status code.</summary>
public sealed class ErrorMiddleware(RequestDelegate next, ILogger<ErrorMiddleware> log)
{
    public async Task InvokeAsync(HttpContext ctx)
    {
        try
        {
            await next(ctx);
        }
        catch (Exception ex) when (!ctx.Response.HasStarted)
        {
            var (status, body) = ex switch
            {
                UserException u => (400, (object)new { error = u.Message, details = u.Details }),
                ForbiddenException f => (403, new { error = f.Message }),
                UnauthorizedException a => (401, new { error = a.Message, reason = a.Reason }),
                NotFoundException n => (404, new { error = n.Message }),
                DbUpdateException { InnerException: SqlException { Number: 2601 or 2627 } } => (400, new { error = "That name is already used. Please choose another." }),
                DbUpdateException { InnerException: SqlException { Number: 547 } } => (400, new { error = "This record is still in use and cannot be deleted." }),
                DbUpdateConcurrencyException => (400, new { error = "This record no longer exists." }),
                _ => (500, new { error = "Something went wrong. Please try again." }),
            };
            if (status == 500) log.LogError(ex, "Unhandled error on {Path}", ctx.Request.Path);
            ctx.Response.Clear();
            ctx.Response.StatusCode = status;
            await ctx.Response.WriteAsJsonAsync(body);
        }
    }
}
