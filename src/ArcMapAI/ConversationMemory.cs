using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;

namespace ArcMapAI
{
    internal sealed class ChatMemoryTurn
    {
        public string Role { get; set; }
        public string Text { get; set; }
        public string TimeUtc { get; set; }

        public ChatMemoryTurn()
        {
            Role = "";
            Text = "";
            TimeUtc = "";
        }

        public ChatMemoryTurn(string role, string text)
        {
            Role = role;
            Text = text;
            TimeUtc = DateTime.UtcNow.ToString("o");
        }
    }

    internal sealed class ChatMemoryFile
    {
        public int SchemaVersion { get; set; }
        public string CreatedUtc { get; set; }
        public string UpdatedUtc { get; set; }
        public List<ChatMemoryTurn> Turns { get; set; }

        public ChatMemoryFile()
        {
            SchemaVersion = 1;
            CreatedUtc = DateTime.UtcNow.ToString("o");
            UpdatedUtc = CreatedUtc;
            Turns = new List<ChatMemoryTurn>();
        }
    }

    // Stores only user-visible conversation turns. Tool payloads and image data
    // URLs are intentionally excluded so a screenshot cannot bloat the memory.
    internal sealed class ConversationMemory
    {
        internal const int MaximumTurns = 100;
        internal const int MaximumCharacters = 120000;
        internal const int MaximumTurnCharacters = 24000;
        internal const int ModelTurnLimit = 40;
        internal const int ModelCharacterLimit = 40000;
        internal const int ModelTurnCharacters = 18000;

        private readonly string _path;
        private readonly ChatMemoryFile _data;

        public string LastError { get; private set; }

        public string FilePath
        {
            get { return _path; }
        }

        public string UpdatedUtc
        {
            get { return _data.UpdatedUtc; }
        }

        public string Title
        {
            get
            {
                foreach (ChatMemoryTurn turn in _data.Turns)
                {
                    if (String.Equals(turn.Role, "user", StringComparison.OrdinalIgnoreCase))
                        return MakeTitle(turn.Text);
                }
                return "空白会话";
            }
        }

        private ConversationMemory(string path, ChatMemoryFile data)
        {
            _path = path;
            _data = Normalize(data);
            LastError = "";
        }

        public static string MemoryDirectory
        {
            get
            {
                string root = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
                return Path.Combine(root, "ArcMapAI", "conversations", "sessions");
            }
        }

        public static string NewSessionPath()
        {
            string name = DateTime.Now.ToString("yyyyMMdd-HHmmss") + "-" +
                Guid.NewGuid().ToString("N").Substring(0, 8) + ".json";
            return Path.Combine(MemoryDirectory, name);
        }

        internal static ConversationMemory CreateNew(string path)
        {
            return new ConversationMemory(path, new ChatMemoryFile());
        }

        public int Count
        {
            get { return _data.Turns.Count; }
        }

        internal static ConversationMemory LoadFrom(string path)
        {
            ChatMemoryFile data = new ChatMemoryFile();
            string error = "";
            try
            {
                if (File.Exists(path))
                {
                    JavaScriptSerializer serializer = new JavaScriptSerializer();
                    serializer.MaxJsonLength = Int32.MaxValue;
                    ChatMemoryFile parsed = serializer.Deserialize<ChatMemoryFile>(
                        File.ReadAllText(path, Encoding.UTF8));
                    if (parsed != null && parsed.Turns != null)
                        data = parsed;
                    else
                        error = "会话记忆格式无效。";
                }
            }
            catch (Exception ex)
            {
                error = "会话记忆读取失败：" + ex.GetBaseException().Message;
                BackupCorruptFile(path);
            }
            ConversationMemory memory = new ConversationMemory(path, data);
            memory.LastError = error;
            return memory;
        }

        public List<ChatMemoryTurn> Turns
        {
            get { return new List<ChatMemoryTurn>(_data.Turns); }
        }

        public bool AppendExchange(string userText, string assistantText)
        {
            string user = NormalizeText(userText, MaximumTurnCharacters);
            string assistant = NormalizeText(assistantText, MaximumTurnCharacters);
            if (String.IsNullOrWhiteSpace(user) || String.IsNullOrWhiteSpace(assistant))
                return false;
            _data.Turns.Add(new ChatMemoryTurn("user", user));
            _data.Turns.Add(new ChatMemoryTurn("assistant", assistant));
            Trim();
            _data.UpdatedUtc = DateTime.UtcNow.ToString("o");
            return Save();
        }

        public List<ChatMemoryTurn> ForModel()
        {
            List<ChatMemoryTurn> turns = new List<ChatMemoryTurn>();
            int characters = 0;
            int start = _data.Turns.Count;
            while (start >= 2)
            {
                ChatMemoryTurn assistant = ForModelCopy(_data.Turns[start - 1]);
                ChatMemoryTurn user = ForModelCopy(_data.Turns[start - 2]);
                int pairCharacters = user.Text.Length + assistant.Text.Length;
                if (turns.Count > 0 && (turns.Count + 2 > ModelTurnLimit ||
                    characters + pairCharacters > ModelCharacterLimit))
                    break;
                turns.Insert(0, assistant);
                turns.Insert(0, user);
                characters += pairCharacters;
                start -= 2;
            }
            return turns;
        }

