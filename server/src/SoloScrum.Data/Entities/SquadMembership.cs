using System;
using System.Collections.Generic;

namespace SoloScrum.Data.Entities;

public partial class SquadMembership
{
    public string Id { get; set; } = null!;

    public string MemberId { get; set; } = null!;

    public string SquadId { get; set; } = null!;

    public double WeeklyHours { get; set; }

    public virtual Member Member { get; set; } = null!;

    public virtual ICollection<MemberLobAllocation> MemberLobAllocation { get; set; } = new List<MemberLobAllocation>();

    public virtual Squad Squad { get; set; } = null!;
}
