using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace ArcMapAI
{
    internal sealed class ChatFileAttachment
    {
        public string FilePath { get; set; }
        public string Name { get; set; }
        public long SizeBytes { get; set; }

        public static ChatFileAttachment FromPath(string path)
        {
            string fullPath = System.IO.Path.GetFullPath(path.Trim().Trim('"'));
            if (!File.Exists(fullPath))
                return null;
            FileInfo info = new FileInfo(fullPath);
            return new ChatFileAttachment
            {
                FilePath = info.FullName,
                Name = info.Name,
                SizeBytes = info.Length
            };
        }

        public override string ToString()
        {
            return Name + " · " + FormatSize(SizeBytes);
        }

        public static string BuildPrompt(string userText, IEnumerable<ChatFileAttachment> files)
        {
            if (files == null)
                return userText;
            List<ChatFileAttachment> list = new List<ChatFileAttachment>(files);
            if (list.Count == 0)
                return userText;

            StringBuilder builder = new StringBuilder();
            builder.AppendLine(userText);
            builder.AppendLine("用户通过输入框附加了以下文件。这些路径只是附件引用，不表示文件已经被读取。请按用户意图调用工具：文本用 read_text_file，MXD 用 inspect_mxd；只有用户明确要求切换文档时才用 open_mxd。不要凭空声称已读取或已打开。 ");
            foreach (ChatFileAttachment file in list)
            {
                builder.Append("- ").Append(file.Name)
                    .Append(" | ").Append(file.FilePath)
                    .Append(" | ").Append(file.SizeBytes).AppendLine(" bytes");
            }
            return builder.ToString();
        }

        private static string FormatSize(long bytes)
        {
            if (bytes < 1024) return bytes + " B";
            if (bytes < 1024 * 1024) return (bytes / 1024.0).ToString("0.#") + " KB";
            return (bytes / 1024.0 / 1024.0).ToString("0.#") + " MB";
        }
    }
}
