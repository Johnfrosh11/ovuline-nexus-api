namespace Nexus.Infrastructure.Social.Zernio;

public sealed class ZernioOptions
{
    public const string Section = "Zernio";

    /// <summary>API v2 base URL (docs.zernio.com: "Use API v2 for new integrations").</summary>
    public string BaseUrl { get; set; } = "https://api.zernio.com/v2/";

    public string ApiKey { get; set; } = string.Empty;

    /// <summary>
    /// Secret of the webhook endpoint. A <c>whsec_</c> secret (made by <c>POST /v2/webhooks</c>) is base64;
    /// any other value is used as text, as Zernio does.
    /// </summary>
    public string WebhookSecret { get; set; } = string.Empty;

    /// <summary>Development: use the in-memory fake instead of calling Zernio.</summary>
    public bool UseFake { get; set; }
}
