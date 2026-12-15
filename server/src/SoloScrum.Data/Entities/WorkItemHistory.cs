using System;
using System.Collections.Generic;

namespace SoloScrum.Data.Entities;

public partial class WorkItemHistory
{
    public string Id { get; set; } = null!;

    public string WorkItemId { get; set; } = null!;

    public string Field { get; set; } = null!;

    public string? OldValue { get; set; }

    public string? NewValue { get; set; }

    public DateTime ChangedAt { get; set; }

    public string? ChangedById { get; set; }

    public virtual WorkItem WorkItem { get; set; } = null!;
}
