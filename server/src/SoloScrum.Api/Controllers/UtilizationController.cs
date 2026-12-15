using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SoloScrum.Api.Infrastructure;
using SoloScrum.Api.Services;
using SoloScrum.Data;
using SoloScrum.Data.Entities;
using SoloScrum.Domain.Common;
using SoloScrum.Domain.Utilization;

namespace SoloScrum.Api.Controllers;

/// <summary>Project utilization: record which products each member works on each day, and the monthly report.</summary>
[ApiController]
[Route("api/utilization")]
public sealed class UtilizationController(SoloScrumDbContext db, CurrentUser current, SettingsService settings, UtilizationService utilization) : ControllerBase
{
    private static string ValueOf(string? productId, string kind) => UtilizationRules.SelectionValue(new Selection(productId, kind));

    private static object Kinds => new
    {
        workTypes = UtilizationRules.WorkTypes.Select(w => new { kind = w.Kind, label = w.Label }),
        miscKinds = UtilizationRules.MiscKinds.Select(w => new { kind = w.Kind, label = w.Label }),
    };

    [HttpGet("day")]
    public async Task<IActionResult> Day([FromQuery] string? date, [FromQuery] string? squad)
    {
        var me = await current.RequireViewAsync("utilization.view");
        var day = Dates.Param(date) ?? Dates.TodayUtc();
        var squads = await db.Squad.AsNoTracking().OrderBy(s => s.Name).Select(s => new { s.Id, s.Name }).ToListAsync();
        var cal = await settings.GetCalendarAsync();
        var sq = string.IsNullOrEmpty(squad) ? null : squad;
        var rows = await db.Member.AsNoTracking().Where(m => m.Active && (sq == null || m.SquadMembership.Any(x => x.SquadId == sq)))
            .OrderBy(m => m.Team).ThenBy(m => m.Name)
            .Select(m => new { m.Id, m.Name, m.Team, Squads = m.SquadMembership.OrderBy(x => x.Squad.Name).Select(x => x.Squad.Name).ToList() }).ToListAsync();
        var members = UtilizationService.SheetOrder(rows, m => m.Team, m => m.Name);
        var ids = members.Select(m => m.Id).ToList();
        var working = UtilizationRules.CanRecord(day, cal);

        // The day's selections, and each member's last recorded day before it (for "Same as previous day").
        var saved = await db.UtilizationEntry.AsNoTracking().Where(e => e.Date == day && ids.Contains(e.MemberId)).Select(e => new { e.MemberId, e.ProductId, e.Kind }).ToListAsync();
        var since = day.AddDays(-45);
        var earlier = await db.UtilizationEntry.AsNoTracking().Where(e => ids.Contains(e.MemberId) && e.Date < day && e.Date >= since)
            .OrderByDescending(e => e.Date)
            .Select(e => new { e.MemberId, e.ProductId, e.Kind, e.Date, ProductActive = e.Product == null ? (bool?)null : e.Product.Active }).ToListAsync();
        var products = await db.Product.AsNoTracking().OrderBy(p => p.SortOrder).ThenBy(p => p.Name).Select(p => new { p.Id, p.Name, p.Active }).ToListAsync();

        var initial = new Dictionary<string, List<string>>();
        foreach (var e in saved) (initial.TryGetValue(e.MemberId, out var l) ? l : initial[e.MemberId] = []).Add(ValueOf(e.ProductId, e.Kind));
        var previous = new Dictionary<string, (string Label, List<string> Values)>();
        var lastDate = new Dictionary<string, DateTime>();
        foreach (var e in earlier)
        {
            lastDate.TryAdd(e.MemberId, e.Date);
            if (lastDate[e.MemberId] != e.Date || e.ProductActive == false) continue;
            if (!previous.TryGetValue(e.MemberId, out var p)) previous[e.MemberId] = p = ($"{Dates.Weekdays[(int)e.Date.DayOfWeek]} {Dates.Format(e.Date)[..6]}", []);
            p.Values.Add(ValueOf(e.ProductId, e.Kind));
        }
        // Switched-off products stay listed for a day that already uses them.
        var usedToday = saved.Select(e => e.ProductId).ToHashSet();
        var shown = products.Where(p => p.Active || usedToday.Contains(p.Id)).Select(p => new { p.Id, p.Name }).ToList();

        string Step(int dir)
        {
            var d = day.AddDays(dir);
            for (var i = 0; i < 14 && !UtilizationRules.CanRecord(d, cal); i++) d = d.AddDays(dir);
            return Dates.ToIso(d);
        }
        var readOnly = !me.Permissions.Contains("utilization.edit");
        return Ok(new
        {
            squads, squad = squad ?? "", date = Dates.ToIso(day),
            dateLabel = $"{Dates.Weekdays[(int)day.DayOfWeek]} {Dates.Format(day)}",
            working, readOnly, previousDay = Step(-1), nextDay = Step(1),
            members = members.Select(m => new { m.Id, m.Name, m.Team, m.Squads }),
            products = shown, initial,
            previous = readOnly ? [] : previous.Where(p => p.Value.Values.Count > 0).ToDictionary(p => p.Key, p => new { label = p.Value.Label, values = p.Value.Values }),
            kinds = Kinds,
        });
    }

