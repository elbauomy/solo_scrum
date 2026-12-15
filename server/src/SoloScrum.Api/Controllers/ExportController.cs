using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SoloScrum.Api.Infrastructure;
using SoloScrum.Api.Services;
using SoloScrum.Data;
using SoloScrum.Domain.Common;
using SoloScrum.Domain.Security;

namespace SoloScrum.Api.Controllers;

/// <summary>Excel downloads. Each needs the permission of the page it comes from.</summary>
[ApiController]
[Route("api/export")]
public sealed partial class ExportController(SoloScrumDbContext db, CurrentUser current, AuditService audit, IServiceProvider services) : ControllerBase
{
    private new FileContentResult File(byte[] book, string name)
    {
        Response.Headers.CacheControl = "no-store";
        return File(book, Excel.ContentType, Excel.FileName(name));
    }

    [HttpGet("audit")]
    public async Task<IActionResult> Audit([FromQuery] string? from, [FromQuery] string? to, [FromQuery] string? user, [FromQuery] string? action)
    {
        var me = await current.RequireViewAsync("audit.view");
        var q = AuditEntry.BuildQuery(from, to, user, action, null, DateTime.UtcNow);
        var rows = db.AuditLog.AsNoTracking().Where(a => a.At >= q.Start && a.At < q.End);
        if (q.UserId != null) rows = rows.Where(a => a.UserId == q.UserId);
        if (q.Action != null) rows = rows.Where(a => a.Action == q.Action);
        var list = await rows.OrderByDescending(a => a.At).ThenByDescending(a => a.Id).Take(50_000).ToListAsync();
        var sheet = new Sheet("Audit log",
        [
            new("when", "When (Cairo)"), new("user", "User"), new("typed", "Typed user name"), new("action", "Action"), new("code", "Action code"),
            new("recordType", "Record type"), new("recordName", "Record"), new("recordId", "Record ID"), new("ip", "IP address"), new("details", "Details"),
        ],
        list.Select(r => (IReadOnlyDictionary<string, object?>)new Dictionary<string, object?>
        {
            ["when"] = Dates.FormatCairo(r.At), ["user"] = r.UserName ?? "", ["typed"] = r.TypedUsername ?? "", ["action"] = AuditEntry.Actions.GetValueOrDefault(r.Action, r.Action),
            ["code"] = r.Action, ["recordType"] = r.RecordType ?? "", ["recordName"] = r.RecordName ?? "", ["recordId"] = r.RecordId ?? "", ["ip"] = r.Ip ?? "", ["details"] = r.Details ?? "",
        }).ToList(), $"Cairo time, {q.From} to {q.To}");
        var book = Excel.Build([sheet]);
        await audit.RecordAsync(AuditService.For(me, "AUDIT_LOG_EXPORTED", "Audit log", null, null, new { from = q.From, to = q.To, user, action, rows = list.Count }));
        return File(book, "audit-log");
    }
}
