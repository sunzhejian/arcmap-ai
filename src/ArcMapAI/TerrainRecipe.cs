using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;

namespace ArcMapAI
{
    // Lower bounds and legend colours transcribed from the two reference
    // legends. They are elevation values only for the matching source DEMs.
    internal sealed class TerrainRecipe
    {
        private static readonly double[] ValleyBreaks = {
            946.3716431, 956.9460077, 969.1471975, 980.5349747, 991.1093392,
            1000.056879, 1009.004419, 1017.951958, 1026.899497, 1036.660449,
            1046.421401, 1056.182353, 1065.943304, 1076.517669, 1086.278621,
            1096.039573, 1105.800524, 1115.561476, 1126.135841, 1138.337031
        };
        private static readonly double[] ProvinceBreaks = {
            -125, 92, 147, 189, 235, 281, 326, 371, 416, 462, 511, 564, 620, 679,
            740, 807, 882, 967, 1070, 1228
        };
        private static readonly string[] ValleyColors = {
            "#9D206E", "#A73A76", "#B54C82", "#C0658B", "#CB7490",
            "#D68EA1", "#DBA3A0", "#E8C0AB", "#F1D6B4", "#F7F5B9",
            "#F2F7B8", "#E2E8A5", "#D1D699", "#BBC586", "#AAB577",
            "#9FAA65", "#8D9754", "#7E8A40", "#6E783B", "#646F30"
        };
        private static readonly string[] ProvinceColors = {
            "#BBEDE9", "#C9F5D2", "#E8FAD7", "#FFFFE0", "#FFFFD4",
            "#FFFFC7", "#FAF8BE", "#F5EDBC", "#EDE3BE", "#DECFAD",
            "#D1BF9F", "#C4B195", "#C9BAAD", "#CCC6CA", "#CCCAD9",
            "#D2CAD9", "#D7CAD9", "#E3D8E3", "#F2EBF2", "#FFFFFF"
        };

        internal bool Province;
        internal bool ReferenceRange;
        internal string Profile { get { return Province ? "province" : "valley"; } }
        internal double[] Breaks;
        internal string[] Colors;
        internal string[] Labels;
        internal string LabelField;
        internal int Transparency;
        internal int Contrast { get { return Province ? 10 : 0; } }
        internal int Brightness { get { return Province ? -15 : 0; } }
        internal double CyanInterval;
        internal double SecondaryInterval;
        internal string PaletteSource = "preset";

        internal static TerrainRecipe Create(string profile, string labelMode, int columns, int rows,
            double minimum, double maximum)
        {
            if (columns <= 0 || rows <= 0 || !(maximum > minimum) || Double.IsInfinity(maximum - minimum))
                throw new ArgumentException("需要具有有效高程范围的单波段 DEM。");
            bool valley = columns == 486 && rows == 327 && Math.Abs(minimum - 946.3716431) < 0.01 &&
                Math.Abs(maximum - 1153.7918701) < 0.01;
            bool province = columns == 11540 && rows == 10980 && minimum == -125 && maximum == 3814;
            if (profile == "auto")
            {
                if (!valley && !province)
                    throw new ArgumentException("该 DEM 与两个示例的尺寸或高程不符，请明确选择 valley 或 province。");
                profile = province ? "province" : "valley";
            }
            if (profile != "province" && profile != "valley")
                throw new ArgumentException("profile 应为 auto、valley 或 province。");
            if (labelMode != "id" && labelMode != "elevation" && labelMode != "none")
                throw new ArgumentException("label_mode 应为 id、elevation 或 none。");
            TerrainRecipe plan = new TerrainRecipe();
            plan.Province = profile == "province";
            plan.ReferenceRange = plan.Province ? province : valley;
            plan.LabelField = labelMode == "id" ? "Id" : labelMode == "elevation" ? "Contour" : "";
            plan.Colors = (string[])(plan.Province ? ProvinceColors : ValleyColors).Clone();
            plan.Transparency = plan.Province ? 10 : 50;
            if (plan.ReferenceRange)
            {
                plan.Breaks = (double[])(plan.Province ? ProvinceBreaks : ValleyBreaks).Clone();
                plan.Breaks[0] = minimum;
                plan.CyanInterval = plan.Province ? 400 : 75;
                plan.SecondaryInterval = plan.Province ? 1000 : 15;
                // Integer elevation classes include the exact upper value.
                if (plan.Province)
                    for (int i = 1; i < plan.Breaks.Length; i++) plan.Breaks[i] += 0.0000001;
            }
            else
            {
                plan.Breaks = RasterToolSupport.EqualIntervalLowerBreaks(minimum, maximum, 20);
                plan.CyanInterval = (maximum - minimum) / (plan.Province ? 10 : 4);
                plan.SecondaryInterval = (maximum - minimum) / (plan.Province ? 4 : 20);
            }
            plan.Labels = new string[plan.Breaks.Length];
            for (int i = 0; i < plan.Labels.Length; i++)
            {
                double upper = i == plan.Labels.Length - 1 ? maximum : plan.Breaks[i + 1];
                if (i < plan.Labels.Length - 1 && plan.ReferenceRange) upper -= 0.0000001;
                plan.Labels[i] = Format(plan.Breaks[i]) + " - " + Format(upper);
            }
            return plan;
        }

        private static string Format(double value)
        {
            return value.ToString("#,0.#######", CultureInfo.InvariantCulture);
        }

