using System;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace SSTrack
{
    internal static class ImageHelper
    {
        /// <summary>Encodes a frozen BitmapSource as PNG bytes.</summary>
        public static byte[] EncodePng(BitmapSource source)
        {
            if (source == null) throw new ArgumentNullException("source");
            PngBitmapEncoder encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(source));
            using (MemoryStream ms = new MemoryStream())
            {
                encoder.Save(ms);
                return ms.ToArray();
            }
        }

        /// <summary>
        /// Creates a small PNG preview (at most maxWidth x maxHeight, never upscaled).
        /// Falls back to the full PNG bytes if anything goes wrong.
        /// </summary>
        public static byte[] MakeThumbnailPng(BitmapSource source, byte[] fullPng, int maxWidth, int maxHeight)
        {
            try
            {
                if (source.PixelWidth <= maxWidth && source.PixelHeight <= maxHeight) return fullPng;
                double scale = Math.Min((double)maxWidth / source.PixelWidth, (double)maxHeight / source.PixelHeight);
                if (scale >= 1.0) return fullPng;
                if (scale < 0.01) scale = 0.01;
                TransformedBitmap scaled = new TransformedBitmap(source, new ScaleTransform(scale, scale));
                scaled.Freeze();
                return EncodePng(scaled);
            }
            catch (Exception)
            {
                return fullPng;
            }
        }

        /// <summary>Loads PNG bytes into a frozen BitmapImage (stream can be disposed afterwards).</summary>
        public static BitmapImage LoadFromBytes(byte[] bytes, int decodePixelWidth)
        {
            if (bytes == null || bytes.Length == 0) throw new ArgumentException("bytes");
            BitmapImage image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
            if (decodePixelWidth > 0) image.DecodePixelWidth = decodePixelWidth;
            image.StreamSource = new MemoryStream(bytes);
            image.EndInit();
            image.Freeze();
            return image;
        }

        public static BitmapImage LoadFromFile(string path, int decodePixelWidth)
        {
            return LoadFromBytes(File.ReadAllBytes(path), decodePixelWidth);
        }
    }
}
