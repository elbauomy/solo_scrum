using System;
using System.Collections.Generic;

namespace SoloScrum.Data.Entities;

public partial class Setting
{
    public int Id { get; set; }

    public string WorkingDays { get; set; } = null!;

    public double DefaultDailyHours { get; set; }

    public int DefaultSprintLengthDays { get; set; }

    public DateTime UpdatedAt { get; set; }

    public int IdleMinutes { get; set; }

    public int LockMinutes { get; set; }

    public int MaxFailedSignIns { get; set; }

    public int MinPasswordLength { get; set; }
}
