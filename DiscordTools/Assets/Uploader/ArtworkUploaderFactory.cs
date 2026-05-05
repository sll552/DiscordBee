namespace MusicBeePlugin.DiscordTools.Assets.Uploader
{
    using System;
    using System.IO;

    public static class ArtworkUploaderFactory
    {
        public const string BackendImgur = "Imgur";
        public const string BackendS3 = "S3";

        public static string GetCachePath(string workingDir, string pluginName, Settings settings)
        {
            var backend = NormalizeBackend(settings?.ArtworkUploadBackend);
            return Path.Combine(workingDir, $"{pluginName}-{backend}.cache");
        }

        public static IAssetUploader Create(Settings settings, string imgurAlbumPath)
        {
            if (settings == null)
            {
                throw new ArgumentNullException(nameof(settings));
            }

            switch (NormalizeBackend(settings.ArtworkUploadBackend))
            {
                case BackendS3:
                    return new S3ArtworkUploader(
                        settings.S3Endpoint,
                        settings.S3Region,
                        settings.S3Bucket,
                        settings.S3AccessKeyId,
                        settings.S3SecretAccessKey,
                        settings.S3KeyPrefix,
                        settings.S3PublicBaseUrl,
                        settings.S3ForcePathStyle,
                        settings.S3UsePublicReadAcl);

                case BackendImgur:
                default:
                    return new ImgurUploader(imgurAlbumPath, settings.ImgurClientId);
            }
        }

        public static bool IsArtworkUploaderSetting(string propertyName)
        {
            switch (propertyName)
            {
                case nameof(Settings.ArtworkUploadBackend):
                case nameof(Settings.ImgurClientId):
                case nameof(Settings.S3Endpoint):
                case nameof(Settings.S3Region):
                case nameof(Settings.S3Bucket):
                case nameof(Settings.S3AccessKeyId):
                case nameof(Settings.S3SecretAccessKey):
                case nameof(Settings.S3KeyPrefix):
                case nameof(Settings.S3PublicBaseUrl):
                case nameof(Settings.S3ForcePathStyle):
                case nameof(Settings.S3UsePublicReadAcl):
                    return true;
                default:
                    return false;
            }
        }

        public static string NormalizeBackend(string backend)
        {
            if (string.Equals(backend, BackendS3, StringComparison.OrdinalIgnoreCase))
            {
                return BackendS3;
            }
            return BackendImgur;
        }
    }
}
