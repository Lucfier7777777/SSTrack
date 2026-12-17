using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;

namespace SSTrack
{
    /// <summary>
    /// Owns the clipboard history files in %LOCALAPPDATA%\SSTrack:
    ///   history.json, settings.json, images\*.png, thumbs\*.png
    /// All members are meant to be used from one thread (the UI thread).
    /// </summary>
    public sealed class HistoryStore
    {
        public const int DefaultMaxItems = 200;
        public const int MinMaxItems = 10;
        public const int MaxMaxItems = 5000;
        public const int MaxTextChars = 2000000;

        private readonly object _saveLock = new object();
        private readonly JavaScriptSerializer _json;
        private readonly List<ClipItem> _items = new List<ClipItem>();

        public string DataDir { get; private set; }
        public string ImagesDir { get; private set; }
        public string ThumbsDir { get; private set; }
        public string HistoryPath { get; private set; }
        public string SettingsPath { get; private set; }
        public AppSettings Settings { get; private set; }

        public IList<ClipItem> Items { get { return _items; } }
        public int Count { get { return _items.Count; } }

        public int PinnedCount
        {
            get
            {
                int count = 0;
                for (int i = 0; i < _items.Count; i++) if (_items[i].Pinned) count++;
                return count;
            }
        }

        public int UnpinnedCount { get { return _items.Count - PinnedCount; } }

        public HistoryStore(string dataDir)
        {
            if (string.IsNullOrEmpty(dataDir)) throw new ArgumentNullException("dataDir");
            DataDir = Path.GetFullPath(dataDir);
            ImagesDir = Path.Combine(DataDir, "images");
            ThumbsDir = Path.Combine(DataDir, "thumbs");
            HistoryPath = Path.Combine(DataDir, "history.json");
            SettingsPath = Path.Combine(DataDir, "settings.json");
            _json = new JavaScriptSerializer();
            _json.MaxJsonLength = int.MaxValue;
            _json.RecursionLimit = 100;
            Settings = new AppSettings();
            Directory.CreateDirectory(DataDir);
            Directory.CreateDirectory(ImagesDir);
            Directory.CreateDirectory(ThumbsDir);
        }

        /// <summary>Default location for history, screenshots, thumbnails and settings.</summary>
        public const string PreferredDataDir = @"D:\SSTrack\Data";

        public static string DefaultDataDir
        {
            get
            {
                string over = Environment.GetEnvironmentVariable("SSTRACK_DATA_DIR");
                if (!string.IsNullOrEmpty(over)) return Path.GetFullPath(over);

                // Prefer D:\SSTrack\Data. If D: is missing, read-only or not writable, fall back to the old per-user folder.
                if (IsUsableDataRoot(PreferredDataDir)) return PreferredDataDir;
                return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SSTrack");
            }
        }

