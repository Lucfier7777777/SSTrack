using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using SSTrack;

internal static class HistoryStoreTests
{
    private static int _passed;
    private static int _failed;

    private static void Check(bool condition, string name)
    {
        if (condition) { _passed++; }
        else { _failed++; Console.WriteLine("FAIL: " + name); }
    }

    private static void Equal<T>(T expected, T actual, string name)
    {
        bool ok = EqualityComparer<T>.Default.Equals(expected, actual);
        if (ok) { _passed++; }
        else { _failed++; Console.WriteLine("FAIL: " + name + " — expected [" + expected + "] got [" + actual + "]"); }
    }

    private static string NewDir(string name)
    {
        string dir = Path.Combine(Path.GetTempPath(), "sstrack-unit-" + name + "-" + Guid.NewGuid().ToString("N").Substring(0, 8));
        Directory.CreateDirectory(dir);
        return dir;
    }

    private static byte[] Bytes(int seed, int count)
    {
        Random r = new Random(seed);
        byte[] b = new byte[count];
        r.NextBytes(b);
        return b;
    }

    private static void DeleteDir(string dir)
    {
        try { Directory.Delete(dir, true); } catch (Exception) { }
    }

    public static int Main()
    {
        TestTextBasics();
        TestDedupeAndNormalization();
        TestImages();
        TestPersistence();
        TestMaxItemsAndTrimming();
        TestRemoveClear();
        TestCorruptionRecovery();
        TestFormatting();
        TestUnicode();
        TestPinning();
        TestPinnedTrimming();
        TestLimits();

        Console.WriteLine();
        Console.WriteLine("Unit tests: " + _passed + " passed, " + _failed + " failed");
        return _failed == 0 ? 0 : 1;
    }

    private static void TestTextBasics()
    {
        string dir = NewDir("basic");
        try
        {
            HistoryStore s = new HistoryStore(dir);
            s.Load();
            Equal(0, s.Count, "fresh store is empty");
            Equal(200, s.Settings.MaxItems, "default max items");
            Check(!s.Settings.OnboardingCompleted, "onboarding not completed by default");

            ClipItem a = s.AddText("hello world");
            Check(a != null, "AddText returns item");
            Equal("text", a.Kind, "kind text");
            Equal(1, s.Count, "count 1 after text");
            Check(a.IsText && !a.IsImage, "IsText/IsImage flags");
            Check(!string.IsNullOrEmpty(a.Id) && !string.IsNullOrEmpty(a.Hash), "id and hash assigned");
            Check(File.Exists(s.HistoryPath), "history.json written");
            Check(a.CopiedAtMs > 0 && a.LastUsedAtMs > 0, "timestamps set");

            Check(s.AddText("") == null, "empty text ignored");
            Check(s.AddText("   \r\n\t ") == null, "whitespace text ignored");
            Check(s.AddText(null) == null, "null text ignored");
            Equal(1, s.Count, "ignored texts don't add items");
        }
        finally { DeleteDir(dir); }
    }

    private static void TestDedupeAndNormalization()
    {
        string dir = NewDir("dedupe");
        try
        {
            HistoryStore s = new HistoryStore(dir);
            s.Load();
            ClipItem a = s.AddText("alpha");
            ClipItem b = s.AddText("beta");
            ClipItem c = s.AddText("gamma");
            Equal(3, s.Count, "three texts");
            Equal("gamma", s.Items[0].Text, "newest first");

            // Exact duplicate moves to the top without adding a new row.
            ClipItem again = s.AddText("alpha");
            Equal(3, s.Count, "duplicate doesn't grow history");
            Equal(a.Id, again.Id, "duplicate returns same id");
            Equal("alpha", s.Items[0].Text, "duplicate promoted to top");
            Equal("gamma", s.Items[1].Text, "second is previous newest");
            Equal("beta", s.Items[2].Text, "third is beta");

            // CRLF/LF and surrounding whitespace are treated as the same copied text.
            ClipItem lf = s.AddText("one\r\ntwo");
            s.AddText("something else");
            int before = s.Count;
            ClipItem crlf = s.AddText("  one\ntwo \n");
            Equal(before, s.Count, "normalised duplicate doesn't grow history");
            Equal(lf.Id, crlf.Id, "normalised duplicate returns same id");
            Equal(lf.Id, s.Items[0].Id, "normalised duplicate promoted");
        }
        finally { DeleteDir(dir); }
    }

