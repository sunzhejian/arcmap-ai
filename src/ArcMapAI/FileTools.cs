using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using ESRI.ArcGIS.Carto;
using ESRI.ArcGIS.Framework;
using Microsoft.VisualBasic.FileIO;

namespace ArcMapAI
{
    internal static class FileTools
    {
        private static readonly HashSet<string> TextExtensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            ".txt", ".md", ".csv", ".tsv", ".json", ".xml", ".yaml", ".yml",
            ".py", ".cs", ".sql", ".log", ".ini", ".cfg", ".html", ".htm", ".css", ".js"
        };

        public static bool RunsWithoutDocument(string tool)
        {
            return tool == "get_cartography_guidelines" || tool == "list_directory" ||
                tool == "read_text_file" || tool == "inspect_mxd" || tool == "inspect_mxd_style" ||
                tool == "open_mxd" || tool == "copy_file" || tool == "delete_file" ||
                tool == "extract_zip";
        }

        public static bool CanRunOnBackgroundThread(string tool)
        {
            return String.Equals(tool, "list_directory", StringComparison.Ordinal) ||
                String.Equals(tool, "read_text_file", StringComparison.Ordinal) ||
                String.Equals(tool, "copy_file", StringComparison.Ordinal) ||
                String.Equals(tool, "extract_zip", StringComparison.Ordinal) ||
                String.Equals(tool, "inspect_map_image", StringComparison.Ordinal) ||
                String.Equals(tool, "compare_map_images", StringComparison.Ordinal);
        }

        public static object ExtractZip(IDictionary<string, object> args)
        {
            int maxEntries = JsonUtil.Int(args, "max_entries", ZipToolSupport.DefaultMaxEntries);
            long maxTotalBytes = JsonUtilLong(args, "max_total_bytes", ZipToolSupport.DefaultMaxTotalBytes);
            return ZipToolSupport.Extract(JsonUtil.String(args, "archive_path", ""),
                JsonUtil.String(args, "destination_directory", ""), maxEntries, maxTotalBytes);
        }

        private static long JsonUtilLong(IDictionary<string, object> args, string key, long fallback)
        {
            object value;
            if (args == null || !args.TryGetValue(key, out value) || value == null)
                return fallback;
            try { return Convert.ToInt64(value, System.Globalization.CultureInfo.InvariantCulture); }
            catch { return fallback; }
        }

        public static object ListDirectory(IDictionary<string, object> args)
        {
            string path = FullPath(args, "path");
            if (!Directory.Exists(path))
                throw new DirectoryNotFoundException("目录不存在: " + path);
            string pattern = JsonUtil.String(args, "search_pattern", "*");
            if (String.IsNullOrWhiteSpace(pattern)) pattern = "*";
            int limit = JsonUtil.Int(args, "max_items", 200);
            if (limit < 1 || limit > 1000)
                throw new ArgumentOutOfRangeException("max_items", "max_items 必须在 1-1000 之间。");

            List<object> items = new List<object>();
            foreach (DirectoryInfo directory in new DirectoryInfo(path).GetDirectories())
            {
                if (items.Count >= limit) break;
                items.Add(new Dictionary<string, object>
                {
                    { "name", directory.Name }, { "path", directory.FullName },
                    { "type", "directory" }, { "last_write_time", directory.LastWriteTime.ToString("s") }
                });
            }
            if (items.Count < limit)
            {
                FileInfo[] files = new DirectoryInfo(path).GetFiles(pattern, System.IO.SearchOption.TopDirectoryOnly)
                    .OrderBy(file => file.Name, StringComparer.CurrentCulture).ToArray();
                foreach (FileInfo file in files)
                {
                    if (items.Count >= limit) break;
                    items.Add(new Dictionary<string, object>
                    {
                        { "name", file.Name }, { "path", file.FullName },
                        { "type", "file" }, { "extension", file.Extension },
                        { "size_bytes", file.Length }, { "last_write_time", file.LastWriteTime.ToString("s") }
                    });
                }
            }
            return new Dictionary<string, object>
            {
                { "path", path }, { "search_pattern", pattern }, { "items", items },
                { "count", items.Count }, { "limit", limit },
                { "truncated", items.Count >= limit }
            };
        }

        public static object ReadTextFile(IDictionary<string, object> args)
        {
            string path = FullPath(args, "path");
            if (!File.Exists(path))
                throw new FileNotFoundException("文件不存在", path);
            if (!TextExtensions.Contains(Path.GetExtension(path)))
                throw new ArgumentException("该文件不是支持的文本格式；MXD 请用 inspect_mxd，图片请用面板图片附件。");
            FileInfo info = new FileInfo(path);
            if (info.Length > 5 * 1024 * 1024)
                throw new ArgumentException("文本文件超过 5 MB，请先截取或过滤。");
            int maxChars = JsonUtil.Int(args, "max_chars", 20000);
            if (maxChars < 100 || maxChars > 100000)
                throw new ArgumentOutOfRangeException("max_chars", "max_chars 必须在 100-100000 之间。");
            byte[] bytes = File.ReadAllBytes(path);
            string text = DecodeText(bytes);
            bool truncated = text.Length > maxChars;
            if (truncated) text = text.Substring(0, maxChars);
            return new Dictionary<string, object>
            {
                { "path", path }, { "name", info.Name }, { "size_bytes", info.Length },
                { "content", text }, { "truncated", truncated },
                { "encoding", "UTF-8/UTF-16/GB18030 自动识别" }
            };
        }

