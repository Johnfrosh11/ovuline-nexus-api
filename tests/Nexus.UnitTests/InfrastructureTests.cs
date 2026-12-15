using Nexus.Infrastructure;
using Nexus.Infrastructure.Images;
using Nexus.Infrastructure.Tenancy;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Metadata.Profiles.Exif;
using SixLabors.ImageSharp.PixelFormats;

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
    public async Task Variants_are_webp_never_upscaled_and_have_no_exif()
    {
        using var source = new Image<Rgb24>(1200, 800);
        var exif = new ExifProfile();
        exif.SetValue(ExifTag.GPSLatitudeRef, "N");
        source.Metadata.ExifProfile = exif;
        using var input = new MemoryStream();
        await source.SaveAsJpegAsync(input);
        input.Position = 0;

        var result = await new ImageSharpProcessor().CreateVariantsAsync(input, [480, 960, 1920], CancellationToken.None);

        Assert.Equal([480, 960, 1200], result.Variants.Select(v => v.Width));
        foreach (var variant in result.Variants)
        {
            using var decoded = Image.Load(variant.WebpBytes);
            Assert.Equal("image/webp", decoded.Metadata.DecodedImageFormat!.DefaultMimeType);
            Assert.Null(decoded.Metadata.ExifProfile);
        }
    }
}
