using SoloScrum.Domain.Work;

namespace SoloScrum.Tests;

public class WorkItemTests
{
    private static WorkItems.Node Task(double? h, bool done = false) => new("TASK", done ? "DONE" : "NEW", h, []);

    [Fact]
    public void Allows_the_agreed_parent_types_and_rejects_others()
    {
        Assert.Null(WorkItems.ValidateParent("EPIC", null));
        Assert.Null(WorkItems.ValidateParent("FEATURE", "EPIC"));
        Assert.Null(WorkItems.ValidateParent("STORY", "FEATURE"));
        Assert.Null(WorkItems.ValidateParent("STORY", null));
        Assert.Null(WorkItems.ValidateParent("BUG", null));
        Assert.Null(WorkItems.ValidateParent("TASK", "BUG"));
        Assert.Contains("must be placed under", WorkItems.ValidateParent("TASK", null));
        Assert.Contains("must be placed under", WorkItems.ValidateParent("FEATURE", null));
        Assert.Contains("cannot be placed under", WorkItems.ValidateParent("TASK", "EPIC"));
        Assert.Contains("cannot be placed under", WorkItems.ValidateParent("EPIC", "FEATURE"));
    }

    [Fact]
    public void Lists_child_types_and_workflows()
    {
        Assert.Equal(["FEATURE"], WorkItems.ChildTypesOf("EPIC"));
        Assert.Equal(["STORY", "BUG"], WorkItems.ChildTypesOf("FEATURE"));
        Assert.Equal(["TASK"], WorkItems.ChildTypesOf("STORY"));
        Assert.Empty(WorkItems.ChildTypesOf("TASK"));
        Assert.Equal(["NEW", "APPROVED", "COMMITTED", "DONE"], WorkItems.StatusesFor("STORY"));
        Assert.Equal(["NEW", "IN_PROGRESS", "DONE"], WorkItems.StatusesFor("TASK"));
        Assert.Empty(WorkItems.StatusesFor("EPIC"));
    }

    [Fact]
    public void Rolls_up_hours_and_falls_back_to_story_count()
    {
        var story = new WorkItems.Node("STORY", "COMMITTED", null, [Task(4, true), Task(6), Task(null)]);
        var bug = new WorkItems.Node("BUG", "DONE", null, [Task(2, true)]);
        var r = WorkItems.RollupOf(new WorkItems.Node("FEATURE", "NEW", null, [story, bug]));
        Assert.Equal(new WorkItems.Rollup(12, 6, 1, 2, 1), r);
        Assert.Equal(50, WorkItems.ProgressPercent(r));

        var f2 = new WorkItems.Node("FEATURE", "NEW", null, [new("STORY", "DONE", null, []), new("STORY", "NEW", null, [])]);
        Assert.Equal(50, WorkItems.ProgressPercent(WorkItems.RollupOf(f2)));
        Assert.Null(WorkItems.ProgressPercent(WorkItems.RollupOf(new("EPIC", "NEW", null, []))));
    }

    [Fact]
    public void Validates_lob_keys_and_ranks()
    {
        Assert.True(WorkItems.IsValidLobKey("RB"));
        Assert.True(WorkItems.IsValidLobKey("RETA2"));
        Assert.False(WorkItems.IsValidLobKey("R"));
        Assert.False(WorkItems.IsValidLobKey("2RB"));
        Assert.False(WorkItems.IsValidLobKey("TOOLONG1"));
        Assert.Equal(1, WorkItems.NextRank([]));
        Assert.Equal(6, WorkItems.NextRank([1, 5, 3]));
    }
}

public class ItemImportTests
{
    private static ItemImport.Context Ctx()
    {
        var c = new ItemImport.Context();
        c.LobsByKey["RB"] = new("lob1", "sq1");
        c.MembersByName["sara ali"] = [new("m1", new HashSet<string> { "sq1" })];
        c.MembersByName["omar"] = [new("m2", new HashSet<string> { "sq2" })];
        c.ExistingByKey["RB-5"] = new("story5", "STORY", "lob1");
        return c;
    }

    private static IReadOnlyDictionary<string, string> Row(params (string K, string V)[] values)
    {
        var d = new Dictionary<string, string> { ["Type"] = "", ["LOB Code"] = "RB", ["Title"] = "", ["Parent"] = "", ["Priority"] = "", ["Assignee"] = "", ["Estimate (h)"] = "", ["Description"] = "" };
        foreach (var (k, v) in values) d[k] = v;
        return d;
    }

    [Fact]
    public void Links_children_to_parents_from_earlier_rows()
    {
        var plan = ItemImport.PlanImport([
            Row(("Type", "Epic"), ("Title", "E")),
            Row(("Type", "Feature"), ("Title", "F"), ("Parent", "E")),
            Row(("Type", "User Story"), ("Title", "S"), ("Parent", "F")),
            Row(("Type", "Task"), ("Title", "T"), ("Parent", "S"), ("Assignee", "Sara Ali"), ("Estimate (h)", "6")),
        ], Ctx());
        Assert.Empty(plan.Errors);
        Assert.Equal(new ItemImport.ParentRef(null, 0), plan.Items[1].Parent);
        Assert.Equal("m1", plan.Items[3].AssigneeId);
        Assert.Equal(6, plan.Items[3].Estimate);
        Assert.Equal(new ItemImport.ParentRef(null, 2), plan.Items[3].Parent);
    }

    [Fact]
    public void Accepts_existing_ids_as_parents()
    {
        var plan = ItemImport.PlanImport([Row(("Type", "Task"), ("Title", "T"), ("Parent", "rb-5"))], Ctx());
        Assert.Empty(plan.Errors);
        Assert.Equal(new ItemImport.ParentRef("story5", null), plan.Items[0].Parent);
    }

    [Fact]
    public void Reports_clear_errors_with_spreadsheet_row_numbers()
    {
        var plan = ItemImport.PlanImport([
            Row(("Type", "Wizard"), ("Title", "x")),
            Row(("Type", "Task"), ("Title", "no parent")),
            Row(("Type", "Epic"), ("Title", "")),
            Row(("Type", "Task"), ("Title", "T"), ("Parent", "RB-5"), ("Assignee", "Omar")),
            Row(("Type", "Epic"), ("Title", "E"), ("Assignee", "Sara Ali")),
            Row(("Type", "Epic"), ("Title", "E2"), ("LOB Code", "ZZ")),
            Row(("Type", "Task"), ("Title", "T2"), ("Parent", "RB-5"), ("Estimate (h)", "abc")),
        ], Ctx());
        Assert.Equal([2, 3, 4, 5, 6, 7, 8], plan.Errors.Select(e => e.Row));
        Assert.Contains("Type must be", plan.Errors[0].Message);
        Assert.Contains("must be placed under", plan.Errors[1].Message);
        Assert.Contains("not a member of the squad", plan.Errors[3].Message);
        Assert.Contains("can only be set on tasks", plan.Errors[4].Message);
        Assert.Contains("no line of business", plan.Errors[5].Message);
    }

    [Fact]
    public void Rejects_wrong_parent_types_and_unknown_parents()
    {
        var plan = ItemImport.PlanImport([
            Row(("Type", "Epic"), ("Title", "E")),
            Row(("Type", "Task"), ("Title", "T"), ("Parent", "E")),
            Row(("Type", "Feature"), ("Title", "F"), ("Parent", "Nope")),
        ], Ctx());
        Assert.Equal([3, 4], plan.Errors.Select(e => e.Row));
    }
}