    private static void TestImages()
    {
        string dir = NewDir("images");
        try
        {
            HistoryStore s = new HistoryStore(dir);
            s.Load();
            byte[] png = Bytes(1, 4096);
            byte[] thumb = Bytes(2, 512);
            ClipItem img = s.AddImage(png, thumb, 800, 600);
            Equal("image", img.Kind, "image kind");
            Check(img.IsImage, "IsImage flag");
            Equal(800, img.Width, "width stored");
            Equal(600, img.Height, "height stored");
            Equal(4096L, img.SizeBytes, "size stored");
            Equal(1, s.Count, "one image");
            Check(File.Exists(s.ResolvePath(img.ImageFile)), "full image written");
            Check(File.Exists(s.ResolvePath(img.ThumbFile)), "thumbnail written");
            Check(s.ImagePath(img).StartsWith(s.ImagesDir, StringComparison.OrdinalIgnoreCase), "image path resolves under images dir");
            Check(s.ThumbPath(img).StartsWith(s.ThumbsDir, StringComparison.OrdinalIgnoreCase), "thumb path resolves under thumbs dir");
            Check(File.ReadAllBytes(s.ResolvePath(img.ImageFile)).SequenceEqual(png), "image bytes round-trip");

            ClipItem text = s.AddText("in between");
            byte[] png2 = Bytes(3, 2048);
            ClipItem img2 = s.AddImage(png2, null, 100, 80);
            Equal(3, s.Count, "text + two images");
            Check(File.Exists(s.ResolvePath(img2.ThumbFile)), "thumbnail falls back to full image when not supplied");

            // Same image bytes again -> promoted, not duplicated.
            ClipItem dup = s.AddImage((byte[])png.Clone(), thumb, 800, 600);
            Equal(3, s.Count, "duplicate image doesn't grow history");
            Equal(img.Id, dup.Id, "duplicate image returns same id");
            Equal(img.Id, s.Items[0].Id, "duplicate image promoted to top");

            // Same dimensions but different pixels is a different image.
            s.AddImage(Bytes(4, 4096), null, 800, 600);
            Equal(4, s.Count, "different bytes = different image");
            Equal(3, Directory.GetFiles(s.ImagesDir).Length, "no extra image files for duplicate");
        }
        finally { DeleteDir(dir); }
    }

    private static void TestPersistence()
    {
        string dir = NewDir("persist");
        try
        {
            HistoryStore s = new HistoryStore(dir);
            s.Load();
            ClipItem img = s.AddImage(Bytes(10, 3000), Bytes(11, 300), 320, 200);
            ClipItem txt = s.AddText("persist me");
            s.SetMaxItems(500);
            s.SetOnboardingCompleted(true);
            s.Save();

            HistoryStore reopened = new HistoryStore(dir);
            reopened.Load();
            Equal(2, reopened.Count, "items reloaded");
            Equal(500, reopened.Settings.MaxItems, "settings reloaded");
            Check(reopened.Settings.OnboardingCompleted, "onboarding flag reloaded");
            Equal(txt.Id, reopened.Items[0].Id, "text remains newest");
            Equal("persist me", reopened.Items[0].Text, "text content reloaded");
            Equal(img.Id, reopened.Items[1].Id, "image reloaded");
            Equal(320, reopened.Items[1].Width, "image width reloaded");
            Equal(img.ThumbFile, reopened.Items[1].ThumbFile, "thumb path reloaded");
            Check(reopened.ImagePath(reopened.Items[1]) != null && File.Exists(reopened.ImagePath(reopened.Items[1])), "image file resolves after reload");

            // Promoting survives a reload.
            reopened.Promote(img.Id);
            HistoryStore third = new HistoryStore(dir);
            third.Load();
            Equal(img.Id, third.Items[0].Id, "promotion persisted");
        }
        finally { DeleteDir(dir); }
    }

