using System.Net;
using System.Net.Http.Json;
using Nexus.Application.Media;
using Nexus.Domain.Media;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

namespace Nexus.IntegrationTests;

public sealed class MediaTests(NexusApiFactory factory) : IClassFixture<NexusApiFactory>
{
    [Fact]
    public async Task Upload_complete_and_process_makes_webp_variants()
    {
        var t = await factory.CreateTenantAsync("media");
        var hub = factory.ClientFor(t, await factory.LoginAsync(t));
        var jpeg = MakeJpeg(1600, 900);

        var upload = await (await hub.PostAsJsonAsync("/api/hub/media/uploads", new CreateUploadRequest("hero.jpg", "image/jpeg", jpeg.Length)))
            .Content.ReadFromJsonAsync<CreateUploadResponse>(TestJson.Options);
        var put = new HttpRequestMessage(HttpMethod.Put, new Uri(upload!.UploadUrl).PathAndQuery) { Content = new ByteArrayContent(jpeg) };
        put.Content.Headers.ContentType = new("image/jpeg");
        Assert.Equal(HttpStatusCode.OK, (await factory.CreateClient().SendAsync(put)).StatusCode);

        var completed = await (await hub.PostAsJsonAsync($"/api/hub/media/{upload.AssetId}/complete", new CompleteUploadRequest("Lab bench", true)))
            .Content.ReadFromJsonAsync<MediaAssetDto>(TestJson.Options);
        Assert.Equal(MediaAssetStatus.Processing, completed!.Status);
        await factory.RunJobsAsync();

        var asset = Assert.Single((await hub.GetFromJsonAsync<List<MediaAssetDto>>("/api/hub/media", TestJson.Options))!);
        Assert.Equal(MediaAssetStatus.Ready, asset.Status);
        Assert.Equal(1600, asset.Width);
        Assert.Contains("480w", asset.Image!.SrcSet);
        Assert.Contains("1600w", asset.Image.SrcSet);
        Assert.DoesNotContain("1920w", asset.Image.SrcSet); // never upscaled
        Assert.Contains(t.Id.ToString(), asset.Image.Src); // stored under the tenant's own prefix
    }

    [Fact]
    public async Task Non_images_and_large_files_are_refused()
    {
        var t = await factory.CreateTenantAsync("mediarules");
        var hub = factory.ClientFor(t, await factory.LoginAsync(t));

        var pdf = await hub.PostAsJsonAsync("/api/hub/media/uploads", new CreateUploadRequest("x.pdf", "application/pdf", 1000));
        var huge = await hub.PostAsJsonAsync("/api/hub/media/uploads", new CreateUploadRequest("x.jpg", "image/jpeg", 11L * 1024 * 1024));

        Assert.Equal(HttpStatusCode.BadRequest, pdf.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, huge.StatusCode);
    }

    private static byte[] MakeJpeg(int width, int height)
    {
        using var image = new Image<Rgb24>(width, height, new Rgb24(14, 110, 107));
        using var stream = new MemoryStream();
        image.SaveAsJpeg(stream);
        return stream.ToArray();
    }
}
