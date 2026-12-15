using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SoloScrum.Api.Infrastructure;
using SoloScrum.Api.Services;
using SoloScrum.Data;
using SoloScrum.Data.Entities;
using SoloScrum.Domain.Common;
using SoloScrum.Domain.Security;

namespace SoloScrum.Api.Controllers;

[ApiController]
[Route("api/profile")]
public sealed class ProfileController(SoloScrumDbContext db, CurrentUser current, AuditService audit, SettingsService settings, SessionTokens tokens) : ControllerBase
{
    public sealed record PasswordRequest(string? Current, string? Next, string? Confirm);

    /// <summary>Any signed-in user changes their own password; their other open sessions are signed out.</summary>
    [HttpPost("password")]
    public async Task<IActionResult> ChangePassword([FromBody] PasswordRequest body)
    {
        var me = await current.RequireAsync();
        var currentPw = body.Current ?? "";
        var next = body.Next ?? "";
        var user = await db.User.FirstAsync(u => u.Id == me.Id);
        if (!string.IsNullOrEmpty(user.PasswordHash) && !Passwords.Verify(currentPw, user.PasswordHash))
        {
            await Task.Delay(600);
            throw new UserException("Your current password is not right.");
        }
        if (next != (body.Confirm ?? "")) throw new UserException("The two new passwords are not the same.");
        if (!string.IsNullOrEmpty(user.PasswordHash) && currentPw == next) throw new UserException(SignInSecurity.SamePasswordMessage);
        if (SignInSecurity.PasswordProblem(next, (await settings.GetSecurityAsync()).MinPasswordLength) is { } problem) throw new UserException(problem);
        var wasTemporary = user.MustChangePassword;
        user.PasswordHash = Passwords.Hash(next);
        user.MustChangePassword = false;
        user.SessionVersion += 1;
        audit.Add(AuditService.For(me, "PASSWORD_CHANGED", "User", me.Id, me.DisplayName, new { atFirstSignIn = wasTemporary }));
        await db.SaveChangesAsync();
        var now = DateTime.UtcNow;
        var opts = SessionTokens.CookieOptions(Request);
        Response.Cookies.Append(SessionTokens.SessionCookie, tokens.CreateSession(user.Id, user.SessionVersion, now), opts);
        Response.Cookies.Append(SessionTokens.ActivityCookie, tokens.CreateActivity(user.Id, now, now), opts);
        HttpContext.Items["signed-out"] = true;
        return Ok(new
        {
            ok = true,
            message = "Password changed. You stay signed in here; other devices were signed out.",
            redirect = wasTemporary ? Permissions.FirstAllowedPath(me.Permissions) : null,
        });
    }
}

