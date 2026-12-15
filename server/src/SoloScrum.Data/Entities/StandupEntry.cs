using System;
using System.Collections.Generic;

namespace SoloScrum.Data.Entities;

public partial class StandupEntry
{
    public string Id { get; set; } = null!;

    public DateTime Date { get; set; }

    public string SquadId { get; set; } = null!;

    public string MemberId { get; set; } = null!;

    public string Status { get; set; } = null!;

    public bool IsOff { get; set; }

    public string OffReason { get; set; } = null!;

    public string Yesterday { get; set; } = null!;

    public string Today { get; set; } = null!;

    public string Blockers { get; set; } = null!;

    public DateTime UpdatedAt { get; set; }

    public virtual Member Member { get; set; } = null!;

    public virtual Squad Squad { get; set; } = null!;
}
