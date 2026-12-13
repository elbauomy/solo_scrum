using System;
using System.Collections.Generic;

namespace SoloScrum.Data.Entities;

public partial class TaskBaseline
{
    public string Id { get; set; } = null!;

    public string WorkItemId { get; set; } = null!;

    public DateTime BaselineStart { get; set; }

    public DateTime BaselineEnd { get; set; }

    public DateTime AcceptedAt { get; set; }

    public virtual WorkItem WorkItem { get; set; } = null!;
}
