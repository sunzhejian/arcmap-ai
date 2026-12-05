using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;

namespace ArcMapAI
{
    // Dependency-free, read-only raster evidence for photo-based map replication.
    internal static class MapImageAnalysis
    {
        private const int InspectMaxEdge = 512;
        private const int CompareMaxEdge = 640;
        private const int GridSize = 8;
        private const double ChangedCellThreshold = 18.0;

        private sealed class ColorCount
        {
            internal int Color;
            internal int Count;
        }

        private sealed class CellDifference
        {
            internal int Row;
            internal int Column;
            internal double Error;
            internal Color Reference;
            internal Color Candidate;
        }

        public static object Inspect(IDictionary<string, object> args)
        {
            string path = ValidateImagePath(JsonUtil.String(args, "path", ""));
            Dictionary<string, object> crop = JsonUtil.Child(args, "crop");
            using (Bitmap source = Load(path))
            using (Bitmap working = CreateWorkingBitmap(source, crop, InspectMaxEdge, InspectMaxEdge, 0, 0))
            {
                Dictionary<string, object> result = Summary(path, source, crop, working);
                result["read_only"] = true;
                result["note"] = "主色和内容边界用于辅助复刻，不代表已理解地图语义；截图含软件界面时应传归一化 crop 聚焦地图区域。";
                return result;
            }
        }

        public static object Compare(IDictionary<string, object> args)
        {
            string referencePath = ValidateImagePath(JsonUtil.String(args, "reference_path", ""));
            string candidatePath = ValidateImagePath(JsonUtil.String(args, "candidate_path", ""));
            Dictionary<string, object> referenceCrop = JsonUtil.Child(args, "reference_crop");
            Dictionary<string, object> candidateCrop = JsonUtil.Child(args, "candidate_crop");
            using (Bitmap referenceSource = Load(referencePath))
            using (Bitmap candidateSource = Load(candidatePath))
            using (Bitmap reference = CreateWorkingBitmap(referenceSource, referenceCrop,
                CompareMaxEdge, CompareMaxEdge, 0, 0))
            using (Bitmap candidate = CreateWorkingBitmap(candidateSource, candidateCrop,
                0, 0, reference.Width, reference.Height))
            {
                double sumAbsolute = 0;
                double sumSquared = 0;
                long pixels = (long)reference.Width * reference.Height;
                for (int y = 0; y < reference.Height; y++)
                {
                    for (int x = 0; x < reference.Width; x++)
                    {
                        Color a = reference.GetPixel(x, y);
                        Color b = candidate.GetPixel(x, y);
                        int red = Math.Abs(a.R - b.R);
                        int green = Math.Abs(a.G - b.G);
                        int blue = Math.Abs(a.B - b.B);
                        double error = (red + green + blue) / 3.0;
                        sumAbsolute += error;
                        sumSquared += red * red + green * green + blue * blue;
                    }
                }
                double mae = pixels == 0 ? 0 : sumAbsolute / pixels;
                double rmse = pixels == 0 ? 0 : Math.Sqrt(sumSquared / (pixels * 3.0));
                List<CellDifference> cells = CompareCells(reference, candidate);
                int changed = 0;
                foreach (CellDifference cell in cells)
                    if (cell.Error >= ChangedCellThreshold) changed++;
                cells.Sort(delegate(CellDifference a, CellDifference b)
                {
                    return b.Error.CompareTo(a.Error);
                });
                List<object> regions = new List<object>();
                int regionCount = 0;
                foreach (CellDifference cell in cells)
                {
                    if (cell.Error < ChangedCellThreshold || regionCount >= 16)
                        continue;
                    regionCount++;
                    regions.Add(new Dictionary<string, object>
                    {
                        { "row", cell.Row },
                        { "column", cell.Column },
                        { "grid_size", GridSize },
                        { "bounds_normalized", Bounds(cell.Column / (double)GridSize,
                            cell.Row / (double)GridSize, 1.0 / GridSize, 1.0 / GridSize) },
                        { "mean_absolute_error", Round(cell.Error, 3) },
                        { "reference_average_color", Hex(cell.Reference) },
                        { "candidate_average_color", Hex(cell.Candidate) }
                    });
                }

                Dictionary<string, object> referenceSummary = Summary(referencePath, referenceSource,
                    referenceCrop, reference);
                Dictionary<string, object> candidateSummary = Summary(candidatePath, candidateSource,
                    candidateCrop, candidate);
                double referenceRatio = CropAspect(referenceSource, referenceCrop);
                double candidateRatio = CropAspect(candidateSource, candidateCrop);
                return new Dictionary<string, object>
                {
                    { "reference_path", referencePath },
                    { "candidate_path", candidatePath },
                    { "comparison_width", reference.Width },
                    { "comparison_height", reference.Height },
                    { "mean_absolute_error", Round(mae, 3) },
                    { "rmse", Round(rmse, 3) },
                    { "similarity_percent", Round(100.0 * (1.0 - mae / 255.0), 2) },
                    { "aspect_ratio_difference", Round(Math.Abs(referenceRatio - candidateRatio), 6) },
                    { "identical", mae == 0 && Math.Abs(referenceRatio - candidateRatio) <= 0.0001 },
                    { "pixel_identical_after_normalization", mae == 0 },
                    { "changed_cell_threshold", ChangedCellThreshold },
                    { "changed_cell_count", changed },
                    { "changed_cell_percentage", Round(100.0 * changed / cells.Count, 2) },
                    { "returned_region_count", regions.Count },
                    { "regions", regions },
                    { "reference", referenceSummary },
                    { "candidate", candidateSummary },
                    { "read_only", true },
                    { "difference_image_created", false },
                    { "note", "相似度在候选图归一化到参考裁剪尺寸后计算；regions 按 8×8 网格平均色差定位。数值相似不等于地图语义、文字和制图规范完全一致，仍需视觉复核。" }
                };
            }
        }