    private static void TestMaxItemsAndTrimming()
    {
        string dir = NewDir("max");
        try
        {
            HistoryStore s = new HistoryStore(dir);
            s.Load();
            s.SetMaxItems(10);
            ClipItem oldImage = s.AddImage(Bytes(20, 1000), Bytes(21, 100), 50, 50);
            string oldImagePath = s.ResolvePath(oldImage.ImageFile);
            string oldThumbPath = s.ResolvePath(oldImage.ThumbFile);
            for (int i = 0; i < 12; i++) s.AddText("item " + i);
            Equal(10, s.Count, "trimmed to max items");
            Check(!File.Exists(oldImagePath), "image file of trimmed item deleted");
            Check(!File.Exists(oldThumbPath), "thumb file of trimmed item deleted");
            Equal("item 11", s.Items[0].Text, "newest kept");
            Equal("item 11", s.Items[0].Text, "newest kept (first)");
            Equal("item 2", s.Items[9].Text, "oldest surviving is item 2");

            s.SetMaxItems(3);
            Equal(10, s.Settings.MaxItems, "max items clamped to minimum 10");
            Equal(10, s.Count, "clamping to 10 keeps ten items");
            Equal("item 11", s.Items[0].Text, "clamp keeps newest");

            s.SetMaxItems(500);
            Equal(10, s.Count, "raising the limit doesn't invent items");
            Equal(500, s.Settings.MaxItems, "limit raised to 500");
            s.SetMaxItems(999999);
            Equal(5000, s.Settings.MaxItems, "max items clamped to maximum 5000");
        }
        finally { DeleteDir(dir); }
    }

    private static void TestRemoveClear()
    {
        string dir = NewDir("remove");
        try
        {
            HistoryStore s = new HistoryStore(dir);
            s.Load();
            ClipItem a = s.AddText("first");
            ClipItem img = s.AddImage(Bytes(30, 800), Bytes(31, 80), 10, 10);
            string imgPath = s.ResolvePath(img.ImageFile);
            string thumbPath = s.ResolvePath(img.ThumbFile);
            ClipItem b = s.AddText("third");

            Check(s.Remove(a.Id), "remove existing returns true");
            Check(!s.Remove("does-not-exist"), "remove missing returns false");
            Equal(2, s.Count, "count after remove");
            Check(!File.Exists(imgPath) == false, "image still present before its removal");
            Check(s.Remove(img.Id), "remove image");
            Check(!File.Exists(imgPath), "removed image file deleted");
            Check(!File.Exists(thumbPath), "removed thumb deleted");
            Equal(1, s.Count, "one item left");

            s.AddImage(Bytes(32, 500), null, 20, 20);
            s.Clear();
            Equal(0, s.Count, "clear empties list");
            Equal(0, Directory.GetFiles(s.ImagesDir).Length, "clear deletes image files");
            Equal(0, Directory.GetFiles(s.ThumbsDir).Length, "clear deletes thumb files");
            HistoryStore reopened = new HistoryStore(dir);
            reopened.Load();
            Equal(0, reopened.Count, "cleared state persists");
        }
        finally { DeleteDir(dir); }
    }

    private static void TestCorruptionRecovery()
    {
        string dir = NewDir("corrupt");
        try
        {
            Directory.CreateDirectory(Path.Combine(dir, "images"));
            Directory.CreateDirectory(Path.Combine(dir, "thumbs"));
            File.WriteAllText(Path.Combine(dir, "history.json"), "{ not valid json !!!");
            File.WriteAllText(Path.Combine(dir, "settings.json"), "garbage");
            HistoryStore s = new HistoryStore(dir);
            s.Load();
            Equal(0, s.Count, "corrupt history starts empty");
            Equal(200, s.Settings.MaxItems, "corrupt settings fall back to defaults");
            Check(Directory.GetFiles(dir, "history.corrupt-*.json").Length == 1, "corrupt history backed up");
            Check(Directory.GetFiles(dir, "settings.corrupt-*.json").Length == 1, "corrupt settings backed up");
            s.AddText("works after corruption");
            Equal(1, s.Count, "store usable after recovery");
        }
        finally { DeleteDir(dir); }
    }

