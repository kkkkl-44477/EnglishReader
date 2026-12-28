using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;
using Microsoft.Win32;

namespace EnglishReader
{
    public static class Logger
    {
        private static readonly object Sync = new object();
        private static string _path;

        public static string FilePath
        {
            get { return _path; }
        }

        public static void Initialize(string logDirectory)
        {
            Directory.CreateDirectory(logDirectory);
            _path = Path.Combine(logDirectory, "english-reader.log");
            try
            {
                FileInfo info = new FileInfo(_path);
                if (info.Exists && info.Length > 1024 * 1024)
                {
                    string old = _path + ".old";
                    if (File.Exists(old)) File.Delete(old);
                    File.Move(_path, old);
                }
            }
            catch
            {
                // Log rotation is best effort.
            }
        }

        public static void Info(string message) { Write("INFO", message); }
        public static void Warn(string message) { Write("WARN", message); }
        public static void Error(string message) { Write("ERROR", message); }

        private static void Write(string level, string message)
        {
            if (string.IsNullOrEmpty(_path)) return;
            lock (Sync)
            {
                try
                {
                    string line = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") + " [" + level + "] " + message + Environment.NewLine;
                    File.AppendAllText(_path, line, new UTF8Encoding(false));
                }
                catch
                {
                    // Logging must never take the reader down.
                }
            }
        }
    }

    internal static class StorageUtil
    {
        public static void WriteAtomic(string path, string content)
        {
            string directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
            string tmp = path + ".tmp-" + Guid.NewGuid().ToString("N");
            try
            {
                File.WriteAllText(tmp, content, new UTF8Encoding(false));
                if (File.Exists(path))
                {
                    try
                    {
                        File.Replace(tmp, path, null);
                    }
                    catch
                    {
                        File.Copy(tmp, path, true);
                        File.Delete(tmp);
                    }
                }
                else
                {
                    File.Move(tmp, path);
                }
            }
            finally
            {
                try { if (File.Exists(tmp)) File.Delete(tmp); } catch { }
            }
        }

        public static string Quarantine(string path, string label)
        {
            try
            {
                if (!File.Exists(path)) return "";
                string bad = path + "." + label + "-" + DateTime.Now.ToString("yyyyMMdd-HHmmss");
                File.Move(path, bad);
                return bad;
            }
            catch
            {
                return "";
            }
        }
    }

    public sealed class ConfigStore
    {
        private readonly JavaScriptSerializer _serializer = new JavaScriptSerializer();

        public string FilePath { get; private set; }

        public ConfigStore(string dataDirectory)
        {
            Directory.CreateDirectory(dataDirectory);
            FilePath = Path.Combine(dataDirectory, "config.json");
        }

        public AppConfig Load()
        {
            if (!File.Exists(FilePath))
            {
                AppConfig defaults = new AppConfig();
                Save(defaults);
                Logger.Info("Config: created defaults");
                return defaults;
            }
            try
            {
                string json = File.ReadAllText(FilePath, Encoding.UTF8);
                AppConfig config = _serializer.Deserialize<AppConfig>(json);
                if (config == null) config = new AppConfig();
                config.Sanitize();
                return config;
            }
            catch (Exception ex)
            {
                string quarantined = StorageUtil.Quarantine(FilePath, "corrupt");
                Logger.Warn("Config: invalid JSON, defaults restored; detail=" + ex.Message + "; backup=" + (quarantined.Length > 0));
                AppConfig defaults = new AppConfig();
                Save(defaults);
                return defaults;
            }
        }

        public void Save(AppConfig config)
        {
            config.Sanitize();
            string json = _serializer.Serialize(config);
            StorageUtil.WriteAtomic(FilePath, json);
        }
    }

    public sealed class CacheStore
    {
        public const int MaxEntries = 2000;
        private readonly object _sync = new object();
        private readonly string _path;
        private readonly JavaScriptSerializer _serializer = new JavaScriptSerializer();
        private CacheData _data;

        public CacheStore(string dataDirectory)
        {
            Directory.CreateDirectory(dataDirectory);
            _path = Path.Combine(dataDirectory, "cache.json");
            _serializer.MaxJsonLength = int.MaxValue;
            Load();
        }

        private void Load()
        {
            _data = new CacheData();
            if (!File.Exists(_path)) return;
            try
            {
                string json = File.ReadAllText(_path, Encoding.UTF8);
                CacheData loaded = _serializer.Deserialize<CacheData>(json);
                if (loaded != null)
                {
                    CacheData normalized = new CacheData();
                    if (loaded.Words != null)
                    {
                        foreach (KeyValuePair<string, WordCacheEntry> pair in loaded.Words)
                        {
                            if (pair.Value != null && pair.Value.Info != null && pair.Key != null)
                                normalized.Words[pair.Key] = pair.Value;
                        }
                    }
                    if (loaded.Translations != null)
                    {
                        foreach (KeyValuePair<string, TranslationCacheEntry> pair in loaded.Translations)
                        {
                            if (pair.Value != null && pair.Value.Translation != null && pair.Key != null)
                                normalized.Translations[pair.Key] = pair.Value;
                        }
                    }
                    _data = normalized;
                }
            }
            catch (Exception ex)
            {
                string quarantined = StorageUtil.Quarantine(_path, "corrupt");
                Logger.Warn("Cache: invalid JSON ignored; detail=" + ex.Message + "; backup=" + (quarantined.Length > 0));
                _data = new CacheData();
            }
        }

