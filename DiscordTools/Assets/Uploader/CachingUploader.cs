namespace MusicBeePlugin.DiscordTools.Assets.Uploader
{
    using System;
    using System.Collections.Generic;
    using System.Diagnostics;
    using System.Threading.Tasks;

    public class CachingUploader : DelegatingUploader
    {
        private readonly AssetCacheStore _cache;
        private bool _initialized;

        public CachingUploader(string cacheFilePath, IAssetUploader assetUploader)
            : base(assetUploader)
        {
            _cache = new AssetCacheStore(
                cacheFilePath ?? throw new ArgumentNullException(nameof(cacheFilePath))
            );
        }

        public override Task<bool> DeleteAsset(AlbumCoverData assetData)
        {
            if (!string.IsNullOrEmpty(assetData?.Hash))
            {
                _cache.Remove(assetData.Hash);
            }

            return base.DeleteAsset(assetData);
        }

        public override void Dispose()
        {
            try
            {
                _cache.Save();
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Unable to write artwork cache: {ex.Message}", "DiscordBee");
            }
            finally
            {
                base.Dispose();
            }
        }

        public override async Task<Dictionary<string, string>> GetAssets()
        {
            Dictionary<string, string> fromInner;
            try
            {
                fromInner = await base.GetAssets() ?? new Dictionary<string, string>();
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Unable to read hosted artwork links: {ex.Message}", "DiscordBee");
                fromInner = new Dictionary<string, string>();
            }

            var added = false;
            foreach (var assetEntry in fromInner)
            {
                if (_cache.TryPut(assetEntry.Key, assetEntry.Value))
                {
                    added = true;
                }
            }

            if (added)
            {
                _cache.Save();
            }

            return _cache.Snapshot();
        }

        public override async Task<bool> Init()
        {
            try
            {
                await base.Init();
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Artwork uploader init failed: {ex.Message}", "DiscordBee");
            }

            if (_initialized)
            {
                return true;
            }

            _cache.Load();
            _initialized = true;
            return true;
        }

        public override bool IsAssetCached(AlbumCoverData assetData)
        {
            if (!string.IsNullOrEmpty(assetData?.Hash) && _cache.TryGet(assetData.Hash, out _))
            {
                return true;
            }

            return base.IsAssetCached(assetData);
        }

        public override UploaderHealthInfo GetHealth()
        {
            var health = new UploaderHealthInfo(base.GetHealth());
            // Healthy stays true when cached links can still be served. The upload chain
            // checks this flag before it ever reaches the cache lookup.
            if (!_cache.IsEmpty || health.IsHealthy)
            {
                health.IsHealthy = true;
            }
            else
            {
                health.IsHealthy = false;
                health.AddInfo("Cache is empty");
            }

            health.AddInfo(_cache.LoadWarning);
            return health;
        }

        public override async Task<UploadResult> UploadAsset(AlbumCoverData assetData)
        {
            if (
                !string.IsNullOrEmpty(assetData?.Hash)
                && _cache.TryGet(assetData.Hash, out var cached)
            )
            {
                Debug.WriteLine($"Returning link from cache for {assetData}", "DiscordBee");
                return new UploadResult { Hash = assetData.Hash, Link = cached };
            }

            Debug.WriteLine($"Not found in cache -> uploading {assetData}", "DiscordBee");
            var result = await base.UploadAsset(assetData);
            if (result != null && result.Success && !string.IsNullOrEmpty(assetData?.Hash))
            {
                _cache.Set(assetData.Hash, result.Link);
            }

            return result ?? new UploadResult { Hash = assetData?.Hash, Link = null };
        }
    }
}
