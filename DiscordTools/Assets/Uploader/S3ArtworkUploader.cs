namespace MusicBeePlugin.DiscordTools.Assets.Uploader
{
  using Amazon.Runtime;
  using Amazon.S3;
  using Amazon.S3.Model;
  using System;
  using System.Collections.Generic;
  using System.Diagnostics;
  using System.IO;
  using System.Net;
  using System.Text.RegularExpressions;
  using System.Threading;
  using System.Threading.Tasks;

  /// <summary>
  /// S3-compatible artwork uploader for DiscordBee.
  ///
  /// This intentionally returns a direct public HTTPS URL, because Discord Rich Presence
  /// must be able to fetch the image without credentials.
  /// </summary>
  public sealed class S3ArtworkUploader : IAssetUploader
  {
    private readonly string _endpoint;
    private readonly string _region;
    private readonly string _bucket;
    private readonly string _accessKeyId;
    private readonly string _secretAccessKey;
    private readonly string _keyPrefix;
    private readonly string _publicBaseUrl;
    private readonly bool _forcePathStyle;
    private readonly bool _usePublicReadAcl;
    private readonly SemaphoreSlim _semaphore = new SemaphoreSlim(1, 1);

    private IAmazonS3 _client;
    private string _lastError;

    public S3ArtworkUploader(
        string endpoint,
        string region,
        string bucket,
        string accessKeyId,
        string secretAccessKey,
        string keyPrefix,
        string publicBaseUrl,
        bool forcePathStyle,
        bool usePublicReadAcl)
    {
      _endpoint = NormalizeEndpoint(endpoint);
      _region = string.IsNullOrWhiteSpace(region) ? "us-east-1" : region.Trim();
      _bucket = bucket?.Trim();
      _accessKeyId = accessKeyId?.Trim();
      _secretAccessKey = secretAccessKey;
      _keyPrefix = NormalizePrefix(keyPrefix);
      _publicBaseUrl = string.IsNullOrWhiteSpace(publicBaseUrl) ? null : publicBaseUrl.Trim().TrimEnd('/');
      _forcePathStyle = forcePathStyle;
      _usePublicReadAcl = usePublicReadAcl;
    }

    public Task<bool> DeleteAsset(AlbumCoverData assetData)
    {
      // Cache entries are handled by CachingUploader. We do not delete remote objects here.
      return Task.FromResult(false);
    }

    public void Dispose()
    {
      _client?.Dispose();
      _semaphore.Dispose();
    }

    public Task<Dictionary<string, string>> GetAssets()
    {
      // Do not list the bucket/prefix. The CachingUploader tracks known hash -> URL mappings.
      return Task.FromResult(new Dictionary<string, string>());
    }

    public async Task<bool> Init()
    {
      await _semaphore.WaitAsync().ConfigureAwait(false);
      try
      {
        if (_client != null)
        {
          return true;
        }

        ValidateConfiguration();

        var serviceUrl = NormalizeEndpoint(_endpoint);

        /*
         * Important for OVH and most S3-compatible providers:
         * - Use ServiceURL, not RegionEndpoint. RegionEndpoint can cause the AWS SDK
         *   to derive AWS hostnames or mix endpoint resolution in surprising ways.
         * - Use AuthenticationRegion for request signing.
         * - Force path-style for custom endpoints, especially OVH:
         *     https://s3.bhs.io.cloud.ovh.net/bucket/key
         *   instead of:
         *     https://bucket.s3.bhs.io.cloud.ovh.net/key
         */
        var config = new AmazonS3Config
        {
          ServiceURL = serviceUrl,
          AuthenticationRegion = _region,
          ForcePathStyle = true,
          UseHttp = serviceUrl.StartsWith("http://", StringComparison.OrdinalIgnoreCase),
          Timeout = TimeSpan.FromSeconds(30),
          ReadWriteTimeout = TimeSpan.FromSeconds(30),
          MaxErrorRetry = 1,
        };

        var credentials = new BasicAWSCredentials(_accessKeyId, _secretAccessKey);
        _client = new AmazonS3Client(credentials, config);
        _lastError = null;
        return true;
      }
      catch (Exception ex)
      {
        SetLastError("Init", ex);
        _client?.Dispose();
        _client = null;
        return false;
      }
      finally
      {
        _semaphore.Release();
      }
    }

    public bool IsAssetCached(AlbumCoverData assetData)
    {
      return false;
    }

    public UploaderHealthInfo GetHealth()
    {
      var health = new UploaderHealthInfo();
      health.IsHealthy = IsConfigured() && string.IsNullOrEmpty(_lastError);

      health.AddInfo($"Backend: S3");
      health.AddInfo($"Endpoint: {(_endpoint ?? "not set")}");
      health.AddInfo($"Region/Auth region: {(_region ?? "not set")}");
      health.AddInfo($"Bucket: {(_bucket ?? "not set")}");
      health.AddInfo($"Prefix: {(_keyPrefix ?? "not set")}");
      health.AddInfo($"Public base URL: {(_publicBaseUrl ?? "not set")}");
      health.AddInfo($"Force path-style setting: {_forcePathStyle}");
      health.AddInfo($"Force path-style actually used: True");
      health.AddInfo($"Use public-read ACL: {_usePublicReadAcl}");

      if (!string.IsNullOrEmpty(_lastError))
      {
        health.AddInfo($"Last error: {_lastError}");
      }

      if (!IsConfigured())
      {
        health.AddInfo("S3 is not fully configured. Endpoint, bucket, access key, secret key, and public base URL are required.");
      }

      return health;
    }

    public async Task<UploadResult> UploadAsset(AlbumCoverData assetData)
    {
      if (assetData == null)
      {
        return new UploadResult { Hash = null, Link = null };
      }

      try
      {
        if (_client == null && !await Init().ConfigureAwait(false))
        {
          return new UploadResult { Hash = assetData.Hash, Link = null };
        }

        var key = BuildObjectKey(assetData.Hash);
        var publicUrl = BuildPublicUrl(key);

        if (await ObjectExists(key).ConfigureAwait(false))
        {
          _lastError = null;
          return new UploadResult { Hash = assetData.Hash, Link = publicUrl };
        }

        byte[] bytes = DecodeBase64Image(assetData.ImageB64);
        using (var stream = new MemoryStream(bytes))
        {
          var put = new PutObjectRequest
          {
            BucketName = _bucket,
            Key = key,
            InputStream = stream,
            ContentType = "image/png",
          };

          if (_usePublicReadAcl)
          {
            put.CannedACL = S3CannedACL.PublicRead;
          }

          await _client.PutObjectAsync(put).ConfigureAwait(false);
        }

        _lastError = null;
        return new UploadResult { Hash = assetData.Hash, Link = publicUrl };
      }
      catch (Exception ex)
      {
        SetLastError("Upload", ex);
        return new UploadResult { Hash = assetData.Hash, Link = null };
      }
    }

    private async Task<bool> ObjectExists(string key)
    {
      try
      {
        await _client.GetObjectMetadataAsync(_bucket, key).ConfigureAwait(false);
        return true;
      }
      catch (AmazonS3Exception ex) when (ex.StatusCode == HttpStatusCode.NotFound)
      {
        return false;
      }
      catch (AmazonS3Exception ex) when (ex.StatusCode == HttpStatusCode.Forbidden)
      {
        // If the key may not be readable via HeadObject because of policy, upload anyway.
        Debug.WriteLine($"DiscordBee S3 HeadObject forbidden for {key}; attempting upload: {ex}");
        return false;
      }
      catch (Exception ex)
      {
        // Preserve the real error for the health window, then rethrow so upload fails visibly.
        SetLastError($"HeadObject key={key}", ex);
        throw;
      }
    }

    private string BuildObjectKey(string hash)
    {
      var safeHash = string.IsNullOrWhiteSpace(hash) ? Guid.NewGuid().ToString("N") : SanitizeKeyPart(hash.Trim());
      return string.IsNullOrWhiteSpace(_keyPrefix)
          ? $"{safeHash}.png"
          : $"{_keyPrefix}/{safeHash}.png";
    }

    private string BuildPublicUrl(string key)
    {
      return $"{_publicBaseUrl}/{EscapeKeyForUrl(key)}";
    }

    private bool IsConfigured()
    {
      return !string.IsNullOrWhiteSpace(_endpoint)
          && !string.IsNullOrWhiteSpace(_bucket)
          && !string.IsNullOrWhiteSpace(_accessKeyId)
          && !string.IsNullOrWhiteSpace(_secretAccessKey)
          && !string.IsNullOrWhiteSpace(_publicBaseUrl);
    }

    private void ValidateConfiguration()
    {
      if (!IsConfigured())
      {
        throw new InvalidOperationException("S3 uploader is not fully configured.");
      }

      Uri endpointUri;
      if (!Uri.TryCreate(_endpoint, UriKind.Absolute, out endpointUri) ||
          (endpointUri.Scheme != Uri.UriSchemeHttp && endpointUri.Scheme != Uri.UriSchemeHttps))
      {
        throw new InvalidOperationException("S3 endpoint must be an absolute http(s) URL, for example https://s3.bhs.io.cloud.ovh.net");
      }

      Uri publicUri;
      if (!Uri.TryCreate(_publicBaseUrl, UriKind.Absolute, out publicUri) ||
          (publicUri.Scheme != Uri.UriSchemeHttp && publicUri.Scheme != Uri.UriSchemeHttps))
      {
        throw new InvalidOperationException("S3 public base URL must be an absolute http(s) URL.");
      }
    }

    private void SetLastError(string operation, Exception ex)
    {
      _lastError = $"{operation}: {ex.GetType().Name}: {ex.Message}";
      Debug.WriteLine($"DiscordBee S3 {operation} failed: {ex}");
    }

    private static byte[] DecodeBase64Image(string imageB64)
    {
      if (string.IsNullOrWhiteSpace(imageB64))
      {
        return new byte[0];
      }

      var value = imageB64.Trim();

      // Be tolerant if upstream ever supplies a data URI instead of raw base64.
      var commaIndex = value.IndexOf(',');
      if (value.StartsWith("data:", StringComparison.OrdinalIgnoreCase) && commaIndex >= 0)
      {
        value = value.Substring(commaIndex + 1);
      }

      return Convert.FromBase64String(value);
    }

    private static string NormalizeEndpoint(string endpoint)
    {
      if (string.IsNullOrWhiteSpace(endpoint))
      {
        return null;
      }

      return endpoint.Trim().TrimEnd('/');
    }

    private static string NormalizePrefix(string prefix)
    {
      return string.IsNullOrWhiteSpace(prefix) ? "discordbee/covers" : prefix.Trim().Trim('/');
    }

    private static string SanitizeKeyPart(string value)
    {
      // Keep object keys boring and URL-safe. Hashes should normally already be safe.
      return Regex.Replace(value, @"[^A-Za-z0-9._-]", "_");
    }

    private static string EscapeKeyForUrl(string key)
    {
      // Escape each path segment but preserve slashes.
      var parts = key.Split(new[] { '/' }, StringSplitOptions.RemoveEmptyEntries);
      for (var i = 0; i < parts.Length; i++)
      {
        parts[i] = Uri.EscapeDataString(parts[i]);
      }

      return string.Join("/", parts);
    }
  }
}