    private static void TestFormatting()
    {
        DateTime now = new DateTime(2026, 12, 16, 14, 30, 0, DateTimeKind.Local);
        Func<DateTime, long> ms = delegate(DateTime local) { return new DateTimeOffset(local).ToUnixTimeMilliseconds(); };
        Equal("Just now", HistoryStore.RelativeTime(ms(now.AddSeconds(-10)), now), "just now");
        Equal("5 min ago", HistoryStore.RelativeTime(ms(now.AddMinutes(-5)), now), "minutes ago");
        Equal("3 hr ago", HistoryStore.RelativeTime(ms(now.AddHours(-3)), now), "hours ago");
        Equal("Yesterday", HistoryStore.RelativeTime(ms(now.AddDays(-1)), now), "yesterday");
        Equal("Dec 10", HistoryStore.RelativeTime(ms(new DateTime(2026, 12, 10, 9, 0, 0, DateTimeKind.Local)), now), "same year date");
        Equal("Dec 10, 2025", HistoryStore.RelativeTime(ms(new DateTime(2025, 12, 10, 9, 0, 0, DateTimeKind.Local)), now), "previous year date");

        Equal("0 B", HistoryStore.FormatBytes(0), "format 0");
        Equal("512 B", HistoryStore.FormatBytes(512), "format bytes");
        Equal("1.5 KB", HistoryStore.FormatBytes(1536), "format KB small");
        Equal("216 KB", HistoryStore.FormatBytes(221184), "format KB large");
        Equal("2.5 MB", HistoryStore.FormatBytes(2621440), "format MB");

        string first, rest; int lines;
        HistoryStore.SplitPreview("  Hello   world \r\n second\tline\n\n third ", out first, out rest, out lines);
        Equal("Hello world", first, "preview first line");
        Equal("second line  third", rest, "preview rest");
        Equal(3, lines, "preview line count");
        HistoryStore.SplitPreview("single", out first, out rest, out lines);
        Equal("single", first, "single line first");
        Equal("", rest, "single line rest empty");
        Equal(1, lines, "single line count");

        // BuildRow metadata
        string dir = NewDir("rows");
        try
        {
            HistoryStore s = new HistoryStore(dir);
            s.Load();
            ClipItem t = s.AddText("Line one\nLine two\nLine three");
            ClipRow row = s.BuildRow(t, now);
            Check(!row.IsImage, "text row not image");
            Equal("Line one", row.Primary, "row primary");
            Equal("Line two  Line three", row.Secondary, "row secondary");
            Check(row.MetaText.Contains("chars") && row.MetaText.Contains("3 lines"), "row meta text/lines");
            ClipItem img = s.AddImage(Bytes(50, 1200), Bytes(51, 100), 1920, 1080);
            ClipRow ir = s.BuildRow(img, now);
            Check(ir.IsImage, "image row flagged");
            Equal("Screenshot", ir.Primary, "image primary");
            Check(ir.MetaText.Contains("1920 × 1080"), "image meta dimensions");
            Check(!string.IsNullOrEmpty(ir.Thumbnail) && File.Exists(ir.Thumbnail), "image row thumbnail path exists");
        }
        finally { DeleteDir(dir); }
    }

    private static void TestUnicode()
    {
        string dir = NewDir("unicode");
        try
        {
            HistoryStore s = new HistoryStore(dir);
            s.Load();
            string sample = "café 你好 🚀 — “quoted”\n第二行 with emoji 🙂";
            ClipItem item = s.AddText(sample);
            Check(item != null, "unicode text accepted");
            HistoryStore reopened = new HistoryStore(dir);
            reopened.Load();
            Equal(1, reopened.Count, "unicode text reloaded");
            Equal(sample, reopened.Items[0].Text, "unicode text preserved exactly");
            // Line endings normalised: same content with CRLF hashes the same.
            reopened.AddText(sample.Replace("\n", "\r\n"));
            Equal(1, reopened.Count, "unicode text deduped across CRLF");
            ClipRow row = reopened.BuildRow(reopened.Items[0], new DateTime(2026, 12, 16, 12, 0, 0, DateTimeKind.Local));
            Equal("café 你好 🚀 — “quoted”", row.Primary, "unicode preview preserved");
            Check(File.Exists(reopened.HistoryPath), "unicode history file exists");
        }
        finally { DeleteDir(dir); }
    }

