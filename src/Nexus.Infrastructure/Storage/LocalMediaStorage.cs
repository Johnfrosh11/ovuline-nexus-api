using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;
using Nexus.Application.Abstractions;

namespace Nexus.Infrastructure.Storage;

/// <summary>
/// Development and test storage on the local disk. Upload and download links point at the API's
/// <c>/dev-media</c> endpoint and are HMAC-signed with an expiry, like R2's presigned URLs.
/// </summary>
public sealed class LocalMediaStorage(IOptions<StorageOptions> options) : IMediaStorage
{
    private readonly LocalStorageOptions _options = options.Value.Local;

    public string RootPath => Path.GetFullPath(_options.RootPath);

    public Uri CreateUploadUrl(string key, string contentType, TimeSpan lifetime) => Signed("PUT", key, lifetime);

    public Uri CreateDownloadUrl(string key, TimeSpan lifetime) => Signed("GET", key, lifetime);

    public Uri GetPublicUrl(string key) => new($"{_options.PublicBaseUrl.TrimEnd('/')}/dev-media/{key}");

    public Task<ObjectInfo?> GetInfoAsync(string key, CancellationToken cancellationToken)
    {
        var path = PathFor(key);
        return Task.FromResult(File.Exists(path) ? new ObjectInfo(new FileInfo(path).Length, null) : null);
    }

    public Task<Stream> OpenReadAsync(string key, CancellationToken cancellationToken) =>
        Task.FromResult<Stream>(File.OpenRead(PathFor(key)));

    public async Task PutAsync(string key, Stream content, string contentType, CancellationToken cancellationToken)
    {
        var path = PathFor(key);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await using var file = File.Create(path);
        await content.CopyToAsync(file, cancellationToken);
    }

    public Task DeleteAsync(string key, CancellationToken cancellationToken)
    {
        File.Delete(PathFor(key));
        return Task.CompletedTask;
    }

    /// <summary>Checks a signed link's method, key and expiry.</summary>
    public bool Verify(string method, string key, long expires, string signature) =>
        expires >= DateTimeOffset.UtcNow.ToUnixTimeSeconds()
        && CryptographicOperations.FixedTimeEquals(
            Encoding.ASCII.GetBytes(Sign(method, key, expires)),
            Encoding.ASCII.GetBytes(signature ?? string.Empty));

    /// <summary>Maps a key to a file under the root, refusing anything that escapes it.</summary>
    public string PathFor(string key)
    {
        var root = RootPath;
        var path = Path.GetFullPath(Path.Combine(root, key));
        if (!path.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.Ordinal))
        {
            throw new ArgumentException("Invalid media key.", nameof(key));
        }

        return path;
    }

    private Uri Signed(string method, string key, TimeSpan lifetime)
    {
        var expires = DateTimeOffset.UtcNow.Add(lifetime).ToUnixTimeSeconds();
        return new Uri($"{_options.PublicBaseUrl.TrimEnd('/')}/dev-media/{key}?expires={expires}&sig={Sign(method, key, expires)}");
    }

    private string Sign(string method, string key, long expires)
    {
        using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(_options.SigningKey));
        return Convert.ToHexString(hmac.ComputeHash(Encoding.UTF8.GetBytes($"{method}\n{key}\n{expires}"))).ToLowerInvariant();
    }
}