        private static List<CellDifference> CompareCells(Bitmap reference, Bitmap candidate)
        {
            List<CellDifference> cells = new List<CellDifference>();
            for (int row = 0; row < GridSize; row++)
            {
                for (int column = 0; column < GridSize; column++)
                {
                    int x0 = column * reference.Width / GridSize;
                    int x1 = (column + 1) * reference.Width / GridSize;
                    int y0 = row * reference.Height / GridSize;
                    int y1 = (row + 1) * reference.Height / GridSize;
                    double error = 0;
                    long redA = 0, greenA = 0, blueA = 0, redB = 0, greenB = 0, blueB = 0;
                    long count = 0;
                    for (int y = y0; y < y1; y++)
                    {
                        for (int x = x0; x < x1; x++)
                        {
                            Color a = reference.GetPixel(x, y);
                            Color b = candidate.GetPixel(x, y);
                            error += (Math.Abs(a.R - b.R) + Math.Abs(a.G - b.G) + Math.Abs(a.B - b.B)) / 3.0;
                            redA += a.R; greenA += a.G; blueA += a.B;
                            redB += b.R; greenB += b.G; blueB += b.B;
                            count++;
                        }
                    }
                    if (count == 0) count = 1;
                    cells.Add(new CellDifference
                    {
                        Row = row,
                        Column = column,
                        Error = error / count,
                        Reference = Color.FromArgb((int)(redA / count), (int)(greenA / count), (int)(blueA / count)),
                        Candidate = Color.FromArgb((int)(redB / count), (int)(greenB / count), (int)(blueB / count))
                    });
                }
            }
            return cells;
        }

        private static Dictionary<string, object> Summary(string path, Bitmap source,
            IDictionary<string, object> crop, Bitmap working)
        {
            return new Dictionary<string, object>
            {
                { "path", path },
                { "width", source.Width },
                { "height", source.Height },
                { "crop", CropDictionary(crop) },
                { "analysis_width", working.Width },
                { "analysis_height", working.Height },
                { "aspect_ratio", Round(working.Width / (double)working.Height, 6) },
                { "dominant_colors", DominantColors(working, false, 8) },
                { "content_colors", DominantColors(working, true, 6) },
                { "content_bounds", ContentBounds(working) }
            };
        }

