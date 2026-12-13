using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SoloScrum.Api.Infrastructure;
using SoloScrum.Api.Services;
using SoloScrum.Data;

namespace SoloScrum.Tests;

/// <summary>
/// Writes what the C# analytics engine returns for a real database, to compare with the previous version's output.
/// Runs only when PARITY_DB (a connection string) and PARITY_OUT (a file path) are set.
/// </summary>
public class ParitySnapshot
{
    [Fact]
    public async Task Write_analytics_snapshot()
    {
        var cs = Environment.GetEnvironmentVariable("PARITY_DB");
        var output = Environment.GetEnvironmentVariable("PARITY_OUT");
        if (string.IsNullOrEmpty(cs) || string.IsNullOrEmpty(output)) return;
        var options = new DbContextOptionsBuilder<SoloScrumDbContext>().UseSqlServer(AppConfig.ToAdoNet(cs), sql => sql.UseCompatibilityLevel(120)).Options;
        await using var db = new SoloScrumDbContext(options);
        var analytics = new AnalyticsService(db, new SettingsService(db));
        var a = await analytics.LoadAsync();
        var asClosed = new Dictionary<string, object>();
        foreach (var s in a.Sprints.Where(x => x.State == "ACTIVE"))
            asClosed[s.Id] = (await analytics.LoadAsync(s.Id)).Sprints.First(x => x.Id == s.Id).Summary;
        var json = new JsonSerializerOptions(JsonSerializerDefaults.Web) { IncludeFields = true, WriteIndented = true };
        await File.WriteAllTextAsync(output, JsonSerializer.Serialize(new
        {
            analytics = new { a.Sprints, a.Tasks, a.Releases, a.Velocity, a.Leaves, a.Today },
            asClosed,
        }, json));
    }
}
