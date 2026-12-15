using System;
using System.Collections.Generic;

namespace SoloScrum.Data.Entities;

public partial class Release
{
    public string Id { get; set; } = null!;

    public string LobId { get; set; } = null!;

    public string Name { get; set; } = null!;

    public string Version { get; set; } = null!;

    public string Notes { get; set; } = null!;

    public DateTime TargetDate { get; set; }

    public DateTime? DeployedDate { get; set; }

    public DateTime CreatedAt { get; set; }

    public DateTime UpdatedAt { get; set; }

    public virtual LineOfBusiness Lob { get; set; } = null!;

    public virtual ICollection<ReleaseDateChange> ReleaseDateChange { get; set; } = new List<ReleaseDateChange>();

    public virtual ICollection<Sprint> Sprint { get; set; } = new List<Sprint>();
}
