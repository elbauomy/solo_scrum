using System;
using System.Collections.Generic;

namespace SoloScrum.Data.Entities;

public partial class Product
{
    public string Id { get; set; } = null!;

    public string Name { get; set; } = null!;

    public int SortOrder { get; set; }

    public bool Active { get; set; }

    public DateTime CreatedAt { get; set; }

    public DateTime UpdatedAt { get; set; }

    public virtual ICollection<UtilizationEntry> UtilizationEntry { get; set; } = new List<UtilizationEntry>();
}