        private static List<object> DominantColors(Bitmap bitmap, bool contentOnly, int limit)
        {
            Dictionary<int, ColorCount> counts = new Dictionary<int, ColorCount>();
            for (int y = 0; y < bitmap.Height; y++)
            {
                for (int x = 0; x < bitmap.Width; x++)
                {
                    Color color = bitmap.GetPixel(x, y);
                    if (contentOnly && IsBackground(color)) continue;
                    int key = ((color.R >> 4) << 8) | ((color.G >> 4) << 4) | (color.B >> 4);
                    ColorCount count;
                    if (!counts.TryGetValue(key, out count))
                    {
                        count = new ColorCount
                        {
                            Color = Color.FromArgb(((color.R >> 4) << 4) + 8,
                                ((color.G >> 4) << 4) + 8, ((color.B >> 4) << 4) + 8).ToArgb(),
                            Count = 0
                        };
                        counts.Add(key, count);
                    }
                    count.Count++;
                }
            }
            List<ColorCount> ordered = new List<ColorCount>(counts.Values);
            ordered.Sort(delegate(ColorCount a, ColorCount b) { return b.Count.CompareTo(a.Count); });
            long total = 0;
            foreach (ColorCount count in ordered) total += count.Count;
            List<object> result = new List<object>();
            for (int index = 0; index < Math.Min(limit, ordered.Count); index++)
            {
                ColorCount count = ordered[index];
                result.Add(new Dictionary<string, object>
                {
                    { "color", Hex(Color.FromArgb(count.Color)) },
                    { "pixel_count", count.Count },
                    { "percentage", Round(total == 0 ? 0 : 100.0 * count.Count / total, 2) }
                });
            }
            return result;
        }

        private static Dictionary<string, object> ContentBounds(Bitmap bitmap)
        {
            int left = bitmap.Width, top = bitmap.Height, right = -1, bottom = -1;
            for (int y = 0; y < bitmap.Height; y++)
            {
                for (int x = 0; x < bitmap.Width; x++)
                {
                    if (IsBackground(bitmap.GetPixel(x, y))) continue;
                    left = Math.Min(left, x);
                    top = Math.Min(top, y);
                    right = Math.Max(right, x);
                    bottom = Math.Max(bottom, y);
                }
            }
            if (right < 0)
                return new Dictionary<string, object> { { "has_content", false } };
            return new Dictionary<string, object>
            {
                { "has_content", true },
                { "bounds_normalized", Bounds(left / (double)bitmap.Width, top / (double)bitmap.Height,
                    (right - left + 1) / (double)bitmap.Width, (bottom - top + 1) / (double)bitmap.Height) }
            };
        }

        private static Bitmap CreateWorkingBitmap(Bitmap source, IDictionary<string, object> crop,
            int maxWidth, int maxHeight, int exactWidth, int exactHeight)
        {
            Rectangle area = CropRectangle(source, crop);
            int width = exactWidth;
            int height = exactHeight;
            if (width <= 0 || height <= 0)
            {
                double scale = Math.Min(maxWidth / (double)area.Width, maxHeight / (double)area.Height);
                scale = Math.Min(1.0, scale);
                width = Math.Max(1, (int)Math.Round(area.Width * scale));
                height = Math.Max(1, (int)Math.Round(area.Height * scale));
            }
            Bitmap target = new Bitmap(width, height, PixelFormat.Format24bppRgb);
            using (Graphics graphics = Graphics.FromImage(target))
            {
                graphics.Clear(Color.White);
                graphics.CompositingMode = CompositingMode.SourceOver;
                graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
                graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;
                graphics.SmoothingMode = SmoothingMode.HighQuality;
                using (ImageAttributes attributes = new ImageAttributes())
                {
                    // Avoid sampling the white canvas outside the source bitmap,
                    // which otherwise creates artificial pale borders on resize.
                    attributes.SetWrapMode(WrapMode.TileFlipXY);
                    graphics.DrawImage(source, new Rectangle(0, 0, width, height),
                        area.X, area.Y, area.Width, area.Height, GraphicsUnit.Pixel, attributes);
                }
            }
            return target;
        }