    private static void TestPinning()
    {
        string dir = NewDir("pinning");
        try
        {
            HistoryStore s = new HistoryStore(dir);
            s.Load();
            DateTime now = new DateTime(2026, 12, 18, 12, 0, 0, DateTimeKind.Local);
            ClipItem a = s.AddText("pin me");
            ClipItem b = s.AddImage(Bytes(70, 900), Bytes(71, 90), 40, 30);
            ClipItem c = s.AddText("third clip");
            Thread.Sleep(15);

            Check(s.SetPinned(a.Id, true), "pin text returns true");
            Check(a.Pinned, "text item flagged pinned");
            Check(a.PinnedAtMs > 0, "pinned timestamp set");
            Equal(1, s.PinnedCount, "one pinned item");
            Equal(2, s.UnpinnedCount, "unpinned count excludes pinned");
            ClipRow unpinnedRow = s.BuildRow(a, now);
            Equal("\uE842", unpinnedRow.PinGlyph, "pinned row uses solid pushpin glyph");
            Equal("Unpin (Ctrl+P)", unpinnedRow.PinTooltip, "pinned row tooltip says unpin");
            Check(unpinnedRow.Pinned, "row view-model Pinned flag");
            ClipRow regularRow = s.BuildRow(c, now);
            Equal("\uE718", regularRow.PinGlyph, "unpinned row uses pin outline glyph");
            Equal("Pin (Ctrl+P)", regularRow.PinTooltip, "unpinned row tooltip says pin");
            Check(!regularRow.Pinned, "regular row Pinned flag false");

            // Pinning the same item twice is harmless; pinning another item records a newer PinnedAtMs.
            Check(s.SetPinned(a.Id, true), "pinning an already pinned item returns true");
            Thread.Sleep(15);
            s.SetPinned(b.Id, true);
            Check(b.PinnedAtMs > a.PinnedAtMs, "second pinned item has newer PinnedAtMs");
            Equal(2, s.PinnedCount, "two pinned items");
            Equal(1, s.UnpinnedCount, "one unpinned item left");

            // Copying the same content again promotes the existing pinned item, never creates a duplicate.
            int beforeCopy = s.Count;
            ClipItem dup = s.AddText("pin me");
            Equal(a.Id, dup.Id, "duplicate copy returns the pinned item");
            Equal(beforeCopy, s.Count, "duplicate copy of pinned item doesn't grow history");
            Equal(2, s.PinnedCount, "duplicate copy keeps pinned count");
            Equal(a.Id, s.Items[0].Id, "promoted pinned item moves to top of internal list");

            // Pinned state and ordering survive a reload.
            HistoryStore reloaded = new HistoryStore(dir);
            reloaded.Load();
            Equal(3, reloaded.Count, "items reloaded");
            Equal(2, reloaded.PinnedCount, "pinned count reloaded");
            ClipItem ra = reloaded.Find(a.Id);
            ClipItem rb = reloaded.Find(b.Id);
            Check(ra != null && ra.Pinned && ra.PinnedAtMs > 0, "text pin reloaded");
            Check(rb != null && rb.Pinned && rb.PinnedAtMs > ra.PinnedAtMs, "image pin and pin timestamp reloaded");
            var pinnedOrder = reloaded.Items.Where(x => x.Pinned).OrderByDescending(x => x.PinnedAtMs).Select(x => x.Id).ToList();
            Equal(b.Id, pinnedOrder[0], "most recently pinned appears first in Pinned tab order");
            Equal(a.Id, pinnedOrder[1], "older pin follows");

            // Unpin one item and verify persistence.
            Check(reloaded.SetPinned(a.Id, false), "unpin returns true");
            Check(!reloaded.Find(a.Id).Pinned, "item unpinned");
            Equal(0L, reloaded.Find(a.Id).PinnedAtMs, "unpin clears PinnedAtMs");
            Equal(1, reloaded.PinnedCount, "unpinned count updated");
            HistoryStore third = new HistoryStore(dir);
            third.Load();
            Equal(1, third.PinnedCount, "unpin persisted");
            Check(third.Find(b.Id).Pinned, "other pinned item stays pinned");

            // Clear removes pinned items and their image files too.
            third.Clear();
            Equal(0, third.Count, "Clear removes everything including pinned items");
            Equal(0, third.PinnedCount, "no pinned items remain after Clear");
            Check(!File.Exists(third.ResolvePath(b.ImageFile)), "Clear deletes the pinned image file");
        }
        finally { DeleteDir(dir); }
    }

