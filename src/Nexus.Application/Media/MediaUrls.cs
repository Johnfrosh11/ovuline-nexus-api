using Nexus.Application.Abstractions;
using Nexus.Application.Common;
using Nexus.Domain.Media;

namespace Nexus.Application.Media;

/// <summary>An image ready to render: largest variant as <c>src</c>, all variants as <c>srcset</c>.</summary>
public sealed record ImageDto(Guid Id, string Src, string SrcSet, int Width, int Height, string Alt);

public sealed class MediaUrls(IMediaStorage storage)
{
    public ImageDto? ToImage(MediaAsset? asset)
    {
        if (asset is null || asset.Status != MediaAssetStatus.Ready)
        {
            return null;
        }

        var variants = Json.Deserialize<Dictionary<int, string>>(asset.VariantsJson);
        if (variants.Count == 0)
        {
            var original = storage.GetPublicUrl(asset.BlobPath).ToString();
            return new ImageDto(asset.Id, original, string.Empty, asset.Width, asset.Height, asset.AltText);
        }

        var ordered = variants.OrderBy(v => v.Key).ToList();
        var srcSet = string.Join(", ", ordered.Select(v => $"{storage.GetPublicUrl(v.Value)} {v.Key}w"));
        var src = storage.GetPublicUrl(ordered[^1].Value).ToString();
        return new ImageDto(asset.Id, src, srcSet, asset.Width, asset.Height, asset.AltText);
    }
}
