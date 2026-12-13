using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SoloScrum.Api.Infrastructure;
using SoloScrum.Api.Services;
using SoloScrum.Data;
using SoloScrum.Data.Entities;
using SoloScrum.Domain.Common;
using SoloScrum.Domain.Security;

namespace SoloScrum.Api.Controllers;

/// <summary>Users, roles and the audit log.</summary>
[ApiController]
[Route("api")]
public sealed partial class AdminController(SoloScrumDbContext db, CurrentUser current, AuditService audit, SettingsService settings) : ControllerBase
{
    // ================= users =================

    private object Status(User u, DateTime now) =>
        !u.Active ? new { tone = "red", label = "Disabled" }
        : SignInSecurity.IsLocked(u.LockedUntil, now) ? new { tone = "red", label = $"Locked until {Dates.FormatCairoTime(u.LockedUntil!.Value)}" }
        : u.MustChangePassword ? new { tone = "amber", label = "Temporary password" }
        : new { tone = "green", label = "Active" };

    [HttpGet("users")]
    public async Task<IActionResult> Users([FromQuery] string? q, [FromQuery] string? member)
    {
        await current.RequireViewAsync("users.manage");
        var sec = await settings.GetSecurityAsync();
        var now = DateTime.UtcNow;
        var query = db.User.AsNoTracking().Include(u => u.Role).Include(u => u.Member).AsQueryable();
        if (!string.IsNullOrWhiteSpace(q)) query = query.Where(u => u.DisplayName.Contains(q) || u.Username.Contains(q) || (u.Email != null && u.Email.Contains(q)));
        var users = (await query.OrderBy(u => u.DisplayName).ToListAsync()).Select(u => new
        {
            u.Id, u.DisplayName, u.Username, u.Email, role = u.Role.Name, builtIn = u.Role.BuiltIn, member = u.Member?.Name,
            lastLoginAt = u.LastLoginAt is null ? null : Dates.ToIso(u.LastLoginAt.Value), status = Status(u, now),
        });
        var roles = await db.Role.AsNoTracking().OrderByDescending(r => r.BuiltIn).ThenBy(r => r.Name).Select(r => new { r.Id, r.Name }).ToListAsync();
        var freeMembers = await db.Member.AsNoTracking().Where(m => m.User == null && m.Active).OrderBy(m => m.Name).Select(m => new { m.Id, m.Name }).ToListAsync();
        var preset = freeMembers.FirstOrDefault(m => m.Id == member);
        return Ok(new
        {
            users, roles, freeMembers,
            preset = preset is null ? null : new { displayName = preset.Name, username = preset.Name.ToLowerInvariant(), memberId = preset.Id },
            passwordRule = SignInSecurity.PasswordRuleText(sec.MinPasswordLength),
            minPasswordLength = sec.MinPasswordLength,
            temporaryPassword = Passwords.GenerateTemporary(sec.MinPasswordLength),
        });
    }

    [HttpGet("users/{id}")]
    public async Task<IActionResult> GetUser(string id)
    {
        var me = await current.RequireViewAsync("users.manage");
        var sec = await settings.GetSecurityAsync();
        var now = DateTime.UtcNow;
        var u = await db.User.AsNoTracking().Include(x => x.Role).FirstOrDefaultAsync(x => x.Id == id) ?? throw new NotFoundException();
        var roles = await db.Role.AsNoTracking().OrderByDescending(r => r.BuiltIn).ThenBy(r => r.Name).Select(r => new { r.Id, r.Name }).ToListAsync();
        var members = await db.Member.AsNoTracking().Where(m => m.User == null || m.Id == u.MemberId).OrderBy(m => m.Name).Select(m => new { m.Id, m.Name }).ToListAsync();
        return Ok(new
        {
            user = new
            {
                u.Id, u.DisplayName, u.Username, u.Email, u.RoleId, u.MemberId, u.Active, u.UpdatedAt, role = u.Role.Name,
                lastLoginAt = u.LastLoginAt is null ? null : Dates.ToIso(u.LastLoginAt.Value), status = Status(u, now),
                locked = SignInSecurity.IsLocked(u.LockedUntil, now),
                lockedUntil = u.LockedUntil is null ? null : Dates.FormatCairoTime(u.LockedUntil.Value),
            },
            self = u.Id == me.Id,
            roles, members,
            passwordRule = SignInSecurity.PasswordRuleText(sec.MinPasswordLength),
            minPasswordLength = sec.MinPasswordLength,
            temporaryPassword = Passwords.GenerateTemporary(sec.MinPasswordLength),
        });
    }

