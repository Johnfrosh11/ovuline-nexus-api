using Nexus.Domain.Common;

namespace Nexus.Domain.Identity;

public enum TenantRole
{
    Owner,
    Editor,
}

public class TenantUser : TenantEntity
{
    public required string Email { get; set; }
    public required string DisplayName { get; set; }
    public string PasswordHash { get; set; } = string.Empty;
    public TenantRole Role { get; set; } = TenantRole.Editor;
    public bool IsActive { get; set; } = true;

    /// <summary>Bumped on password change so older tokens stop working.</summary>
    public int SecurityStamp { get; set; }

    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? LastLoginAt { get; set; }
}

public class PasswordResetToken : TenantEntity
{
    public Guid TenantUserId { get; set; }

    /// <summary>SHA-256 of the token sent by email; the token itself is never stored.</summary>
    public required string TokenHash { get; set; }

    public DateTimeOffset ExpiresAt { get; set; }
    public DateTimeOffset? UsedAt { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

/// <summary>Super-admin of the platform. Not tenant-owned. Used from Phase 2.</summary>
public class PlatformAdmin : Entity
{
    public required string Email { get; set; }
    public string PasswordHash { get; set; } = string.Empty;
}
