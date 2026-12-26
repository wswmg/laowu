using System;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace LaoWu
{
    // Build-time only. Preserve the source atlases for editing and preview.
    internal static class AssetBuild
    {
        static long MakeSheet(string input, string output, int edge)
        {
            if (edge == 0)
            {
                File.Copy(input, output);
                return new FileInfo(output).Length;
            }
            BitmapSource image;
            using (var stream = File.OpenRead(input))
            {
                var decoder = new PngBitmapDecoder(stream, BitmapCreateOptions.IgnoreColorProfile,
                    BitmapCacheOption.OnLoad);
                image = decoder.Frames[0];
            }
            if (Math.Max(image.PixelWidth, image.PixelHeight) <= edge)
            {
                File.Copy(input, output);
                return new FileInfo(output).Length;
            }
            // Filter in premultiplied alpha to keep hidden RGB out of fur edges.
            image = new FormatConvertedBitmap(image, PixelFormats.Pbgra32, null, 0);
            double factor = (double)edge / Math.Max(image.PixelWidth, image.PixelHeight);
            image = new TransformedBitmap(image, new ScaleTransform(factor, factor));
            image = new FormatConvertedBitmap(image, PixelFormats.Bgra32, null, 0);
            int w = image.PixelWidth, h = image.PixelHeight;
            var pixels = new byte[w * h * 4];
            image.CopyPixels(pixels, w * 4, 0);
            // Discard near-transparent background noise (at most 3/255 opacity).
            // This also prevents stray pixels from blocking clicks on the desktop.
            for (int i = 0; i < pixels.Length; i += 4)
                if (pixels[i+3] < 4) pixels[i] = pixels[i+1] = pixels[i+2] = pixels[i+3] = 0;
            var sheet = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, pixels, w * 4);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(sheet));
            using (var stream = new FileStream(output, FileMode.CreateNew, FileAccess.Write))
            {
                encoder.Save(stream);
                return stream.Length;
            }
        }

        [STAThread]
        public static int Main(string[] args)
        {
            try
            {
                if (args.Length != 3) throw new ArgumentException("AssetBuild input output maxEdge");
                int maxEdge = int.Parse(args[2]);
                if (maxEdge <= 0) throw new ArgumentOutOfRangeException("maxEdge");
                Directory.CreateDirectory(args[1]);
                long total = 0, baseSize = 0;
                for (int i = 0; i <= 26; ++i)
                {
                    // The replacement atlas is referenced directly as sprite24.
                    if (i == 14) continue;
                    string file = i + ".png";
                    int edge = i == 2 || i == 3 ? 0 : maxEdge;
                    total += MakeSheet(Path.Combine(args[0], file), Path.Combine(args[1], file), edge);
                    if (i == 7) baseSize = total;
                }
                Console.WriteLine("26 atlases: {0:N0} bytes (base {1:N0}, additional {2:N0})",
                    total, baseSize, total - baseSize);
                return 0;
            }
            catch (Exception e)
            {
                Console.Error.WriteLine(e.Message);
                return 1;
            }
        }
    }
}
