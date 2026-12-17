using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Media.Imaging;

namespace SSTrack
{
    /// <summary>All direct interaction with the Windows clipboard lives here.</summary>
    internal static class ClipboardHelper
    {
        private const int MaxAttempts = 10;
        private const int RetryDelayMs = 35;

        private static readonly uint FmtExcludeFromMonitor = NativeMethods.RegisterClipboardFormat("ExcludeClipboardContentFromMonitorProcessing");
        private static readonly uint FmtCanIncludeInHistory = NativeMethods.RegisterClipboardFormat("CanIncludeInClipboardHistory");

        public sealed class Snapshot
        {
            public string Text;
            public BitmapSource Image;
            public bool HasContent { get { return Text != null || Image != null; } }
        }

        public sealed class WriteResult
        {
            public bool Ok;
            public long Sequence;
            public string Error;
        }

        private static T Retry<T>(Func<T> action)
        {
            for (int attempt = 0; ; attempt++)
            {
                try
                {
                    return action();
                }
                catch (ExternalException)
                {
                    if (attempt >= MaxAttempts - 1) throw;
                    Thread.Sleep(RetryDelayMs);
                }
            }
        }

        /// <summary>
        /// Password managers and other privacy-aware apps mark clipboard data so clipboard monitors skip it.
        /// We honour both documented opt-out formats. Fails open only if the clipboard cannot be opened at all
        /// after retries (in which case the subsequent clipboard read will normally fail as well).
        /// </summary>
        public static bool IsExcludedBySource()
        {
            for (int attempt = 0; ; attempt++)
            {
                if (NativeMethods.OpenClipboard(IntPtr.Zero))
                {
                    try
                    {
                        if (FmtExcludeFromMonitor != 0 && NativeMethods.IsClipboardFormatAvailable(FmtExcludeFromMonitor))
                            return true;
                        if (FmtCanIncludeInHistory != 0 && NativeMethods.IsClipboardFormatAvailable(FmtCanIncludeInHistory))
                        {
                            IntPtr handle = NativeMethods.GetClipboardData(FmtCanIncludeInHistory);
                            if (handle != IntPtr.Zero)
                            {
                                IntPtr ptr = NativeMethods.GlobalLock(handle);
                                if (ptr != IntPtr.Zero)
                                {
                                    try
                                    {
                                        int value = Marshal.ReadInt32(ptr);
                                        if (value == 0) return true;
                                    }
                                    finally
                                    {
                                        NativeMethods.GlobalUnlock(handle);
                                    }
                                }
                            }
                        }
                        return false;
                    }
                    finally
                    {
                        NativeMethods.CloseClipboard();
                    }
                }
                if (attempt >= 6) return false;
                Thread.Sleep(25);
            }
        }

        /// <summary>Reads the current clipboard as text (preferred) or an image. Returns null on failure.</summary>
        public static Snapshot Read()
        {
            try
            {
                return Retry<Snapshot>(delegate
                {
                    Snapshot snap = new Snapshot();
                    // Text wins when both formats are offered (e.g. copying cells from Excel or rich text).
                    if (Clipboard.ContainsText())
                    {
                        string text = Clipboard.GetText();
                        if (text != null)
                        {
                            text = text.TrimEnd('\0');
                            if (!string.IsNullOrWhiteSpace(text)) snap.Text = text;
                        }
                    }
                    if (snap.Text == null && Clipboard.ContainsImage())
                    {
                        BitmapSource img = Clipboard.GetImage();
                        if (img != null)
                        {
                            if (img.CanFreeze) img.Freeze();
                            snap.Image = img;
                        }
                    }
                    return snap;
                });
            }
            catch (Exception)
            {
                return null;
            }
        }

        public static WriteResult WriteText(string text)
        {
            WriteResult result = new WriteResult();
            try
            {
                DataObject data = new DataObject();
                data.SetData(DataFormats.UnicodeText, text ?? string.Empty);
                Retry<bool>(delegate
                {
                    Clipboard.SetDataObject(data, true);
                    return true;
                });
                result.Ok = true;
                // The sequence number may advance more than once while OLE flushes the data object;
                // App records the number on the next clipboard update instead of relying on this value.
                result.Sequence = (long)NativeMethods.GetClipboardSequenceNumber();
            }
            catch (Exception ex)
            {
                result.Ok = false;
                result.Error = ex.Message;
            }
            return result;
        }

        public static WriteResult WriteImage(byte[] pngBytes)
        {
            WriteResult result = new WriteResult();
            try
            {
                BitmapImage image = ImageHelper.LoadFromBytes(pngBytes, 0);
                byte[] pngCopy = (byte[])pngBytes.Clone();
                // A fresh DataObject per attempt: WPF data objects should not be reused after a failed flush.
                Retry<bool>(delegate
                {
                    DataObject data = new DataObject();
                    data.SetImage(image);
                    data.SetData("PNG", new MemoryStream(pngCopy), true);
                    Clipboard.SetDataObject(data, true);
                    return true;
                });
                result.Ok = true;
                result.Sequence = (long)NativeMethods.GetClipboardSequenceNumber();
            }
            catch (Exception ex)
            {
                result.Ok = false;
                result.Error = ex.Message;
            }
            return result;
        }
    }
}
