namespace MusicBeePlugin.FreeImageHost
{
    using System;
    using System.Diagnostics;
    using System.Threading.Tasks;
    using RestSharp;
    using RestSharp.Serializers.NewtonsoftJson;
    using Types;

    public class FreeImageHostClient : IDisposable
    {
        private const string ApiUrl = "https://freeimage.host/api/1/";
        private static readonly TimeSpan RateLimitCooldown = TimeSpan.FromSeconds(90);

        private readonly RestClient _client;
        private readonly string _clientKey;
        private int _disposed;

        public FreeImageHostClient(string apiKey)
        {
            var options = new RestClientOptions(ApiUrl)
            {
                ThrowOnAnyError = false,
                FollowRedirects = true,
            };

            _clientKey = apiKey;
            _client = new RestClient(options, configureSerialization: s => s.UseNewtonsoftJson());
        }

        public string LastUploadError { get; private set; }

        public bool AuthenticationFailed { get; private set; }

        public bool HasApiKey => !string.IsNullOrWhiteSpace(_clientKey);

        public async Task<FreeImageHostUploadResult> UploadImage(string title, string dataB64)
        {
            if (!HasApiKey)
            {
                return Remember(
                    FreeImageHostUploadResult.Failed(0, "FreeImageHost API key is missing")
                );
            }

            if (AuthenticationFailed)
            {
                return FreeImageHostUploadResult.Failed(
                    401,
                    LastUploadError ?? "FreeImageHost rejected the API key"
                );
            }

            var (limited, limitInfo) = IsRateLimited();
            if (limited)
            {
                return FreeImageHostUploadResult.Failed(429, limitInfo);
            }

            if (string.IsNullOrWhiteSpace(dataB64))
            {
                return Remember(FreeImageHostUploadResult.Failed(0, "Image data is empty"));
            }

            var request = new RestRequest("upload", Method.Post);
            request.AddParameter("action", "upload");
            request.AddParameter("key", _clientKey);
            request.AddParameter("source", dataB64);
            request.AddParameter("format", "json");

            try
            {
                var response = await _client.ExecuteAsync(request);
                if (response == null)
                {
                    return Remember(
                        FreeImageHostUploadResult.Failed(0, "No response from FreeImageHost")
                    );
                }

                var result = FreeImageHostUploadResult.FromHttp(
                    (int)response.StatusCode,
                    response.Content,
                    response.ErrorMessage
                );
                if (!result.IsSuccess)
                {
                    Debug.WriteLine(
                        $"FreeImageHost upload failed ({result.StatusCode}): {result.ErrorMessage}",
                        "DiscordBee"
                    );
                }

                return Remember(result);
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"FreeImageHost upload failed: {ex.Message}", "DiscordBee");
                return Remember(FreeImageHostUploadResult.Failed(0, ex.Message));
            }
        }

        public (bool status, string info) IsRateLimited()
        {
            if (RateLimitedUntilUtc.HasValue && RateLimitedUntilUtc.Value > DateTime.UtcNow)
            {
                return (
                    true,
                    string.IsNullOrEmpty(LastUploadError)
                        ? "FreeImageHost rate limit reached. New uploads are paused briefly."
                        : LastUploadError
                );
            }

            return (false, string.Empty);
        }

        private DateTime? RateLimitedUntilUtc { get; set; }

        public void Dispose()
        {
            if (System.Threading.Interlocked.Exchange(ref _disposed, 1) == 1)
            {
                return;
            }

            _client?.Dispose();
            GC.SuppressFinalize(this);
        }

        private FreeImageHostUploadResult Remember(FreeImageHostUploadResult result)
        {
            if (result == null)
            {
                result = FreeImageHostUploadResult.Failed(0, "No response from FreeImageHost");
            }

            if (result.IsSuccess)
            {
                LastUploadError = null;
                AuthenticationFailed = false;
                RateLimitedUntilUtc = null;
                return result;
            }

            LastUploadError = result.ErrorMessage;
            if (result.IsAuthenticationFailure)
            {
                AuthenticationFailed = true;
                return result;
            }

            if (result.IsRateLimit)
            {
                RateLimitedUntilUtc = DateTime.UtcNow.Add(RateLimitCooldown);
                if (string.IsNullOrWhiteSpace(LastUploadError))
                {
                    LastUploadError =
                        "FreeImageHost rate limit reached. New uploads are paused briefly.";
                }
            }

            return result;
        }
    }
}
