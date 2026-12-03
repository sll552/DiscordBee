namespace MusicBeePlugin.DiscordTools.Assets.Uploader
{
    using System;
    using System.Collections.Generic;
    using System.Diagnostics;
    using System.IO;
    using System.Text;
    using Newtonsoft.Json;
    using Newtonsoft.Json.Linq;

    /// <summary>
    /// Remembers artwork links in the existing JSON object of hash to URL.
    /// A file that cannot be read is left in place so a later launch can still use it.
    /// </summary>
    internal sealed class AssetCacheStore
    {
        private readonly string _path;
        private readonly object _gate = new object();
        private readonly Dictionary<string, string> _entries = new Dictionary<string, string>();
        private bool _loaded;
        private bool _persist = true;
        private bool _dirty;
        private string _loadWarning;

        public AssetCacheStore(string path)
        {
            if (string.IsNullOrEmpty(path))
            {
                throw new ArgumentNullException(nameof(path));
            }

            _path = path;
        }

        public bool IsEmpty
        {
            get
            {
                lock (_gate)
                {
                    EnsureLoadedLocked();
                    return _entries.Count == 0;
                }
            }
        }

        public string LoadWarning
        {
            get
            {
                lock (_gate)
                {
                    EnsureLoadedLocked();
                    return _loadWarning;
                }
            }
        }

        public void Load()
        {
            lock (_gate)
            {
                EnsureLoadedLocked();
            }
        }

        public bool TryGet(string key, out string value)
        {
            value = null;
            if (string.IsNullOrEmpty(key))
            {
                return false;
            }

            lock (_gate)
            {
                EnsureLoadedLocked();
                return _entries.TryGetValue(key, out value) && IsUsableLink(value);
            }
        }

        public bool TryPut(string key, string value)
        {
            if (string.IsNullOrEmpty(key) || !IsUsableLink(value))
            {
                return false;
            }

            lock (_gate)
            {
                EnsureLoadedLocked();
                if (_entries.ContainsKey(key))
                {
                    return false;
                }

                _entries[key] = value;
                _dirty = true;
                return true;
            }
        }

        public void Set(string key, string value)
        {
            if (string.IsNullOrEmpty(key) || !IsUsableLink(value))
            {
                return;
            }

            lock (_gate)
            {
                EnsureLoadedLocked();
                if (_entries.TryGetValue(key, out var existing) && existing == value)
                {
                    return;
                }

                _entries[key] = value;
                _dirty = true;
                WriteLocked();
            }
        }

        public void Remove(string key)
        {
            if (string.IsNullOrEmpty(key))
            {
                return;
            }

            lock (_gate)
            {
                EnsureLoadedLocked();
                if (!_entries.Remove(key))
                {
                    return;
                }

                _dirty = true;
                WriteLocked();
            }
        }

        public Dictionary<string, string> Snapshot()
        {
            lock (_gate)
            {
                EnsureLoadedLocked();
                return new Dictionary<string, string>(_entries);
            }
        }

        public void Save()
        {
            lock (_gate)
            {
                EnsureLoadedLocked();
                WriteLocked();
            }
        }

        public static bool IsUsableLink(string link)
        {
            if (string.IsNullOrWhiteSpace(link))
            {
                return false;
            }

            return link.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
                || link.StartsWith("http://", StringComparison.OrdinalIgnoreCase);
        }

        private void EnsureLoadedLocked()
        {
            if (_loaded)
            {
                return;
            }

            ReadLocked();
            _loaded = true;
        }

        private void ReadLocked()
        {
            try
            {
                ReadCoreLocked();
            }
            catch (Exception ex)
            {
                // The previous file is still the best copy we have. Do not replace it.
                _persist = false;
                _loadWarning =
                    "Artwork cache could not be read ("
                    + ex.Message
                    + "). Existing links were left untouched.";
                Debug.WriteLine(_loadWarning, "DiscordBee");
            }
        }

        private void ReadCoreLocked()
        {
            if (!File.Exists(_path))
            {
                try
                {
                    EnsureDirectory();
                    _persist = true;
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
                {
                    _persist = false;
                    _loadWarning =
                        "Artwork cache folder could not be created (" + ex.Message + ").";
                    Debug.WriteLine(_loadWarning, "DiscordBee");
                }

                return;
            }

            string text;
            try
            {
                text = File.ReadAllText(_path);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                // The previous file is still the best copy we have. Do not replace it.
                _persist = false;
                _loadWarning =
                    "Artwork cache could not be read ("
                    + ex.Message
                    + "). Existing links were left untouched.";
                Debug.WriteLine(_loadWarning, "DiscordBee");
                return;
            }

            if (string.IsNullOrWhiteSpace(text))
            {
                _persist = true;
                return;
            }

            try
            {
                var token = JToken.Parse(text);
                if (!(token is JObject obj) || !TryReadStringMap(obj))
                {
                    QuarantineLocked();
                    return;
                }
            }
            catch (JsonException)
            {
                QuarantineLocked();
            }
        }

        private bool TryReadStringMap(JObject obj)
        {
            foreach (var property in obj.Properties())
            {
                if (property.Value.Type == JTokenType.Null)
                {
                    continue;
                }

                if (property.Value.Type != JTokenType.String)
                {
                    return false;
                }
            }

            foreach (var property in obj.Properties())
            {
                var link =
                    property.Value.Type == JTokenType.String
                        ? property.Value.Value<string>()
                        : null;
                if (!string.IsNullOrEmpty(link))
                {
                    link = link.Trim();
                }

                if (!string.IsNullOrEmpty(property.Name) && IsUsableLink(link))
                {
                    _entries[property.Name] = link;
                }
            }

            _persist = true;
            return true;
        }

        private void QuarantineLocked()
        {
            try
            {
                var backupPath = NextBackupPath();
                File.Move(_path, backupPath);
                _persist = true;
                _loadWarning =
                    "Artwork cache could not be read. The previous file was kept as "
                    + Path.GetFileName(backupPath)
                    + ".";
            }
            catch (Exception ex)
            {
                _persist = false;
                _loadWarning =
                    "Artwork cache could not be read (" + ex.Message + "). It was left unchanged.";
            }

            Debug.WriteLine(_loadWarning, "DiscordBee");
        }

        private string NextBackupPath()
        {
            var backupPath = _path + ".bak";
            if (!File.Exists(backupPath))
            {
                return backupPath;
            }

            return _path + "." + DateTime.UtcNow.ToString("yyyyMMddHHmmss") + ".bak";
        }

        private void WriteLocked()
        {
            if (!_persist || !_dirty)
            {
                return;
            }

            try
            {
                EnsureDirectory();
                var json = JsonConvert.SerializeObject(_entries);
                AtomicWrite(_path, json);
                _dirty = false;
            }
            catch (Exception ex)
            {
                _loadWarning = "Artwork cache could not be saved (" + ex.Message + ").";
                Debug.WriteLine(_loadWarning, "DiscordBee");
            }
        }

        private void EnsureDirectory()
        {
            var directory = Path.GetDirectoryName(_path);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }
        }

        private static void AtomicWrite(string path, string contents)
        {
            var tempPath = path + ".tmp";
            File.WriteAllText(
                tempPath,
                contents,
                new UTF8Encoding(encoderShouldEmitUTF8Identifier: false)
            );
            try
            {
                if (File.Exists(path))
                {
                    File.Replace(tempPath, path, null);
                }
                else
                {
                    File.Move(tempPath, path);
                }
            }
            catch (IOException)
            {
                File.Copy(tempPath, path, true);
                File.Delete(tempPath);
            }
        }
    }
}
