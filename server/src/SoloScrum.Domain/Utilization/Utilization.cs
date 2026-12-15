using SoloScrum.Domain.Common;
using SoloScrum.Domain.Planning;

namespace SoloScrum.Domain.Utilization;

/// <summary>A product (or Misc.) and the type of work on it.</summary>
public sealed record Selection(string? ProductId, string Kind);

public sealed record UtilEntry(string MemberId, DateTime Date, string? ProductId, string Kind);

public sealed record MonthInfo(DateTime Start, DateTime End, int MonthlyDays, int DaysOff, int Holidays, int WorkingDays, List<string> WorkingDates);

public sealed record MemberMonth(string MemberId, Dictionary<string, double> Days, double Utilized, double Unutilized);

public sealed record MonthSummary(List<MemberMonth> Rows, Dictionary<string, double> Totals, double TotalUtilized, double TotalUnutilized);

/// <summary>
/// Project utilization: which products each member works on each day, and the monthly days per product.
/// Pure (no database), so every rule is unit-tested.
/// </summary>
public static class UtilizationRules
{
    /// <summary>Types of work on a product, in the order of the workbook's columns.</summary>
    public static readonly (string Kind, string Label)[] WorkTypes = [("RND", "R&D"), ("ADDON", "Add-On"), ("SUPPORT", "Support")];

    /// <summary>Days that are not spent on a product (the workbook's "Misc." columns).</summary>
    public static readonly (string Kind, string Label)[] MiscKinds = [("LEAVE", "Leaves"), ("TRAINING", "Training"), ("OTHER", "Other")];

    private static readonly HashSet<string> Work = WorkTypes.Select(w => w.Kind).ToHashSet();
    private static readonly HashSet<string> Misc = MiscKinds.Select(m => m.Kind).ToHashSet();

    public static string KindLabel(string kind) => WorkTypes.Concat(MiscKinds).FirstOrDefault(k => k.Kind == kind).Label ?? kind;

    /// <summary>How a selection travels in a form: "p:&lt;productId&gt;:RND" or "m:LEAVE".</summary>
    public static string SelectionValue(Selection s) => s.ProductId != null ? $"p:{s.ProductId}:{s.Kind}" : $"m:{s.Kind}";

    public const string UnknownSelection = "One of the selections is not a known product or type. Reload the page and try again.";

    /// <summary>Reads form values back into selections. Unknown products or kinds are refused (null); repeats count once.</summary>
    public static List<Selection>? ParseSelections(IEnumerable<string> values, IReadOnlySet<string> knownProducts)
    {
        var seen = new HashSet<string>();
        var out_ = new List<Selection>();
        foreach (var v in values)
        {
            var parts = v.Split(':');
            Selection s;
            if (parts[0] == "p" && parts.Length == 3 && knownProducts.Contains(parts[1]) && Work.Contains(parts[2])) s = new(parts[1], parts[2]);
            else if (parts[0] == "m" && parts.Length == 2 && Misc.Contains(parts[1])) s = new(null, parts[1]);
            else return null;
            if (seen.Add(v)) out_.Add(s);
        }
        return out_;
    }

    /// <summary>A member's day is split equally between that day's selections.</summary>
    public static double ShareOfDay(int selectionsThatDay) => selectionsThatDay > 0 ? 1.0 / selectionsThatDay : 0;

    /// <summary>"2026-11" → the month's numbers; null for anything that is not a month.</summary>
    public static MonthInfo? Month(string? month, WorkCalendar cal)
    {
        var m = System.Text.RegularExpressions.Regex.Match(month ?? "", @"^(\d{4})-(\d{2})$");
        if (!m.Success) return null;
        var year = int.Parse(m.Groups[1].Value);
        var mon = int.Parse(m.Groups[2].Value);
        if (mon < 1 || mon > 12 || year < 2000 || year > 2100) return null;
        var start = new DateTime(year, mon, 1, 0, 0, 0, DateTimeKind.Utc);
        var end = start.AddMonths(1);
        int daysOff = 0, holidays = 0;
        var working = new List<string>();
        for (var d = start; d < end; d = d.AddDays(1))
        {
            if (!cal.WorkingDays.Contains((int)d.DayOfWeek)) daysOff++;
            else if (cal.Holidays.Contains(Dates.ToIso(d))) holidays++;
            else working.Add(Dates.ToIso(d));
        }
        return new MonthInfo(start, end, (int)(end - start).TotalDays, daysOff, holidays, working.Count, working);
    }

    /// <summary>Only working days (Settings working days, not public holidays) can be recorded.</summary>
    public static bool CanRecord(DateTime day, WorkCalendar cal) => Capacity.IsWorkingDay(day, cal);

    public static string CellKey(string? productId, string kind) => $"{productId ?? "MISC"}|{kind}";

    /// <summary>
    /// Days per member, product and type of work for one month. Every recorded day counts once, split equally between
    /// its selections. Un-utilized days are the month's working days not covered (never below zero).
    /// </summary>
    public static MonthSummary SummarizeMonth(IReadOnlyList<string> memberIds, IEnumerable<UtilEntry> entries, int workingDays)
    {
        var byMember = memberIds.Distinct().ToDictionary(id => id, _ => new Dictionary<string, double>());
        foreach (var list in entries.GroupBy(e => (e.MemberId, Dates.ToIso(e.Date))))
        {
            if (!byMember.TryGetValue(list.Key.MemberId, out var days)) continue;
            var share = ShareOfDay(list.Count());
            foreach (var e in list) days[CellKey(e.ProductId, e.Kind)] = days.GetValueOrDefault(CellKey(e.ProductId, e.Kind)) + share;
        }
        var totals = new Dictionary<string, double>();
        double totalUtilized = 0, totalUnutilized = 0;
        var rows = memberIds.Select(id =>
        {
            var days = byMember[id];
            double utilized = 0;
            foreach (var (k, v) in days.ToList())
            {
                utilized += v;
                totals[k] = totals.GetValueOrDefault(k) + v;
                days[k] = Num.Round2(v);
            }
            var unutilized = Math.Max(0, workingDays - utilized);
            totalUtilized += utilized;
            totalUnutilized += unutilized;
            return new MemberMonth(id, days, Num.Round2(utilized), Num.Round2(unutilized));
        }).ToList();
        foreach (var k in totals.Keys.ToList()) totals[k] = Num.Round2(totals[k]);
        return new MonthSummary(rows, totals, Num.Round2(totalUtilized), Num.Round2(totalUnutilized));
    }

    /// <summary>Sheet order: by team (members with no team last), then by name.</summary>
    public static int ByTeamThenName(string teamA, string nameA, string teamB, string nameB)
    {
        if (string.IsNullOrEmpty(teamA) != string.IsNullOrEmpty(teamB)) return string.IsNullOrEmpty(teamA) ? 1 : -1;
        var c = string.Compare(teamA, teamB, StringComparison.InvariantCulture);
        return c != 0 ? c : string.Compare(nameA, nameB, StringComparison.InvariantCulture);
    }
}
