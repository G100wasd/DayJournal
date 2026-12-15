using System;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace DayJournal.Storage
{
    internal static class PhotoCodec
    {
        public const int LongSide = 4096;
        public const int ThumbSize = 400;

        public static Photo FromFile(string path)
        {
            using var stream = new FileStream(Notebook.LocalPath(path), FileMode.Open, FileAccess.Read, FileShare.Read);
            if (stream.Length > 64L * 1024 * 1024) throw new ArchiveProblem("原图片超过 64 MiB，请先缩小。");
            return FromBitmap(Decode(stream, LongSide, false));
        }

        public static Photo FromBitmap(BitmapSource picture)
        {
            CheckSize(picture.PixelWidth, picture.PixelHeight);
            double ratio = (double)LongSide/Math.Max(picture.PixelWidth, picture.PixelHeight);
            if (ratio < 1) picture = new TransformedBitmap(picture, new ScaleTransform(ratio,ratio));
            // A fresh bitmap frame writes pixels only, excluding camera/GPS metadata and file paths.
            if (picture.Format != PixelFormats.Bgra32 && picture.Format != PixelFormats.Bgr24 &&
                picture.Format != PixelFormats.Bgr32)
                picture = new FormatConvertedBitmap(picture, PixelFormats.Bgra32, null, 0);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(picture, null, null, null));
            using var dest = new MemoryStream();
            encoder.Save(dest);
            if (dest.Length > DayArchive.MaxPhotoBytes)
                throw new ArchiveProblem("转为 PNG 后超过 48 MiB，请先缩小图片。");
            return Photo.Create(dest.ToArray());
        }

        public static BitmapSource Preview(byte[] bytes, int longSide = ThumbSize)
        {
            using var src = new MemoryStream(bytes, false);
            var source = Decode(src, longSide, true);
            // CacheOption.OnLoad permits closing the stream, but BitmapImage can retain a
            // MemoryStream's full buffer. Detach a bounded thumbnail before returning to the UI.
            var converted = new FormatConvertedBitmap(source, PixelFormats.Pbgra32, null, 0);
            int stride = checked(converted.PixelWidth*4);
            byte[] pixels = new byte[checked(stride*converted.PixelHeight)];
            converted.CopyPixels(pixels, stride, 0);
            var result = BitmapSource.Create(converted.PixelWidth, converted.PixelHeight, 96,96, PixelFormats.Pbgra32, null,pixels,stride);
            result.Freeze();
            return result;
        }

        private static void CheckSize(int w, int h)
        {
            if (w < 1 || h < 1 || (long)w*h > 64000000 || w > 32768 || h > 32768)
                throw new ArchiveProblem("图片尺寸异常或超过 6400 万像素。");
        }

        private static BitmapSource Decode(Stream stream, int limit, bool pngOnly)
        {
            var decoder = BitmapDecoder.Create(stream, BitmapCreateOptions.DelayCreation |
                BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.None);
            if (pngOnly && !(decoder is PngBitmapDecoder)) throw new InvalidDataException("附件不是 PNG 图片。");
            BitmapFrame frame = decoder.Frames[0];
            int w = frame.PixelWidth, h = frame.PixelHeight;
            CheckSize(w,h);
            int orientation = 1;
            if (decoder is JpegBitmapDecoder || decoder is TiffBitmapDecoder)
            {
                try
                {
                    var metadata = frame.Metadata as BitmapMetadata;
                    object? turn = metadata?.GetQuery(decoder is JpegBitmapDecoder ? "/app1/ifd/{ushort=274}" : "/ifd/{ushort=274}");
                    if (turn is ushort value) orientation = value;
                }
                catch (Exception ex) when (ex is NotSupportedException || ex is ArgumentException || ex is FileFormatException) { }
            }
            stream.Position = 0;
            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.StreamSource = stream;
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
            if (Math.Max(w,h) > limit)
            {
                if (w >= h) bitmap.DecodePixelWidth = limit;
                else bitmap.DecodePixelHeight = limit;
            }
            switch (orientation)
            {
                case 3: case 4: bitmap.Rotation = Rotation.Rotate180; break;
                case 5: case 6: bitmap.Rotation = Rotation.Rotate90; break;
                case 7: case 8: bitmap.Rotation = Rotation.Rotate270; break;
            }
            bitmap.EndInit();
            bitmap.Freeze();
            if (orientation == 2 || orientation == 4 || orientation == 5 || orientation == 7)
            {
                var flipped = new TransformedBitmap(bitmap,new ScaleTransform(-1,1));
                flipped.Freeze();
                return flipped;
            }
            return bitmap;
        }
    }
}
