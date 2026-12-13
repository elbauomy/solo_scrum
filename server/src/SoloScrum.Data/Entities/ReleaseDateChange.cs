using System;
using System.Collections.Generic;

namespace SoloScrum.Data.Entities;

public partial class ReleaseDateChange
{
    public string Id { get; set; } = null!;

    public string ReleaseId { get; set; } = null!;

    public DateTime OldDate { get; set; }

    public DateTime NewDate { get; set; }

    public string Reason { get; set; } = null!;

    public DateTime ChangedAt { get; set; }

    public virtual Release Release { get; set; } = null!;
}
