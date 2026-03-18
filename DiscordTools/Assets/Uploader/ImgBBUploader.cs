namespace MusicBeePlugin.DiscordTools.Assets.Uploader
{
  using Newtonsoft.Json.Linq;
  using System;
  using System.Collections.Generic;
  using System.Diagnostics;
  using System.Net.Http;
  using System.Threading.Tasks;

  public class ImgBBUploader : IAssetUploader
  {
    private const string UploadEndpoint = "https://api.imgbb.com/1/upload";

    private static readonly HttpClient _httpClient = new HttpClient();

    private string _apiKey;
    private bool _isRateLimited;
    private string _rateLimitInfo = "";

    public ImgBBUploader(string apiKey)
    {
      _apiKey = apiKey ?? "";
    }

    public void UpdateApiKey(string apiKey)
    {
      _apiKey = apiKey ?? "";
      _isRateLimited = false;
      _rateLimitInfo = "";
    }

    public Task<bool> Init()
    {
      // ImgBB has no album setup step needed - just return true
      return Task.FromResult(true);
    }

    public bool IsAssetCached(AlbumCoverData assetData)
    {
      return false;
    }

    public async Task<UploadResult> UploadAsset(AlbumCoverData assetData)
    {
      var link = await UploadAsync(assetData.ImageB64, assetData.Hash).ConfigureAwait(false);
      return new UploadResult { Hash = assetData.Hash, Link = link };
    }

    public Task<bool> DeleteAsset(AlbumCoverData assetData)
    {
      // ImgBB anonymous uploads cannot be deleted via the API without the delete URL
      // stored at upload time - not implemented for now
      throw new NotImplementedException();
    }

    public Task<Dictionary<string, string>> GetAssets()
    {
      // ImgBB has no album/listing concept for anonymous uploads
      return Task.FromResult(new Dictionary<string, string>());
    }

    public UploaderHealthInfo GetHealth()
    {
      var health = new UploaderHealthInfo();

      if (string.IsNullOrWhiteSpace(_apiKey))
      {
        health.IsHealthy = false;
        health.AddInfo("No ImgBB API key set. Get a free key at https://api.imgbb.com");
      }
      else if (_isRateLimited)
      {
        health.IsHealthy = false;
        health.AddInfo(_rateLimitInfo);
      }
      else
      {
        health.IsHealthy = true;
        health.AddInfo("OK");
      }

      return health;
    }

    public void Dispose()
    {
      // HttpClient is static/shared - nothing to dispose
    }

    // ── Internal upload logic ────────────────────────────────────────────────

    private async Task<string> UploadAsync(string base64ImageData, string name = null)
    {
      if (string.IsNullOrWhiteSpace(_apiKey))
      {
        Debug.WriteLine("ImgBBUploader: No API key configured.", "DiscordBee");
        return null;
      }

      try
      {
        using (var content = new MultipartFormDataContent())
        {
          content.Add(new StringContent(StripDataUriPrefix(base64ImageData)), "image");

          if (!string.IsNullOrWhiteSpace(name))
          {
            content.Add(new StringContent(name), "name");
          }

          var requestUri = $"{UploadEndpoint}?key={Uri.EscapeDataString(_apiKey)}";
          var response = await _httpClient.PostAsync(requestUri, content).ConfigureAwait(false);
          var responseBody = await response.Content.ReadAsStringAsync().ConfigureAwait(false);

          Debug.WriteLine($"ImgBBUploader: HTTP {(int)response.StatusCode} – {responseBody}", "DiscordBee");

          // ImgBB returns 429 when rate limited
          if ((int)response.StatusCode == 429)
          {
            _isRateLimited = true;
            _rateLimitInfo = "ImgBB rate limit reached. Uploads will resume automatically.";
            return null;
          }

          if (!response.IsSuccessStatusCode)
          {
            _isRateLimited = true;
            _rateLimitInfo = $"ImgBB upload failed: HTTP {(int)response.StatusCode} {response.ReasonPhrase}";
            return null;
          }

          var json = JObject.Parse(responseBody);
          var url = json["data"]?["url"]?.ToString();

          if (string.IsNullOrEmpty(url))
          {
            Debug.WriteLine("ImgBBUploader: Response did not contain an image URL.", "DiscordBee");
            return null;
          }

          _isRateLimited = false;
          _rateLimitInfo = "";
          return url;
        }
      }
      catch (Exception ex)
      {
        _isRateLimited = true;
        _rateLimitInfo = $"ImgBB upload exception: {ex.Message}";
        Debug.WriteLine($"ImgBBUploader: Exception – {ex}", "DiscordBee");
        return null;
      }
    }

    private static string StripDataUriPrefix(string data)
    {
      if (data == null) return data;
      var idx = data.IndexOf(',');
      return idx >= 0 && data.StartsWith("data:") ? data.Substring(idx + 1) : data;
    }
  }
}
