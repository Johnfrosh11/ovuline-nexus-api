namespace Nexus.Infrastructure.Storage;

public sealed class StorageOptions
{
    public const string Section = "Storage";

    /// <summary><c>R2</c> in production; <c>Local</c> for development and tests.</summary>
    public string Provider { get; set; } = "Local";

    public R2Options R2 { get; set; } = new();
    public LocalStorageOptions Local { get; set; } = new();
}

public sealed class R2Options
{
    public string AccountId { get; set; } = string.Empty;
    public string AccessKeyId { get; set; } = string.Empty;
    public string SecretAccessKey { get; set; } = string.Empty;
    public string Bucket { get; set; } = string.Empty;

    /// <summary>Public base URL of the bucket, e.g. <c>https://media.yourplatform.com</c> (an R2 custom domain behind Cloudflare).</summary>
    public string PublicBaseUrl { get; set; } = string.Empty;
}

public sealed class LocalStorageOptions
{
    public string RootPath { get; set; } = "./.media";

    /// <summary>Base URL of the API, which serves <c>/dev-media</c>.</summary>
    public string PublicBaseUrl { get; set; } = "http://localhost:5080";

    /// <summary>HMAC key for signed local upload/download links.</summary>
    public string SigningKey { get; set; } = "local-dev-signing-key-change-me";
}
