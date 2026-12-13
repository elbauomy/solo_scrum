using System;
using System.Collections.Generic;

namespace SoloScrum.Data.Entities;

public partial class SprintMemberShare
{
    public string Id { get; set; } = null!;

    public string SprintId { get; set; } = null!;

    public string MemberId { get; set; } = null!;

    public double SharePercent { get; set; }

    public virtual Member Member { get; set; } = null!;

    public virtual Sprint Sprint { get; set; } = null!;
}
