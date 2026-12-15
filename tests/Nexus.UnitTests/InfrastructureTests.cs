using Nexus.Infrastructure;
using Nexus.Infrastructure.Images;
using Nexus.Infrastructure.Tenancy;
using VipsImage = NetVips.Image;

namespace Nexus.UnitTests;

public sealed class InfrastructureTests
{
    [Theory]
    [InlineData("WWW.OvulineNexus.com.", "ovulinenexus.com")]
    [InlineData("ovulinenexus.nexus.test:443", "ovulinenexus.nexus.test:443")]
    [InlineData("  ", null)]
    public void Hosts_normalize(string input, string? expected) => Assert.Equal(expected, TenantResolver.Normalize(input));

    [Fact]
    public void Neon_style_urls_become_npgsql_connection_strings()
    {
        var cs = DatabaseUrl.ToConnectionString("postgresql://user:p%40ss@ep-x.eu-central-1.aws.neon.tech/nexus?sslmode=require&channel_binding=require");

        Assert.Contains("Host=ep-x.eu-central-1.aws.neon.tech", cs);
        Assert.Contains("Password=p@ss", cs);
        Assert.Contains("SSL Mode=Require", cs);
        Assert.Equal("Host=x", DatabaseUrl.ToConnectionString("Host=x"));
    }

    [Fact]
    public async Task Variants_are_webp_never_upscaled_and_have_no_metadata()
    {
        var jpeg = Jpeg(1200, 800, orientation: 1);
        Assert.Contains("exif-ifd3-GPSLatitudeRef", VipsImage.NewFromBuffer(jpeg).GetFields()); // the test photo carries a location

        var result = await new VipsImageProcessor().CreateVariantsAsync(new MemoryStream(jpeg), [480, 960, 1920], CancellationToken.None);

        Assert.Equal((1200, 800), (result.Width, result.Height));
        Assert.Equal([480, 960, 1200], result.Variants.Select(v => v.Width));
        foreach (var variant in result.Variants)
        {
            using var decoded = VipsImage.NewFromBuffer(variant.WebpBytes);
            Assert.Equal("webpload_buffer", decoded.Get("vips-loader"));
            Assert.Equal(variant.Width, decoded.Width);
            Assert.DoesNotContain(decoded.GetFields(), f => f.StartsWith("exif", StringComparison.Ordinal) || f.StartsWith("xmp", StringComparison.Ordinal) || f.StartsWith("iptc", StringComparison.Ordinal));
        }
    }

    [Fact]
    public async Task Sideways_phone_photos_are_turned_upright()
    {
        // Stored 1200x800 with EXIF orientation 6 (rotate 90 degrees): the photo is really 800 wide, 1200 tall.
        var jpeg = Jpeg(1200, 800, orientation: 6);

        var result = await new VipsImageProcessor().CreateVariantsAsync(new MemoryStream(jpeg), [480, 960, 1920], CancellationToken.None);

        Assert.Equal((800, 1200), (result.Width, result.Height));
        Assert.Equal([480, 800], result.Variants.Select(v => v.Width));
        using var largest = VipsImage.NewFromBuffer(result.Variants[^1].WebpBytes);
        Assert.Equal((800, 1200), (largest.Width, largest.Height));
        Assert.DoesNotContain("orientation", largest.GetFields());
    }

    [Fact]
    public async Task Files_that_are_not_images_are_rejected()
    {
        await Assert.ThrowsAnyAsync<Exception>(() =>
            new VipsImageProcessor().CreateVariantsAsync(new MemoryStream("not an image"u8.ToArray()), [480], CancellationToken.None));
    }

    /// <summary>A JPEG with an EXIF orientation and a GPS tag, like a phone photo.</summary>
    private static byte[] Jpeg(int width, int height, int orientation)
    {
        using var image = (VipsImage.Black(width, height, bands: 3) + 120).Cast(NetVips.Enums.BandFormat.Uchar);
        using var tagged = image.Mutate(m =>
        {
            m.Set(NetVips.GValue.GIntType, "orientation", orientation);
            m.Set(NetVips.GValue.GStrType, "exif-ifd3-GPSLatitudeRef", "N");
        });
        return tagged.JpegsaveBuffer();
    }
}
