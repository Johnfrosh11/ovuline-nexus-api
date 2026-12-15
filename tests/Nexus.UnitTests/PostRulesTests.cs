using Nexus.Application.Posts;
using Nexus.Application.Social;
using Nexus.Domain.Posts;
using Nexus.Domain.Social;

namespace Nexus.UnitTests;

public sealed class PostRulesTests
{
    [Theory]
    [InlineData(SocialPlatform.Facebook, new PostMediaType[0], true)]
    [InlineData(SocialPlatform.Instagram, new PostMediaType[0], false)]
    [InlineData(SocialPlatform.Instagram, new[] { PostMediaType.Image }, true)]
    [InlineData(SocialPlatform.TikTok, new[] { PostMediaType.Video }, true)]
    [InlineData(SocialPlatform.YouTube, new[] { PostMediaType.Image }, false)]
    [InlineData(SocialPlatform.YouTube, new[] { PostMediaType.Video }, true)]
    public void Media_rules_follow_the_scope_table(SocialPlatform platform, PostMediaType[] media, bool allowed) =>
        Assert.Equal(allowed, PlatformRules.WhyNot(platform, media) is null);

    [Fact]
    public void Every_platform_has_a_rule() =>
        Assert.All(SocialPlatformNames.All, p => Assert.NotNull(PlatformRules.For(p)));

    [Theory]
    [InlineData(new[] { PostTargetStatus.Posted, PostTargetStatus.Posted }, PostStatus.Done)]
    [InlineData(new[] { PostTargetStatus.Posted, PostTargetStatus.Skipped }, PostStatus.Done)]
    [InlineData(new[] { PostTargetStatus.Posted, PostTargetStatus.Failed }, PostStatus.PartlyFailed)]
    [InlineData(new[] { PostTargetStatus.Failed, PostTargetStatus.Failed }, PostStatus.Failed)]
    [InlineData(new[] { PostTargetStatus.Posted, PostTargetStatus.Pending }, PostStatus.Sending)]
    public void Post_status_rolls_up_from_targets(PostTargetStatus[] targets, PostStatus expected) =>
        Assert.Equal(expected, PostService.RollUp(targets.Select(s => new PostTarget { Status = s })));
}