        // Search the left-hand TOC for a vertical sequence of twenty swatches.
        // Reject unrelated screenshots instead of sampling toolbars or map pixels.
        internal void SampleLegend(Bitmap image)
        {
            if ((long)image.Width * image.Height > 32000000)
                throw new ArgumentException("参考截图过大，请使用不超过 3200 万像素的截图。");
            Color[] expected = Array.ConvertAll(Colors, ColorTranslator.FromHtml);
            int bestX = -1, bestY = -1;
            double bestPitch = 0, best = 20 * 3 * 13;
            foreach (double pitch in new[] { 25.0, 25.0 * image.Width / 1917.0, 20, 24, 30, 31.25, 37.5, 50 })
            {
                if (pitch < 10 || 19 * pitch + 6 > image.Height) continue;
                for (int x = 4; x < Math.Min(image.Width / 4, 350); x += 3)
                for (int y = 3; y + 19 * pitch + 3 < image.Height; y += 2)
                {
                    if (ColorDistance(image.GetPixel(x, y), expected[0]) > 60) continue;
                    double score = 0;
                    for (int i = 0; i < expected.Length && score < best; i++)
                    {
                        int row = y + (int)Math.Round(i * pitch);
                        score += ColorDistance(image.GetPixel(x, row), expected[i]);
                        score += 0.5 * (ColorDistance(image.GetPixel(x - 2, row - 2), expected[i]) +
                            ColorDistance(image.GetPixel(x + 2, row + 2), expected[i]));
                    }
                    if (score < best) { best = score; bestX = x; bestY = y; bestPitch = pitch; }
                }
            }
            if (bestX < 0) throw new ArgumentException("未找到与所选样式相符的 20 级图例。请保留左侧图例，或不传截图以使用预设。");
            for (int i = 0; i < Colors.Length; i++)
            {
                int y = bestY + (int)Math.Round(i * bestPitch);
                int[] channels = new int[3];
                for (int channel = 0; channel < 3; channel++)
                {
                    List<byte> samples = new List<byte>();
                    for (int dx = -2; dx <= 2; dx++)
                    for (int dy = -2; dy <= 2; dy++)
                    {
                        Color c = image.GetPixel(bestX + dx, y + dy);
                        samples.Add(channel == 0 ? c.R : channel == 1 ? c.G : c.B);
                    }
                    samples.Sort();
                    channels[channel] = samples[samples.Count / 2];
                }
                Color sampled = Color.FromArgb(channels[0], channels[1], channels[2]);
                if (ColorDistance(sampled, expected[i]) > 65)
                    throw new ArgumentException("图例第 " + (i + 1) + " 级取色异常，请检查截图是否遮挡。");
                Colors[i] = String.Format("#{0:X2}{1:X2}{2:X2}", sampled.R, sampled.G, sampled.B);
            }
            PaletteSource = "screenshot";
        }

        private static int ColorDistance(Color a, Color b)
        {
            return Math.Abs(a.R - b.R) + Math.Abs(a.G - b.G) + Math.Abs(a.B - b.B);
        }

        internal static string ResolveDem(IEnumerable<string> files)
        {
            List<string> candidates = new List<string>();
            List<string> named = new List<string>();
            foreach (string file in files)
            {
                string extension = Path.GetExtension(file).ToLowerInvariant();
                bool grid = String.Equals(Path.GetFileName(file), "hdr.adf", StringComparison.OrdinalIgnoreCase);
                if (!grid && extension != ".tif" && extension != ".tiff") continue;
                string path = grid ? Path.GetDirectoryName(file) : file;
                candidates.Add(path);
                string stem = Path.GetFileNameWithoutExtension(path).ToLowerInvariant();
                if (stem == "dem" || stem.EndsWith("_dem")) named.Add(path);
            }
            if (named.Count == 1) return named[0];
            if (candidates.Count == 1) return candidates[0];
            throw new ArgumentException(candidates.Count == 0 ? "压缩包没有 ESRI Grid 或 TIFF 高程栅格。" :
                "压缩包有多个候选栅格，无法确定 DEM。请直接指定 TIFF 或 Grid 的 hdr.adf。");
        }

        internal static bool IsComponent(string dem, string path)
        {
            if (String.Equals(Path.GetDirectoryName(path), dem, StringComparison.OrdinalIgnoreCase))
                return String.Equals(Path.GetExtension(path), ".adf", StringComparison.OrdinalIgnoreCase);
            if (String.Equals(Path.Combine(Path.GetDirectoryName(dem), "info"), Path.GetDirectoryName(path),
                StringComparison.OrdinalIgnoreCase) && String.IsNullOrEmpty(Path.GetExtension(dem)))
                return Path.GetFileName(path).StartsWith("arc", StringComparison.OrdinalIgnoreCase) &&
                    Array.IndexOf(new[] { ".dir", ".dat", ".nit" }, Path.GetExtension(path).ToLowerInvariant()) >= 0;
            foreach (string suffix in new[] { "", ".aux", ".aux.xml", ".ovr", ".vat.dbf", ".vat.cpg" })
                if (String.Equals(dem + suffix, path, StringComparison.OrdinalIgnoreCase)) return true;
            foreach (string extension in new[] { ".tfw", ".tifw", ".prj" })
                if (String.Equals(Path.ChangeExtension(dem, extension), path, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }
    }
}
