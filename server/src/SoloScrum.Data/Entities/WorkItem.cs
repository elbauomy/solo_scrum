using System;
using System.Collections.Generic;

namespace SoloScrum.Data.Entities;

public partial class WorkItem
{
    public string Id { get; set; } = null!;

    public string Type { get; set; } = null!;

    public int Number { get; set; }

    public string Title { get; set; } = null!;

    public string Description { get; set; } = null!;

    public string AcceptanceCriteria { get; set; } = null!;

    public string Status { get; set; } = null!;

    public string Priority { get; set; } = null!;

    public double Rank { get; set; }

    public string LobId { get; set; } = null!;

    public string? ParentId { get; set; }

    public string? AssigneeId { get; set; }

    public double? EstimateHours { get; set; }

    public bool Blocked { get; set; }

    public string BlockedReason { get; set; } = null!;

    public DateTime? DoneAt { get; set; }

    public string? SprintId { get; set; }

    public int? AdoId { get; set; }

    public string? AdoSnapshot { get; set; }

    public DateTime CreatedAt { get; set; }

    public DateTime UpdatedAt { get; set; }

    public virtual Member? Assignee { get; set; }

    public virtual ICollection<WorkItem> InverseParent { get; set; } = new List<WorkItem>();

    public virtual LineOfBusiness Lob { get; set; } = null!;

    public virtual WorkItem? Parent { get; set; }

    public virtual Sprint? Sprint { get; set; }

    public virtual ICollection<SprintCommitment> SprintCommitment { get; set; } = new List<SprintCommitment>();

    public virtual TaskBaseline? TaskBaseline { get; set; }

    public virtual ICollection<WorkItemHistory> WorkItemHistory { get; set; } = new List<WorkItemHistory>();
}
