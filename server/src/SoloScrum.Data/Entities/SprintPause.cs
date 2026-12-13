using System;
using System.Collections.Generic;

namespace SoloScrum.Data.Entities;

public partial class SprintPause
{
    public string Id { get; set; } = null!;

    public string SprintId { get; set; } = null!;

    public DateTime StartDate { get; set; }

    public DateTime? ResumedOn { get; set; }

    public string Reason { get; set; } = null!;

    public int ExtendedByDays { get; set; }

    public DateTime CreatedAt { get; set; }

    public virtual Sprint Sprint { get; set; } = null!;
}
