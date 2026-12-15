using System;
using System.Collections.Generic;

namespace SoloScrum.Data.Entities;

public partial class Sprint
{
    public string Id { get; set; } = null!;

    public string LobId { get; set; } = null!;

    public string Name { get; set; } = null!;

    public string Goal { get; set; } = null!;

    public DateTime StartDate { get; set; }

    public DateTime EndDate { get; set; }

    public string State { get; set; } = null!;

    public string? AdoPath { get; set; }

    public string? ReleaseId { get; set; }

    public DateTime? StartedAt { get; set; }

    public DateTime? ClosedAt { get; set; }

    public string? Result { get; set; }

    public DateTime CreatedAt { get; set; }

    public DateTime UpdatedAt { get; set; }

    public virtual LineOfBusiness Lob { get; set; } = null!;

    public virtual Release? Release { get; set; }

    public virtual ICollection<SprintCommitment> SprintCommitment { get; set; } = new List<SprintCommitment>();

    public virtual ICollection<SprintMemberPlan> SprintMemberPlan { get; set; } = new List<SprintMemberPlan>();

    public virtual ICollection<SprintMemberShare> SprintMemberShare { get; set; } = new List<SprintMemberShare>();

    public virtual ICollection<SprintPause> SprintPause { get; set; } = new List<SprintPause>();

    public virtual ICollection<WorkItem> WorkItem { get; set; } = new List<WorkItem>();
}
