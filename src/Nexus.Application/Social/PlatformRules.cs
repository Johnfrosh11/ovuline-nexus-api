using Nexus.Domain.Posts;
using Nexus.Domain.Social;

namespace Nexus.Application.Social;

public enum MediaRequirement
{
    None,
    ImageOrVideo,
    Video,
}

public sealed record PlatformRule(SocialPlatform Platform, string DisplayName, bool TextOnlyAllowed, MediaRequirement Needs, string ClientMustHave);

/// <summary>
/// What each network needs before a post can go to it, from the scope doc's
/// "Platform rules" table (source: Zernio platforms page).
/// </summary>
public static class PlatformRules
{
    private static readonly Dictionary<SocialPlatform, PlatformRule> Rules = new()
    {
        [SocialPlatform.Facebook] = new(SocialPlatform.Facebook, "Facebook", true, MediaRequirement.None, "A Facebook Page (not a personal profile)"),
        [SocialPlatform.Instagram] = new(SocialPlatform.Instagram, "Instagram", false, MediaRequirement.ImageOrVideo, "Business or Creator account"),
        [SocialPlatform.TikTok] = new(SocialPlatform.TikTok, "TikTok", false, MediaRequirement.ImageOrVideo, "TikTok account"),
        [SocialPlatform.X] = new(SocialPlatform.X, "X", true, MediaRequirement.None, "X account; posts cost API credits"),
        [SocialPlatform.YouTube] = new(SocialPlatform.YouTube, "YouTube", false, MediaRequirement.Video, "YouTube channel"),
        [SocialPlatform.LinkedIn] = new(SocialPlatform.LinkedIn, "LinkedIn", true, MediaRequirement.None, "LinkedIn profile or company page"),
        [SocialPlatform.Threads] = new(SocialPlatform.Threads, "Threads", true, MediaRequirement.None, "Threads account"),
        [SocialPlatform.Bluesky] = new(SocialPlatform.Bluesky, "Bluesky", true, MediaRequirement.None, "Bluesky account"),
        [SocialPlatform.Pinterest] = new(SocialPlatform.Pinterest, "Pinterest", false, MediaRequirement.ImageOrVideo, "Pinterest account with a board"),
        [SocialPlatform.Reddit] = new(SocialPlatform.Reddit, "Reddit", true, MediaRequirement.None, "Reddit account and target subreddit"),
        [SocialPlatform.GoogleBusiness] = new(SocialPlatform.GoogleBusiness, "Google Business Profile", true, MediaRequirement.None, "Verified Google Business Profile"),
        [SocialPlatform.Snapchat] = new(SocialPlatform.Snapchat, "Snapchat", false, MediaRequirement.ImageOrVideo, "Snapchat account; closed beta on Zernio"),
    };

    public static PlatformRule For(SocialPlatform platform) => Rules[platform];

    public static IReadOnlyCollection<PlatformRule> All => Rules.Values;

    /// <summary>Why a post with this media cannot go to the platform, or null when it can.</summary>
    public static string? WhyNot(SocialPlatform platform, IReadOnlyCollection<PostMediaType> media)
    {
        var rule = For(platform);
        var hasImage = media.Contains(PostMediaType.Image);
        var hasVideo = media.Contains(PostMediaType.Video);

        return rule.Needs switch
        {
            MediaRequirement.ImageOrVideo when !hasImage && !hasVideo => $"{rule.DisplayName} needs an image or a video.",
            MediaRequirement.Video when !hasVideo => $"{rule.DisplayName} needs a video.",
            _ => null,
        };
    }
}
