using System;
using System.Collections.Generic;

namespace SoloScrum.Data.Entities;

public partial class SprintMemberPlan
{
    public string Id { get; set; } = null!;

    public string SprintId { get; set; } = null!;

    public string MemberId { get; set; } = null!;

    public double AvailabilityPct { get; set; }

    public double InitialHours { get; set; }

    public double MeetingsHours { get; set; }

    public double VacationHours { get; set; }

    public double ExcuseHours { get; set; }

    public double OtherHours { get; set; }

    public double CapacityHours { get; set; }

    public virtual Member Member { get; set; } = null!;

    public virtual Sprint Sprint { get; set; } = null!;
}