    public sealed record UserRequest(string? DisplayName, string? Username, string? Email, string? RoleId, string? MemberId, string? Password, bool? Active);

    [GeneratedRegex("^[a-z0-9 ._-]+$")]
    private static partial Regex UsernameChars();

    [GeneratedRegex(@"^[^\s@]+@[^\s@]+\.[^\s@]+$")]
    private static partial Regex EmailShape();

    private static (string DisplayName, string Username, string? Email, string RoleId, string? MemberId) ParseUser(UserRequest b)
    {
        var display = (b.DisplayName ?? "").Trim();
        if (display.Length == 0) throw new UserException("Name is required");
        if (display.Length > 100) throw new UserException("Name is too long");
        var username = Credentials.NormalizeName(b.Username ?? "");
        if (username.Length < 3) throw new UserException("User name needs at least 3 characters");
        if (username.Length > 60) throw new UserException("User name is too long");
        if (!UsernameChars().IsMatch(username)) throw new UserException("User name may use letters, digits, spaces, dots, dashes and underscores");
        var email = string.IsNullOrWhiteSpace(b.Email) ? null : b.Email.Trim().ToLowerInvariant();
        if (email != null && !EmailShape().IsMatch(email)) throw new UserException("Enter a valid email address");
        if (string.IsNullOrEmpty(b.RoleId)) throw new UserException("Choose a role");
        var memberId = string.IsNullOrWhiteSpace(b.MemberId) ? null : b.MemberId.Trim();
        return (Credentials.DisplayName(display), username, email, b.RoleId, memberId);
    }

    /// <summary>Friendly checks for the unique fields.</summary>
    private async Task AssertFree(string username, string? email, string? memberId, string? exceptId)
    {
        if (await db.User.AnyAsync(u => u.Username == username && u.Id != exceptId)) throw new UserException($"The user name \"{username}\" is already taken.");
        if (email != null && await db.User.AnyAsync(u => u.Email == email && u.Id != exceptId)) throw new UserException($"Another user already has the email {email}.");
        if (memberId != null && await db.User.AnyAsync(u => u.MemberId == memberId && u.Id != exceptId)) throw new UserException("That member already has a sign-in account.");
    }

    /// <summary>The app must always keep at least one active administrator.</summary>
    private async Task AssertAdminRemains(string userId, string? nextRoleId = null, bool? nextActive = null, bool deleting = false)
    {
        var user = await db.User.AsNoTracking().Include(u => u.Role).FirstOrDefaultAsync(u => u.Id == userId);
        if (user is null || !user.Role.BuiltIn || !user.Active) return;
        var nextRole = nextRoleId is null ? user.Role : await db.Role.AsNoTracking().FirstOrDefaultAsync(r => r.Id == nextRoleId);
        var staysAdmin = !deleting && nextActive != false && nextRole?.BuiltIn == true;
        if (staysAdmin) return;
        var others = await db.User.CountAsync(u => u.Id != userId && u.Active && u.Role.BuiltIn);
        if (others == 0) throw new UserException("This is the last active administrator. Make someone else an administrator first.");
    }

    private async Task<object?> Snapshot(string id)
    {
        var u = await db.User.AsNoTracking().Include(x => x.Role).Include(x => x.Member).FirstOrDefaultAsync(x => x.Id == id);
        return u is null ? null : new Dictionary<string, object?>
        {
            ["displayName"] = u.DisplayName, ["username"] = u.Username, ["email"] = u.Email, ["role"] = u.Role.Name, ["member"] = u.Member?.Name, ["active"] = u.Active,
        };
    }

    [HttpPost("users")]
    public async Task<IActionResult> CreateUser([FromBody] UserRequest body)
    {
        var me = await current.RequirePermissionAsync("users.manage");
        var v = ParseUser(body);
        if (SignInSecurity.PasswordProblem(body.Password ?? "", (await settings.GetSecurityAsync()).MinPasswordLength) is { } problem) throw new UserException($"Temporary password: {problem}");
        if (!await db.Role.AnyAsync(r => r.Id == v.RoleId)) throw new UserException("That role no longer exists.");
        await AssertFree(v.Username, v.Email, v.MemberId, null);
        var user = new User
        {
            DisplayName = v.DisplayName, Username = v.Username, Email = v.Email, RoleId = v.RoleId, MemberId = v.MemberId,
            PasswordHash = Passwords.Hash(body.Password!), MustChangePassword = true, Active = true,
        };
        db.User.Add(user);
        await db.SaveChangesAsync();
        await audit.RecordAsync(AuditService.For(me, "USER_CREATED", "User", user.Id, user.DisplayName, new { after = await Snapshot(user.Id) }));
        return Ok(new { ok = true, redirect = $"/users/{user.Id}?created=1" });
    }

