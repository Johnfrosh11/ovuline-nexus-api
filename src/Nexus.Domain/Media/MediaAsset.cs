using Nexus.Domain.Common;

namespace Nexus.Domain.Media;

public enum MediaAssetStatus
{
    /// <summary>Presigned URL issued; the browser has not confirmed the upload.</summary>
    PendingUpload,

    /// <summary>Upload confirmed; variants are being generated.</summary>
    Processing,

    Ready,
    Failed,
}

/// <summary>An image in the tenant's media library.</summary>
public class MediaAsset : TenantEntity
{
    /// <summary>Object key of the original, under <c>tenants/{tenantId}/images/</c>.</summary>
    public required string BlobPath { get; set; }

    public required string ContentType { get; set; }

    /// <summary>JSON map of width → object key of each WebP variant.</summary>
    public string VariantsJson { get; set; } = "{}";

    public int Width { get; set; }
    public int Height { get; set; }
    public string AltText { get; set; } = string.Empty;
    public long SizeBytes { get; set; }
    public MediaAssetStatus Status { get; set; } = MediaAssetStatus.PendingUpload;

    /// <summary>Gallery membership; every image can also fill slots and posts.</summary>
    public bool InGallery { get; set; }

    public DateTimeOffset UploadedAt { get; set; } = DateTimeOffset.UtcNow;
}
