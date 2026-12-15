using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Nexus.Application.Abstractions;
using Nexus.Application.Common;
using Nexus.Domain.Media;

namespace Nexus.Application.Media;

public sealed record CreateUploadRequest(string FileName, string ContentType, long SizeBytes);

public sealed record CreateUploadResponse(Guid AssetId, string UploadUrl, string ContentType, DateTimeOffset ExpiresAt);

public sealed record CompleteUploadRequest(string AltText, bool InGallery);

public sealed record UpdateMediaRequest(string AltText, bool InGallery);

public sealed record MediaAssetDto(
    Guid Id,
    MediaAssetStatus Status,
    string AltText,
    bool InGallery,
    int Width,
    int Height,
    long SizeBytes,
    DateTimeOffset UploadedAt,
    ImageDto? Image);

/// <summary>Turns an uploaded original into WebP variants. Implemented with libvips (NetVips).</summary>
public interface IImageProcessor
{
    Task<ProcessedImage> CreateVariantsAsync(Stream original, IReadOnlyList<int> widths, CancellationToken ct);
}

public sealed record ProcessedImage(int Width, int Height, IReadOnlyList<ImageVariant> Variants);

public sealed record ImageVariant(int Width, byte[] WebpBytes);

public sealed class MediaService(
    INexusDbContext db,
    ICurrentTenant currentTenant,
    IMediaStorage storage,
    IBackgroundJobs jobs,
    IImageProcessor images,
    MediaUrls urls,
    IOptions<MediaOptions> options,
    TimeProvider clock)
{
    /// <summary>Images only (scope doc: "The server accepts images only, up to 10 MB each").</summary>
    public static readonly IReadOnlyDictionary<string, string> ImageTypes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        ["image/jpeg"] = "jpg",
        ["image/png"] = "png",
        ["image/webp"] = "webp",
    };

    private readonly MediaOptions _options = options.Value;

    public async Task<CreateUploadResponse> CreateUploadAsync(CreateUploadRequest request, CancellationToken ct)
    {
        var tenantId = currentTenant.RequireTenantId();
        new Validator()
            .NotBlank(request.FileName, "fileName", 200)
            .Require(ImageTypes.ContainsKey(request.ContentType ?? string.Empty), "contentType", "Upload a JPEG, PNG or WebP image.")
            .Require(request.SizeBytes > 0 && request.SizeBytes <= _options.MaxImageBytes, "sizeBytes", $"Images can be up to {_options.MaxImageBytes / (1024 * 1024)} MB.")
            .ThrowIfInvalid();

        var asset = new MediaAsset
        {
            BlobPath = string.Empty,
            ContentType = request.ContentType!.ToLowerInvariant(),
            SizeBytes = request.SizeBytes,
            UploadedAt = clock.GetUtcNow(),
        };
        // The media bucket is public, so the original (which may still carry camera metadata) gets its own
        // folder and a random name: it cannot be worked out from the public variant addresses.
        var secret = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16));
        asset.BlobPath = $"tenants/{tenantId}/originals/{asset.Id}-{secret}.{ImageTypes[asset.ContentType]}";
        db.MediaAssets.Add(asset);
        await db.SaveChangesAsync(ct);

        var url = storage.CreateUploadUrl(asset.BlobPath, asset.ContentType, _options.UploadUrlLifetime);
        return new CreateUploadResponse(asset.Id, url.ToString(), asset.ContentType, clock.GetUtcNow() + _options.UploadUrlLifetime);
    }

    public async Task<MediaAssetDto> CompleteUploadAsync(Guid assetId, CompleteUploadRequest request, CancellationToken ct)
    {
        new Validator().NotBlank(request.AltText, "altText", 300).ThrowIfInvalid();

        var asset = await db.MediaAssets.SingleOrDefaultAsync(a => a.Id == assetId, ct) ?? throw new NotFoundException("Image");
        if (asset.Status != MediaAssetStatus.PendingUpload)
        {
            return ToDto(asset);
        }

        var info = await storage.GetInfoAsync(asset.BlobPath, ct)
            ?? throw new ValidationException("file", "The upload did not reach storage. Try again.");
        if (info.SizeBytes > _options.MaxImageBytes)
        {
            await storage.DeleteAsync(asset.BlobPath, ct);
            throw new ValidationException("file", $"Images can be up to {_options.MaxImageBytes / (1024 * 1024)} MB.");
        }

        asset.SizeBytes = info.SizeBytes;
        asset.AltText = request.AltText.Trim();
        asset.InGallery = request.InGallery;
        asset.Status = MediaAssetStatus.Processing;
        await db.SaveChangesAsync(ct);

        jobs.EnqueueImageVariants(asset.TenantId, asset.Id);
        return ToDto(asset);
    }

    /// <summary>Background job: makes WebP variants and strips metadata.</summary>
    public async Task ProcessVariantsAsync(Guid assetId, CancellationToken ct)
    {
        var asset = await db.MediaAssets.SingleOrDefaultAsync(a => a.Id == assetId, ct);
        if (asset is null || asset.Status == MediaAssetStatus.Ready)
        {
            return;
        }

        try
        {
            await using var original = await storage.OpenReadAsync(asset.BlobPath, ct);
            var processed = await images.CreateVariantsAsync(original, _options.VariantWidths, ct);

            var variants = new Dictionary<int, string>();
            foreach (var variant in processed.Variants)
            {
                var key = $"tenants/{asset.TenantId}/images/{asset.Id}/{variant.Width}.webp";
                using var content = new MemoryStream(variant.WebpBytes);
                await storage.PutAsync(key, content, "image/webp", ct);
                variants[variant.Width] = key;
            }

            asset.Width = processed.Width;
            asset.Height = processed.Height;
            asset.VariantsJson = Json.Serialize(variants);
            asset.Status = MediaAssetStatus.Ready;
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not ProviderException)
        {
            // Not an image the processor can read: mark it so the hub can show the error.
            asset.Status = MediaAssetStatus.Failed;
        }

        await db.SaveChangesAsync(ct);
    }

    public async Task<IReadOnlyList<MediaAssetDto>> ListAsync(CancellationToken ct)
    {
        var assets = await db.MediaAssets
            .Where(a => a.Status != MediaAssetStatus.PendingUpload)
            .OrderByDescending(a => a.UploadedAt)
            .ToListAsync(ct);
        return assets.Select(ToDto).ToList();
    }

    public async Task<MediaAssetDto> UpdateAsync(Guid assetId, UpdateMediaRequest request, CancellationToken ct)
    {
        new Validator().NotBlank(request.AltText, "altText", 300).ThrowIfInvalid();
        var asset = await db.MediaAssets.SingleOrDefaultAsync(a => a.Id == assetId, ct) ?? throw new NotFoundException("Image");
        asset.AltText = request.AltText.Trim();
        asset.InGallery = request.InGallery;
        await db.SaveChangesAsync(ct);
        return ToDto(asset);
    }

    public async Task DeleteAsync(Guid assetId, CancellationToken ct)
    {
        var asset = await db.MediaAssets.SingleOrDefaultAsync(a => a.Id == assetId, ct) ?? throw new NotFoundException("Image");

        var idText = assetId.ToString();
        var tenant = await db.Tenants.SingleAsync(t => t.Id == asset.TenantId, ct);
        var inUse = await db.SiteContents.AnyAsync(s => s.MediaAssetId == assetId, ct)
            || await db.Services.AnyAsync(s => s.MediaAssetId == assetId, ct)
            || tenant.BrandingJson.Contains(idText, StringComparison.OrdinalIgnoreCase);
        if (inUse)
        {
            throw new ConflictException("This image is used on your site. Replace it there first, then delete it.");
        }

        var keys = Json.Deserialize<Dictionary<int, string>>(asset.VariantsJson).Values.Append(asset.BlobPath).ToList();
        db.MediaAssets.Remove(asset);
        await db.SaveChangesAsync(ct);
        foreach (var key in keys)
        {
            await storage.DeleteAsync(key, ct);
        }
    }

    private MediaAssetDto ToDto(MediaAsset a) =>
        new(a.Id, a.Status, a.AltText, a.InGallery, a.Width, a.Height, a.SizeBytes, a.UploadedAt, urls.ToImage(a));
}
