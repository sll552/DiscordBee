namespace MusicBeePlugin.DiscordTools.Assets.Uploader
{
    using System;
    using System.Collections.Generic;
    using System.Diagnostics;
    using System.Threading;
    using System.Threading.Tasks;
    using MusicBeePlugin.FreeImageHost;

    public class FreeImageHostUploader : IAssetUploader
    {
        private readonly FreeImageHostClient _client;
        private readonly AssetCacheStore _cache;
        private readonly SemaphoreSlim _semaphore = new SemaphoreSlim(1, 1);
        private int _disposed;

        public FreeImageHostUploader(string cachePath, string apiKey)
        {
            if (string.IsNullOrEmpty(cachePath))
            {
                throw new ArgumentNullException(nameof(cachePath));
            }

            _cache = new AssetCacheStore(cachePath);
            _client = new FreeImageHostClient(apiKey);
        }

        public Task<bool> DeleteAsset(AlbumCoverData assetData)
        {
            throw new NotImplementedException();
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 1)
            {
                return;
            }

            var acquired = false;
            try
            {
                acquired = _semaphore.Wait(TimeSpan.FromSeconds(2));
                if (!acquired)
                {
                    Debug.WriteLine(
                        "FreeImageHost uploader dispose timed out waiting for an upload.",
                        "DiscordBee"
                    );
                }
            }
            catch (ObjectDisposedException)
            {
                acquired = false;
            }

            try
            {
                _cache.Save();
            }
            finally
            {
                _client.Dispose();
                if (acquired)
                {
                    _semaphore.Release();
                }
            }
        }

        public Task<Dictionary<string, string>> GetAssets()
        {
            return Task.FromResult(_cache.Snapshot());
        }

        public Task<bool> Init()
        {
            _cache.Load();
            return Task.FromResult(true);
        }

        public bool IsAssetCached(AlbumCoverData assetData)
        {
            return assetData?.Hash != null && _cache.TryGet(assetData.Hash, out _);
        }

        public UploaderHealthInfo GetHealth()
        {
            var health = new UploaderHealthInfo();
            var (limited, info) = _client.IsRateLimited();

            if (!_client.HasApiKey)
            {
                health.IsHealthy = false;
                health.AddInfo("FreeImageHost API key is missing");
            }
            else if (_client.AuthenticationFailed)
            {
                health.IsHealthy = false;
                health.AddInfo(_client.LastUploadError ?? "FreeImageHost rejected the API key");
            }
            else if (limited)
            {
                health.IsHealthy = false;
                health.AddInfo(
                    string.IsNullOrEmpty(info)
                        ? "FreeImageHost rate limit reached. New uploads are paused briefly."
                        : info
                );
            }
            else
            {
                health.IsHealthy = true;
                health.AddInfo(_client.LastUploadError);
            }

            health.AddInfo(_cache.LoadWarning);
            return health;
        }

        public async Task<UploadResult> UploadAsset(AlbumCoverData assetData)
        {
            if (string.IsNullOrEmpty(assetData?.Hash))
            {
                return new UploadResult { Hash = assetData?.Hash, Link = null };
            }

            if (_cache.TryGet(assetData.Hash, out var cached))
            {
                return new UploadResult { Hash = assetData.Hash, Link = cached };
            }

            if (string.IsNullOrEmpty(assetData.ImageB64))
            {
                return new UploadResult { Hash = assetData.Hash, Link = null };
            }

            var acquired = false;
            try
            {
                await _semaphore.WaitAsync();
                acquired = true;

                if (_cache.TryGet(assetData.Hash, out cached))
                {
                    return new UploadResult { Hash = assetData.Hash, Link = cached };
                }

                if (Volatile.Read(ref _disposed) == 1)
                {
                    return new UploadResult { Hash = assetData.Hash, Link = null };
                }

                var uploaded = await _client.UploadImage(assetData.Hash, assetData.ImageB64);
                var link = uploaded?.DirectUrl;
                if (uploaded != null && uploaded.IsSuccess && AssetCacheStore.IsUsableLink(link))
                {
                    _cache.Set(assetData.Hash, link);
                    return new UploadResult { Hash = assetData.Hash, Link = link };
                }

                return new UploadResult { Hash = assetData.Hash, Link = null };
            }
            catch (Exception ex)
                when (ex is ObjectDisposedException || ex is OperationCanceledException)
            {
                Debug.WriteLine($"FreeImageHost upload skipped: {ex.Message}", "DiscordBee");
                return new UploadResult { Hash = assetData.Hash, Link = null };
            }
            finally
            {
                if (acquired)
                {
                    _semaphore.Release();
                }
            }
        }
    }
}
