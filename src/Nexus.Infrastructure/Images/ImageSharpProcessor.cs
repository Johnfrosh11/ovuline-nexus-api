using Nexus.Application.Media;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats.Webp;
using SixLabors.ImageSharp.Processing;

namespace Nexus.Infrastructure.Images;

/// <summary>Makes WebP variants with ImageSharp; strips EXIF (including GPS location) and other metadata.</summary>
public sealed class ImageSharpProcessor : IImageProcessor
{
    private static readonly WebpEncoder Encoder = new() { Quality = 80 };

    public async Task<ProcessedImage> CreateVariantsAsync(Stream original, IReadOnlyList<int> widths, CancellationToken ct)
    {
        using var image = await Image.LoadAsync(original, ct);

        // Apply the camera's orientation before the EXIF block that holds it is removed.
        image.Mutate(x => x.AutoOrient());
        image.Metadata.ExifProfile = null;
        image.Metadata.IptcProfile = null;
        image.Metadata.XmpProfile = null;
        image.Metadata.IccProfile = null;

        var width = image.Width;
        var height = image.Height;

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
            using var resized = image.Clone(x => x.Resize(new ResizeOptions { Size = new Size(target, 0), Mode = ResizeMode.Max }));
            using var output = new MemoryStream();
            await resized.SaveAsWebpAsync(output, Encoder, ct);
            variants.Add(new ImageVariant(target, output.ToArray()));
        }

        return new ProcessedImage(width, height, variants);
    }
}