[ApiController]
[Route("api/settings")]
public sealed class SettingsController(SoloScrumDbContext db, CurrentUser current, AuditService audit, SettingsService settings) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> Get()
    {
        await current.RequireViewAsync("settings.view");
        var s = await settings.GetAsync();
        var holidays = await db.Holiday.AsNoTracking().OrderBy(h => h.Date).Select(h => new { h.Id, date = h.Date, h.Name }).ToListAsync();
        var products = await db.Product.AsNoTracking().OrderBy(p => p.SortOrder).ThenBy(p => p.Name)
            .Select(p => new { p.Id, p.Name, p.SortOrder, p.Active, p.UpdatedAt, entries = p.UtilizationEntry.Count }).ToListAsync();
        return Ok(new
        {
            workingDays = SettingsService.ParseWorkingDays(s.WorkingDays),
            s.DefaultDailyHours,
            s.DefaultSprintLengthDays,
            s.MinPasswordLength,
            s.MaxFailedSignIns,
            s.LockMinutes,
            s.IdleMinutes,
            s.UpdatedAt,
            securityLimits = SignInSecurity.Limits,
            holidays = holidays.Select(h => new { h.Id, date = Dates.ToIso(h.date), h.Name }),
            products,
        });
    }

    public sealed record CalendarRequest(int[]? WorkingDays, JsonElement? DefaultDailyHours, JsonElement? DefaultSprintLengthDays);

    [HttpPut("calendar")]
    public async Task<IActionResult> UpdateCalendar([FromBody] CalendarRequest body)
    {
        var me = await current.RequirePermissionAsync("settings.manage");
        var days = (body.WorkingDays ?? []).Where(d => d is >= 0 and <= 6).Distinct().Order().ToArray();
        if (days.Length == 0) throw new UserException("Pick at least one working day");
        var hours = Check.Number(body.DefaultDailyHours, "Expected number, received nan", 0, "Hours per day must be more than 0", 24, "Hours per day cannot exceed 24");
        if (hours <= 0) throw new UserException("Hours per day must be more than 0");
        var length = Check.WholeNumber(body.DefaultSprintLengthDays, "Expected number, received nan", "Sprint length must be a whole number", 1, "Too small: expected number to be >=1", 365, "Too big: expected number to be <=365");
        var s = await settings.GetAsync();
        var before = new Dictionary<string, object?> { ["workingDays"] = SettingsService.ParseWorkingDays(s.WorkingDays), ["defaultDailyHours"] = s.DefaultDailyHours, ["defaultSprintLengthDays"] = s.DefaultSprintLengthDays };
        s.WorkingDays = SettingsService.FormatWorkingDays(days);
        s.DefaultDailyHours = hours;
        s.DefaultSprintLengthDays = length;
        var diff = AuditEntry.ChangedFields(before, new Dictionary<string, object?> { ["workingDays"] = days, ["defaultDailyHours"] = hours, ["defaultSprintLengthDays"] = length });
        if (diff != null) audit.Add(AuditService.For(me, "SETTINGS_CHANGED", "Settings", null, "Working calendar", diff));
        await db.SaveChangesAsync();
        return Ok(new { ok = true, message = "Settings saved." });
    }

    public sealed record SecurityRequest(JsonElement? MinPasswordLength, JsonElement? MaxFailedSignIns, JsonElement? LockMinutes, JsonElement? IdleMinutes);

    [HttpPut("security")]
    public async Task<IActionResult> UpdateSecurity([FromBody] SecurityRequest body)
    {
        var me = await current.RequirePermissionAsync("settings.manage");
        static string? Raw(JsonElement? e) => e is null ? null : e.Value.ValueKind == JsonValueKind.String ? e.Value.GetString() : e.Value.ToString();
        var problem = SignInSecurity.Validate(new Dictionary<string, string?>
        {
            ["minPasswordLength"] = Raw(body.MinPasswordLength), ["maxFailedSignIns"] = Raw(body.MaxFailedSignIns),
            ["lockMinutes"] = Raw(body.LockMinutes), ["idleMinutes"] = Raw(body.IdleMinutes),
        }, out var parsed);
        if (problem != null) throw new UserException(problem);
        var s = await settings.GetAsync();
        var before = new Dictionary<string, object?> { ["minPasswordLength"] = s.MinPasswordLength, ["maxFailedSignIns"] = s.MaxFailedSignIns, ["lockMinutes"] = s.LockMinutes, ["idleMinutes"] = s.IdleMinutes };
        s.MinPasswordLength = parsed!.MinPasswordLength;
        s.MaxFailedSignIns = parsed.MaxFailedSignIns;
        s.LockMinutes = parsed.LockMinutes;
        s.IdleMinutes = parsed.IdleMinutes;
        var diff = AuditEntry.ChangedFields(before, new Dictionary<string, object?> { ["minPasswordLength"] = parsed.MinPasswordLength, ["maxFailedSignIns"] = parsed.MaxFailedSignIns, ["lockMinutes"] = parsed.LockMinutes, ["idleMinutes"] = parsed.IdleMinutes });
        if (diff != null) audit.Add(AuditService.For(me, "SETTINGS_CHANGED", "Settings", null, "Sign-in security", diff));
        await db.SaveChangesAsync();
        return Ok(new { ok = true, message = "Sign-in security saved." });
    }

    public sealed record HolidayRequest(string? Date, string? Name);

    [HttpPost("holidays")]
    public async Task<IActionResult> AddHoliday([FromBody] HolidayRequest body)
    {
        var me = await current.RequirePermissionAsync("settings.manage");
        var date = Check.Date(body.Date);
        var name = Check.Name(body.Name);
        if (await db.Holiday.AnyAsync(h => h.Date == date)) throw new UserException("There is already a holiday on that date.");
        var h = new Holiday { Date = date, Name = name };
        db.Holiday.Add(h);
        await db.SaveChangesAsync();
        await audit.RecordAsync(AuditService.For(me, "SETTINGS_CHANGED", "Holiday", h.Id, $"{Dates.ToIso(date)} {name}", new { holidayAdded = new { date = Dates.ToIso(date), name } }));
        return Ok(new { ok = true });
    }

    [HttpDelete("holidays/{id}")]
    public async Task<IActionResult> DeleteHoliday(string id)
    {
        var me = await current.RequirePermissionAsync("settings.manage");
        var h = await db.Holiday.FirstOrDefaultAsync(x => x.Id == id) ?? throw new UserException("This record no longer exists.");
        db.Holiday.Remove(h);
        audit.Add(AuditService.For(me, "SETTINGS_CHANGED", "Holiday", h.Id, $"{Dates.ToIso(h.Date)} {h.Name}", new { holidayRemoved = new { date = Dates.ToIso(h.Date), name = h.Name } }));
        await db.SaveChangesAsync();
        return Ok(new { ok = true });
    }

    // ---------- products (utilization) ----------

    public sealed record ProductRequest(string? Name, JsonElement? SortOrder, bool? Active);

    [HttpPost("products")]
    public async Task<IActionResult> AddProduct([FromBody] ProductRequest body)
    {
        var me = await current.RequirePermissionAsync("settings.manage");
        var name = Check.Name(body.Name, "Product name");
        if (await db.Product.AnyAsync(p => p.Name == name)) throw new UserException("That name is already used. Please choose another.");
        var last = await db.Product.OrderByDescending(p => p.SortOrder).Select(p => (int?)p.SortOrder).FirstOrDefaultAsync();
        var p = new Product { Name = name, SortOrder = (last ?? 0) + 1, Active = true };
        db.Product.Add(p);
        await db.SaveChangesAsync();
        await audit.RecordAsync(AuditService.For(me, "SETTINGS_CHANGED", "Settings", p.Id, "Products", new { added = name }));
        return Ok(new { ok = true, message = "Product added." });
    }

    [HttpPut("products/{id}")]
    public async Task<IActionResult> UpdateProduct(string id, [FromBody] ProductRequest body)
    {
        var me = await current.RequirePermissionAsync("settings.manage");
        var name = Check.Name(body.Name, "Product name");
        var order = Check.WholeNumber(body.SortOrder, "Order must be a number", "Order must be a whole number", 0, "Order must be between 0 and 999", 999, "Order must be between 0 and 999");
        var p = await db.Product.FirstOrDefaultAsync(x => x.Id == id) ?? throw new UserException("This product no longer exists.");
        if (await db.Product.AnyAsync(x => x.Name == name && x.Id != id)) throw new UserException("That name is already used. Please choose another.");
        var before = new Dictionary<string, object?> { ["name"] = p.Name, ["sortOrder"] = p.SortOrder, ["active"] = p.Active };
        p.Name = name;
        p.SortOrder = order;
        p.Active = body.Active ?? false;
        var diff = AuditEntry.ChangedFields(before, new Dictionary<string, object?> { ["name"] = name, ["sortOrder"] = order, ["active"] = p.Active });
        if (diff != null) audit.Add(AuditService.For(me, "SETTINGS_CHANGED", "Settings", id, "Products", diff));
        await db.SaveChangesAsync();
        return Ok(new { ok = true, message = "Saved." });
    }
}
