using Microsoft.EntityFrameworkCore;
using SoloScrum.Data;
using SoloScrum.Domain.Security;

namespace SoloScrum.Api.Infrastructure;

/// <summary>The signed-in user of this request, as the pages and actions see it.</summary>
public sealed record SessionUser(
    string Id,
    string Username,
    string DisplayName,
    string? Email,
    string RoleName,
    bool IsAdmin,
    IReadOnlySet<string> Permissions,
    bool MustChangePassword,
    bool HasPassword,
    string? MemberId,
    int SessionVersion);

/// <summary>
/// Reads the session once per request: a disabled user, a deleted user, a session from before a password change, or a
/// session idle for too long counts as nobody.
/// </summary>
public sealed class CurrentUser(SoloScrumDbContext db, SessionTokens tokens, IHttpContextAccessor http)
{
    private bool _loaded;
    private SessionUser? _user;
    private bool _idle;
    private DateTime? _previousActivity;

    public async Task<SessionUser?> GetAsync()
    {
        await LoadAsync();
        return _user;
    }

    public async Task<bool> WentIdleAsync()
    {
        await LoadAsync();
        return _idle;
    }

    /// <summary>The last activity before this request (for the idle check), when known.</summary>
    public DateTime? PreviousActivity => _previousActivity;

    private async Task LoadAsync()
    {
        if (_loaded) return;
        _loaded = true;
        var ctx = http.HttpContext!;
        var now = DateTime.UtcNow;
        var session = tokens.ReadSession(ctx.Request.Cookies[SessionTokens.SessionCookie], now);
        if (session is null) return;
        var user = await db.User.AsNoTracking()
            .Include(u => u.Role).ThenInclude(r => r.RolePermission)
            .FirstOrDefaultAsync(u => u.Id == session.Value.UserId);
        if (user is null || !user.Active || user.SessionVersion != session.Value.Version) return;
        var idleMinutes = await db.Setting.AsNoTracking().Where(s => s.Id == 1).Select(s => (int?)s.IdleMinutes).FirstOrDefaultAsync() ?? 120;
        var seen = tokens.ReadActivity(ctx.Request.Cookies[SessionTokens.ActivityCookie], now);
        _previousActivity = seen is { } s && s.UserId == user.Id ? s.At : null;
        if (SignInSecurity.IsIdleExpired(_previousActivity, now, idleMinutes))
        {
            _idle = true;
            _user = null;
            // Kept for the "session ended" audit entry.
            IdleUser = (user.Id, user.DisplayName, idleMinutes);
            return;
        }
        var isAdmin = user.Role.BuiltIn;
        _user = new SessionUser(user.Id, user.Username, user.DisplayName, user.Email, user.Role.Name, isAdmin,
            new HashSet<string>(isAdmin ? Permissions.All : user.Role.RolePermission.Select(p => p.Permission)),
            user.MustChangePassword, !string.IsNullOrEmpty(user.PasswordHash), user.MemberId, user.SessionVersion);
    }

    /// <summary>The user whose session just went idle (for the audit entry).</summary>
    public (string Id, string DisplayName, int IdleMinutes)? IdleUser { get; private set; }

    /// <summary>The signed-in user, or an exception that becomes 401.</summary>
    public async Task<SessionUser> RequireAsync()
    {
        var u = await GetAsync();
        if (u is null) throw new UnauthorizedException(_idle ? "idle" : "none");
        return u;
    }

    /// <summary>Passes when the user has at least one of the permissions; otherwise 403.</summary>
    public async Task<SessionUser> RequirePermissionAsync(params string[] anyOf)
    {
        var u = await RequireAsync();
        if (u.MustChangePassword || !Permissions.HasAny(u.Permissions, anyOf)) throw new ForbiddenException();
        return u;
    }

    /// <summary>For reading pages: like RequirePermission, but a user with a temporary password may still read.</summary>
    public async Task<SessionUser> RequireViewAsync(params string[] anyOf)
    {
        var u = await RequireAsync();
        if (!Permissions.HasAny(u.Permissions, anyOf)) throw new ForbiddenException();
        return u;
    }

    public async Task<string?> ActorIdAsync() => (await GetAsync())?.Id;
}

/// <summary>A message for the person (400), shown on the form as it is.</summary>
public class UserException(string message, IReadOnlyList<string>? details = null) : Exception(message)
{
    public IReadOnlyList<string>? Details { get; } = details;
}

public sealed class ForbiddenException() : Exception("Your role does not allow this. Ask an administrator if you need access.");

public sealed class UnauthorizedException(string reason) : Exception("Please sign in.")
{
    public string Reason { get; } = reason;
}

public sealed class NotFoundException(string message = "This record no longer exists.") : Exception(message);
