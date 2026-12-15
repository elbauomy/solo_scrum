using System;
using System.Collections.Generic;

namespace SoloScrum.Data.Entities;

public partial class MemberLobAllocation
{
    public string Id { get; set; } = null!;

    public string MembershipId { get; set; } = null!;

    public string LobId { get; set; } = null!;

    public double WeeklyHours { get; set; }

    public virtual LineOfBusiness Lob { get; set; } = null!;

    public virtual SquadMembership Membership { get; set; } = null!;
}
