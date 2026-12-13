using System;
using System.Collections.Generic;

namespace SoloScrum.Data.Entities;

public partial class LineOfBusiness
{
    public string Id { get; set; } = null!;

    public string Name { get; set; } = null!;

    public string Description { get; set; } = null!;

    public string SquadId { get; set; } = null!;

    public int? SprintLengthDays { get; set; }

    public string Code { get; set; } = null!;

    public int NextItemNumber { get; set; }

    public string? AdoProject { get; set; }

    public DateTime? AdoLastSyncAt { get; set; }

    public string? AdoLastResult { get; set; }

    public DateTime CreatedAt { get; set; }

    public DateTime UpdatedAt { get; set; }

    public virtual ICollection<MemberLobAllocation> MemberLobAllocation { get; set; } = new List<MemberLobAllocation>();

    public virtual ICollection<Release> Release { get; set; } = new List<Release>();

    public virtual ICollection<Sprint> Sprint { get; set; } = new List<Sprint>();

    public virtual Squad Squad { get; set; } = null!;

    public virtual ICollection<WorkItem> WorkItem { get; set; } = new List<WorkItem>();
}
