using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace ArcMapAI
{
    // Pure validation and break maths for the raster tools. Keeping it free of
    // ArcObjects makes every rule testable without ArcMap.
    internal static class RasterToolSupport
    {
        public const int MaximumClasses = 64;

        private static readonly string[] RasterFileExtensions = { ".tif", ".tiff", ".img" };

        public static string ValidateRasterOutputPath(string outputPath)
        {
            if (String.IsNullOrWhiteSpace(outputPath))
                throw new ArgumentException("缺少参数: output_path");
            string path = outputPath.Trim();
            bool driveAbsolute = path.Length >= 3 && Char.IsLetter(path[0]) && path[1] == ':' &&
                (path[2] == '\\' || path[2] == '/');
            bool uncAbsolute = path.StartsWith("\\\\", StringComparison.Ordinal);
            if (!driveAbsolute && !uncAbsolute)
                throw new ArgumentException("output_path 必须是根路径明确的绝对路径: " + outputPath);
            string full = Path.GetFullPath(path);
            string extension = Path.GetExtension(full);
            bool gridDirectory = String.IsNullOrEmpty(extension);
            if (!gridDirectory)
            {
                bool allowed = false;
                foreach (string candidate in RasterFileExtensions)
                {
                    if (String.Equals(extension, candidate, StringComparison.OrdinalIgnoreCase))
                    {
                        allowed = true;
                        break;
                    }
                }
                if (!allowed)
                    throw new ArgumentException("栅格输出只支持 .tif/.tiff/.img 文件或无扩展名的 ESRI Grid 目录: " + full);
            }
            string parent = Path.GetDirectoryName(full);
            if (String.IsNullOrWhiteSpace(parent) || !Directory.Exists(parent))
                throw new DirectoryNotFoundException("输出父目录必须已经存在: " + parent);
            if (File.Exists(full) || Directory.Exists(full))
                throw new IOException("目标已存在，禁止覆盖: " + full);
            return full;
        }

        // Lower bounds of each class, strictly ascending. ArcObjects treats
        // Break(i) as the lower bound of class i; the last class extends to the
        // raster maximum.
        public static double[] ValidateBreaks(IList<object> raw)
        {
            if (raw == null || raw.Count < 2)
                throw new ArgumentException("breaks 至少需要 2 个分级下界。");
            if (raw.Count > MaximumClasses)
                throw new ArgumentOutOfRangeException("breaks", "breaks 最多 " + MaximumClasses + " 个。");
            double[] breaks = new double[raw.Count];
            for (int index = 0; index < raw.Count; index++)
            {
                object item = raw[index];
                if (item == null)
                    throw new ArgumentException("breaks 第 " + index + " 项为空。");
                double value;
                if (!Double.TryParse(Convert.ToString(item, CultureInfo.InvariantCulture),
                    NumberStyles.Float, CultureInfo.InvariantCulture, out value))
                    throw new ArgumentException("breaks 必须是数值: " + Convert.ToString(item, CultureInfo.InvariantCulture));
                if (Double.IsNaN(value) || Double.IsInfinity(value))
                    throw new ArgumentException("breaks 必须是有限数值。");
                breaks[index] = value;
            }
            for (int index = 1; index < breaks.Length; index++)
            {
                if (breaks[index] <= breaks[index - 1])
                    throw new ArgumentException("breaks 必须严格递增；第 " + index + " 项不大于前一项。");
            }
            return breaks;
        }

        public static List<string> ValidateClassColors(IList<object> raw, int classCount)
        {
            List<string> colors = new List<string>();
            if (raw == null || raw.Count == 0)
                throw new ArgumentException("colors 不能为空；需要与分级数相同的颜色，或 2-8 个色带颜色。");
            foreach (object item in raw)
            {
                if (item == null)
                    throw new ArgumentException("colors 含有空项。");
                string normalized = NormalizeColor(Convert.ToString(item, CultureInfo.InvariantCulture));
                if (String.IsNullOrEmpty(normalized))
                    throw new ArgumentException("colors 必须是 #RRGGBB 或 #RGB: " +
                        Convert.ToString(item, CultureInfo.InvariantCulture));
                colors.Add(normalized);
            }
            if (colors.Count == classCount)
                return colors;
            if (colors.Count < 2 || colors.Count > 8)
                throw new ArgumentException("colors 需要与分级数相同的颜色（" + classCount +
                    " 个），或 2-8 个用于插值的色带颜色；当前 " + colors.Count + " 个。");
            return InterpolateColors(colors, classCount);
        }

        public static List<string> InterpolateColors(IList<string> ramp, int classCount)
        {
            if (ramp == null || ramp.Count < 2)
                throw new ArgumentException("色带至少需要 2 个颜色。");
            if (classCount < 1)
                throw new ArgumentOutOfRangeException("classCount", "分级数必须为正数。");
            List<string> result = new List<string>();
            for (int index = 0; index < classCount; index++)
            {
                double position = classCount == 1 ? 0 : (double)index / (classCount - 1);
                double scaled = position * (ramp.Count - 1);
                int left = (int)Math.Floor(scaled);
                if (left >= ramp.Count - 1)
                    left = ramp.Count - 2;
                double fraction = scaled - left;
                int from = CartographyMath.ParseHexRgb(ramp[left]);
                int to = CartographyMath.ParseHexRgb(ramp[left + 1]);
                int red = (int)Math.Round(((from >> 16) & 255) + (((to >> 16) & 255) - ((from >> 16) & 255)) * fraction);
                int green = (int)Math.Round(((from >> 8) & 255) + (((to >> 8) & 255) - ((from >> 8) & 255)) * fraction);
                int blue = (int)Math.Round((from & 255) + ((to & 255) - (from & 255)) * fraction);
                result.Add("#" + ((red << 16) | (green << 8) | blue).ToString("X6", CultureInfo.InvariantCulture));
            }
            return result;
        }

        public static List<string> ValidateClassLabels(IList<object> raw, int classCount)
        {
            if (raw == null || raw.Count == 0)
                return null;
            if (raw.Count != classCount)
                throw new ArgumentException("labels 数量必须等于分级数 " + classCount + "，当前 " + raw.Count + "。");
            List<string> labels = new List<string>();
            foreach (object item in raw)
                labels.Add(item == null ? "" : Convert.ToString(item, CultureInfo.InvariantCulture));
            return labels;
        }

        // Lower bounds for an equal-interval classification. The first bound is
        // the raster minimum and the last class extends to the maximum.
        public static double[] EqualIntervalLowerBreaks(double minimum, double maximum, int classCount)
        {
            if (classCount < 2 || classCount > MaximumClasses)
                throw new ArgumentOutOfRangeException("class_count", "class_count 必须在 2-" + MaximumClasses + " 之间。");
            if (Double.IsNaN(minimum) || Double.IsNaN(maximum) ||
                Double.IsInfinity(minimum) || Double.IsInfinity(maximum))
                throw new ArgumentException("栅格统计值无效，无法等间距分级。");
            if (maximum <= minimum)
                throw new ArgumentException("栅格最大值必须大于最小值，无法分级。");
            double[] breaks = new double[classCount];
            double range = maximum - minimum;
            for (int index = 0; index < classCount; index++)
                breaks[index] = minimum + range * index / classCount;
            return breaks;
        }

        // Quantile lower bounds from histogram bins. counts and binUpperEdges
        // must have the same length; the first bound is the raster minimum and
        // every later bound is the upper edge of the bin that reaches the
        // target cumulative count.
        public static double[] QuantileLowerBreaks(IList<double> counts, IList<double> binUpperEdges,
            double minimum, int classCount)
        {
            if (counts == null || binUpperEdges == null || counts.Count == 0)
                throw new ArgumentException("栅格直方图为空，无法按分位数分级。");
            if (counts.Count != binUpperEdges.Count)
                throw new ArgumentException("直方图计数与分箱边界数量不一致。");
            if (classCount < 2 || classCount > MaximumClasses)
                throw new ArgumentOutOfRangeException("class_count", "class_count 必须在 2-" + MaximumClasses + " 之间。");
            if (Double.IsNaN(minimum) || Double.IsInfinity(minimum))
                throw new ArgumentException("栅格最小值无效，无法按分位数分级。");
            double total = 0;
            foreach (double count in counts)
            {
                if (count < 0)
                    throw new ArgumentException("直方图计数不能为负数。");
                total += count;
            }
            if (total <= 0)
                throw new ArgumentException("直方图没有有效像元，无法按分位数分级。");

            double[] breaks = new double[classCount];
            breaks[0] = minimum;
            double cumulative = 0;
            int bin = 0;
            for (int index = 1; index < classCount; index++)
            {
                double target = total * index / classCount;
                while (bin < counts.Count - 1 && cumulative + counts[bin] < target)
                {
                    cumulative += counts[bin];
                    bin++;
                }
                breaks[index] = binUpperEdges[bin];
            }
            for (int index = 1; index < breaks.Length; index++)
            {
                if (breaks[index] <= breaks[index - 1])
                    throw new InvalidOperationException("分位数断点不严格递增（数据分布过于集中），请改用 breaks 或 equal-interval。");
            }
            return breaks;
        }

        public static double ValidateContourInterval(double value)
        {
            if (Double.IsNaN(value) || Double.IsInfinity(value) || value <= 0)
                throw new ArgumentException("contour_interval 必须是有限正数。");
            return value;
        }

        public static double ValidateAzimuth(double value)
        {
            if (Double.IsNaN(value) || Double.IsInfinity(value) || value < 0 || value > 360)
                throw new ArgumentOutOfRangeException("azimuth", "azimuth 必须在 0-360 度之间。");
            return value;
        }

        public static double ValidateAltitude(double value)
        {
            if (Double.IsNaN(value) || Double.IsInfinity(value) || value < 0 || value > 90)
                throw new ArgumentOutOfRangeException("altitude", "altitude 必须在 0-90 度之间。");
            return value;
        }

        public static double ValidateZFactor(double value)
        {
            if (Double.IsNaN(value) || Double.IsInfinity(value) || value <= 0)
                throw new ArgumentException("z_factor 必须是有限正数。");
            return value;
        }

        public static string NormalizeColor(string value)
        {
            string text = (value ?? "").Trim();
            if (text.Length == 0)
                return "";
            try
            {
                int rgb = CartographyMath.ParseHexRgb(text);
                return "#" + rgb.ToString("X6", CultureInfo.InvariantCulture);
            }
            catch
            {
                return "";
            }
        }
    }
}
