using Microsoft.AspNetCore.Mvc;
using SoloScrum.Api.Services;
using SoloScrum.Domain.Work;

namespace SoloScrum.Api.Controllers;

public sealed partial class ExportController
{
    private static IReadOnlyDictionary<string, object?> R(params (string K, object? V)[] values) => values.ToDictionary(v => v.K, v => v.V);

    [HttpGet("backlog")]
    public async Task<IActionResult> Backlog([FromQuery] BacklogFilters f)
    {
        await current.RequireViewAsync("backlog.view");
        var groups = await services.GetRequiredService<BacklogService>().LoadAsync(f);
        var rows = groups.SelectMany(g => g.Rows.Where(r => r.Matched).Select(r => R(
            ("lob", $"{g.Lob.Key} · {g.Lob.Name}"), ("id", r.Key), ("type", WorkItems.TypeLabel[r.Type]), ("title", r.Title),
            ("status", r.Type is "EPIC" or "FEATURE" ? "" : WorkItems.StatusLabel[r.Status]), ("priority", WorkItems.PriorityLabel[r.Priority]),
            ("assignee", r.AssigneeName ?? ""), ("estimate", r.Type == "TASK" ? r.EstimateHours : null), ("total", r.TotalHours), ("done", r.DoneHours),
            ("progress", r.Progress), ("blocked", r.Blocked ? (r.BlockedReason.Length > 0 ? r.BlockedReason : "Yes") : "")))).ToList();
        return File(Excel.Build([new Sheet("Backlog",
        [
            new("lob", "Line of Business"), new("id", "ID"), new("type", "Type"), new("title", "Title"), new("status", "Status"), new("priority", "Priority"),
            new("assignee", "Assignee"), new("estimate", "Estimate h", true), new("total", "Total task h", true), new("done", "Done task h", true),
            new("progress", "Progress %", true), new("blocked", "Blocked"),
        ], rows)]), "backlog");
    }

    [HttpGet("template")]
    public async Task<IActionResult> Template()
    {
        await current.RequireViewAsync("data.import");
        var cols = new List<Col>
        {
            new("type", "Type"), new("lob", "LOB Code"), new("title", "Title"), new("parent", "Parent"), new("priority", "Priority"),
            new("assignee", "Assignee"), new("estimate", "Estimate (h)", true), new("description", "Description"),
        };
        IReadOnlyDictionary<string, object?> Item(string type, string title, string parent, string priority, string assignee, double? estimate, string description) =>
            R(("type", type), ("lob", "RB"), ("title", title), ("parent", parent), ("priority", priority), ("assignee", assignee), ("estimate", estimate), ("description", description));
        var items = new Sheet("Items", cols,
        [
            Item("Epic", "Online onboarding", "", "High", "", null, "Example row: delete these examples before importing"),
            Item("Feature", "KYC check", "Online onboarding", "Medium", "", null, ""),
            Item("User Story", "Upload ID document", "KYC check", "Medium", "", null, "As a customer I can upload my ID"),
            Item("Task", "Build upload API", "Upload ID document", "Medium", "Sara Ali", 6, ""),
            Item("Bug", "Login button misaligned", "", "Low", "", null, ""),
            Item("Task", "Fix CSS", "Login button misaligned", "Low", "", 1.5, ""),
        ]);
        var help = new Sheet("How to fill", [new("c", "Column"), new("r", "Rules")],
        [
            R(("c", "Type"), ("r", "Epic, Feature, User Story (or Story), Bug or Task.")),
            R(("c", "LOB Code"), ("r", "The code of an existing line of business, e.g. RB.")),
            R(("c", "Title"), ("r", "Required, up to 200 characters.")),
            R(("c", "Parent"), ("r", "Required for Feature (an Epic) and Task (a Story or Bug). Optional for a Story or Bug (a Feature). Write the parent's title from an earlier row, or an existing ID such as RB-12. Leave empty for Epics.")),
            R(("c", "Priority"), ("r", "High, Medium or Low. Empty means Medium.")),
            R(("c", "Assignee"), ("r", "Tasks only. The exact name of a member of the squad that owns the line of business.")),
            R(("c", "Estimate (h)"), ("r", "Tasks only. Hours, e.g. 6 or 1.5.")),
            R(("c", "Description"), ("r", "Optional text.")),
            R(("c", "Order"), ("r", "Put a parent above its children. Nothing is imported if any row has an error.")),
        ]);
        return File(Excel.Build([items, help]), "import-template");
    }
}
