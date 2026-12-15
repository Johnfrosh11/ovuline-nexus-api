using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Nexus.Application.Posts;
using Nexus.Application.Social;
using Nexus.Domain.Posts;
using Microsoft.Extensions.DependencyInjection;

namespace Nexus.IntegrationTests;

/// <summary>Phase 1 goal: connect Facebook, Instagram and TikTok, switch them on, post once to all.</summary>
public sealed class PostingFlowTests(NexusApiFactory factory) : IClassFixture<NexusApiFactory>
{
    [Fact]
    public async Task Channels_start_off_and_connect_through_the_provider_link()
    {
        var t = await factory.CreateTenantAsync("channels");
        var hub = factory.ClientFor(t, await factory.LoginAsync(t));

        var channels = await hub.GetFromJsonAsync<List<ChannelDto>>("/api/hub/social/channels", TestJson.Options);
        Assert.Equal(12, channels!.Count);
        Assert.All(channels, c => Assert.False(c.IsEnabled));

        var connect = await hub.PostAsJsonAsync("/api/hub/social/channels/instagram/connect", new ConnectRequest($"https://{t.Host}/hub/social/callback"));
        connect.EnsureSuccessStatusCode();
        var link = await connect.Content.ReadFromJsonAsync<ConnectResponse>(TestJson.Options);
        Assert.StartsWith($"https://{t.Host}/hub/social/callback", link!.Url);

        var synced = await (await hub.PostAsync("/api/hub/social/sync", null)).Content.ReadFromJsonAsync<List<ChannelDto>>(TestJson.Options);
        Assert.True(synced!.Single(c => c.Platform == "instagram").IsLinked);
        Assert.False(synced!.Single(c => c.Platform == "tiktok").IsLinked);
    }

