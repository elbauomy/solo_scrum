using System;
using System.Collections.Generic;

namespace SoloScrum.Data.Entities;

public partial class SprintCommitment
{
    public string Id { get; set; } = null!;

    public string SprintId { get; set; } = null!;

    public string WorkItemId { get; set; } = null!;

    public double Hours { get; set; }

    public bool CarriedOver { get; set; }

    public virtual Sprint Sprint { get; set; } = null!;

    public virtual WorkItem WorkItem { get; set; } = null!;
}
