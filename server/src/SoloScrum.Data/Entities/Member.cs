using System;
using System.Collections.Generic;

namespace SoloScrum.Data.Entities;

public partial class Member
{
    public string Id { get; set; } = null!;

    public string Name { get; set; } = null!;

    public string Role { get; set; } = null!;

    public bool Active { get; set; }

    public DateTime CreatedAt { get; set; }

    public DateTime UpdatedAt { get; set; }

    public string Company { get; set; } = null!;

    public string EmployeeCode { get; set; } = null!;

    public DateTime? HiringDate { get; set; }

    public string Team { get; set; } = null!;

    public virtual ICollection<Leave> Leave { get; set; } = new List<Leave>();

    public virtual ICollection<SprintMemberPlan> SprintMemberPlan { get; set; } = new List<SprintMemberPlan>();

    public virtual ICollection<SprintMemberShare> SprintMemberShare { get; set; } = new List<SprintMemberShare>();

    public virtual ICollection<SquadMembership> SquadMembership { get; set; } = new List<SquadMembership>();

    public virtual ICollection<StandupEntry> StandupEntry { get; set; } = new List<StandupEntry>();

    public virtual User? User { get; set; }

    public virtual ICollection<UtilizationEntry> UtilizationEntry { get; set; } = new List<UtilizationEntry>();

    public virtual ICollection<WorkItem> WorkItem { get; set; } = new List<WorkItem>();
}