        public static object InspectMxd(IDictionary<string, object> args)
        {
            string path = FullPath(args, "path");
            if (!String.Equals(Path.GetExtension(path), ".mxd", StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("inspect_mxd 仅接受 .mxd 文件。");
            if (!File.Exists(path))
                throw new FileNotFoundException("MXD 文件不存在", path);

            IMapDocument mapDocument = new MapDocumentClass();
            try
            {
                mapDocument.Open(path, "");
                List<object> maps = new List<object>();
                for (int mapIndex = 0; mapIndex < mapDocument.MapCount; mapIndex++)
                {
                    IMap map = mapDocument.get_Map(mapIndex);
                    List<object> layers = new List<object>();
                    for (int layerIndex = 0; layerIndex < map.LayerCount; layerIndex++)
                    {
                        ILayer layer = map.get_Layer(layerIndex);
                        if (layer == null) continue;
                        layers.Add(new Dictionary<string, object>
                        {
                            { "name", layer.Name },
                            { "type", layer is IRasterLayer ? "raster" : layer is IFeatureLayer ? "feature" : layer.GetType().Name },
                            { "visible", layer.Visible }
                        });
                    }
                    maps.Add(new Dictionary<string, object>
                    {
                        { "index", mapIndex }, { "name", map.Name },
                        { "layer_count", layers.Count }, { "layers", layers }
                    });
                }
                FileInfo info = new FileInfo(path);
                return new Dictionary<string, object>
                {
                    { "path", path }, { "map_count", maps.Count }, { "maps", maps },
                    { "size_bytes", info.Length },
                    { "last_write_time", info.LastWriteTime.ToString("s") },
                    { "current_document_modified", false }
                };
            }
            finally
            {
                if (mapDocument != null && Marshal.IsComObject(mapDocument))
                    Marshal.ReleaseComObject(mapDocument);
            }
        }

        public static object OpenMxd(IDictionary<string, object> args)
        {
            string path = FullPath(args, "path");
            if (!String.Equals(Path.GetExtension(path), ".mxd", StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("open_mxd 仅接受 .mxd 文件。");
            if (!File.Exists(path))
                throw new FileNotFoundException("MXD 文件不存在", path);
            IApplication application = ArcMap.Application;
            if (application == null)
                throw new InvalidOperationException("ArcMap 应用程序不可用。");
            application.OpenDocument(path);
            return new Dictionary<string, object>
            {
                { "path", path }, { "opened", true },
                { "note", "若当前文档有未保存修改，ArcMap 会弹出保存确认；未自动保存任何文档。" }
            };
        }

        public static object CopyFile(IDictionary<string, object> args)
        {
            string source = FullPath(args, "source_path");
            string destination = FullPath(args, "destination_path");
            if (!File.Exists(source))
                throw new FileNotFoundException("源文件不存在", source);
            if (File.Exists(destination) || Directory.Exists(destination))
                throw new IOException("目标已存在，禁止覆盖: " + destination);
            if (!Directory.Exists(Path.GetDirectoryName(destination)))
                throw new DirectoryNotFoundException("目标目录不存在: " + Path.GetDirectoryName(destination));
            File.Copy(source, destination, false);
            FileInfo info = new FileInfo(destination);
            return new Dictionary<string, object>
            {
                { "source_path", source }, { "destination_path", destination },
                { "size_bytes", info.Length }, { "overwritten", false }
            };
        }

        public static object DeleteFile(IDictionary<string, object> args)
        {
            string path = FullPath(args, "path");
            if (Directory.Exists(path))
                throw new ArgumentException("只支持删除单个文件；目录请手动处理。");
            if (!File.Exists(path))
                throw new FileNotFoundException("文件不存在", path);
            long size = new FileInfo(path).Length;
            FileSystem.DeleteFile(path, UIOption.OnlyErrorDialogs, RecycleOption.SendToRecycleBin);
            if (File.Exists(path))
                throw new IOException("文件未能移入回收站: " + path);
            return new Dictionary<string, object>
            {
                { "path", path }, { "size_bytes", size },
                { "deleted_from_disk", true }, { "sent_to_recycle_bin", true },
                { "note", "文件已移入 Windows 回收站，不是永久删除。" }
            };
        }

        private static string FullPath(IDictionary<string, object> args, string key)
        {
            string path = JsonUtil.String(args, key, "").Trim().Trim('"');
            if (String.IsNullOrWhiteSpace(path))
                throw new ArgumentException(key + " 不能为空。");
            try { return Path.GetFullPath(path); }
            catch (Exception ex) { throw new ArgumentException("路径无效: " + path, ex); }
        }

        private static string DecodeText(byte[] bytes)
        {
            if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
                return Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);
            if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE)
                return Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2);
            if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF)
                return Encoding.BigEndianUnicode.GetString(bytes, 2, bytes.Length - 2);
            try { return new UTF8Encoding(false, true).GetString(bytes); }
            catch { return Encoding.GetEncoding("GB18030").GetString(bytes); }
        }
    }
}