        public WordCacheEntry GetWord(string key)
        {
            lock (_sync)
            {
                WordCacheEntry entry;
                if (_data.Words.TryGetValue(key, out entry)) return entry;
                return null;
            }
        }

        public void PutWord(string key, WordInfo info)
        {
            if (string.IsNullOrEmpty(key) || info == null) return;
            lock (_sync)
            {
                if (!_data.Words.ContainsKey(key) && _data.Words.Count >= MaxEntries)
                    TrimOldestWords(_data.Words.Count - MaxEntries + 1);
                WordCacheEntry entry = new WordCacheEntry();
                entry.Info = info;
                entry.FetchedAtUtc = DateTime.UtcNow;
                _data.Words[key] = entry;
                TrySaveLocked();
            }
        }

        public TranslationCacheEntry GetTranslation(string key)
        {
            lock (_sync)
            {
                TranslationCacheEntry entry;
                if (_data.Translations.TryGetValue(key, out entry)) return entry;
                return null;
            }
        }

        public void PutTranslation(string key, string translation)
        {
            if (string.IsNullOrEmpty(key) || translation == null) return;
            lock (_sync)
            {
                if (!_data.Translations.ContainsKey(key) && _data.Translations.Count >= MaxEntries)
                    TrimOldestTranslations(_data.Translations.Count - MaxEntries + 1);
                TranslationCacheEntry entry = new TranslationCacheEntry();
                entry.Translation = translation;
                entry.FetchedAtUtc = DateTime.UtcNow;
                _data.Translations[key] = entry;
                TrySaveLocked();
            }
        }

        private void TrimOldestWords(int removeCount)
        {
            List<KeyValuePair<string, WordCacheEntry>> all = new List<KeyValuePair<string, WordCacheEntry>>(_data.Words);
            all.Sort(delegate(KeyValuePair<string, WordCacheEntry> a, KeyValuePair<string, WordCacheEntry> b)
            {
                return a.Value.FetchedAtUtc.CompareTo(b.Value.FetchedAtUtc);
            });
            for (int i = 0; i < removeCount && i < all.Count; i++) _data.Words.Remove(all[i].Key);
        }

        private void TrimOldestTranslations(int removeCount)
        {
            List<KeyValuePair<string, TranslationCacheEntry>> all = new List<KeyValuePair<string, TranslationCacheEntry>>(_data.Translations);
            all.Sort(delegate(KeyValuePair<string, TranslationCacheEntry> a, KeyValuePair<string, TranslationCacheEntry> b)
            {
                return a.Value.FetchedAtUtc.CompareTo(b.Value.FetchedAtUtc);
            });
            for (int i = 0; i < removeCount && i < all.Count; i++) _data.Translations.Remove(all[i].Key);
        }

        private void TrySaveLocked()
        {
            try
            {
                string json = _serializer.Serialize(_data);
                StorageUtil.WriteAtomic(_path, json);
            }
            catch (Exception ex)
            {
                Logger.Warn("Cache: save failed; detail=" + ex.Message);
            }
        }

        public int Clear()
        {
            lock (_sync)
            {
                int removed = _data.Words.Count + _data.Translations.Count;
                _data = new CacheData();
                TrySaveLocked();
                Logger.Info("Cache: cleared entries=" + removed.ToString());
                return removed;
            }
        }

        public int WordCount
        {
            get { lock (_sync) { return _data.Words.Count; } }
        }

        public int TranslationCount
        {
            get { lock (_sync) { return _data.Translations.Count; } }
        }
    }

    public static class AutostartManager
    {
        private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
        public const string ValueName = "EnglishReader";

        public static string BuildCommand(string exePath)
        {
            return "\"" + exePath + "\" --autostart";
        }

        public static void Apply(bool enabled, string exePath)
        {
            using (RegistryKey key = Registry.CurrentUser.CreateSubKey(RunKeyPath))
            {
                if (key == null) throw new InvalidOperationException("无法打开当前用户的启动项注册表。");
                if (enabled)
                {
                    key.SetValue(ValueName, BuildCommand(exePath), RegistryValueKind.String);
                }
                else
                {
                    object existing = key.GetValue(ValueName);
                    if (existing != null) key.DeleteValue(ValueName, false);
                }
            }
        }

        public static bool IsEnabled(string exePath)
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RunKeyPath, false))
                {
                    if (key == null) return false;
                    string value = key.GetValue(ValueName) as string;
                    return value != null && string.Equals(value, BuildCommand(exePath), StringComparison.OrdinalIgnoreCase);
                }
            }
            catch
            {
                return false;
            }
        }
    }
}
