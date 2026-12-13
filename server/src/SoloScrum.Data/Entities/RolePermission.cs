using System;
using System.Collections.Generic;

namespace SoloScrum.Data.Entities;

public partial class RolePermission
{
    public string Id { get; set; } = null!;

    public string RoleId { get; set; } = null!;

    public string Permission { get; set; } = null!;

    public virtual Role Role { get; set; } = null!;
}
