using System;
using System.Collections.Generic;

namespace SoloScrum.Data.Entities;

public partial class UtilizationEntry
{
    public string Id { get; set; } = null!;

    public string MemberId { get; set; } = null!;

    public DateTime Date { get; set; }

    public string? ProductId { get; set; }

    public string Kind { get; set; } = null!;

    public string? SavedById { get; set; }

    public DateTime SavedAt { get; set; }

    public virtual Member Member { get; set; } = null!;

    public virtual Product? Product { get; set; }
}