    public sealed record DayMember(string? MemberId, List<string>? Selections);
    public sealed record SaveDayRequest(string? Date, List<DayMember>? Members);

    /// <summary>Save one day: for every member listed, their selections replace what was saved for that date. Nothing ticked means nothing recorded.</summary>
    [HttpPost("day")]
    public async Task<IActionResult> SaveDay([FromBody] SaveDayRequest body)
    {
        var me = await current.RequirePermissionAsync("utilization.edit");
        var date = Check.Date(body.Date);
        if (!UtilizationRules.CanRecord(date, await settings.GetCalendarAsync())) throw new UserException("Only working days can be recorded (not weekends or public holidays).");
        var list = (body.Members ?? []).Where(m => !string.IsNullOrEmpty(m.MemberId)).GroupBy(m => m.MemberId!).Select(g => g.First()).ToList();
        var memberIds = list.Select(m => m.MemberId!).ToList();
        if (memberIds.Count == 0) throw new UserException("There is nobody to save.");
        if (await db.Member.CountAsync(m => memberIds.Contains(m.Id)) != memberIds.Count) throw new UserException("One of the members no longer exists. Reload the page and try again.");
        var activeProducts = await db.Product.Where(p => p.Active).Select(p => p.Id).ToListAsync();
        var savedProducts = await db.UtilizationEntry.Where(e => e.Date == date && memberIds.Contains(e.MemberId) && e.ProductId != null).Select(e => e.ProductId!).ToListAsync();
        // Active products, plus a switched-off product that was already saved on this day (so saving again keeps it).
        var known = activeProducts.Concat(savedProducts).ToHashSet();

        var rows = new List<UtilizationEntry>();
        foreach (var m in list)
        {
            var parsed = UtilizationRules.ParseSelections(m.Selections ?? [], known) ?? throw new UserException(UtilizationRules.UnknownSelection);
            rows.AddRange(parsed.Select(s => new UtilizationEntry { MemberId = m.MemberId!, Date = date, ProductId = s.ProductId, Kind = s.Kind, SavedById = me.Id, SavedAt = DateTime.UtcNow }));
        }
        await using var tx = await db.Database.BeginTransactionAsync();
        await db.UtilizationEntry.Where(e => e.Date == date && memberIds.Contains(e.MemberId)).ExecuteDeleteAsync();
        db.UtilizationEntry.AddRange(rows);
        await db.SaveChangesAsync();
        await tx.CommitAsync();
        var recorded = rows.Select(r => r.MemberId).Distinct().Count();
        return Ok(new { ok = true, message = $"Saved {Dates.Format(date)}: {recorded} of {memberIds.Count} member(s) have projects recorded." });
    }

    public static string Department(string? d)
    {
        var v = (d ?? "").Trim();
        if (v.Length > 100) v = v[..100];
        return v.Length > 0 ? v : "Software Development";
    }

    [HttpGet("month")]
    public async Task<IActionResult> Month([FromQuery] string? month, [FromQuery] string? squad, [FromQuery] string? department)
    {
        await current.RequireViewAsync("utilization.view");
        var m = month != null && System.Text.RegularExpressions.Regex.IsMatch(month, @"^\d{4}-\d{2}$") ? month : Dates.ToIso(Dates.TodayUtc())[..7];
        var squads = await db.Squad.AsNoTracking().OrderBy(s => s.Name).Select(s => new { s.Id, s.Name }).ToListAsync();
        var data = await utilization.LoadMonthAsync(m, squad);
        return Ok(new
        {
            squads, month = m, squad = squad ?? "", department = Department(department), kinds = Kinds,
            data = data is null ? null : new
            {
                info = new { data.Info.MonthlyDays, data.Info.DaysOff, data.Info.Holidays, data.Info.WorkingDays },
                members = data.Members.Select(x => new { x.Id, x.Name, x.Team, x.Squads }),
                products = data.Products.Select(p => new { p.Id, p.Name }),
                rows = data.Summary.Rows.Select(r => new { r.MemberId, r.Days, r.Utilized, r.Unutilized }),
                data.Summary.Totals, data.Summary.TotalUtilized, data.Summary.TotalUnutilized,
            },
        });
    }
}
