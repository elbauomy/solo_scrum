using System;
using System.Collections.Generic;

namespace SoloScrum.Data.Entities;

public partial class Holiday
{
    public string Id { get; set; } = null!;

    public DateTime Date { get; set; }

    public string Name { get; set; } = null!;

    public DateTime CreatedAt { get; set; }
}