        private static ChatMemoryTurn ForModelCopy(ChatMemoryTurn turn)
        {
            string text = (turn.Text ?? "").Trim();
            if (text.Length > ModelTurnCharacters)
                text = text.Substring(0, ModelTurnCharacters) + "\n…（注入模型时已截断）";
            return new ChatMemoryTurn(turn.Role, text) { TimeUtc = turn.TimeUtc ?? "" };
        }

        private void Trim()
        {
            while (_data.Turns.Count > MaximumTurns)
                _data.Turns.RemoveRange(0, 2);
            int characters = 0;
            foreach (ChatMemoryTurn turn in _data.Turns)
                characters += (turn.Text ?? "").Length;
            while (characters > MaximumCharacters && _data.Turns.Count > 2)
            {
                characters -= (_data.Turns[0].Text ?? "").Length;
                characters -= (_data.Turns[1].Text ?? "").Length;
                _data.Turns.RemoveRange(0, 2);
            }
        }

        private bool Save()
        {
            string temporary = _path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                string directory = Path.GetDirectoryName(_path);
                Directory.CreateDirectory(directory);
                JavaScriptSerializer serializer = new JavaScriptSerializer();
                serializer.MaxJsonLength = Int32.MaxValue;
                File.WriteAllText(temporary, serializer.Serialize(_data), new UTF8Encoding(false));
                if (File.Exists(_path))
                    File.Replace(temporary, _path, null, true);
                else
                    File.Move(temporary, _path);
                LastError = "";
                return true;
            }
            catch (Exception ex)
            {
                LastError = "会话记忆保存失败：" + ex.GetBaseException().Message;
                try { if (File.Exists(temporary)) File.Delete(temporary); } catch { }
                return false;
            }
        }

        private static ChatMemoryFile Normalize(ChatMemoryFile data)
        {
            if (data == null)
                data = new ChatMemoryFile();
            if (data.Turns == null)
                data.Turns = new List<ChatMemoryTurn>();
            List<ChatMemoryTurn> valid = new List<ChatMemoryTurn>();
            foreach (ChatMemoryTurn turn in data.Turns)
            {
                if (turn == null || String.IsNullOrWhiteSpace(turn.Text))
                    continue;
                string role = String.Equals(turn.Role, "user", StringComparison.OrdinalIgnoreCase)
                    ? "user" : String.Equals(turn.Role, "assistant", StringComparison.OrdinalIgnoreCase)
                    ? "assistant" : "";
                if (role.Length == 0)
                    continue;
                valid.Add(new ChatMemoryTurn(role, NormalizeText(turn.Text, MaximumTurnCharacters))
                {
                    TimeUtc = turn.TimeUtc ?? ""
                });
            }
            while (valid.Count > 0 && valid[0].Role != "user")
                valid.RemoveAt(0);
            if (valid.Count % 2 != 0)
                valid.RemoveAt(valid.Count - 1);
            data.Turns = valid;
            if (String.IsNullOrEmpty(data.CreatedUtc))
                data.CreatedUtc = DateTime.UtcNow.ToString("o");
            if (String.IsNullOrEmpty(data.UpdatedUtc))
                data.UpdatedUtc = data.CreatedUtc;
            return data;
        }

        internal static ChatMemoryFile ReadFile(string path)
        {
            try
            {
                if (!File.Exists(path))
                    return null;
                JavaScriptSerializer serializer = new JavaScriptSerializer();
                serializer.MaxJsonLength = Int32.MaxValue;
                ChatMemoryFile data = serializer.Deserialize<ChatMemoryFile>(
                    File.ReadAllText(path, Encoding.UTF8));
                return data == null ? null : Normalize(data);
            }
            catch
            {
                return null;
            }
        }

        private static string MakeTitle(string text)
        {
            string value = (text ?? "").Replace("\r", " ").Replace("\n", " ").Trim();
            if (value.Length > 42)
                value = value.Substring(0, 42) + "…";
            return value.Length == 0 ? "空白会话" : value;
        }

        private static string NormalizeText(string value, int maximum)
        {
            string text = (value ?? "").Replace("\r\n", "\n").Trim();
            if (text.Length > maximum)
                text = text.Substring(0, maximum) + "\n…（会话记忆已截断）";
            return text;
        }

        private static void BackupCorruptFile(string path)
        {
            try
            {
                if (!File.Exists(path))
                    return;
                string backup = path + ".corrupt-" + DateTime.Now.ToString("yyyyMMdd-HHmmss");
                File.Copy(path, backup, false);
            }
            catch { }
        }
    }
}
