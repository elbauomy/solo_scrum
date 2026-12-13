using Microsoft.EntityFrameworkCore;
using SoloScrum.Api.Infrastructure;
using SoloScrum.Data;
using SoloScrum.Data.Entities;
using SoloScrum.Domain.Common;
using SoloScrum.Domain.Planning;
using SoloScrum.Domain.Security;

namespace SoloScrum.Api.Services;

/// <summary>Writes audit entries. Saved with the caller's other changes when they are pending; a failure to write
/// an entry on its own never stops the user's action (it goes to the server log instead).</summary>
public sealed class AuditService(SoloScrumDbContext db, IHttpContextAccessor http, ILogger<AuditService> log)
{
    private string? Ip()
    {
        var req = http.HttpContext?.Request;
        if (req is null) return null;
        return AuditEntry.ClientIp(n => req.Headers[n].ToString() is { Length: > 0 } v ? v : null) ?? http.HttpContext?.Connection.RemoteIpAddress?.ToString();
    }

    /// <summary>Adds the entry to the context without saving (saved with the caller's SaveChanges).</summary>
    public void Add(AuditEntry.Input input)
    {
        var row = AuditEntry.Build(input with { Ip = input.Ip ?? Ip() });
        db.AuditLog.Add(new AuditLog
        {
            Id = SoloScrumDbContext.NewId(),
            At = DateTime.UtcNow,
            UserId = row.UserId,
            UserName = row.UserName,
            TypedUsername = row.TypedUsername,
            Action = row.Action,
            RecordType = row.RecordType,
            RecordId = row.RecordId,
            RecordName = row.RecordName,
            Details = row.Details,
            Ip = row.Ip,
        });
    }

    /// <summary>Saves one entry on its own.</summary>
    public async Task RecordAsync(AuditEntry.Input input)
    {
        try
        {
            Add(input);
            await db.SaveChangesAsync();
        }
        catch (Exception ex)
        {
            log.LogError(ex, "Could not write the audit entry {Action}", input.Action);
        }
    }

    public static AuditEntry.Input For(SessionUser me, string action, string? type = null, string? id = null, string? name = null, object? details = null) =>
        new(action, me.Id, me.DisplayName, RecordType: type, RecordId: id, RecordName: name, Details: details);
}

/// <summary>The single settings row (id = 1), created with its defaults on first use.</summary>
public sealed class SettingsService(SoloScrumDbContext db)
{
    public async Task<Setting> GetAsync()
    {
        var s = await db.Setting.FirstOrDefaultAsync(x => x.Id == 1);
        if (s is not null) return s;
        try
        {
            await db.Database.ExecuteSqlRawAsync("IF NOT EXISTS (SELECT 1 FROM [Setting] WHERE id = 1) INSERT INTO [Setting] (id, updatedAt) VALUES (1, SYSUTCDATETIME())");
        }
        catch (Microsoft.Data.SqlClient.SqlException)
        {
            // Another request created the row first: that is fine.
        }
        return await db.Setting.FirstAsync(x => x.Id == 1);
    }

    /// <summary>Working days are stored as text ("0,1,2,3,4").</summary>
    public static int[] ParseWorkingDays(string value) =>
        value.Split(',').Select(d => int.TryParse(d.Trim(), out var n) ? n : -1).Where(n => n is >= 0 and <= 6).Distinct().Order().ToArray();

    public static string FormatWorkingDays(IEnumerable<int> days) => string.Join(',', days.Distinct().Order());

    public async Task<WorkCalendar> GetCalendarAsync()
    {
        var s = await GetAsync();
        var holidays = await db.Holiday.AsNoTracking().Select(h => h.Date).ToListAsync();
        return new WorkCalendar(ParseWorkingDays(s.WorkingDays), new HashSet<string>(holidays.Select(h => Dates.ToIso(h))));
    }

    public async Task<SignInSecurity.Settings> GetSecurityAsync()
    {
        var s = await GetAsync();
        return new SignInSecurity.Settings(s.MinPasswordLength, s.MaxFailedSignIns, s.LockMinutes, s.IdleMinutes);
    }
}

/// <summary>Built-in roles and the first users from the environment.</summary>
public sealed class UserBootstrap(SoloScrumDbContext db, AppConfig config)
{
    public const string AdminRoleName = "Administrator";
    public const string ViewerRoleName = "Viewer";

    /// <summary>The built-in Administrator role, and the starting Viewer role when there are no other roles yet.</summary>
    public async Task<(string AdminRoleId, string? ViewerRoleId)> EnsureBuiltInRolesAsync()
    {
        var admin = await db.Role.FirstOrDefaultAsync(r => r.BuiltIn);
        if (admin is null)
        {
            admin = new Role { Name = AdminRoleName, Description = "Every permission. Cannot be changed or deleted.", BuiltIn = true };
            db.Role.Add(admin);
            await db.SaveChangesAsync();
        }
        var viewer = await db.Role.FirstOrDefaultAsync(r => r.Name == ViewerRoleName);
        if (viewer is null && await db.Role.CountAsync() == 1)
        {
            viewer = new Role { Name = ViewerRoleName, Description = "Sees every page and downloads reports and the backup. Changes nothing." };
            foreach (var p in Permissions.ViewerPermissions) viewer.RolePermission.Add(new RolePermission { Permission = p });
            db.Role.Add(viewer);
            await db.SaveChangesAsync();
        }
        return (admin.Id, viewer?.Id);
    }

    /// <summary>First sign-in on an empty database: the two accounts from the environment become real users.</summary>
    public async Task BootstrapAsync()
    {
        if (await db.User.AnyAsync()) return;
        var (adminRoleId, viewerRoleId) = await EnsureBuiltInRolesAsync();
        foreach (var account in Credentials.FromEnvironment(config.Env))
        {
            if (string.IsNullOrEmpty(account.Password)) continue;
            var roleId = account.Role == "admin" ? adminRoleId : viewerRoleId;
            if (roleId is null) continue;
            db.User.Add(new User
            {
                Username = Credentials.NormalizeName(account.Username),
                DisplayName = Credentials.DisplayName(account.Username),
                PasswordHash = Passwords.Hash(account.Password),
                RoleId = roleId,
                Active = true,
            });
        }
        try
        {
            await db.SaveChangesAsync();
        }
        catch (DbUpdateException)
        {
            // Two sign-ins at the same moment: the other one created them.
            db.ChangeTracker.Clear();
        }
    }

    /// <summary>A user by user name or e-mail address.</summary>
    public Task<User?> FindByLoginAsync(string identifier)
    {
        var value = Credentials.NormalizeName(identifier);
        if (value.Length == 0) return Task.FromResult<User?>(null);
        return value.Contains('@')
            ? db.User.FirstOrDefaultAsync(u => u.Email == value)
            : db.User.FirstOrDefaultAsync(u => u.Username == value);
    }
}
