namespace Nexus.Application.Abstractions;

public sealed class PlatformOptions
{
    public const string Section = "Platform";

    /// <summary>Root domain for tenant subdomains, e.g. <c>yourplatform.com</c> → <c>ovulinenexus.yourplatform.com</c>.</summary>
    public string RootDomain { get; set; } = "localhost";

    /// <summary>Platform name used in emails.</summary>
    public string Name { get; set; } = "Nexus";

    /// <summary>Scheme used to build links to tenant sites (https in production).</summary>
    public string PublicScheme { get; set; } = "https";

    /// <summary>
    /// Development only: extra hosts that map to a tenant, e.g. <c>localhost:3000</c> → <c>ovulinenexus</c>.
    /// A list rather than a map because configuration keys cannot contain <c>:</c>.
    /// </summary>
    public List<HostAlias> DevHostAliases { get; set; } = [];
}

public sealed class HostAlias
{
    public string Host { get; set; } = string.Empty;
    public string Slug { get; set; } = string.Empty;
}

public sealed class MediaOptions
{
    public const string Section = "Media";

    public long MaxImageBytes { get; set; } = 10 * 1024 * 1024;
    public long MaxVideoBytes { get; set; } = 1024L * 1024 * 1024;
    public int[] VariantWidths { get; set; } = [480, 960, 1920];
    public TimeSpan UploadUrlLifetime { get; set; } = TimeSpan.FromMinutes(15);

    /// <summary>How long the posting provider can fetch a video or image from R2.</summary>
    public TimeSpan ProviderDownloadLifetime { get; set; } = TimeSpan.FromHours(6);
}
