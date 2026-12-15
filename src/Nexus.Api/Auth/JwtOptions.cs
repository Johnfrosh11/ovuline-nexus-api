namespace Nexus.Api.Auth;

public sealed class JwtOptions
{
    public const string Section = "Jwt";

    /// <summary>HMAC-SHA256 key, at least 32 bytes. Set from a Railway variable in production.</summary>
    public string SigningKey { get; set; } = string.Empty;

    public string Issuer { get; set; } = "nexus-api";
    public string Audience { get; set; } = "nexus-hub";
    public TimeSpan Lifetime { get; set; } = TimeSpan.FromHours(12);
}

public static class NexusClaims
{
    public const string TenantId = "tenant_id";
    public const string Role = "role";
    public const string SecurityStamp = "stamp";
}
