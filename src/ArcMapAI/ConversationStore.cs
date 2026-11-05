using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace ArcMapAI
{
    internal sealed class ConversationSessionInfo
    {
        public string FilePath { get; set; }
        public string Title { get; set; }
        public string UpdatedUtc { get; set; }
        public int TurnCount { get; set; }

        public string DisplayLabel
        {
            get
            {
                DateTime updated;
                if (!DateTime.TryParse(UpdatedUtc, CultureInfo.InvariantCulture,
                    DateTimeStyles.RoundtripKind, out updated))
                    updated = DateTime.MinValue;
                string when = updated == DateTime.MinValue
                    ? "未知时间"
                    : updated.ToLocalTime().ToString("MM-dd HH:mm");
                return when + "  ·  " + Title + "  ·  " + (TurnCount / 2) + " 轮";
            }
        }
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
            ConversationMemory memory = ConversationMemory.LoadFrom(path);
            if (memory.Count == 0)
                return false;
            _current = memory;
            return true;
        }

        public List<ConversationSessionInfo> ListSessions()
        {
            List<ConversationSessionInfo> sessions = new List<ConversationSessionInfo>();
            try
            {
                foreach (string path in Directory.GetFiles(_directory, "*.json"))
                {
                    ChatMemoryFile data = ConversationMemory.ReadFile(path);
                    if (data == null || data.Turns == null || data.Turns.Count == 0)
                        continue;
                    sessions.Add(new ConversationSessionInfo
                    {
                        FilePath = path,
                        Title = TitleOf(data),
                        UpdatedUtc = data.UpdatedUtc ?? "",
                        TurnCount = data.Turns.Count
                    });
                }
            }
            catch (Exception ex)
            {
                AppLog.Error("memory", "列出历史会话失败: " + ex.GetBaseException().Message);
            }
            sessions.Sort(delegate(ConversationSessionInfo left, ConversationSessionInfo right)
            {
                return String.Compare(right.UpdatedUtc, left.UpdatedUtc, StringComparison.Ordinal);
            });
            return sessions;
        }

        private static ConversationMemory LoadLatest(string directory)
        {
            List<string> files = new List<string>(Directory.GetFiles(directory, "*.json"));
            files.Sort(delegate(string left, string right)
            {
                return File.GetLastWriteTimeUtc(right).CompareTo(File.GetLastWriteTimeUtc(left));
            });
            foreach (string path in files)
            {
                ConversationMemory memory = ConversationMemory.LoadFrom(path);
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

        private static string TitleOf(ChatMemoryFile data)
        {
            foreach (ChatMemoryTurn turn in data.Turns)
            {
                if (String.Equals(turn.Role, "user", StringComparison.OrdinalIgnoreCase))
                {
                    string value = (turn.Text ?? "").Replace("\r", " ").Replace("\n", " ").Trim();
                    return value.Length > 42 ? value.Substring(0, 42) + "…" : value;
                }
            }
            return "空白会话";
        }
    }
}
