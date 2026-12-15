using System.Net;
using Amazon.Runtime;
using Amazon.S3;
using Amazon.S3.Model;
using Microsoft.Extensions.Options;
using Nexus.Application.Abstractions;
using Nexus.Application.Common;

namespace Nexus.Infrastructure.Storage;

/// <summary>Cloudflare R2 through its S3-compatible API.</summary>
public sealed class R2MediaStorage : IMediaStorage, IDisposable
{
    private readonly AmazonS3Client _client;
    private readonly R2Options _options;
    private readonly Uri _publicBase;

    public R2MediaStorage(IOptions<StorageOptions> options)
    {
        _options = options.Value.R2;
        _client = new AmazonS3Client(
            new BasicAWSCredentials(_options.AccessKeyId, _options.SecretAccessKey),
            new AmazonS3Config
            {
                ServiceURL = $"https://{_options.AccountId}.r2.cloudflarestorage.com",
                AuthenticationRegion = "auto",
                ForcePathStyle = true,
                // R2 rejects the newer default checksum headers on presigned uploads.
                RequestChecksumCalculation = RequestChecksumCalculation.WHEN_REQUIRED,
                ResponseChecksumValidation = ResponseChecksumValidation.WHEN_REQUIRED,
            });
        _publicBase = new Uri(_options.PublicBaseUrl.TrimEnd('/') + "/");
    }

    public Uri CreateUploadUrl(string key, string contentType, TimeSpan lifetime) =>
        new(_client.GetPreSignedURL(new GetPreSignedUrlRequest
        {
            BucketName = _options.Bucket,
            Key = key,
            Verb = HttpVerb.PUT,
            ContentType = contentType,
            Expires = DateTime.UtcNow.Add(lifetime),
        }));

    public Uri CreateDownloadUrl(string key, TimeSpan lifetime) =>
        new(_client.GetPreSignedURL(new GetPreSignedUrlRequest
        {
            BucketName = _options.Bucket,
            Key = key,
            Verb = HttpVerb.GET,
            Expires = DateTime.UtcNow.Add(lifetime),
        }));

    public Uri GetPublicUrl(string key) => new(_publicBase, key);

    public async Task<ObjectInfo?> GetInfoAsync(string key, CancellationToken cancellationToken)
    {
        try
        {
            var meta = await _client.GetObjectMetadataAsync(_options.Bucket, key, cancellationToken);
            return new ObjectInfo(meta.ContentLength, meta.Headers.ContentType);
        }
        catch (AmazonS3Exception ex) when (ex.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }
        catch (AmazonServiceException ex)
        {
            throw new ProviderException("R2", ex.Message, retryable: true, ex);
        }
    }

    public async Task<Stream> OpenReadAsync(string key, CancellationToken cancellationToken)
    {
        try
        {
            using var response = await _client.GetObjectAsync(_options.Bucket, key, cancellationToken);
            var buffer = new MemoryStream();
            await response.ResponseStream.CopyToAsync(buffer, cancellationToken);
            buffer.Position = 0;
            return buffer;
        }
        catch (AmazonServiceException ex)
        {
            throw new ProviderException("R2", ex.Message, retryable: true, ex);
        }
    }

    public async Task PutAsync(string key, Stream content, string contentType, CancellationToken cancellationToken)
    {
        try
        {
            await _client.PutObjectAsync(new PutObjectRequest
            {
                BucketName = _options.Bucket,
                Key = key,
                InputStream = content,
                ContentType = contentType,
                // Variants never change in place (a new upload gets a new key), so cache them for a year.
                Headers = { CacheControl = "public, max-age=31536000, immutable" },
                DisablePayloadSigning = true,
            }, cancellationToken);
        }
        catch (AmazonServiceException ex)
        {
            throw new ProviderException("R2", ex.Message, retryable: true, ex);
        }
    }

    public async Task DeleteAsync(string key, CancellationToken cancellationToken)
    {
        try
        {
            await _client.DeleteObjectAsync(_options.Bucket, key, cancellationToken);
        }
        catch (AmazonServiceException ex)
        {
            throw new ProviderException("R2", ex.Message, retryable: true, ex);
        }
    }

    public void Dispose() => _client.Dispose();
}
