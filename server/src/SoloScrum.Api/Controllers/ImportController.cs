using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SoloScrum.Api.Infrastructure;
using SoloScrum.Api.Services;
using SoloScrum.Data;
using SoloScrum.Data.Entities;
using SoloScrum.Domain.Work;

namespace SoloScrum.Api.Controllers;

/// <summary>Work items from an Excel file: "check" validates, "import" adds them. Nothing is imported if any row has an error.</summary>
[ApiController]
[Route("api")]
public sealed class ImportController(SoloScrumDbContext db, CurrentUser current, AuditService audit) : ControllerBase
{
    private const long MaxBytes = 2 * 1024 * 1024;
    private const int MaxRows = 1000;

    [HttpGet("data/summary")]
    public async Task<IActionResult> Summary()
    {
        var me = await current.RequireViewAsync("data.import", "data.backup", "sprints.import");
        return Ok(new { items = await db.WorkItem.CountAsync(), sprints = await db.Sprint.CountAsync(), standups = await db.StandupEntry.CountAsync() });
    }

    [HttpPost("import/items")]
    [RequestSizeLimit(4 * 1024 * 1024)]
    public async Task<IActionResult> ImportItems([FromForm] IFormFile? file, [FromForm] string? mode)
    {
        var me = await current.RequirePermissionAsync("data.import");
        if (file is null || file.Length == 0) throw new UserException("Please choose an Excel (.xlsx) file.");
        if (!file.FileName.EndsWith(".xlsx", StringComparison.OrdinalIgnoreCase)) throw new UserException("The file must be an Excel .xlsx file.");
        if (file.Length > MaxBytes) throw new UserException("The file is larger than 2 MB.");
        var doImport = mode == "import";

        List<string> headers;
        List<IReadOnlyDictionary<string, string>> rows;
        try
        {
            await using var stream = file.OpenReadStream();
            using var ms = new MemoryStream();
            await stream.CopyToAsync(ms);
            ms.Position = 0;
            (headers, rows) = Excel.ReadFirstSheet(ms);
        }
        catch
        {
            throw new UserException("This file could not be read. Please use the template.");
        }
        var have = headers.Select(h => h.ToLowerInvariant()).ToHashSet();
        var missing = new[] { "Type", "LOB Code", "Title" }.Where(h => !have.Contains(h.ToLowerInvariant())).ToList();
        if (missing.Count > 0) throw new UserException($"The first row must contain these headings: {string.Join(", ", ItemImport.Columns)}. Missing: {string.Join(", ", missing)}.");
        if (rows.Count == 0) throw new UserException("The file has no rows to import.");
        if (rows.Count > MaxRows) throw new UserException($"Please import at most {MaxRows} rows at a time.");

        var lobs = await db.LineOfBusiness.AsNoTracking().Select(l => new { l.Id, l.Code, l.SquadId }).ToListAsync();
        var members = await db.Member.AsNoTracking().Where(m => m.Active).Select(m => new { m.Id, m.Name, squads = m.SquadMembership.Select(x => x.SquadId).ToList() }).ToListAsync();
        var existing = await db.WorkItem.AsNoTracking().Select(i => new { i.Id, i.Type, i.Title, i.Number, i.LobId }).ToListAsync();
        var keyOfLob = lobs.ToDictionary(l => l.Id, l => l.Code);
        var ctx = new ItemImport.Context();
        foreach (var l in lobs) ctx.LobsByKey[l.Code] = new(l.Id, l.SquadId);
        foreach (var m in members)
        {
            var k = m.Name.Trim().ToLowerInvariant();
            if (!ctx.MembersByName.TryGetValue(k, out var list)) ctx.MembersByName[k] = list = [];
            list.Add(new(m.Id, m.squads.ToHashSet()));
        }
        foreach (var i in existing)
        {
            ctx.ExistingByKey[WorkItems.ItemKey(keyOfLob.GetValueOrDefault(i.LobId, "?"), i.Number)] = new(i.Id, i.Type, i.LobId);
            var k = $"{i.LobId}|{i.Title.Trim().ToLowerInvariant()}";
            if (!ctx.ExistingByTitle.TryGetValue(k, out var list)) ctx.ExistingByTitle[k] = list = [];
            list.Add(new(i.Id, i.Type, i.LobId));
        }

        var plan = ItemImport.PlanImport(rows, ctx);
        if (plan.Errors.Count > 0)
            throw new UserException($"{plan.Errors.Count} row(s) have problems. Nothing was imported. Fix them and upload the file again.",
                plan.Errors.Take(50).Select(e => $"Row {e.Row}: {e.Message}").ToList());

        var counts = new List<(string Label, int N)>();
        foreach (var i in plan.Items)
        {
            var label = WorkItems.TypeLabel[i.Type];
            var at = counts.FindIndex(c => c.Label == label);
            if (at < 0) counts.Add((label, 1)); else counts[at] = (label, counts[at].N + 1);
        }
        var summary = string.Join(", ", counts.Select(c => $"{c.N} {c.Label}{(c.N == 1 ? "" : "s")}"));
        if (!doImport) return Ok(new { ok = true, message = $"The file is valid: {summary}. Click “Import” to add them." });

        await using var tx = await db.Database.BeginTransactionAsync();
        var ids = plan.Items.Select(_ => SoloScrumDbContext.NewId()).ToList();
        var existingParents = plan.Items.Where(p => p.Parent?.ExistingId != null).Select(p => p.Parent!.ExistingId!).Distinct().ToList();
        var lobIds = plan.Items.Select(p => p.LobId).Distinct().ToList();
        var perLob = plan.Items.GroupBy(p => p.LobId).ToDictionary(g => g.Key, g => g.Count());
        var sprintOf = new Dictionary<string, string?>();
        foreach (var chunk in existingParents.Chunk(1000))
            foreach (var p in await db.WorkItem.AsNoTracking().Where(i => chunk.Contains(i.Id)).Select(i => new { i.Id, i.SprintId }).ToListAsync())
                sprintOf[p.Id] = p.SprintId;
        var lastRank = new Dictionary<string, double>();
        foreach (var r in await db.WorkItem.AsNoTracking().Where(i => lobIds.Contains(i.LobId) && i.ParentId == null)
                     .GroupBy(i => i.LobId).Select(g => new { g.Key, max = g.Max(i => i.Rank) }).ToListAsync())
            lastRank[$"{r.Key}|"] = r.max;
        foreach (var chunk in existingParents.Chunk(1000))
            foreach (var r in await db.WorkItem.AsNoTracking().Where(i => i.ParentId != null && chunk.Contains(i.ParentId))
                         .GroupBy(i => new { i.LobId, i.ParentId }).Select(g => new { g.Key.LobId, g.Key.ParentId, max = g.Max(i => i.Rank) }).ToListAsync())
                lastRank[$"{r.LobId}|{r.ParentId}"] = r.max;
        var nextNumber = new Dictionary<string, int>();
        foreach (var lobId in lobIds)
        {
            var next = await db.Database
                .SqlQuery<int>($"UPDATE [LineOfBusiness] SET [nextItemNumber] = [nextItemNumber] + {perLob[lobId]} OUTPUT inserted.[nextItemNumber] AS [Value] WHERE [id] = {lobId}")
                .ToListAsync();
            nextNumber[lobId] = next[0] - perLob[lobId];
        }
        var now = DateTime.UtcNow;
        for (var i = 0; i < plan.Items.Count; i++)
        {
            var p = plan.Items[i];
            var parentId = p.Parent is null ? null : p.Parent.ExistingId ?? ids[p.Parent.Index!.Value];
            var sprintId = p.Type == "TASK" && parentId != null ? sprintOf.GetValueOrDefault(parentId) : null;
            var rankKey = $"{p.LobId}|{parentId}";
            var rank = WorkItems.NextRank(lastRank.TryGetValue(rankKey, out var lr) ? [lr] : []);
            lastRank[rankKey] = rank;
            var number = nextNumber[p.LobId]++;
            sprintOf[ids[i]] = sprintId;
            db.WorkItem.Add(new WorkItem
            {
                Id = ids[i], Type = p.Type, Number = number, Title = p.Title, Description = p.Description, AcceptanceCriteria = "", Status = "NEW", Priority = p.Priority,
                LobId = p.LobId, ParentId = parentId, AssigneeId = p.AssigneeId, EstimateHours = p.Estimate, SprintId = sprintId, Rank = rank, BlockedReason = "",
            });
            db.WorkItemHistory.Add(new WorkItemHistory { WorkItemId = ids[i], Field = "created", NewValue = p.Type, ChangedById = me.Id, ChangedAt = now });
            if (sprintId != null) db.WorkItemHistory.Add(new WorkItemHistory { WorkItemId = ids[i], Field = "sprint", NewValue = sprintId, ChangedById = me.Id, ChangedAt = now });
        }
        audit.Add(AuditService.For(me, "WORK_ITEMS_IMPORTED", "Work items", null, null, new { items = plan.Items.Count, summary }));
        await db.SaveChangesAsync();
        await tx.CommitAsync();
        return Ok(new { ok = true, message = $"Imported {summary}." });
    }
}
