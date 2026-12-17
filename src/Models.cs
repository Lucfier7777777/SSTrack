using System;
using System.Collections.Generic;
using System.Web.Script.Serialization;

namespace SSTrack
{
    /// <summary>One clipboard history entry: either copied text or a screenshot/image.</summary>
    public sealed class ClipItem
    {
        public string Id { get; set; }
        public string Kind { get; set; }          // "text" or "image"
        public string Text { get; set; }          // full copied text (text items only)
        public string ImageFile { get; set; }     // relative path, e.g. "images/20261216_....png"
        public string ThumbFile { get; set; }     // relative path, e.g. "thumbs/20261216_....png"
        public string Hash { get; set; }          // content hash used for de-duplication
        public int Width { get; set; }            // pixels (image items only)
        public int Height { get; set; }
        public long SizeBytes { get; set; }       // PNG size on disk (image items only)
        public long CopiedAtMs { get; set; }      // UTC Unix milliseconds
        public long LastUsedAtMs { get; set; }    // UTC Unix milliseconds
        public bool Pinned { get; set; }          // pinned items live in the separate Pinned tab and never auto-expire
        public long PinnedAtMs { get; set; }      // UTC Unix milliseconds; orders the Pinned tab (newest pin first)

        [ScriptIgnore]
        public bool IsImage
        {
            get { return string.Equals(Kind, "image", StringComparison.Ordinal); }
        }

        [ScriptIgnore]
        public bool IsText
        {
            get { return !IsImage; }
        }

        public ClipItem Clone()
        {
            return (ClipItem)MemberwiseClone();
        }
    }

    public sealed class HistoryFile
    {
        public int Version { get; set; }
        public List<ClipItem> Items { get; set; }

        public HistoryFile()
        {
            Version = 1;
            Items = new List<ClipItem>();
        }
    }

    public sealed class AppSettings
    {
        public int MaxItems { get; set; }
        public bool OnboardingCompleted { get; set; }

        public AppSettings()
        {
            MaxItems = HistoryStore.DefaultMaxItems;
            OnboardingCompleted = false;
        }
    }

    /// <summary>Small view-model that the history popup binds each row to.</summary>
    public sealed class ClipRow
    {
        public ClipItem Item { get; set; }
        public string Primary { get; set; }
        public string Secondary { get; set; }
        public string TimeText { get; set; }
        public string MetaText { get; set; }
        public bool IsImage { get; set; }
        public string Thumbnail { get; set; }     // file path bound to Image.Source (loaded lazily)
        public string KindGlyph { get; set; }
        public string TooltipText { get; set; }   // image details shown on hover (screenshot tiles hide their text)
        public string AutomationName { get; set; } // screen-reader label for the row
        public bool Pinned { get; set; }
        public string PinGlyph { get; set; }      // pin outline when unpinned, solid pushpin when pinned
        public string PinTooltip { get; set; }
    }
}
