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
    }
}
