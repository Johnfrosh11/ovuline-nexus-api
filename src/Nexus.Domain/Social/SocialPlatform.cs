namespace Nexus.Domain.Social;

/// <summary>
/// Posting targets the hub supports. The string form (see <see cref="SocialPlatformNames"/>)
/// is the provider-neutral identifier stored in the database and used in the API.
/// </summary>
public enum SocialPlatform
{
    Facebook,
    Instagram,
    TikTok,
    X,
    YouTube,
    LinkedIn,
    Threads,
    Bluesky,
    Pinterest,
    Reddit,
    GoogleBusiness,
    Snapchat,
}

public static class SocialPlatformNames
{
    public static readonly IReadOnlyList<SocialPlatform> All = Enum.GetValues<SocialPlatform>();

    public static string ToSlug(this SocialPlatform platform) => platform switch
    {
        SocialPlatform.Facebook => "facebook",
        SocialPlatform.Instagram => "instagram",
        SocialPlatform.TikTok => "tiktok",
        SocialPlatform.X => "x",
        SocialPlatform.YouTube => "youtube",
        SocialPlatform.LinkedIn => "linkedin",
        SocialPlatform.Threads => "threads",
        SocialPlatform.Bluesky => "bluesky",
        SocialPlatform.Pinterest => "pinterest",
        SocialPlatform.Reddit => "reddit",
        SocialPlatform.GoogleBusiness => "googlebusiness",
        SocialPlatform.Snapchat => "snapchat",
        _ => throw new ArgumentOutOfRangeException(nameof(platform), platform, null),
    };

    public static bool TryParseSlug(string? slug, out SocialPlatform platform)
    {
        foreach (var candidate in All)
        {
            if (string.Equals(candidate.ToSlug(), slug, StringComparison.OrdinalIgnoreCase))
            {
                platform = candidate;
                return true;
            }
        }

        platform = default;
        return false;
    }
}
