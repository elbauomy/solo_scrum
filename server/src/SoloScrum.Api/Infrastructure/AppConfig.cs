using Microsoft.Data.SqlClient;

namespace SoloScrum.Api.Infrastructure;

/// <summary>
/// The server's settings, read from the same environment variables as the previous version (so the deployment's
/// settings file does not change): DATABASE_URL, SESSION_SECRET, APP_PASSWORD, VIEWER_PASSWORD, ADMIN_USERNAME,
/// VIEWER_USERNAME, APP_URL and the optional MS_ENTRA_* values.
/// </summary>
public sealed class AppConfig
{
    public required string ConnectionString { get; init; }
    public required string SessionSecret { get; init; }
    public string? AppUrl { get; init; }
    public Func<string, string?> Env { get; init; } = Environment.GetEnvironmentVariable;

    public static AppConfig FromEnvironment(IConfiguration config)
    {
        string? Get(string key) => config[key] is { Length: > 0 } v ? v : null;
        var cs = Get("ConnectionStrings:Default") ?? Get("DATABASE_URL")
            ?? throw new InvalidOperationException("DATABASE_URL (or ConnectionStrings:Default) must be set.");
        var secret = Get("SESSION_SECRET");
        if (secret is null || secret.Length < 32) throw new InvalidOperationException("SESSION_SECRET must be set and at least 32 characters long.");
        return new AppConfig { ConnectionString = ToAdoNet(cs), SessionSecret = secret, AppUrl = Get("APP_URL"), Env = Get };
    }

    /// <summary>
    /// Accepts both an ADO.NET connection string and the previous version's Prisma URL
    /// ("sqlserver://host:1433;database=x;user=y;password={p;w};encrypt=true;trustServerCertificate=false").
    /// </summary>
    public static string ToAdoNet(string value)
    {
        if (!value.StartsWith("sqlserver://", StringComparison.OrdinalIgnoreCase)) return value;
        var rest = value["sqlserver://".Length..];
        var parts = SplitPrisma(rest);
        var hostPort = parts[0];
        var b = new SqlConnectionStringBuilder();
        var colon = hostPort.LastIndexOf(':');
        var host = colon > 0 ? hostPort[..colon] : hostPort;
        var port = colon > 0 ? hostPort[(colon + 1)..] : "1433";
        var instance = host.Contains('\\');
        b.DataSource = instance ? host : $"{host},{port}";
        b.Encrypt = SqlConnectionEncryptOption.Mandatory;
        foreach (var p in parts.Skip(1))
        {
            var eq = p.IndexOf('=');
            if (eq <= 0) continue;
            var key = p[..eq].Trim().ToLowerInvariant();
            var val = Unwrap(p[(eq + 1)..].Trim());
            switch (key)
            {
                case "database" or "initial catalog": b.InitialCatalog = val; break;
                case "user" or "username" or "user id": b.UserID = val; break;
                case "password": b.Password = val; break;
                case "encrypt": b.Encrypt = val.Equals("true", StringComparison.OrdinalIgnoreCase) ? SqlConnectionEncryptOption.Mandatory : SqlConnectionEncryptOption.Optional; break;
                case "trustservercertificate": b.TrustServerCertificate = val.Equals("true", StringComparison.OrdinalIgnoreCase); break;
                case "integratedsecurity" or "integrated security": b.IntegratedSecurity = val.Equals("true", StringComparison.OrdinalIgnoreCase); break;
                case "connectiontimeout" or "connect timeout": if (int.TryParse(val, out var t)) b.ConnectTimeout = t; break;
                case "applicationname": b.ApplicationName = val; break;
            }
        }
        if (string.IsNullOrEmpty(b.ApplicationName)) b.ApplicationName = "Solo Scrum";
        return b.ConnectionString;
    }

    /// <summary>Splits on ';' except inside {braces} (Prisma's way of quoting a password that contains ; or =).</summary>
    private static List<string> SplitPrisma(string s)
    {
        var list = new List<string>();
        var depth = 0;
        var start = 0;
        for (var i = 0; i < s.Length; i++)
        {
            if (s[i] == '{') depth++;
            else if (s[i] == '}') depth = Math.Max(0, depth - 1);
            else if (s[i] == ';' && depth == 0)
            {
                list.Add(s[start..i]);
                start = i + 1;
            }
        }
        list.Add(s[start..]);
        return list.Where(x => x.Length > 0).ToList();
    }

    private static string Unwrap(string v) => v.Length >= 2 && v[0] == '{' && v[^1] == '}' ? v[1..^1] : v;
}