    [HttpPut("users/{id}")]
    public async Task<IActionResult> UpdateUser(string id, [FromBody] UserRequest body)
    {
        var me = await current.RequirePermissionAsync("users.manage");
        var v = ParseUser(body);
        var active = body.Active ?? false;
        if (id == me.Id && !active) throw new UserException("You cannot disable your own account.");
        await AssertFree(v.Username, v.Email, v.MemberId, id);
        await AssertAdminRemains(id, v.RoleId, active);
        var user = await db.User.FirstOrDefaultAsync(u => u.Id == id) ?? throw new UserException("This user no longer exists.");
        var was = (Dictionary<string, object?>?)await Snapshot(id);
        user.DisplayName = v.DisplayName;
        user.Username = v.Username;
        user.Email = v.Email;
        user.RoleId = v.RoleId;
        user.MemberId = v.MemberId;
        // Disabling ends the user's sessions at once.
        if (user.Active && !active) user.SessionVersion += 1;
        user.Active = active;
        await db.SaveChangesAsync();
        var now = (Dictionary<string, object?>?)await Snapshot(id);
        if (was != null && now != null)
        {
            var wasActive = (bool)was["active"]!;
            var isActive = (bool)now["active"]!;
            was.Remove("active");
            now.Remove("active");
            var diff = AuditEntry.ChangedFields(was, now);
            if (diff != null) audit.Add(AuditService.For(me, "USER_UPDATED", "User", id, user.DisplayName, diff));
            if (wasActive != isActive) audit.Add(AuditService.For(me, isActive ? "USER_ENABLED" : "USER_DISABLED", "User", id, user.DisplayName));
            await db.SaveChangesAsync();
        }
        return Ok(new { ok = true, message = "Saved." });
    }

    public sealed record PasswordRequest(string? Password);

    [HttpPost("users/{id}/password")]
    public async Task<IActionResult> ResetPassword(string id, [FromBody] PasswordRequest body)
    {
        var me = await current.RequirePermissionAsync("users.manage");
        var user = await db.User.FirstOrDefaultAsync(u => u.Id == id) ?? throw new UserException("This user no longer exists.");
        var password = body.Password ?? "";
        if (SignInSecurity.PasswordProblem(password, (await settings.GetSecurityAsync()).MinPasswordLength) is { } problem) throw new UserException(problem);
        if (Passwords.Verify(password, user.PasswordHash)) throw new UserException(SignInSecurity.SamePasswordMessage);
        user.PasswordHash = Passwords.Hash(password);
        user.MustChangePassword = true;
        user.SessionVersion += 1;
        // A temporary password also unlocks the account.
        user.FailedSignIns = 0;
        user.LockedUntil = null;
        audit.Add(AuditService.For(me, "PASSWORD_RESET", "User", user.Id, user.DisplayName));
        await db.SaveChangesAsync();
        return Ok(new { ok = true, message = $"Password reset. Give {user.DisplayName} the temporary password; they choose their own at the next sign-in. Their open sessions were signed out." });
    }

    [HttpPost("users/{id}/unlock")]
    public async Task<IActionResult> Unlock(string id)
    {
        var me = await current.RequirePermissionAsync("users.manage");
        var user = await db.User.FirstOrDefaultAsync(u => u.Id == id) ?? throw new UserException("This user no longer exists.");
        audit.Add(AuditService.For(me, "ACCOUNT_UNLOCKED", "User", id, user.DisplayName, new { before = new { lockedUntil = user.LockedUntil, failedSignIns = user.FailedSignIns } }));
        user.FailedSignIns = 0;
        user.LockedUntil = null;
        await db.SaveChangesAsync();
        return Ok(new { ok = true, message = "Unlocked. They can sign in again." });
    }

    [HttpDelete("users/{id}")]
    public async Task<IActionResult> DeleteUser(string id)
    {
        var me = await current.RequirePermissionAsync("users.manage");
        if (id == me.Id) throw new UserException("You cannot delete your own account.");
        await AssertAdminRemains(id, deleting: true);
        var was = (Dictionary<string, object?>?)await Snapshot(id);
        await db.User.Where(u => u.Id == id).ExecuteDeleteAsync();
        await audit.RecordAsync(AuditService.For(me, "USER_DELETED", "User", id, was?["displayName"] as string, new { before = was }));
        return Ok(new { ok = true, redirect = "/users" });
    }

