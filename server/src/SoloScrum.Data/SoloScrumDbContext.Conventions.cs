using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace SoloScrum.Data;

/// <summary>
/// What the database does not do by itself (Prisma used to do it in the app): new string ids, CreatedAt / UpdatedAt,
/// and dates read back as UTC (the columns store UTC without a time zone).
/// </summary>
public partial class SoloScrumDbContext
{
    partial void OnModelCreatingPartial(ModelBuilder modelBuilder)
    {
        var utc = new ValueConverter<DateTime, DateTime>(v => v, v => DateTime.SpecifyKind(v, DateTimeKind.Utc));
        var utcNullable = new ValueConverter<DateTime?, DateTime?>(v => v, v => v.HasValue ? DateTime.SpecifyKind(v.Value, DateTimeKind.Utc) : v);
        // Columns of SQL type DATE (calendar days, stored as UTC midnight in .NET).
        string[] dateColumns =
        [
            "Holiday.date", "Leave.endDate", "Leave.startDate", "Member.hiringDate", "Release.deployedDate", "Release.targetDate",
            "ReleaseDateChange.newDate", "ReleaseDateChange.oldDate", "Sprint.endDate", "Sprint.startDate", "SprintPause.resumedOn",
            "SprintPause.startDate", "StandupEntry.date", "TaskBaseline.baselineEnd", "TaskBaseline.baselineStart", "UtilizationEntry.date",
        ];
        foreach (var entity in modelBuilder.Model.GetEntityTypes())
        {
            var table = entity.GetTableName();
            foreach (var property in entity.GetProperties())
                if (dateColumns.Contains($"{table}.{property.GetColumnName()}")) property.SetColumnType("date");
        }
        foreach (var entity in modelBuilder.Model.GetEntityTypes())
        {
            // Text ids are made by the app (the database has no default for them).
            var key = entity.FindPrimaryKey();
            if (key is { Properties.Count: 1 } && key.Properties[0].ClrType == typeof(string))
            {
                key.Properties[0].ValueGenerated = Microsoft.EntityFrameworkCore.Metadata.ValueGenerated.OnAdd;
                key.Properties[0].SetValueGeneratorFactory((_, _) => new StringIdGenerator());
            }
            foreach (var property in entity.GetProperties())
            {
                if (property.ClrType == typeof(DateTime)) property.SetValueConverter(utc);
                else if (property.ClrType == typeof(DateTime?)) property.SetValueConverter(utcNullable);
            }
        }
    }

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        Stamp();
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        Stamp();
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    /// <summary>A new id for every new row that has none, and the time stamps.</summary>
    private void Stamp()
    {
        var now = DateTime.UtcNow;
        foreach (EntityEntry entry in ChangeTracker.Entries())
        {
            if (entry.State == EntityState.Added)
            {
                var id = entry.Metadata.FindProperty("Id");
                if (id?.ClrType == typeof(string) && string.IsNullOrEmpty(entry.Property("Id").CurrentValue as string))
                    entry.Property("Id").CurrentValue = NewId();
                SetIfPresent(entry, "CreatedAt", now, onlyIfDefault: true);
                SetIfPresent(entry, "UpdatedAt", now, onlyIfDefault: false);
            }
            else if (entry.State == EntityState.Modified)
            {
                SetIfPresent(entry, "UpdatedAt", now, onlyIfDefault: false);
            }
        }
    }

    private static void SetIfPresent(EntityEntry entry, string name, DateTime value, bool onlyIfDefault)
    {
        var p = entry.Metadata.FindProperty(name);
        if (p == null || p.ClrType != typeof(DateTime)) return;
        var prop = entry.Property(name);
        if (onlyIfDefault && prop.CurrentValue is DateTime d && d != default) return;
        prop.CurrentValue = value;
    }

    /// <summary>Ids are text: 32 hex characters, like a Guid without dashes (existing rows keep their old ids).</summary>
    public static string NewId() => Guid.NewGuid().ToString("N");
}

/// <summary>New text ids: 32 hex characters.</summary>
public sealed class StringIdGenerator : Microsoft.EntityFrameworkCore.ValueGeneration.ValueGenerator<string>
{
    public override bool GeneratesTemporaryValues => false;
    public override string Next(EntityEntry entry) => SoloScrumDbContext.NewId();
}
