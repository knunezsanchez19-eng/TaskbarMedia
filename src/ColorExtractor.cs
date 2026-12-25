using System;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace TaskbarMedia
{
    internal static class ColorExtractor
    {
        public static readonly Color DefaultPink = Color.FromRgb(0xF4, 0x62, 0xC2);
        public static readonly Color SpotifyGreen = Color.FromRgb(0x1E, 0xD7, 0x60);
        public static readonly Color SkyBlue = Color.FromRgb(0x38, 0xBD, 0xF8);
        public static readonly Color VibrantPurple = Color.FromRgb(0xB4, 0x7A, 0xFF);

        public static Color ResolveAccent(Color extractedColor, string mode)
        {
            if (mode == "pink") return DefaultPink;
            if (mode == "green") return SpotifyGreen;
            if (mode == "blue") return SkyBlue;
            if (mode == "purple") return VibrantPurple;
            return extractedColor;
        }

        public static Color ExtractDominantVibrant(BitmapSource source)
        {
            if (source == null) return DefaultPink;

            try
            {
                BitmapSource converted = source;
                if (source.Format != PixelFormats.Bgra32 && source.Format != PixelFormats.Pbgra32)
                {
                    FormatConvertedBitmap fcb = new FormatConvertedBitmap();
                    fcb.BeginInit();
                    fcb.Source = source;
                    fcb.DestinationFormat = PixelFormats.Bgra32;
                    fcb.EndInit();
                    converted = fcb;
                }

                int w = converted.PixelWidth;
                int h = converted.PixelHeight;
                if (w <= 0 || h <= 0) return DefaultPink;

                int stride = w * 4;
                byte[] pixels = new byte[stride * h];
                converted.CopyPixels(pixels, stride, 0);

                // Bucket hues into 24 bins (15 degrees each) weighted by vibrancy
                const int bins = 24;
                double[] binWeight = new double[bins];
                double[] binR = new double[bins];
                double[] binG = new double[bins];
                double[] binB = new double[bins];

                int stepX = Math.Max(1, w / 36);
                int stepY = Math.Max(1, h / 36);

                for (int y = 0; y < h; y += stepY)
                {
                    int row = y * stride;
                    for (int x = 0; x < w; x += stepX)
                    {
                        int idx = row + x * 4;
                        byte b = pixels[idx];
                        byte g = pixels[idx + 1];
                        byte r = pixels[idx + 2];
                        byte a = pixels[idx + 3];
                        if (a < 180) continue;

                        double hue, sat, val;
                        RgbToHsv(r, g, b, out hue, out sat, out val);

                        // Skip near-black, near-white, and desaturated grays
                        if (val < 0.22 || sat < 0.20) continue;
                        if (val > 0.96 && sat < 0.28) continue;

                        // Weight strongly toward vivid, pleasant mid-bright colors
                        double weight = sat * sat * (0.45 + 0.55 * val);
                        int bin = ((int)Math.Floor(hue / 15.0)) % bins;
                        if (bin < 0) bin += bins;

                        binWeight[bin] += weight;
                        binR[bin] += r * weight;
                        binG[bin] += g * weight;
                        binB[bin] += b * weight;
                    }
                }

                int bestBin = -1;
                double bestScore = 0;
                for (int i = 0; i < bins; i++)
                {
                    // Include neighboring bin weight slightly for smooth clusters
                    double prev = binWeight[(i + bins - 1) % bins];
                    double next = binWeight[(i + 1) % bins];
                    double score = binWeight[i] + 0.35 * (prev + next);
                    if (score > bestScore && binWeight[i] > 0.2)
                    {
                        bestScore = score;
                        bestBin = i;
                    }
                }

                if (bestBin < 0 || binWeight[bestBin] <= 0)
                    return DefaultPink;

                double avgR = binR[bestBin] / binWeight[bestBin];
                double avgG = binG[bestBin] / binWeight[bestBin];
                double avgB = binB[bestBin] / binWeight[bestBin];

                double hFinal, sFinal, vFinal;
                RgbToHsv((byte)Math.Round(avgR), (byte)Math.Round(avgG), (byte)Math.Round(avgB), out hFinal, out sFinal, out vFinal);

                // Clamp so the accent always glows cleanly on dark #141216 surfaces
                sFinal = Math.Max(0.48, Math.Min(0.78, sFinal));
                vFinal = Math.Max(0.84, Math.Min(0.96, vFinal));

                return HsvToRgb(hFinal, sFinal, vFinal);
            }
            catch
            {
                return DefaultPink;
            }
        }

        public static Color GetContrastTextColor(Color bg)
        {
            double luminance = (0.299 * bg.R + 0.587 * bg.G + 0.114 * bg.B) / 255.0;
            return luminance > 0.48 ? Color.FromRgb(0x14, 0x12, 0x16) : Colors.White;
        }

        private static void RgbToHsv(byte r, byte g, byte b, out double h, out double s, out double v)
        {
            double rd = r / 255.0;
            double gd = g / 255.0;
            double bd = b / 255.0;
            double max = Math.Max(rd, Math.Max(gd, bd));
            double min = Math.Min(rd, Math.Min(gd, bd));
            double delta = max - min;

            v = max;
            s = max <= 0.0001 ? 0 : delta / max;

            if (delta <= 0.0001)
            {
                h = 0;
            }
            else if (Math.Abs(max - rd) < 0.0001)
            {
                h = 60.0 * (((gd - bd) / delta) % 6.0);
            }
            else if (Math.Abs(max - gd) < 0.0001)
            {
                h = 60.0 * (((bd - rd) / delta) + 2.0);
            }
            else
            {
                h = 60.0 * (((rd - gd) / delta) + 4.0);
            }

            if (h < 0) h += 360.0;
        }

        private static Color HsvToRgb(double h, double s, double v)
        {
            h = h % 360.0;
            if (h < 0) h += 360.0;

            double c = v * s;
            double x = c * (1.0 - Math.Abs((h / 60.0) % 2.0 - 1.0));
            double m = v - c;

            double r = 0, g = 0, b = 0;
            if (h < 60) { r = c; g = x; }
            else if (h < 120) { r = x; g = c; }
            else if (h < 180) { g = c; b = x; }
            else if (h < 240) { g = x; b = c; }
            else if (h < 300) { r = x; b = c; }
            else { r = c; b = x; }

            return Color.FromRgb(
                (byte)Math.Max(0, Math.Min(255, Math.Round((r + m) * 255.0))),
                (byte)Math.Max(0, Math.Min(255, Math.Round((g + m) * 255.0))),
                (byte)Math.Max(0, Math.Min(255, Math.Round((b + m) * 255.0))));
        }
    }
}