    // ================= roles =================

    [HttpGet("roles")]
    public async Task<IActionResult> Roles()
    {
        await current.RequireViewAsync("roles.manage");
        var roles = await db.Role.AsNoTracking().OrderByDescending(r => r.BuiltIn).ThenBy(r => r.Name)
            .Select(r => new { r.Id, r.Name, r.Description, r.BuiltIn, users = r.User.Count, permissions = r.RolePermission.Count }).ToListAsync();
        return Ok(new { roles, total = Permissions.All.Count });
    }

    /// <summary>The permission groups (visible ones), for the role form.</summary>
    [HttpGet("roles/permissions")]
    public async Task<IActionResult> PermissionGroups()
    {
        await current.RequireViewAsync("roles.manage");
        return Ok(Permissions.VisibleGroups.Select(g => new { g.Key, g.Label, permissions = g.Items.Select(p => new { p.Key, p.Label, p.Hint }) }));
    }

    [HttpGet("roles/{id}")]
    public async Task<IActionResult> GetRole(string id)
    {
        await current.RequireViewAsync("roles.manage");
        var r = await db.Role.AsNoTracking().Include(x => x.RolePermission).FirstOrDefaultAsync(x => x.Id == id) ?? throw new NotFoundException();
        var users = await db.User.AsNoTracking().Where(u => u.RoleId == id).OrderBy(u => u.DisplayName).Select(u => new { u.Id, u.DisplayName, u.Username }).ToListAsync();
        return Ok(new
        {
            role = new { r.Id, r.Name, r.Description, r.BuiltIn, r.UpdatedAt, permissions = r.BuiltIn ? Permissions.All : r.RolePermission.Select(p => p.Permission).ToList() },
            users,
        });
    }

    public sealed record RoleRequest(string? Name, string? Description, List<string>? Permissions);

    private static (string Name, string Description) ParseRole(RoleRequest b)
    {
        var name = (b.Name ?? "").Trim();
        if (name.Length == 0) throw new UserException("Name is required");
        if (name.Length > 60) throw new UserException("Name is too long");
        var description = (b.Description ?? "").Trim();
        if (description.Length > 300) throw new UserException("Description is too long");
        return (name, description);
    }

    [HttpPost("roles")]
    public async Task<IActionResult> CreateRole([FromBody] RoleRequest body)
    {
        var me = await current.RequirePermissionAsync("roles.manage");
        var (name, description) = ParseRole(body);
        if (await db.Role.AnyAsync(r => r.Name == name)) throw new UserException("Another role already has that name.");
        var permissions = Permissions.Normalize(body.Permissions ?? []);
        var role = new Role { Name = name, Description = description };
        foreach (var p in permissions) role.RolePermission.Add(new RolePermission { Permission = p });
        db.Role.Add(role);
        await db.SaveChangesAsync();
        await audit.RecordAsync(AuditService.For(me, "ROLE_CREATED", "Role", role.Id, role.Name, new { after = new { name, description, permissions } }));
        return Ok(new { ok = true, redirect = $"/roles/{role.Id}?saved=1" });
    }

    [HttpPut("roles/{id}")]
    public async Task<IActionResult> UpdateRole(string id, [FromBody] RoleRequest body)
    {
        var me = await current.RequirePermissionAsync("roles.manage");
        var role = await db.Role.Include(r => r.RolePermission).FirstOrDefaultAsync(r => r.Id == id) ?? throw new UserException("This role no longer exists.");
        if (role.BuiltIn) throw new UserException("The Administrator role always has every permission and cannot be changed.");
        var (name, description) = ParseRole(body);
        if (await db.Role.AnyAsync(r => r.Name == name && r.Id != id)) throw new UserException("Another role already has that name.");
        var had = role.RolePermission.Select(p => p.Permission).ToList();
        var permissions = Permissions.Normalize(body.Permissions ?? []);
        var diff = AuditEntry.ChangedFields(new Dictionary<string, object?> { ["name"] = role.Name, ["description"] = role.Description }, new Dictionary<string, object?> { ["name"] = name, ["description"] = description });
        role.Name = name;
        role.Description = description;
        db.RolePermission.RemoveRange(role.RolePermission);
        foreach (var p in permissions) db.RolePermission.Add(new RolePermission { RoleId = id, Permission = p });
        if (diff != null) audit.Add(AuditService.For(me, "ROLE_UPDATED", "Role", id, name, diff));
        var added = permissions.Where(p => !had.Contains(p)).ToList();
        var removed = had.Where(p => !permissions.Contains(p)).ToList();
        if (added.Count > 0 || removed.Count > 0)
            audit.Add(AuditService.For(me, "ROLE_PERMISSIONS_CHANGED", "Role", id, name, new { added, removed, before = new { permissions = had }, after = new { permissions } }));
        await db.SaveChangesAsync();
        return Ok(new { ok = true, message = "Saved. Users with this role get the new permissions straight away." });
    }

