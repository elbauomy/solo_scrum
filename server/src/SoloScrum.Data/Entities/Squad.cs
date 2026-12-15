using System;
using System.Collections.Generic;

namespace SoloScrum.Data.Entities;

public partial class Squad
{
    public string Id { get; set; } = null!;

    public string Name { get; set; } = null!;

    public string Description { get; set; } = null!;

    public int? SprintLengthDays { get; set; }

    public DateTime CreatedAt { get; set; }

    public DateTime UpdatedAt { get; set; }

    public virtual ICollection<LineOfBusiness> LineOfBusiness { get; set; } = new List<LineOfBusiness>();

    public virtual ICollection<SquadMembership> SquadMembership { get; set; } = new List<SquadMembership>();

    public virtual ICollection<StandupEntry> StandupEntry { get; set; } = new List<StandupEntry>();
}
