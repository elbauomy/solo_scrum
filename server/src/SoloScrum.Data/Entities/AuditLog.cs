using System;
using System.Collections.Generic;

namespace SoloScrum.Data.Entities;

public partial class AuditLog
{
    public string Id { get; set; } = null!;

    public DateTime At { get; set; }

    public string? UserId { get; set; }

    public string? UserName { get; set; }

    public string? TypedUsername { get; set; }

    public string Action { get; set; } = null!;

    public string? RecordType { get; set; }

    public string? RecordId { get; set; }

    public string? RecordName { get; set; }

    public string? Details { get; set; }

    public string? Ip { get; set; }
}
