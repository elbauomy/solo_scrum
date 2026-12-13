using System;
using System.Collections.Generic;

namespace SoloScrum.Data.Entities;

public partial class User
{
    public string Id { get; set; } = null!;

    public string Username { get; set; } = null!;

    public string DisplayName { get; set; } = null!;

    public string? Email { get; set; }

    public string? PasswordHash { get; set; }

    public bool MustChangePassword { get; set; }

    public bool Active { get; set; }

    public string RoleId { get; set; } = null!;

    public string? MemberId { get; set; }

    public int SessionVersion { get; set; }

    public DateTime? LastLoginAt { get; set; }

    public DateTime CreatedAt { get; set; }

    public DateTime UpdatedAt { get; set; }

    public int FailedSignIns { get; set; }

    public DateTime? LockedUntil { get; set; }

    public virtual Member? Member { get; set; }

    public virtual Role Role { get; set; } = null!;
}
