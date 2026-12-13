using System.Data;
using System.Globalization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SoloScrum.Api.Services;
using SoloScrum.Domain.Work;

namespace SoloScrum.Api.Controllers;

public sealed partial class ExportController
{
    /// <summary>Every table, one sheet each, in the previous version's order and with its column names. Never the password hashes.</summary>
    private static readonly (string Sheet, string Table, string OrderBy)[] BackupTables =
    [
        ("Settings", "Setting", "id"), ("Holidays", "Holiday", "date"), ("Squads", "Squad", "name"), ("LinesOfBusiness", "LineOfBusiness", "name"),
        ("Members", "Member", "name"), ("SquadMemberships", "SquadMembership", "id"), ("MemberLobAllocations", "MemberLobAllocation", "id"),
        ("Leave", "Leave", "startDate"), ("WorkItems", "WorkItem", "lobId, number"), ("WorkItemHistory", "WorkItemHistory", "changedAt"),
        ("Sprints", "Sprint", "startDate"), ("SprintShares", "SprintMemberShare", "id"), ("SprintCommitments", "SprintCommitment", "id"),
        ("Releases", "Release", "targetDate"), ("ReleaseDateChanges", "ReleaseDateChange", "changedAt"), ("TaskBaselines", "TaskBaseline", "id"),
        ("Standups", "StandupEntry", "date"), ("SprintMemberPlans", "SprintMemberPlan", "id"), ("SprintPauses", "SprintPause", "startDate"),
        ("Users", "User", "username"), ("Roles", "Role", "name"), ("RolePermissions", "RolePermission", "roleId, permission"),
        ("AuditLog", "AuditLog", "at"), ("Products", "Product", "sortOrder"), ("Utilization", "UtilizationEntry", "date, memberId"),
    ];

    /// <summary>Database column → the previous version's field name, where they differ.</summary>
    private static readonly Dictionary<(string Table, string Column), string> Renamed = new()
    {
        [("LineOfBusiness", "code")] = "key", [("SprintMemberShare", "sharePercent")] = "percent", [("StandupEntry", "isOff")] = "off",
    };

    [HttpGet("backup")]
    public async Task<IActionResult> Backup()
    {
        await current.RequireViewAsync("data.backup");
        var conn = db.Database.GetDbConnection();
        if (conn.State != ConnectionState.Open) await db.Database.OpenConnectionAsync();
        var lobKeys = await db.LineOfBusiness.AsNoTracking().ToDictionaryAsync(l => l.Id, l => l.Code);
        var sheets = new List<Sheet>();
        foreach (var (sheet, table, orderBy) in BackupTables)
        {
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = $"SELECT * FROM [{table}] ORDER BY {string.Join(", ", orderBy.Split(", ").Select(c => $"[{c}]"))}";
            await using var reader = await cmd.ExecuteReaderAsync();
            var names = Enumerable.Range(0, reader.FieldCount).Select(reader.GetName).ToList();
            var keep = names.Select((n, i) => (n, i)).Where(x => !(table == "User" && x.n == "passwordHash")).ToList();
            var rows = new List<IReadOnlyDictionary<string, object?>>();
            var numeric = new HashSet<string>();
            while (await reader.ReadAsync())
            {
                var row = new Dictionary<string, object?>();
                if (table == "WorkItem") row["key"] = WorkItems.ItemKey(lobKeys.GetValueOrDefault((string)reader["lobId"], "?"), (int)reader["number"]);
                foreach (var (n, i) in keep)
                {
                    var name = Renamed.GetValueOrDefault((table, n), n);
                    var v = reader.IsDBNull(i) ? null : reader.GetValue(i);
                    row[name] = v switch
                    {
                        null => null,
                        DateTime d => DateTime.SpecifyKind(d, DateTimeKind.Utc).ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture),
                        bool b => b ? "Yes" : "No",
                        int or long or short or byte or double or float or decimal => Convert.ToDouble(v, CultureInfo.InvariantCulture),
                        _ => v.ToString(),
                    };
                    if (row[name] is double) numeric.Add(name);
                }
                rows.Add(row);
            }
            var columns = (table == "WorkItem" ? new[] { "key" } : []).Concat(keep.Select(k => Renamed.GetValueOrDefault((table, k.n), k.n)))
                .Select(c => new Col(c, c, numeric.Contains(c))).ToList();
            sheets.Add(new Sheet(sheet, columns, rows));
        }
        return File(Excel.Build(sheets), "backup");
    }
}
