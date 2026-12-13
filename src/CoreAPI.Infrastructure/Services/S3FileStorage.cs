using Amazon;
using Amazon.S3;
using Amazon.S3.Model;
using CoreAPI.Application.Abstractions;
using CoreAPI.Application.Options;
using Microsoft.Extensions.Options;

namespace CoreAPI.Infrastructure.Services;

/// <summary>Stores files in a private S3 bucket and hands out short-lived presigned links. Credentials: AWS default chain.</summary>
public sealed class S3FileStorage : IFileStorage, IDisposable
{
    private readonly S3Options _o;
    private readonly TimeProvider _clock;
    private readonly IAmazonS3? _s3;

    public S3FileStorage(IOptions<S3Options> options, TimeProvider clock)
    {
        _o = options.Value;
        _clock = clock;
        if (string.IsNullOrWhiteSpace(_o.BucketName)) return;
        var cfg = new AmazonS3Config { RegionEndpoint = RegionEndpoint.GetBySystemName(_o.Region) };
        if (!string.IsNullOrWhiteSpace(_o.ServiceUrl)) { cfg.ServiceURL = _o.ServiceUrl; cfg.ForcePathStyle = true; }
        _s3 = new AmazonS3Client(cfg);
    }

    public bool IsConfigured => _s3 is not null;

    private string Full(string key) => string.IsNullOrWhiteSpace(_o.KeyPrefix) ? key : $"{_o.KeyPrefix.Trim('/')}/{key}";

    public async Task PutAsync(string key, Stream content, string contentType, CancellationToken ct = default) =>
        await _s3!.PutObjectAsync(new PutObjectRequest
        {
            BucketName = _o.BucketName, Key = Full(key), InputStream = content, ContentType = contentType,
            ServerSideEncryptionMethod = ServerSideEncryptionMethod.AES256,
            AutoCloseStream = false,
        }, ct);

    public async Task DeleteAsync(string key, CancellationToken ct = default) =>
        await _s3!.DeleteObjectAsync(_o.BucketName, Full(key), ct);

    public (string Url, DateTimeOffset ExpiresAt) CreateDownloadUrl(string key)
    {
        var expires = _clock.GetUtcNow().AddMinutes(_o.UrlExpiryMinutes);
        var url = _s3!.GetPreSignedURL(new GetPreSignedUrlRequest
        {
            BucketName = _o.BucketName, Key = Full(key), Verb = HttpVerb.GET, Expires = expires.UtcDateTime,
        });
        return (url, expires);
    }

    public void Dispose() => _s3?.Dispose();
}