        private static Rectangle CropRectangle(Bitmap source, IDictionary<string, object> crop)
        {
            double x = Number(crop, "x", 0);
            double y = Number(crop, "y", 0);
            double width = Number(crop, "width", 1);
            double height = Number(crop, "height", 1);
            if (x < 0 || y < 0 || width <= 0 || height <= 0 || x >= 1 || y >= 1 ||
                x + width > 1.000001 || y + height > 1.000001)
                throw new ArgumentException("crop 必须满足 0≤x/y<1、0<width/height≤1，且 x+width、y+height 不超过 1。");
            int left = Math.Max(0, Math.Min(source.Width - 1, (int)Math.Floor(x * source.Width)));
            int top = Math.Max(0, Math.Min(source.Height - 1, (int)Math.Floor(y * source.Height)));
            int pixelWidth = Math.Max(1, (int)Math.Round(width * source.Width));
            int pixelHeight = Math.Max(1, (int)Math.Round(height * source.Height));
            pixelWidth = Math.Min(source.Width - left, pixelWidth);
            pixelHeight = Math.Min(source.Height - top, pixelHeight);
            return new Rectangle(left, top, pixelWidth, pixelHeight);
        }

        private static double CropAspect(Bitmap source, IDictionary<string, object> crop)
        {
            Rectangle area = CropRectangle(source, crop);
            return area.Width / (double)area.Height;
        }

        private static Dictionary<string, object> CropDictionary(IDictionary<string, object> crop)
        {
            return Bounds(Number(crop, "x", 0), Number(crop, "y", 0),
                Number(crop, "width", 1), Number(crop, "height", 1));
        }

        private static Dictionary<string, object> Bounds(double x, double y, double width, double height)
        {
            return new Dictionary<string, object>
            {
                { "x", Round(x, 6) }, { "y", Round(y, 6) },
                { "width", Round(width, 6) }, { "height", Round(height, 6) }
            };
        }

        private static Bitmap Load(string path)
        {
            using (Image image = Image.FromFile(path))
                return new Bitmap(image);
        }

        private static string ValidateImagePath(string rawPath)
        {
            if (String.IsNullOrWhiteSpace(rawPath))
                throw new ArgumentException("图片路径不能为空。");
            string path = Path.GetFullPath(rawPath.Trim().Trim('"'));
            string extension = Path.GetExtension(path).ToLowerInvariant();
            string[] supported = { ".png", ".jpg", ".jpeg", ".bmp", ".gif", ".tif", ".tiff" };
            if (Array.IndexOf(supported, extension) < 0)
                throw new ArgumentException("仅支持 PNG/JPEG/BMP/GIF/TIFF 图片。");
            if (!File.Exists(path))
                throw new FileNotFoundException("图片文件不存在", path);
            return path;
        }

        private static double Number(IDictionary<string, object> values, string key, double fallback)
        {
            object value;
            if (values == null || !values.TryGetValue(key, out value) || value == null)
                return fallback;
            try { return Convert.ToDouble(value, CultureInfo.InvariantCulture); }
            catch { return fallback; }
        }

        private static bool IsBackground(Color color)
        {
            return color.A < 20 || (color.R >= 245 && color.G >= 245 && color.B >= 245);
        }

        private static string Hex(Color color)
        {
            return "#" + color.R.ToString("X2", CultureInfo.InvariantCulture) +
                color.G.ToString("X2", CultureInfo.InvariantCulture) +
                color.B.ToString("X2", CultureInfo.InvariantCulture);
        }

        private static double Round(double value, int digits)
        {
            return Math.Round(value, digits, MidpointRounding.AwayFromZero);
        }
    }
}