    private static void TestPinnedTrimming()
    {
        string dir = NewDir("pinnedtrim");
        try
        {
            HistoryStore s = new HistoryStore(dir);
            s.Load();
            s.SetMaxItems(10);
            ClipItem oldImage = s.AddImage(Bytes(80, 700), Bytes(81, 70), 30, 30);
            string oldImagePath = s.ResolvePath(oldImage.ImageFile);
            Check(s.SetPinned(oldImage.Id, true), "pin oldest image");
            for (int i = 0; i < 12; i++) s.AddText("item " + i);

            Equal(11, s.Count, "10 unpinned + 1 pinned item kept");
            Equal(10, s.UnpinnedCount, "trimming counts unpinned items only");
            Equal(1, s.PinnedCount, "pinned item survived trimming");
            Check(s.Find(oldImage.Id) != null && File.Exists(oldImagePath), "pinned image not auto-deleted");
            Check(s.Find(oldImage.Id) == s.Items[s.Items.Count - 1], "pinned image kept its original history position");
            var keptTexts = s.Items.Where(x => !x.IsImage).Select(x => x.Text).ToList();
            Check(!keptTexts.Contains("item 0") && !keptTexts.Contains("item 1"), "oldest unpinned items were trimmed");
            Check(keptTexts.Contains("item 2") && keptTexts.Contains("item 11"), "newest unpinned items remain");

            // Reducing the limit only trims unpinned items.
            s.SetMaxItems(10);
            Equal(11, s.Count, "limit change keeps pinned item");
            Equal(1, s.PinnedCount, "pinned count stable after clamp");

            // Unpinning when history is full protects the item just unpinned and trims the oldest OTHER unpinned item.
            Check(s.SetPinned(oldImage.Id, false), "unpin old image");
            Equal(10, s.Count, "unpinning trimmed one other unpinned item");
            Check(s.Find(oldImage.Id) != null, "item just unpinned is protected from immediate trimming");
            Check(File.Exists(oldImagePath), "protected item's file still exists");
            Equal(0, s.PinnedCount, "no pinned items after unpin");
            Check(s.Find(oldImage.Id) != null && !s.Find(oldImage.Id).Pinned, "unpinned item now regular");
            Check(!s.Items.Any(x => x.Text == "item 2"), "oldest other unpinned item was trimmed on unpin");
            Check(s.Items.Any(x => x.Text == "item 3"), "next oldest unpinned item kept");

            // Adding a new clip now trims the oldest unpinned item, which is the formerly pinned image.
            s.AddText("brand new");
            Equal(10, s.Count, "adding a clip keeps unpinned limit at 10");
            Check(s.Find(oldImage.Id) == null, "formerly pinned item is trimmed once it is oldest unpinned");
            Check(!File.Exists(oldImagePath), "trimmed formerly pinned image file deleted");

            HistoryStore reloaded = new HistoryStore(dir);
            reloaded.Load();
            Equal(10, reloaded.Count, "trimmed state persists");
            Equal(0, reloaded.PinnedCount, "pinned count zero after reload");
        }
        finally { DeleteDir(dir); }
    }

    private static void TestLimits()
    {
        string dir = NewDir("limits");
        try
        {
            HistoryStore s = new HistoryStore(dir);
            s.Load();
            StringBuilder sb = new StringBuilder();
            sb.Append('x', HistoryStore.MaxTextChars + 1);
            Check(s.AddText(sb.ToString()) == null, "over-long text ignored");
            Equal(0, s.Count, "over-long text not stored");

            // Missing image file on disk -> item dropped on load, no crash.
            ClipItem img = s.AddImage(Bytes(60, 1000), null, 10, 10);
            ClipItem keep = s.AddText("keep me");
            File.Delete(s.ResolvePath(img.ImageFile));
            HistoryStore reopened = new HistoryStore(dir);
            reopened.Load();
            Equal(1, reopened.Count, "missing image dropped on reload");
            Equal("keep me", reopened.Items[0].Text, "valid item survives");

            // Orphan cleanup
            File.WriteAllBytes(Path.Combine(reopened.ImagesDir, "orphan.png"), Bytes(61, 100));
            File.WriteAllBytes(Path.Combine(reopened.ThumbsDir, "orphan.png"), Bytes(62, 100));
            HistoryStore cleaned = new HistoryStore(dir);
            cleaned.Load();
            Check(!File.Exists(Path.Combine(cleaned.ImagesDir, "orphan.png")), "orphan image cleaned");
            Check(!File.Exists(Path.Combine(cleaned.ThumbsDir, "orphan.png")), "orphan thumb cleaned");
        }
        finally { DeleteDir(dir); }
    }
}