    [HttpDelete("roles/{id}")]
    public async Task<IActionResult> DeleteRole(string id)
    {
        var me = await current.RequirePermissionAsync("roles.manage");
        var role = await db.Role.Include(r => r.RolePermission).FirstOrDefaultAsync(r => r.Id == id) ?? throw new UserException("This role no longer exists.");
        if (role.BuiltIn) throw new UserException("The Administrator role cannot be deleted.");
        var users = await db.User.CountAsync(u => u.RoleId == id);
        if (users > 0) throw new UserException($"{users} user(s) still have this role. Give them another role first.");
        var perms = role.RolePermission.Select(p => p.Permission).ToList();
        db.RolePermission.RemoveRange(role.RolePermission);
        db.Role.Remove(role);
        audit.Add(AuditService.For(me, "ROLE_DELETED", "Role", id, role.Name, new { before = new { name = role.Name, description = role.Description, permissions = perms } }));
        await db.SaveChangesAsync();
        return Ok(new { ok = true, redirect = "/roles" });
    }

    // ================= audit log =================

    [HttpGet("audit")]
    public async Task<IActionResult> AuditLog([FromQuery] string? from, [FromQuery] string? to, [FromQuery] string? user, [FromQuery] string? action, [FromQuery] string? page)
    {
        await current.RequireViewAsync("audit.view");
        var q = AuditEntry.BuildQuery(from, to, user, action, page, DateTime.UtcNow);
        var rows = Filter(q);
        var total = await rows.CountAsync();
        var list = await rows.OrderByDescending(a => a.At).ThenByDescending(a => a.Id).Skip((q.Page - 1) * AuditEntry.PageSize).Take(AuditEntry.PageSize).ToListAsync();
        var users = await db.User.AsNoTracking().OrderBy(u => u.DisplayName).Select(u => new { u.Id, u.DisplayName }).ToListAsync();
        return Ok(new
        {
            q.From, q.To, q.Page, total, pages = Math.Max(1, (int)Math.Ceiling(total / (double)AuditEntry.PageSize)),
            rows = list.Select(a => new { a.Id, at = Dates.FormatCairo(a.At), a.UserName, a.TypedUsername, a.Action, actionLabel = AuditEntry.Actions.GetValueOrDefault(a.Action, a.Action), a.RecordType, a.RecordName, a.Ip }),
            users,
            actions = AuditEntry.Actions.Select(kv => new { code = kv.Key, label = kv.Value }),
        });
    }

    internal IQueryable<AuditLog> Filter(AuditEntry.Query q)
    {
        var rows = db.AuditLog.AsNoTracking().Where(a => a.At >= q.Start && a.At < q.End);
        if (q.UserId != null) rows = rows.Where(a => a.UserId == q.UserId);
        if (q.Action != null) rows = rows.Where(a => a.Action == q.Action);
        return rows;
    }

    [HttpGet("audit/{id}")]
    public async Task<IActionResult> AuditEntryDetail(string id)
    {
        await current.RequireViewAsync("audit.view");
        var e = await db.AuditLog.AsNoTracking().FirstOrDefaultAsync(a => a.Id == id) ?? throw new NotFoundException();
        JsonElement? details = null;
        string? raw = null;
        if (e.Details != null)
        {
            try { details = JsonDocument.Parse(e.Details).RootElement.Clone(); }
            catch (JsonException) { raw = e.Details; }
        }
        return Ok(new
        {
            e.Id, at = Dates.FormatCairo(e.At), e.Action, actionLabel = AuditEntry.Actions.GetValueOrDefault(e.Action, e.Action), e.UserName, e.TypedUsername,
            e.RecordType, e.RecordId, e.RecordName, e.Ip, details, raw,
        });
    }
}
