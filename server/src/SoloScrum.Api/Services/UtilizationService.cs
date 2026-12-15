using Microsoft.EntityFrameworkCore;
using SoloScrum.Data;
using SoloScrum.Domain.Utilization;

namespace SoloScrum.Api.Services;

public sealed record UtilMember(string Id, string Name, string EmployeeCode, string Company, string Team, DateTime? HiringDate, List<string> Squads);
public sealed record UtilProduct(string Id, string Name, bool Active);
public sealed record UtilizationMonth(string Month, MonthInfo Info, List<UtilMember> Members, List<UtilProduct> Products, MonthSummary Summary);

public sealed class UtilizationService(SoloScrumDbContext db, SettingsService settings)
{
    /// <summary>Members in sheet order: by team (no team last), then by name.</summary>
    public static List<T> SheetOrder<T>(IEnumerable<T> list, Func<T, string> team, Func<T, string> name) =>
        list.OrderBy(x => x, Comparer<T>.Create((a, b) => UtilizationRules.ByTeamThenName(team(a), name(a), team(b), name(b)))).ToList();

    /// <summary>
    /// One month of utilization. Members: the active members of the squad (or of every squad), plus anyone else who has
    /// days recorded in the month (for example a member made inactive after it).
    /// </summary>
    public async Task<UtilizationMonth?> LoadMonthAsync(string? month, string? squadId)
    {
        var cal = await settings.GetCalendarAsync();
        var info = UtilizationRules.Month(month, cal);
        if (info is null) return null;
        var squad = string.IsNullOrEmpty(squadId) ? null : squadId;
        var entries = await db.UtilizationEntry.AsNoTracking()
            .Where(e => e.Date >= info.Start && e.Date < info.End && (squad == null || e.Member.SquadMembership.Any(m => m.SquadId == squad)))
            .Select(e => new UtilEntry(e.MemberId, e.Date, e.ProductId, e.Kind)).ToListAsync();
        var products = await db.Product.AsNoTracking().OrderBy(p => p.SortOrder).ThenBy(p => p.Name).Select(p => new UtilProduct(p.Id, p.Name, p.Active)).ToListAsync();
        var listed = await db.Member.AsNoTracking().Where(m => m.Active && (squad == null || m.SquadMembership.Any(x => x.SquadId == squad))).Select(m => m.Id).ToListAsync();
        var ids = listed.Concat(entries.Select(e => e.MemberId)).Distinct().ToList();
        var rows = await db.Member.AsNoTracking().Where(m => ids.Contains(m.Id)).OrderBy(m => m.Team).ThenBy(m => m.Name)
            .Select(m => new { m.Id, m.Name, m.EmployeeCode, m.Company, m.Team, m.HiringDate, Squads = m.SquadMembership.OrderBy(x => x.Squad.Name).Select(x => x.Squad.Name).ToList() })
            .ToListAsync();
        var members = SheetOrder(rows.Select(m => new UtilMember(m.Id, m.Name, m.EmployeeCode, m.Company, m.Team, m.HiringDate, m.Squads)), m => m.Team, m => m.Name);
        var used = entries.Where(e => e.ProductId != null).Select(e => e.ProductId!).ToHashSet();
        var summary = UtilizationRules.SummarizeMonth(members.Select(m => m.Id).ToList(), entries, info.WorkingDays);
        return new UtilizationMonth(month!, info, members, products.Where(p => p.Active || used.Contains(p.Id)).ToList(), summary);
    }
}
