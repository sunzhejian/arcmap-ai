using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;

namespace ArcMapAI
{
    internal sealed class ConversationSessionInfo
    {
        public string FilePath { get; set; }
        public string Title { get; set; }
        public string UpdatedUtc { get; set; }
        public int TurnCount { get; set; }
        public string Preview { get; set; }

        public string LocalTime
        {
            get
            {
                DateTime updated;
                if (!DateTime.TryParse(UpdatedUtc, CultureInfo.InvariantCulture,
                    DateTimeStyles.RoundtripKind, out updated))
                    updated = DateTime.MinValue;
                return updated == DateTime.MinValue
                    ? "未知时间"
                    : updated.ToLocalTime().ToString("yyyy-MM-dd HH:mm");
            }
        }
    }

    internal sealed class ConversationSearchResult
    {
        internal readonly List<ConversationSessionInfo> Matches = new List<ConversationSessionInfo>();
        internal int Skipped;
    }

    internal sealed class ConversationStore
    {
        private readonly string _directory;
        private ConversationMemory _current;

        private ConversationStore(string directory, ConversationMemory current)
        {
            _directory = directory;
            _current = current;
        }

        public ConversationMemory Current
        {
            get { return _current; }
        }

        public string DirectoryPath
        {
            get { return _directory; }
        }

        public static ConversationStore Load()
        {
            return LoadFrom(ConversationMemory.MemoryDirectory);
        }

        internal static ConversationStore LoadFrom(string directory)
        {
            directory = Path.GetFullPath(directory);
            if (directory.Length > Path.GetPathRoot(directory).Length)
                directory = directory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            Directory.CreateDirectory(directory);
            ConversationMemory latest = LoadLatest(directory);
            if (latest == null)
                latest = ConversationMemory.CreateNew(
                    Path.Combine(directory, NewFileName()));
            return new ConversationStore(directory, latest);
        }

        public ConversationMemory StartNew()
        {
            _current = ConversationMemory.CreateNew(
                Path.Combine(_directory, NewFileName()));
            return _current;
        }

        public bool Open(string path)
        {
            ValidatePath(path, false);
            ConversationMemory memory = ConversationMemory.LoadFrom(path);
            if (memory.Count == 0)
                return false;
            _current = memory;
            return true;
        }

        public List<ConversationSessionInfo> ListSessions()
        {
            return Search("", false, CancellationToken.None).Matches;
        }

        private string Folder(bool archived)
        {
            return archived ? Path.Combine(_directory, "archive") : _directory;
        }

