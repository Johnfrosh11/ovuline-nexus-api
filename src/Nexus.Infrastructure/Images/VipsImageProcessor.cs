using Nexus.Application.Media;
using NetVips;
using VipsImage = NetVips.Image;

namespace Nexus.Infrastructure.Images;

/// <summary>
/// Makes WebP variants with libvips (NetVips, MIT; libvips, LGPL; no licence key needed).
/// Photos are turned upright from their EXIF orientation and converted to sRGB, and every
/// variant is saved without metadata, so EXIF (including GPS location), XMP and IPTC never
/// reach the public site.
/// </summary>
public sealed class VipsImageProcessor : IImageProcessor
{
    private const int WebpQuality = 80;

    /// <summary>Upper bound for the height so thumbnail sizes by width only.</summary>
    private const int Unbounded = 100_000;

    static VipsImageProcessor()
    {
        // Each upload is processed once; libvips' operation cache would only hold memory.
        Cache.Max = 0;
    }

    public async Task<ProcessedImage> CreateVariantsAsync(Stream original, IReadOnlyList<int> widths, CancellationToken ct)
    {
        using var buffer = new MemoryStream();
        await original.CopyToAsync(buffer, ct);
        var bytes = buffer.ToArray();
        return await Task.Run(() => CreateVariants(bytes, widths, ct), ct);
    }

    private static ProcessedImage CreateVariants(byte[] bytes, IReadOnlyList<int> widths, CancellationToken ct)
    {
        var (width, height) = UprightSize(bytes);

        // Never upscale: keep the widths below the original, plus the original width when it is smaller than the largest.
        var targets = widths.Where(w => w < width).ToList();
        if (targets.Count == 0 || width < widths.Max())
        {
            targets.Add(width);
        }

        var variants = new List<ImageVariant>();
        foreach (var target in targets.Distinct().Order())
        {
            ct.ThrowIfCancellationRequested();

            // thumbnail applies the EXIF orientation, imports any ICC profile to sRGB, and shrinks
            // while decoding, so large photos are never fully expanded in memory.
            using var resized = VipsImage.ThumbnailBuffer(bytes, target, height: Unbounded, size: Enums.Size.Down);
            var webp = resized.WebpsaveBuffer(q: WebpQuality, keep: Enums.ForeignKeep.None);
            variants.Add(new ImageVariant(resized.Width, webp));
        }

        return new ProcessedImage(width, height, variants);
    }

    /// <summary>The original's size once turned upright (orientations 5-8 swap width and height).</summary>
    private static (int Width, int Height) UprightSize(byte[] bytes)
    {
        using var header = VipsImage.NewFromBuffer(bytes);
        var orientation = header.Contains("orientation") ? Convert.ToInt32(header.Get("orientation")) : 1;
        return orientation is >= 5 and <= 8 ? (header.Height, header.Width) : (header.Width, header.Height);
    }
}
