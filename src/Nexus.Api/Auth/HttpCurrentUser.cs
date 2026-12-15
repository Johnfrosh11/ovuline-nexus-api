using Microsoft.IdentityModel.JsonWebTokens;
using Nexus.Application.Abstractions;
using Nexus.Application.Common;
using Nexus.Domain.Identity;

namespace Nexus.Api.Auth;

public sealed class HttpCurrentUser(IHttpContextAccessor accessor) : ICurrentUser
{
    public Guid? UserId =>
        Guid.TryParse(accessor.HttpContext?.User.FindFirst(JwtRegisteredClaimNames.Sub)?.Value, out var id) ? id : null;

    public TenantRole? Role =>
        Enum.TryParse<TenantRole>(accessor.HttpContext?.User.FindFirst(NexusClaims.Role)?.Value, out var role) ? role : null;

    public Guid RequireUserId() => UserId ?? throw new UnauthorizedException("Please sign in.");
}