        private void ValidatePath(string path, bool archived)
        {
            if (!String.Equals(Path.GetDirectoryName(Path.GetFullPath(path)), Folder(archived),
                    StringComparison.OrdinalIgnoreCase) ||
                !String.Equals(Path.GetExtension(path), ".json", StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("请选择历史列表中的会话。");
            if (!File.Exists(path))
                throw new FileNotFoundException("会话已移动或无法访问。");
        }

        internal ConversationSearchResult Search(string query, bool archived, CancellationToken cancellation)
        {
            ConversationSearchResult result = new ConversationSearchResult();
            string[] words = (query ?? "").Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
            string folder = Folder(archived);
            cancellation.ThrowIfCancellationRequested();
            if (archived && !Directory.Exists(folder))
                return result;
            foreach (string path in Directory.EnumerateFiles(folder, "*.json"))
            {
                cancellation.ThrowIfCancellationRequested();
                ChatMemoryFile data = ConversationMemory.ReadFile(path);
                if (data == null || data.Turns.Count == 0)
                {
                    result.Skipped++;
                    continue;
                }
                string title = ConversationMemory.TitleOf(data);
                string preview = MatchPreview(data, title, words);
                if (preview != null)
                    result.Matches.Add(new ConversationSessionInfo
                    {
                        FilePath = path, Title = title, Preview = preview,
                        UpdatedUtc = data.UpdatedUtc, TurnCount = data.Turns.Count
                    });
            }
            result.Matches.Sort(delegate(ConversationSessionInfo left, ConversationSessionInfo right)
            {
                return String.Compare(right.UpdatedUtc, left.UpdatedUtc, StringComparison.Ordinal);
            });
            return result;
        }

        private static string MatchPreview(ChatMemoryFile data, string title, string[] words)
        {
            ChatMemoryTurn hit = null;
            int offset = 0;
            foreach (string word in words)
            {
                if (title.IndexOf(word, StringComparison.OrdinalIgnoreCase) >= 0)
                    continue;
                bool found = false;
                for (int i = data.Turns.Count - 1; i >= 0; i--)
                {
                    int index = data.Turns[i].Text.IndexOf(word, StringComparison.OrdinalIgnoreCase);
                    if (index < 0) continue;
                    if (hit == null)
                    {
                        hit = data.Turns[i];
                        offset = index;
                    }
                    found = true;
                    break;
                }
                if (!found) return null;
            }
            if (hit == null) hit = data.Turns[data.Turns.Count - 1];
            int start = Math.Max(0, offset - 10);
            int length = Math.Min(120, hit.Text.Length - start);
            return (hit.Role == "user" ? "你 · " : "AI · ") + (start > 0 ? "…" : "") +
                hit.Text.Substring(start, length).Replace('\r', ' ').Replace('\n', ' ').Trim() +
                (start + length < hit.Text.Length ? "…" : "");
        }

        internal void Rename(string path, string title)
        {
            ValidatePath(path, false);
            _current.RenameStoredSession(path, title);
        }

        internal string MoveSession(string path, bool toArchive)
        {
            ValidatePath(path, !toArchive);
            if (String.Equals(Path.GetFullPath(path), _current.FilePath, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("请先切换到其他会话或新建对话，再归档当前会话。");
            string folder = Folder(toArchive);
            Directory.CreateDirectory(folder);
            string destination = Path.Combine(folder, Path.GetFileName(path));
            File.Move(path, destination);
            return destination;
        }

        internal void Export(string path, bool archived, string output)
        {
            ValidatePath(path, archived);
            string extension = Path.GetExtension(output).ToLowerInvariant();
            if (extension != ".txt" && extension != ".md")
                throw new ArgumentException("请使用 .txt 或 .md 文件名。");
            if (File.Exists(output))
                throw new IOException("目标文件已存在，请换一个文件名。");
            ChatMemoryFile data = ConversationMemory.ReadFile(path);
            if (data == null || data.Turns.Count == 0)
                throw new InvalidDataException("无法读取已保存的问答。");
            bool markdown = extension == ".md";
            StringBuilder text = new StringBuilder();
            text.AppendLine(markdown ? "# ArcMap AI 会话记录" : "ArcMap AI 会话记录");
            AppendLiteral(text, ConversationMemory.TitleOf(data), markdown);
            foreach (ChatMemoryTurn turn in data.Turns)
            {
                text.Append(markdown ? "## " : "").AppendLine(turn.Role == "user" ? "你" : "ArcMap AI");
                AppendLiteral(text, turn.Text, markdown);
            }
            ConversationMemory.WriteAtomically(output, text.ToString(), false, null);
        }

        // Keep pasted HTML, remote image links and model output literal in Markdown viewers.
        private static void AppendLiteral(StringBuilder text, string value, bool markdown)
        {
            text.AppendLine();
            foreach (string line in value.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n'))
                text.Append(markdown ? "    " : "").AppendLine(line);
            text.AppendLine();
        }

        private static ConversationMemory LoadLatest(string directory)
        {
            FileInfo[] files = new DirectoryInfo(directory).GetFiles("*.json");
            Array.Sort(files, delegate(FileInfo left, FileInfo right)
            {
                return right.LastWriteTimeUtc.CompareTo(left.LastWriteTimeUtc);
            });
            foreach (FileInfo file in files)
            {
                ConversationMemory memory = ConversationMemory.LoadFrom(file.FullName);
                if (memory.Count > 0)
                    return memory;
            }
            return null;
        }

        private static string NewFileName()
        {
            return DateTime.Now.ToString("yyyyMMdd-HHmmss") + "-" +
                Guid.NewGuid().ToString("N").Substring(0, 8) + ".json";
        }
    }
}
