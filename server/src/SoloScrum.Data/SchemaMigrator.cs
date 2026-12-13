using System.Reflection;
using Microsoft.Data.SqlClient;

namespace SoloScrum.Data;

/// <summary>
/// Brings the database up to date with the numbered SQL scripts in server/database (embedded in this assembly).
/// A script counts as applied when it is in [SchemaVersions], or when the old app (Prisma) applied the same migration
/// (listed in [_prisma_migrations]), so a database created by the previous version is picked up as it is.
/// Plain SQL on purpose: a DBA can read and run every script by hand.
/// </summary>
public static class SchemaMigrator
{
    public static IReadOnlyList<string> Scripts()
    {
        var asm = typeof(SchemaMigrator).Assembly;
        return asm.GetManifestResourceNames().Where(n => n.EndsWith(".sql", StringComparison.Ordinal)).OrderBy(n => n, StringComparer.Ordinal).ToList();
    }

    /// <summary>"SoloScrum.Data.database.0003_audit_log.sql" → "0003_audit_log"</summary>
    public static string ScriptName(string resource)
    {
        var file = resource[..^4];
        var dot = file.LastIndexOf(".database.", StringComparison.Ordinal);
        return dot >= 0 ? file[(dot + ".database.".Length)..] : file;
    }

    /// <summary>"0003_audit_log" ↔ Prisma's "20261126090000_audit_log": the same step when the names after the number match.</summary>
    public static string StepName(string scriptName) => scriptName[(scriptName.IndexOf('_') + 1)..];

    public static async Task<IReadOnlyList<string>> ApplyAsync(string connectionString, Action<string>? log = null)
    {
        await using var conn = new SqlConnection(connectionString);
        await conn.OpenAsync();
        await Exec(conn, "IF OBJECT_ID('dbo.SchemaVersions') IS NULL CREATE TABLE dbo.SchemaVersions (ScriptName NVARCHAR(200) NOT NULL PRIMARY KEY, AppliedAt DATETIME2 NOT NULL DEFAULT SYSUTCDATETIME())");
        var applied = new HashSet<string>(await List(conn, "SELECT ScriptName FROM dbo.SchemaVersions"));
        var prisma = new HashSet<string>(
            (await List(conn, "IF OBJECT_ID('dbo._prisma_migrations') IS NOT NULL SELECT migration_name FROM dbo._prisma_migrations WHERE finished_at IS NOT NULL AND rolled_back_at IS NULL ELSE SELECT CAST(NULL AS NVARCHAR(10)) WHERE 1 = 0"))
            .Select(n => n[(n.IndexOf('_') + 1)..]));
        var done = new List<string>();
        foreach (var resource in Scripts())
        {
            var name = ScriptName(resource);
            if (applied.Contains(name)) continue;
            if (!prisma.Contains(StepName(name)))
            {
                using var reader = new StreamReader(typeof(SchemaMigrator).Assembly.GetManifestResourceStream(resource)!);
                var sql = await reader.ReadToEndAsync();
                log?.Invoke($"Applying database script {name}");
                await Exec(conn, sql);
            }
            await using var cmd = new SqlCommand("INSERT INTO dbo.SchemaVersions (ScriptName) VALUES (@n)", conn);
            cmd.Parameters.AddWithValue("@n", name);
            await cmd.ExecuteNonQueryAsync();
            done.Add(name);
        }
        return done;
    }

    private static async Task Exec(SqlConnection conn, string sql)
    {
        await using var cmd = new SqlCommand(sql, conn) { CommandTimeout = 600 };
        await cmd.ExecuteNonQueryAsync();
    }

    private static async Task<List<string>> List(SqlConnection conn, string sql)
    {
        await using var cmd = new SqlCommand(sql, conn);
        await using var r = await cmd.ExecuteReaderAsync();
        var list = new List<string>();
        while (await r.ReadAsync()) if (!r.IsDBNull(0)) list.Add(r.GetString(0));
        return list;
    }
}