        private static bool IsUsableDataRoot(string path)
        {
            try
            {
                string root = Path.GetPathRoot(path);
                if (string.IsNullOrEmpty(root) || !Directory.Exists(root)) return false;
                Directory.CreateDirectory(path);
                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }

        // ------------------------------------------------------------------
        // Load / save
        // ------------------------------------------------------------------

        public void Load()
        {
            LoadSettings();
            _items.Clear();

            if (File.Exists(HistoryPath))
            {
                try
                {
                    string json = File.ReadAllText(HistoryPath, Encoding.UTF8);
                    HistoryFile file = _json.Deserialize<HistoryFile>(json);
                    if (file != null && file.Items != null)
                    {
                        HashSet<string> ids = new HashSet<string>(StringComparer.Ordinal);
                        foreach (ClipItem item in file.Items)
                        {
                            if (!IsValidLoadedItem(item)) continue;
                            if (!ids.Add(item.Id)) item.Id = NewId();
                            if (item.LastUsedAtMs <= 0) item.LastUsedAtMs = item.CopiedAtMs;
                            if (item.IsImage && !string.IsNullOrEmpty(item.ThumbFile) &&
                                !File.Exists(ResolvePath(item.ThumbFile)))
                            {
                                item.ThumbFile = null; // popup falls back to the full image
                            }
                            _items.Add(item);
                        }
                        // Newest first; OrderByDescending is stable.
                        _items.Sort(delegate(ClipItem a, ClipItem b) { return b.CopiedAtMs.CompareTo(a.CopiedAtMs); });
                    }
                }
                catch (Exception)
                {
                    // Corrupt history must never stop the app. Keep the bad file for inspection.
                    _items.Clear();
                    BackupCorruptFile(HistoryPath);
                }
            }

            int before = _items.Count;
            TrimToMax(false);
            CleanupOrphans();
            CleanupTempFiles();
            if (before != _items.Count) Save();
        }

        private void LoadSettings()
        {
            Settings = new AppSettings();
            if (!File.Exists(SettingsPath)) return;
            try
            {
                AppSettings loaded = _json.Deserialize<AppSettings>(File.ReadAllText(SettingsPath, Encoding.UTF8));
                if (loaded != null)
                {
                    Settings.MaxItems = ClampMaxItems(loaded.MaxItems);
                    Settings.OnboardingCompleted = loaded.OnboardingCompleted;
                }
            }
            catch (Exception)
            {
                BackupCorruptFile(SettingsPath);
                Settings = new AppSettings();
            }
        }

        public void SaveSettings()
        {
            string json = _json.Serialize(Settings);
            AtomicWrite(SettingsPath, json);
        }

        public void Save()
        {
            lock (_saveLock)
            {
                HistoryFile file = new HistoryFile();
                file.Items.AddRange(_items);
                string json = _json.Serialize(file);
                AtomicWrite(HistoryPath, json);
            }
        }

        private static void AtomicWrite(string path, string contents)
        {
            string tmp = path + ".tmp";
            File.WriteAllText(tmp, contents, new UTF8Encoding(false));
            if (File.Exists(path))
            {
                try
                {
                    File.Replace(tmp, path, null);
                    return;
                }
                catch (Exception)
                {
                    // Some sync-backed folders reject Replace; fall back to delete + move.
                }
            }
            if (File.Exists(path)) File.Delete(path);
            File.Move(tmp, path);
        }

        private static void BackupCorruptFile(string path)
        {
            try
            {
                if (!File.Exists(path)) return;
                string stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss");
                string backup = Path.Combine(Path.GetDirectoryName(path), Path.GetFileNameWithoutExtension(path) + ".corrupt-" + stamp + ".json");
                if (!File.Exists(backup)) File.Move(path, backup);
            }
            catch (Exception) { /* best effort */ }
        }

        private bool IsValidLoadedItem(ClipItem item)
        {
            if (item == null) return false;
            if (string.IsNullOrEmpty(item.Id)) item.Id = NewId();
            if (item.CopiedAtMs <= 0) item.CopiedAtMs = NowMs();
            if (item.Pinned)
            {
                if (item.PinnedAtMs <= 0) item.PinnedAtMs = item.CopiedAtMs;
            }
            else
            {
                item.PinnedAtMs = 0;
            }
            if (item.IsImage)
            {
                if (string.IsNullOrEmpty(item.ImageFile)) return false;
                if (!IsSafeRelativePath(item.ImageFile)) return false;
                if (!File.Exists(ResolvePath(item.ImageFile))) return false;
                if (item.Width <= 0 || item.Height <= 0) { item.Width = 0; item.Height = 0; }
                if (item.SizeBytes <= 0)
                {
                    try { item.SizeBytes = new FileInfo(ResolvePath(item.ImageFile)).Length; } catch (Exception) { }
                }
                if (string.IsNullOrEmpty(item.Hash)) item.Hash = ComputeFileHash(ResolvePath(item.ImageFile));
                return true;
            }
            if (item.Text == null) return false;
            item.Kind = "text";
            item.ImageFile = null;
            item.ThumbFile = null;
            if (string.IsNullOrEmpty(item.Hash)) item.Hash = ComputeTextHash(item.Text);
            return true;
        }

        private static bool IsSafeRelativePath(string relative)
        {
            if (relative.IndexOf("..", StringComparison.Ordinal) >= 0) return false;
            if (Path.IsPathRooted(relative)) return false;
            return relative.StartsWith("images/", StringComparison.OrdinalIgnoreCase) ||
                   relative.StartsWith("thumbs/", StringComparison.OrdinalIgnoreCase);
        }

        // ------------------------------------------------------------------
        // Mutations
        // ------------------------------------------------------------------

        /// <summary>Records copied text. Returns the stored item (existing or new), or null if ignored.</summary>
        public ClipItem AddText(string text)
        {
            if (text == null) return null;
            text = text.TrimEnd('\0');
            if (string.IsNullOrWhiteSpace(text)) return null;
            if (text.Length > MaxTextChars) return null;

            string hash = ComputeTextHash(text);
            long now = NowMs();
            ClipItem existing = FindByHash(hash, "text");
            if (existing != null)
            {
                PromoteInternal(existing, now);
                Save();
                return existing;
            }

            ClipItem item = new ClipItem();
            item.Id = NewId();
            item.Kind = "text";
            item.Text = text;
            item.Hash = hash;
            item.CopiedAtMs = now;
            item.LastUsedAtMs = now;
            _items.Insert(0, item);
            TrimToMax(false);
            Save();
            return item;
        }

        /// <summary>
        /// Records an image from its encoded PNG bytes. A duplicate (same PNG bytes) is moved to the top
        /// instead of being stored twice. Returns the stored item.
        /// </summary>
        public ClipItem AddImage(byte[] pngBytes, byte[] thumbBytes, int width, int height)
        {
            if (pngBytes == null || pngBytes.Length == 0) throw new ArgumentException("pngBytes");
            if (width <= 0 || height <= 0) throw new ArgumentException("Invalid image dimensions.");
            if (thumbBytes == null || thumbBytes.Length == 0) thumbBytes = pngBytes;

            string hash = ComputeBytesHash(pngBytes);
            long now = NowMs();
            ClipItem existing = FindByHash(hash, "image");
            if (existing != null)
            {
                // Thumbnail files are always kept, so a fresh capture only needs promoting.
                PromoteInternal(existing, now);
                Save();
                return existing;
            }

            string id = NewId();
            string imageRel = "images/" + id + ".png";
            string thumbRel = "thumbs/" + id + ".png";
            string imageAbs = ResolvePath(imageRel);
            string thumbAbs = ResolvePath(thumbRel);
            try
            {
                Directory.CreateDirectory(ImagesDir);
                Directory.CreateDirectory(ThumbsDir);
                File.WriteAllBytes(imageAbs, pngBytes);
                File.WriteAllBytes(thumbAbs, thumbBytes);
            }
            catch (Exception)
            {
                TryDelete(imageAbs);
                TryDelete(thumbAbs);
                throw;
            }

            ClipItem item = new ClipItem();
            item.Id = id;
            item.Kind = "image";
            item.ImageFile = imageRel;
            item.ThumbFile = thumbRel;
            item.Hash = hash;
            item.Width = width;
            item.Height = height;
            item.SizeBytes = pngBytes.LongLength;
            item.CopiedAtMs = now;
            item.LastUsedAtMs = now;
            _items.Insert(0, item);
            TrimToMax(false);
            Save();
            return item;
        }

        /// <summary>Moves an item to the top of the history (used after picking it for pasting).</summary>
        public bool Promote(string id)
        {
            ClipItem item = Find(id);
            if (item == null) return false;
            PromoteInternal(item, NowMs());
            Save();
            return true;
        }

        /// <summary>
        /// Pins or unpins an item. Pinned items are kept out of the regular history tabs and are never
        /// removed by auto-trimming. When unpinning would exceed the history limit, the oldest other
        /// unpinned item is trimmed so the item just unpinned always stays visible.
        /// </summary>
        public bool SetPinned(string id, bool pinned)
        {
            ClipItem item = Find(id);
            if (item == null) return false;
            if (item.Pinned == pinned) return true;
            if (pinned)
            {
                item.Pinned = true;
                item.PinnedAtMs = NowMs();
            }
            else
            {
                item.Pinned = false;
                item.PinnedAtMs = 0;
                TrimToMax(false, item.Id);
            }
            Save();
            return true;
        }

        public bool Remove(string id)
        {
            ClipItem item = Find(id);
            if (item == null) return false;
            _items.Remove(item);
            DeleteItemFiles(item);
            Save();
            return true;
        }

        public void Clear()
        {
            foreach (ClipItem item in _items) DeleteItemFiles(item);
            _items.Clear();
            CleanupOrphans();
            Save();
        }

        public void SetMaxItems(int max)
        {
            Settings.MaxItems = ClampMaxItems(max);
            TrimToMax(false);
            SaveSettings();
            Save();
        }

        public void SetOnboardingCompleted(bool value)
        {
            if (Settings.OnboardingCompleted == value) return;
            Settings.OnboardingCompleted = value;
            SaveSettings();
        }

        public ClipItem Find(string id)
        {
            if (string.IsNullOrEmpty(id)) return null;
            for (int i = 0; i < _items.Count; i++)
            {
                if (string.Equals(_items[i].Id, id, StringComparison.Ordinal)) return _items[i];
            }
            return null;
        }

        public string ResolvePath(string relative)
        {
            if (string.IsNullOrEmpty(relative)) return null;
            return Path.Combine(DataDir, relative.Replace('/', Path.DirectorySeparatorChar));
        }

        public string ImagePath(ClipItem item)
        {
            return item == null || string.IsNullOrEmpty(item.ImageFile) ? null : ResolvePath(item.ImageFile);
        }

        public string ThumbPath(ClipItem item)
        {
            if (item == null) return null;
            string p = string.IsNullOrEmpty(item.ThumbFile) ? ImagePath(item) : ResolvePath(item.ThumbFile);
            if (p != null && !File.Exists(p)) p = ImagePath(item);
            return p;
        }

        public long TotalImageBytes()
        {
            long total = 0;
            foreach (ClipItem item in _items)
            {
                if (item.IsImage) total += Math.Max(0, item.SizeBytes);
            }
            return total;
        }

        // ------------------------------------------------------------------
        // Helpers
        // ------------------------------------------------------------------

        private ClipItem FindByHash(string hash, string kind)
        {
            for (int i = 0; i < _items.Count; i++)
            {
                ClipItem it = _items[i];
                if (it.IsImage == (kind == "image") && string.Equals(it.Hash, hash, StringComparison.OrdinalIgnoreCase))
                    return it;
            }
            return null;
        }

        private void PromoteInternal(ClipItem item, long now)
        {
            _items.Remove(item);
            item.CopiedAtMs = now;
            item.LastUsedAtMs = now;
            _items.Insert(0, item);
        }

        /// <summary>
        /// Trims the oldest unpinned items until at most MaxItems of them remain. Pinned items never count
        /// toward the limit and are never auto-removed. protectedId (used when unpinning) is also kept.
        /// </summary>
        private void TrimToMax(bool persist, string protectedId = null)
        {
            int max = ClampMaxItems(Settings.MaxItems);
            bool changed = false;
            while (true)
            {
                int unpinned = 0;
                for (int i = 0; i < _items.Count; i++) if (!_items[i].Pinned) unpinned++;
                if (unpinned <= max) break;

                int removeAt = -1;
                for (int i = _items.Count - 1; i >= 0; i--)
                {
                    ClipItem candidate = _items[i];
                    if (candidate.Pinned) continue;
                    if (protectedId != null && string.Equals(candidate.Id, protectedId, StringComparison.Ordinal)) continue;
                    removeAt = i;
                    break;
                }
                if (removeAt < 0) break; // nothing else can be trimmed without touching a protected or pinned item

                ClipItem last = _items[removeAt];
                _items.RemoveAt(removeAt);
                DeleteItemFiles(last);
                changed = true;
            }
            if (changed && persist) Save();
        }

        private void DeleteItemFiles(ClipItem item)
        {
            if (item == null || !item.IsImage) return;
            if (!string.IsNullOrEmpty(item.ImageFile)) TryDelete(ResolvePath(item.ImageFile));
            if (!string.IsNullOrEmpty(item.ThumbFile)) TryDelete(ResolvePath(item.ThumbFile));
        }

        private void CleanupOrphans()
        {
            HashSet<string> keep = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (ClipItem item in _items)
            {
                if (!item.IsImage) continue;
                if (!string.IsNullOrEmpty(item.ImageFile)) keep.Add(Path.GetFileName(item.ImageFile));
                if (!string.IsNullOrEmpty(item.ThumbFile)) keep.Add(Path.GetFileName(item.ThumbFile));
            }
            CleanupFolder(ImagesDir, keep);
            CleanupFolder(ThumbsDir, keep);
        }

        private static void CleanupFolder(string folder, HashSet<string> keep)
        {
            try
            {
                if (!Directory.Exists(folder)) return;
                foreach (string file in Directory.GetFiles(folder))
                {
                    string name = Path.GetFileName(file);
                    if (!keep.Contains(name)) TryDelete(file);
                }
            }
            catch (Exception) { /* best effort */ }
        }

        private void CleanupTempFiles()
        {
            try
            {
                foreach (string file in Directory.GetFiles(DataDir, "*.tmp")) TryDelete(file);
            }
            catch (Exception) { }
        }

        public static int ClampMaxItems(int value)
        {
            if (value < MinMaxItems) return MinMaxItems;
            if (value > MaxMaxItems) return MaxMaxItems;
            return value;
        }

        public static string ComputeTextHash(string text)
        {
            string normalized = (text ?? string.Empty).Replace("\r\n", "\n").Replace('\r', '\n').Trim();
            return ComputeBytesHash(Encoding.UTF8.GetBytes("text\n" + normalized));
        }

        public static string ComputeBytesHash(byte[] bytes)
        {
            using (SHA256 sha = SHA256.Create())
            {
                return ToHex(sha.ComputeHash(bytes));
            }
        }

        public static string ComputeFileHash(string path)
        {
            try
            {
                using (SHA256 sha = SHA256.Create())
                using (FileStream fs = File.OpenRead(path))
                {
                    return ToHex(sha.ComputeHash(fs));
                }
            }
            catch (Exception)
            {
                return string.Empty;
            }
        }

        private static string ToHex(byte[] bytes)
        {
            StringBuilder sb = new StringBuilder(bytes.Length * 2);
            for (int i = 0; i < bytes.Length; i++) sb.Append(bytes[i].ToString("x2"));
            return sb.ToString();
        }

        private string NewId()
        {
            while (true)
            {
                string id = DateTime.UtcNow.ToString("yyyyMMdd_HHmmss_fff") + "_" + Guid.NewGuid().ToString("N").Substring(0, 6);
                bool clash = false;
                for (int i = 0; i < _items.Count; i++)
                {
                    if (string.Equals(_items[i].Id, id, StringComparison.Ordinal)) { clash = true; break; }
                }
                if (!clash) return id;
            }
        }

        private static long NowMs()
        {
            return DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        }

        private static void TryDelete(string path)
        {
            try
            {
                if (!string.IsNullOrEmpty(path) && File.Exists(path)) File.Delete(path);
            }
            catch (Exception) { /* best effort */ }
        }

        // ------------------------------------------------------------------
        // Display formatting (shared by popup and tests)
        // ------------------------------------------------------------------

        public static string FormatBytes(long bytes)
        {
            if (bytes < 1024) return bytes + " B";
            double kb = bytes / 1024.0;
            if (kb < 1024) return (kb < 10 ? kb.ToString("0.0") : Math.Round(kb).ToString("0")) + " KB";
            double mb = kb / 1024.0;
            if (mb < 1024) return (mb < 10 ? mb.ToString("0.0") : Math.Round(mb).ToString("0")) + " MB";
            double gb = mb / 1024.0;
            return gb.ToString("0.0") + " GB";
        }

        public static string RelativeTime(long utcMs, DateTime nowLocal)
        {
            DateTime local = DateTimeOffset.FromUnixTimeMilliseconds(utcMs).LocalDateTime;
            TimeSpan delta = nowLocal - local;
            if (delta.TotalSeconds < 45) return "Just now";
            if (delta.TotalMinutes < 60) return Math.Max(1, (int)Math.Round(delta.TotalMinutes)) + " min ago";
            if (local.Date == nowLocal.Date)
            {
                int h = (int)Math.Floor(delta.TotalHours);
                return Math.Max(1, h) + " hr ago";
            }
            if (local.Date == nowLocal.Date.AddDays(-1)) return "Yesterday";
            if (local.Year == nowLocal.Year) return local.ToString("MMM d");
            return local.ToString("MMM d, yyyy");
        }

        /// <summary>Builds the UI view-model row for one item.</summary>
        public ClipRow BuildRow(ClipItem item, DateTime nowLocal)
        {
            ClipRow row = new ClipRow();
            row.Item = item;
            row.IsImage = item.IsImage;
            row.TimeText = RelativeTime(item.CopiedAtMs, nowLocal);
            if (item.IsImage)
            {
                row.Primary = "Screenshot";
                row.Secondary = item.Width + " × " + item.Height + " pixels";
                row.MetaText = item.Width + " × " + item.Height + "  ·  " + FormatBytes(item.SizeBytes);
                row.Thumbnail = ThumbPath(item);
                row.KindGlyph = "\uE91B";
                // The popup shows screenshots as thumbnails only; details are available on hover and to screen readers.
                row.TooltipText = "Screenshot  ·  " + item.Width + " × " + item.Height + "  ·  " + FormatBytes(item.SizeBytes) + "  ·  " + row.TimeText;
                row.AutomationName = "Screenshot " + item.Width + " by " + item.Height + ", copied " + row.TimeText;
            }
            else
            {
                string first;
                string rest;
                int lineCount;
                SplitPreview(item.Text, out first, out rest, out lineCount);
                row.Primary = first;
                row.Secondary = rest;
                row.MetaText = item.Text.Length.ToString("N0") + " chars" + (lineCount > 1 ? "  ·  " + lineCount + " lines" : "");
                row.KindGlyph = "\uE8A5";
                row.AutomationName = first + (rest.Length > 0 ? " " + rest : "") + ", copied " + row.TimeText;
            }
            row.Pinned = item.Pinned;
            row.PinGlyph = item.Pinned ? "\uE842" : "\uE718"; // solid pushpin vs pin outline
            row.PinTooltip = item.Pinned ? "Unpin (Ctrl+P)" : "Pin (Ctrl+P)";
            return row;
        }

        /// <summary>Splits text into a first-line headline and a flattened preview of the remaining lines.</summary>
        public static void SplitPreview(string text, out string first, out string rest, out int lineCount)
        {
            string norm = (text ?? string.Empty).Replace("\r\n", "\n").Replace('\r', '\n');
            string[] lines = norm.Split('\n');
            StringBuilder firstB = new StringBuilder();
            StringBuilder restB = new StringBuilder();
            lineCount = 0;
            bool seenFirst = false;
            for (int i = 0; i < lines.Length; i++)
            {
                string flat = FlattenWhitespace(lines[i]);
                if (flat.Length == 0) continue;
                lineCount++;
                if (!seenFirst)
                {
                    firstB.Append(flat);
                    seenFirst = true;
                }
                else if (restB.Length < 600)
                {
                    if (restB.Length > 0) restB.Append("  ");
                    restB.Append(flat);
                }
            }
            first = firstB.Length == 0 ? "(whitespace)" : firstB.ToString();
            if (first.Length > 400) first = first.Substring(0, 400);
            rest = restB.ToString();
            if (rest.Length > 400) rest = rest.Substring(0, 400);
            if (lineCount == 0) lineCount = 1;
        }

        private static string FlattenWhitespace(string line)
        {
            if (string.IsNullOrEmpty(line)) return string.Empty;
            StringBuilder sb = new StringBuilder(line.Length);
            bool pendingSpace = false;
            for (int i = 0; i < line.Length; i++)
            {
                char c = line[i];
                if (char.IsWhiteSpace(c) || c == '\u00A0')
                {
                    if (sb.Length > 0) pendingSpace = true;
                    continue;
                }
                if (char.IsControl(c)) continue;
                if (pendingSpace) { sb.Append(' '); pendingSpace = false; }
                sb.Append(c);
            }
            return sb.ToString();
        }
    }
}
