using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;

namespace ArcMapAI
{
    // Pure ZIP extraction with explicit safety rules. It never overwrites an
    // existing destination, never writes outside the destination root and
    // enforces bounded entry count and total uncompressed size.
    internal static class ZipToolSupport
    {
        public const int DefaultMaxEntries = 5000;
        public const long DefaultMaxTotalBytes = 2L * 1024 * 1024 * 1024;
        private const int MaximumReportedFiles = 200;

        public static string ValidateArchivePath(string rawPath)
        {
            string path = (rawPath ?? "").Trim().Trim('"');
            if (String.IsNullOrWhiteSpace(path))
                throw new ArgumentException("archive_path 不能为空。");
            string full;
            try { full = Path.GetFullPath(path); }
            catch (Exception ex) { throw new ArgumentException("路径无效: " + path, ex); }
            if (!String.Equals(Path.GetExtension(full), ".zip", StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("extract_zip 仅接受 .zip 压缩包: " + full);
            if (!File.Exists(full))
                throw new FileNotFoundException("ZIP 文件不存在", full);
            return full;
        }

        public static string ValidateDestination(string rawPath)
        {
            string path = (rawPath ?? "").Trim().Trim('"');
            if (String.IsNullOrWhiteSpace(path))
                throw new ArgumentException("destination_directory 不能为空。");
            string full;
            try { full = Path.GetFullPath(path); }
            catch (Exception ex) { throw new ArgumentException("路径无效: " + path, ex); }
            bool driveAbsolute = full.Length >= 3 && Char.IsLetter(full[0]) && full[1] == ':' &&
                (full[2] == '\\' || full[2] == '/');
            bool uncAbsolute = full.StartsWith("\\\\", StringComparison.Ordinal);
            if (!driveAbsolute && !uncAbsolute)
                throw new ArgumentException("destination_directory 必须是根路径明确的绝对路径: " + rawPath);
            if (File.Exists(full) || Directory.Exists(full))
                throw new IOException("目标已存在，禁止覆盖: " + full);
            string parent = Path.GetDirectoryName(full);
            if (String.IsNullOrWhiteSpace(parent) || !Directory.Exists(parent))
                throw new DirectoryNotFoundException("目标父目录必须已经存在: " + parent);
            return full;
        }

        // Reject absolute entries, drive letters and any ".." segment, then
        // confirm the resolved path still lives under the destination root.
        public static string ResolveEntryPath(string root, string entryName)
        {
            if (String.IsNullOrWhiteSpace(entryName))
                throw new InvalidOperationException("ZIP 条目名称为空。");
            string normalized = entryName.Replace('/', '\\').Trim();
            if (normalized.StartsWith("\\", StringComparison.Ordinal) || normalized.IndexOf(':') >= 0)
                throw new InvalidOperationException("拒绝绝对路径或含盘符的 ZIP 条目: " + entryName);
            string[] segments = normalized.Split(new[] { '\\' }, StringSplitOptions.RemoveEmptyEntries);
            if (segments.Length == 0)
                throw new InvalidOperationException("ZIP 条目名称无效: " + entryName);
            foreach (string segment in segments)
            {
                if (segment == "..")
                    throw new InvalidOperationException("拒绝越界 ZIP 条目: " + entryName);
            }
            string rootFull = Path.GetFullPath(root).TrimEnd('\\') + "\\";
            string combined = Path.Combine(rootFull, String.Join("\\", segments));
            string full;
            try { full = Path.GetFullPath(combined); }
            catch (Exception ex) { throw new InvalidOperationException("ZIP 条目路径无效: " + entryName, ex); }
            if (!full.StartsWith(rootFull, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("拒绝越界 ZIP 条目: " + entryName);
            return full;
        }

        public static Dictionary<string, object> Extract(string archivePath, string destinationDirectory,
            int maxEntries, long maxTotalBytes, Func<List<string>, Predicate<string>> selectFiles = null)
        {
            if (maxEntries < 1 || maxEntries > 100000)
                throw new ArgumentOutOfRangeException("max_entries", "max_entries 必须在 1-100000 之间。");
            if (maxTotalBytes < 1)
                throw new ArgumentOutOfRangeException("max_total_bytes", "max_total_bytes 必须是正数。");

            string archive = ValidateArchivePath(archivePath);
            string root = ValidateDestination(destinationDirectory);

            int fileCount = 0;
            int directoryEntryCount = 0;
            long totalBytes = 0;
            bool truncated = false;
            List<object> files = new List<object>();
            using (FileStream stream = new FileStream(archive, FileMode.Open, FileAccess.Read, FileShare.Read))
            using (ZipArchive zip = new ZipArchive(stream, ZipArchiveMode.Read))
            {
                if (zip.Entries.Count > maxEntries)
                    throw new InvalidOperationException("ZIP 条目数 " + zip.Entries.Count +
                        " 超过上限 " + maxEntries + "；未解压任何文件。");

                // Validate every entry before writing anything, so a hostile
                // archive can never leave a partially extracted destination.
                List<KeyValuePair<ZipArchiveEntry, string>> plan = new List<KeyValuePair<ZipArchiveEntry, string>>();
                long plannedBytes = 0;
                foreach (ZipArchiveEntry entry in zip.Entries)
                {
                    if (String.IsNullOrEmpty(entry.Name))
                    {
                        directoryEntryCount++;
                        continue;
                    }
                    string target = ResolveEntryPath(root, entry.FullName);
                    if (File.Exists(target) || Directory.Exists(target))
                        throw new IOException("目标已存在，禁止覆盖: " + target);
                    long length = entry.Length;
                    if (length < 0)
                        throw new InvalidOperationException("无法读取 ZIP 条目大小: " + entry.FullName);
                    plannedBytes += length;
                    if (plannedBytes > maxTotalBytes)
                        throw new InvalidOperationException("解压总字节将超过上限 " +
                            maxTotalBytes.ToString(CultureInfo.InvariantCulture) + "；未解压任何文件。");
                    plan.Add(new KeyValuePair<ZipArchiveEntry, string>(entry, target));
                }

                Predicate<string> include = selectFiles == null ? null :
                    selectFiles(plan.ConvertAll(item => item.Value));
                Directory.CreateDirectory(root);
                foreach (KeyValuePair<ZipArchiveEntry, string> item in plan)
                {
                    ZipArchiveEntry entry = item.Key;
                    string target = item.Value;
                    if (include != null && !include(target)) continue;
                    string parent = Path.GetDirectoryName(target);
                    if (!String.IsNullOrEmpty(parent) && !Directory.Exists(parent))
                        Directory.CreateDirectory(parent);
                    using (Stream source = entry.Open())
                    using (FileStream output = new FileStream(target, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    {
                        source.CopyTo(output);
                    }
                    totalBytes += entry.Length;
                    fileCount++;
                    if (files.Count < MaximumReportedFiles)
                    {
                        string relative = target.Substring(root.Length).TrimStart('\\');
                        files.Add(new Dictionary<string, object>
                        {
                            { "path", relative },
                            { "size_bytes", entry.Length }
                        });
                    }
                    else
                    {
                        truncated = true;
                    }
                }
            }

            return new Dictionary<string, object>
            {
                { "archive_path", archive },
                { "destination_directory", root },
                { "entry_count", fileCount + directoryEntryCount },
                { "extracted_file_count", fileCount },
                { "directory_entry_count", directoryEntryCount },
                { "total_bytes", totalBytes },
                { "max_entries", maxEntries },
                { "max_total_bytes", maxTotalBytes },
                { "files", files },
                { "files_truncated", truncated },
                { "overwritten", false },
                { "source_archive_modified", false }
            };
        }
    }
}
