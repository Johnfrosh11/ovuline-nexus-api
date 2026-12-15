using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Nexus.Domain.Posts;
using Nexus.Domain.Social;
using Nexus.Infrastructure.Social.Zernio;

namespace Nexus.UnitTests;

public sealed class ZernioTests
{
    private const string Secret = "whsec_dGVzdC1zZWNyZXQtdGVzdC1zZWNyZXQtdGVzdC1zZWM=";
    private static readonly DateTimeOffset Now = DateTimeOffset.FromUnixTimeSeconds(1_800_000_000);

    [Fact]
    public void V2_signature_over_id_timestamp_and_body_verifies()
    {
        const string body = """{"id":"evt_1","type":"post.published"}""";
        var ts = Now.ToUnixTimeSeconds().ToString();
        var sig = "v1," + Convert.ToBase64String(HMACSHA256.HashData(Convert.FromBase64String(Secret[6..]), Encoding.UTF8.GetBytes($"evt_1.{ts}.{body}")));

        Assert.True(ZernioWebhook.Verify(Secret, body, "evt_1", ts, $"v1,bm9wZQ== {sig}", null, Now));
        Assert.False(ZernioWebhook.Verify(Secret, body + " ", "evt_1", ts, sig, null, Now));
        Assert.False(ZernioWebhook.Verify(Secret, body, "evt_1", ts, sig, null, Now.AddMinutes(10))); // replayed too late
    }

    [Fact]
    public void V1_hex_signature_with_a_text_secret_verifies()
    {
        const string secret = "plain-text-secret";
        const string body = """{"id":"e","event":"post.failed"}""";
        var hex = Convert.ToHexString(HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), Encoding.UTF8.GetBytes(body))).ToLowerInvariant();

        Assert.True(ZernioWebhook.Verify(secret, body, null, null, null, hex, Now));
        Assert.False(ZernioWebhook.Verify(secret, body, null, null, null, new string('0', 64), Now));
        Assert.False(ZernioWebhook.Verify(string.Empty, body, null, null, null, hex, Now)); // no secret, no trust
    }

    [Fact]
    public void Parses_v2_and_v1_post_and_account_events()
    {
        var v2 = ZernioWebhook.Parse("""{"id":"e2","type":"post.partial","data":{"object":{"id":"post_9"}}}""", "hdr-id");
        Assert.Equal(("hdr-id", "post.partial", "post_9"), (v2!.EventId, v2.Type, v2.ExternalPostId));

        var v1 = ZernioWebhook.Parse("""{"id":"e1","event":"account.connected","profiles":[{"id":"prof_1","externalId":"t-1"}],"account":{"accountId":"a","profileId":"prof_1"}}""", null);
        Assert.Equal(("e1", "prof_1", "t-1"), (v1!.EventId, v1.ProfileId, v1.ExternalId));

        Assert.Null(ZernioWebhook.Parse("not json", null));
    }

    [Fact]
    public void Post_legs_map_to_hub_statuses()
    {
        var json = JsonNode.Parse("""
        {"id":"p1","platforms":[
          {"platform":"facebook","accountId":"a1","status":"published","platformPostId":"fb_1","platformPostUrl":"https://facebook.com/1","error":null},
          {"platform":"instagram","accountId":"a2","status":"failed","error":{"message":"Aspect ratio not supported"}},
          {"platform":"tiktok","accountId":"a3","status":"uploading"},
          {"platform":"twitter","accountId":"a4","status":"cancelled"},
          {"platform":"whatsapp","accountId":"a5","status":"published"}
        ]}
        """)!;

        var state = ZernioPublisher.ParsePost("p1", json);

        Assert.Equal(4, state.Targets.Count); // messaging targets are not posting targets
        Assert.Equal(PostTargetStatus.Posted, state.Targets.Single(t => t.Platform == SocialPlatform.Facebook).Status);
        Assert.Equal("Aspect ratio not supported", state.Targets.Single(t => t.Platform == SocialPlatform.Instagram).Error);
        Assert.Equal(PostTargetStatus.Pending, state.Targets.Single(t => t.Platform == SocialPlatform.TikTok).Status);
        Assert.Equal(PostTargetStatus.Failed, state.Targets.Single(t => t.Platform == SocialPlatform.X).Status);
    }

    [Theory]
    [InlineData(SocialPlatform.X, "twitter")]
    [InlineData(SocialPlatform.GoogleBusiness, "googlebusiness")]
    [InlineData(SocialPlatform.TikTok, "tiktok")]
    public void Platform_ids_round_trip(SocialPlatform platform, string zernio)
    {
        Assert.Equal(zernio, ZernioPublisher.ToZernio(platform));
        Assert.True(ZernioPublisher.TryFromZernio(zernio, out var back));
        Assert.Equal(platform, back);
    }
}