    [Fact]
    public async Task Connect_refuses_a_return_link_on_another_site()
    {
        var t = await factory.CreateTenantAsync("openredirect");
        var hub = factory.ClientFor(t, await factory.LoginAsync(t));

        var response = await hub.PostAsJsonAsync("/api/hub/social/channels/facebook/connect", new ConnectRequest("https://evil.example/steal"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Text_post_goes_to_facebook_skips_instagram_and_reports_status()
    {
        var t = await factory.CreateTenantAsync("posting");
        var hub = factory.ClientFor(t, await factory.LoginAsync(t));
        await ConnectAndEnableAsync(hub, t, "facebook", "instagram", "tiktok");

        var check = await (await hub.PostAsJsonAsync("/api/hub/posts/check", new CheckPostRequest("Hello", ["facebook", "instagram", "tiktok"], [])))
            .Content.ReadFromJsonAsync<CheckPostResponse>(TestJson.Options);
        Assert.True(check!.Platforms.Single(p => p.Platform == "facebook").WillSend);
        Assert.Equal("Instagram needs an image or a video.", check.Platforms.Single(p => p.Platform == "instagram").Reason);

        var created = await hub.PostAsJsonAsync("/api/hub/posts", new CreatePostRequest("Hello from the hub", ["facebook", "instagram", "tiktok"], [], null));
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var post = await created.Content.ReadFromJsonAsync<PostDto>(TestJson.Options);
        Assert.Equal(PostStatus.Sending, post!.Status);

        await factory.RunJobsAsync(); // publish
        await SendSignedWebhookAsync(post.Id, t);
        await factory.RunJobsAsync(); // sync status

        var done = await hub.GetFromJsonAsync<PostDto>($"/api/hub/posts/{post.Id}", TestJson.Options);
        Assert.Equal(PostStatus.Done, done!.Status);
        Assert.Equal(PostTargetStatus.Posted, done.Targets.Single(x => x.Platform == "facebook").Status);
        Assert.NotNull(done.Targets.Single(x => x.Platform == "facebook").PostUrl);
        Assert.Equal(PostTargetStatus.Skipped, done.Targets.Single(x => x.Platform == "instagram").Status);
    }

    [Fact]
    public async Task A_failure_on_one_network_marks_the_post_partly_failed()
    {
        var t = await factory.CreateTenantAsync("partial");
        var hub = factory.ClientFor(t, await factory.LoginAsync(t));
        await ConnectAndEnableAsync(hub, t, "facebook", "linkedin");

        var post = await (await hub.PostAsJsonAsync("/api/hub/posts", new CreatePostRequest("Testing #fail", ["facebook", "linkedin"], [], null)))
            .Content.ReadFromJsonAsync<PostDto>(TestJson.Options);
        await factory.RunJobsAsync();
        factory.Jobs.EnqueueSyncPostStatus(t.Id, post!.Id);
        await factory.RunJobsAsync();

        var result = await hub.GetFromJsonAsync<PostDto>($"/api/hub/posts/{post.Id}", TestJson.Options);
        Assert.Equal(PostStatus.PartlyFailed, result!.Status);
        Assert.Contains(result.Targets, x => x.Status == PostTargetStatus.Failed && x.Error is not null);
    }

    [Fact]
    public async Task Publishing_schedules_a_status_check_in_case_no_webhook_arrives()
    {
        var t = await factory.CreateTenantAsync("nowebhook");
        var hub = factory.ClientFor(t, await factory.LoginAsync(t));
        await ConnectAndEnableAsync(hub, t, "facebook");

        var post = await (await hub.PostAsJsonAsync("/api/hub/posts", new CreatePostRequest("No webhook", ["facebook"], [], null)))
            .Content.ReadFromJsonAsync<PostDto>(TestJson.Options);
        await factory.RunJobsAsync(); // publish, then the follow-up status check it schedules

        var result = await hub.GetFromJsonAsync<PostDto>($"/api/hub/posts/{post!.Id}", TestJson.Options);
        Assert.Equal(PostStatus.Done, result!.Status);
    }

    [Fact]
    public async Task Posting_needs_at_least_one_usable_network()
    {
        var t = await factory.CreateTenantAsync("nousable");
        var hub = factory.ClientFor(t, await factory.LoginAsync(t));

        var response = await hub.PostAsJsonAsync("/api/hub/posts", new CreatePostRequest("Hi", ["facebook"], [], null));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(0, factory.Jobs.Pending);
    }

    [Fact]
    public async Task Scheduled_post_can_be_cancelled_before_it_is_sent()
    {
        var t = await factory.CreateTenantAsync("schedule");
        var hub = factory.ClientFor(t, await factory.LoginAsync(t));
        await ConnectAndEnableAsync(hub, t, "facebook");

        var post = await (await hub.PostAsJsonAsync("/api/hub/posts", new CreatePostRequest("Later", ["facebook"], [], DateTimeOffset.UtcNow.AddDays(1))))
            .Content.ReadFromJsonAsync<PostDto>(TestJson.Options);
        Assert.Equal(PostStatus.Scheduled, post!.Status);

        var cancel = await hub.DeleteAsync($"/api/hub/posts/{post.Id}");

        Assert.Equal(HttpStatusCode.NoContent, cancel.StatusCode);
        Assert.Contains($"job-{post.Id}", factory.Jobs.Cancelled);
        while (factory.Jobs.TryDequeue(out _))
        {
        }
    }

    [Fact]
    public async Task Webhook_with_a_bad_signature_is_refused_and_duplicates_are_ignored()
    {
        var bad = new HttpRequestMessage(HttpMethod.Post, "/api/webhooks/zernio") { Content = new StringContent("""{"id":"e1","type":"post.published"}""", Encoding.UTF8, "application/json") };
        bad.Headers.Add("webhook-id", "e1");
        bad.Headers.Add("webhook-timestamp", DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString());
        bad.Headers.Add("webhook-signature", "v1,AAAA");
        Assert.Equal(HttpStatusCode.BadRequest, (await factory.CreateClient().SendAsync(bad)).StatusCode);

        var body = """{"id":"dup-1","type":"post.published","data":{"object":{"id":"unknown-post"}}}""";
        Assert.Equal(HttpStatusCode.OK, (await factory.CreateClient().SendAsync(Signed("dup-1", body))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await factory.CreateClient().SendAsync(Signed("dup-1", body))).StatusCode);
        var (scope, _) = factory.TenantDb(Guid.NewGuid());
        using (scope)
        {
            var db = scope.ServiceProvider.GetRequiredService<Nexus.Infrastructure.Persistence.NexusDbContext>();
            Assert.Equal(1, await db.ProcessedWebhookEvents.CountAsync(e => e.EventId == "dup-1"));
        }
    }

    private async Task ConnectAndEnableAsync(HttpClient hub, TestTenant t, params string[] platforms)
    {
        foreach (var platform in platforms)
        {
            (await hub.PostAsJsonAsync($"/api/hub/social/channels/{platform}/connect", new ConnectRequest($"https://{t.Host}/hub/social"))).EnsureSuccessStatusCode();
            (await hub.PutAsJsonAsync($"/api/hub/social/channels/{platform}", new SetChannelRequest(true))).EnsureSuccessStatusCode();
        }

        (await hub.PostAsync("/api/hub/social/sync", null)).EnsureSuccessStatusCode();
    }

    private async Task SendSignedWebhookAsync(Guid postId, TestTenant t)
    {
        var (scope, db) = factory.TenantDb(t.Id);
        string externalId;
        using (scope)
        {
            externalId = (await db.Posts.SingleAsync(p => p.Id == postId)).ExternalPostId!;
        }

        var eventId = Guid.NewGuid().ToString();
        var body = System.Text.Json.JsonSerializer.Serialize(new { id = eventId, type = "post.published", apiVersion = 2, data = new { @object = new { id = externalId } } });
        var response = await factory.CreateClient().SendAsync(Signed(eventId, body));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    private static HttpRequestMessage Signed(string id, string body)
    {
        var timestamp = DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString();
        var key = Convert.FromBase64String(NexusApiFactory.WebhookSecret["whsec_".Length..]);
        var signature = Convert.ToBase64String(HMACSHA256.HashData(key, Encoding.UTF8.GetBytes($"{id}.{timestamp}.{body}")));
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/webhooks/zernio") { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        request.Headers.Add("webhook-id", id);
        request.Headers.Add("webhook-timestamp", timestamp);
        request.Headers.Add("webhook-signature", $"v1,{signature}");
        return request;
    }
}
