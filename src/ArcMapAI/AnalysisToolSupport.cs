using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace ArcMapAI
{
    internal enum AnalysisSpatialReferenceKind
    {
        Unknown,
        Geographic,
        Projected
    }

    internal sealed class AnalysisBufferResolution
    {
        public string DistanceText;
        public string Method;
        public string Warning;
    }

    internal static class AnalysisToolSupport
    {
        public static string ValidateOutputPath(string outputPath)
        {
            if (String.IsNullOrWhiteSpace(outputPath))
                throw new ArgumentException("缺少参数: output_path");
            string path = outputPath.Trim();
            bool driveAbsolute = path.Length >= 3 && Char.IsLetter(path[0]) && path[1] == ':' &&
                (path[2] == '\\' || path[2] == '/');
            bool uncAbsolute = path.StartsWith("\\\\", StringComparison.Ordinal);
            if (!driveAbsolute && !uncAbsolute)
                throw new ArgumentException("output_path 必须是根路径明确的绝对路径: " + outputPath);
            string fullPath = Path.GetFullPath(path);
            if (!String.Equals(Path.GetExtension(fullPath), ".shp", StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("分析输出只支持 .shp: " + fullPath);
            if (Directory.Exists(fullPath))
                throw new InvalidOperationException(
                    "output_path 指向一个已存在的目录，不能作为 Shapefile 输出: " + fullPath);
            string parent = Path.GetDirectoryName(fullPath);
            if (String.IsNullOrWhiteSpace(parent) || !Directory.Exists(parent))
                throw new DirectoryNotFoundException("输出父目录必须已经存在: " + parent);

            string baseName = Path.GetFileNameWithoutExtension(fullPath);
            string prefix = baseName + ".";
            List<string> conflicts = new List<string>();
            foreach (string candidate in Directory.GetFiles(parent))
            {
                string name = Path.GetFileName(candidate);
                if (name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                    conflicts.Add(candidate);
            }
            if (conflicts.Count > 0)
                throw new InvalidOperationException(
                    "禁止覆盖 Shapefile 或其同名 sidecar；请使用新的 output_path。冲突文件: " +
                    String.Join(", ", conflicts.ToArray()));
            return fullPath;
        }

        public static AnalysisBufferResolution ResolveBuffer(
            double distance,
            string unit,
            AnalysisSpatialReferenceKind spatialReferenceKind)
        {
            if (Double.IsNaN(distance) || Double.IsInfinity(distance) || distance <= 0)
                throw new ArgumentException("distance 必须是有限正数。");
            string normalizedUnit = String.IsNullOrWhiteSpace(unit) ? "map-units" : unit.Trim().ToLowerInvariant();
            double meters;
            switch (normalizedUnit)
            {
                case "map-units":
                    string warning = null;
                    if (spatialReferenceKind == AnalysisSpatialReferenceKind.Unknown)
                        warning = "坐标系未知，距离按数据坐标单位解释。";
                    else if (spatialReferenceKind == AnalysisSpatialReferenceKind.Geographic)
                        warning = "地理坐标系下 map-units 通常按度解释，不代表米。";
                    return new AnalysisBufferResolution
                    {
                        DistanceText = FormatNumber(distance),
                        Method = "PLANAR",
                        Warning = warning
                    };
                case "meters":
                    meters = distance;
                    break;
                case "kilometers":
                    meters = distance * 1000.0;
                    break;
                case "feet":
                    meters = distance * 0.3048;
                    break;
                default:
                    throw new ArgumentException("unit 仅支持 map-units、meters、kilometers、feet。");
            }

            if (Double.IsNaN(meters) || Double.IsInfinity(meters) || meters <= 0)
                throw new ArgumentException("换算后的缓冲距离必须是有限正数。");
            if (spatialReferenceKind == AnalysisSpatialReferenceKind.Unknown)
                throw new InvalidOperationException("输入坐标系未知，不能在 Geoprocessor 执行前安全解释米制距离；请改用 map-units 或为数据定义坐标系。");
            return new AnalysisBufferResolution
            {
                DistanceText = FormatNumber(meters) + " Meters",
                Method = spatialReferenceKind == AnalysisSpatialReferenceKind.Geographic ? "GEODESIC" : "PLANAR",
                Warning = null
            };
        }

        private static string FormatNumber(double value)
        {
            return value.ToString("G15", CultureInfo.InvariantCulture);
        }

        // Files that already share the output base name. ValidateOutputPath
        // rejects any pre-existing conflict, so every file that appears after
        // this snapshot belongs to the current run and may be cleaned up.
        public static List<string> SnapshotOutputFiles(string outputPath)
        {
            List<string> files = new List<string>();
            if (String.IsNullOrWhiteSpace(outputPath))
                return files;
            string parent = Path.GetDirectoryName(outputPath);
            string baseName = Path.GetFileNameWithoutExtension(outputPath);
            if (String.IsNullOrEmpty(parent) || String.IsNullOrEmpty(baseName) ||
                !Directory.Exists(parent))
                return files;
            string prefix = baseName + ".";
            foreach (string candidate in Directory.GetFiles(parent))
            {
                if (Path.GetFileName(candidate).StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                    files.Add(candidate);
            }
            return files;
        }

        // Pure decision: which current files were created by this run.
        public static List<string> PlanCleanup(string outputPath, IList<string> before)
        {
            List<string> created = new List<string>();
            HashSet<string> existing = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (before != null)
            {
                foreach (string file in before)
                    existing.Add(file);
            }
            foreach (string candidate in SnapshotOutputFiles(outputPath))
            {
                if (!existing.Contains(candidate))
                    created.Add(candidate);
            }
            return created;
        }

        public static List<string> CleanupCreatedOutputFiles(string outputPath, IList<string> before)
        {
            List<string> removed = new List<string>();
            foreach (string file in PlanCleanup(outputPath, before))
            {
                try
                {
                    File.Delete(file);
                    removed.Add(file);
                }
                catch { }
            }
            return removed;
        }

        // GeoProcessor failures are classified so the caller gets an explicit
        // reason instead of a raw message dump. Returns "" when no known class
        // matches; the raw GP messages are still reported by the executor.
        public static string ClassifyGeoProcessorFailure(string messages)
        {
            string text = (messages ?? "").ToLowerInvariant();
            if (text.Length == 0)
                return "";
            if (text.Contains("license") || text.Contains("许可") || text.Contains("not licensed"))
                return "扩展许可不足（可能需要 Spatial Analyst / 3D Analyst），未产生可用输出。";
            if (text.Contains("read-only") || text.Contains("read only") || text.Contains("只读") ||
                text.Contains("access denied") || text.Contains("拒绝访问") ||
                text.Contains("permission"))
                return "输出目录不可写（只读或权限不足），未产生可用输出。";
            if (text.Contains("disk full") || text.Contains("磁盘已满") ||
                text.Contains("not enough space") || text.Contains("空间不足"))
                return "磁盘空间不足，未产生可用输出。";
            return "";
        }
    }

    // Bounded field statistics. ArcObjects cursors are the only data source;
    // this accumulator keeps the arithmetic pure and unit-testable, and it never
    // silently drops rows: once the scan limit is reached it reports truncation.
    internal sealed class FieldStatisticsAccumulator
    {
        private readonly long _limit;
        private double _sum;
        private double _sumSquares;
        private double _min;
        private double _max;

        public FieldStatisticsAccumulator(long limit)
        {
            if (limit <= 0)
                throw new ArgumentOutOfRangeException("limit", "扫描上限必须为正整数。");
            _limit = limit;
            _min = Double.MaxValue;
            _max = Double.MinValue;
        }

        public long Scanned { get; private set; }
        public long Count { get; private set; }
        public long NullCount { get; private set; }
        public bool Truncated { get; private set; }

        public bool AddNull()
        {
            if (Scanned >= _limit)
            {
                Truncated = true;
                return false;
            }
            Scanned++;
            NullCount++;
            return true;
        }

        public bool Add(double value)
        {
            if (Scanned >= _limit)
            {
                Truncated = true;
                return false;
            }
            if (Double.IsNaN(value) || Double.IsInfinity(value))
                throw new ArgumentException("统计字段包含非有限数值（NaN/Inf），无法计算统计值。");
            Scanned++;
            Count++;
            _sum += value;
            _sumSquares += value * value;
            if (value < _min) _min = value;
            if (value > _max) _max = value;
            return true;
        }

        public Dictionary<string, object> ToDictionary()
        {
            double mean = Count == 0 ? 0.0 : _sum / Count;
            double variance = Count == 0 ? 0.0 : (_sumSquares / Count) - (mean * mean);
            if (variance < 0) variance = 0;
            Dictionary<string, object> result = new Dictionary<string, object>
            {
                { "scanned", Scanned },
                { "value_count", Count },
                { "null_count", NullCount },
                { "truncated", Truncated },
                { "scan_limit", _limit }
            };
            if (Count > 0)
            {
                result["min"] = _min;
                result["max"] = _max;
                result["sum"] = _sum;
                result["mean"] = mean;
                result["standard_deviation"] = Math.Sqrt(variance);
            }
            return result;
        }
    }

    // Pure helpers for the read-only spatial analysis tools.
    internal static class SpatialAnalysisSupport
    {
        public const long DefaultScanLimit = 100000;
        public const long MaximumScanLimit = 5000000;

        public static string NormalizeRelation(string value)
        {
            string relation = (value ?? "").Trim().ToLowerInvariant();
            switch (relation)
            {
                case "":
                case "intersects":
                    return "intersects";
                case "within":
                    return "within";
                case "contains":
                    return "contains";
                case "touches":
                    return "touches";
                default:
                    throw new ArgumentException(
                        "spatial_relation 仅支持 intersects、within、contains、touches；收到: " + value);
            }
        }

        public static string NormalizeSelectionMethod(string value)
        {
            string method = (value ?? "").Trim().ToLowerInvariant();
            switch (method)
            {
                case "":
                case "new":
                    return "new";
                case "add":
                    return "add";
                case "subtract":
                    return "subtract";
                default:
                    throw new ArgumentException(
                        "selection_method 仅支持 new、add、subtract；收到: " + value);
            }
        }

        public static long ResolveScanLimit(object value)
        {
            long limit = DefaultScanLimit;
            if (value != null)
            {
                try { limit = Convert.ToInt64(value, CultureInfo.InvariantCulture); }
                catch { throw new ArgumentException("max_features 必须是整数。"); }
            }
            if (limit <= 0)
                throw new ArgumentException("max_features 必须为正整数。");
            if (limit > MaximumScanLimit)
                throw new ArgumentException("max_features 不能超过 " + MaximumScanLimit + "。");
            return limit;
        }

        // ArcObjects field types that can be aggregated numerically. Anything
        // else must fail loudly instead of being coerced to zero.
        public static bool IsNumericFieldType(string fieldType)
        {
            switch ((fieldType ?? "").Trim())
            {
                case "esriFieldTypeDouble":
                case "esriFieldTypeSingle":
                case "esriFieldTypeInteger":
                case "esriFieldTypeSmallInteger":
                    return true;
                default:
                    return false;
            }
        }

        public static double EnvelopeArea(double xmin, double ymin, double xmax, double ymax)
        {
            double width = xmax - xmin;
            double height = ymax - ymin;
            if (width <= 0 || height <= 0)
                throw new ArgumentException("范围面积必须为正：xmax 必须大于 xmin，ymax 必须大于 ymin。");
            return width * height;
        }

        public static double Density(long count, double area)
        {
            if (area <= 0)
                throw new ArgumentException("密度计算要求面积为正。");
            return count / area;
        }
    }
}
