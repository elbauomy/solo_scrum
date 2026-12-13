using System;
using System.Collections.Generic;

namespace SoloScrum.Data.Entities;

public partial class Leave
{
    public string Id { get; set; } = null!;

    public string MemberId { get; set; } = null!;

    public DateTime StartDate { get; set; }

    public DateTime EndDate { get; set; }

    public string Note { get; set; } = null!;

    public DateTime CreatedAt { get; set; }

    public virtual Member Member { get; set; } = null!;
}
