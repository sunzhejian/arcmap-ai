using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;

namespace ArcMapAI
{
    internal sealed class CommandUsageEntry
    {
        public string CommandId { get; set; }
        public int UseCount { get; set; }
        public long LastUsedUtcTicks { get; set; }

        public CommandUsageEntry()
        {
            CommandId = "";
        }
    }

    internal sealed class CommandUsageFile
    {
        public string SortMode { get; set; }
        public int PopupRows { get; set; }
        public List<CommandUsageEntry> Commands { get; set; }

        public CommandUsageFile()
        {
            SortMode = QuickCommandUsage.FrequencySort;
            PopupRows = QuickCommandUsage.DefaultPopupRows;
            Commands = new List<CommandUsageEntry>();
        }
    }

    internal sealed class QuickCommandUsage
    {
        internal const string FrequencySort = "frequency";
        internal const string InitialSort = "initial";
        internal const int DefaultPopupRows = 6;
        internal const int MinimumPopupRows = 2;
        internal const int MaximumPopupRows = 20;
        private readonly CommandUsageFile _data;
        private readonly Dictionary<string, CommandUsageEntry> _entries = new Dictionary<string, CommandUsageEntry>();

        private QuickCommandUsage(CommandUsageFile data)
        {
            _data = Normalize(data);
            foreach (CommandUsageEntry entry in _data.Commands)
                _entries[entry.CommandId] = entry;
        }

        public static string UsageFile
        {
            get
            {
                string root = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
                return Path.Combine(root, "ArcMapAI", "command-usage.json");
            }
        }

        public bool IsInitialSort
        {
            get { return String.Equals(_data.SortMode, InitialSort, StringComparison.OrdinalIgnoreCase); }
        }

        public int PopupRows
        {
            get { return _data.PopupRows; }
        }

        public bool SetPopupRows(int rows)
        {
            _data.PopupRows = Math.Max(MinimumPopupRows, Math.Min(MaximumPopupRows, rows));
            return Save();
        }

        public static QuickCommandUsage Load()
        {
            CommandUsageFile data = new CommandUsageFile();
            try
            {
                if (File.Exists(UsageFile))
                {
                    JavaScriptSerializer serializer = new JavaScriptSerializer();
                    serializer.MaxJsonLength = 1024 * 1024;
                    CommandUsageFile parsed = serializer.Deserialize<CommandUsageFile>(File.ReadAllText(UsageFile, Encoding.UTF8));
                    if (parsed != null)
                        data = parsed;
                }
            }
            catch { }
            return new QuickCommandUsage(data);
        }

        public int GetUseCount(string commandId)
        {
            CommandUsageEntry entry;
            return !String.IsNullOrEmpty(commandId) && _entries.TryGetValue(commandId, out entry) ? entry.UseCount : 0;
        }

        public List<QuickCommand> Sort(IEnumerable<QuickCommand> commands)
        {
            List<QuickCommand> list = new List<QuickCommand>();
            if (commands != null)
            {
                foreach (QuickCommand command in commands)
                    list.Add(command);
            }
            Dictionary<string, int> originalOrder = new Dictionary<string, int>();
            for (int index = 0; index < list.Count; index++)
                originalOrder[list[index].Id] = index;

            if (IsInitialSort)
            {
                list.Sort(delegate(QuickCommand left, QuickCommand right)
                {
                    int comparison = String.Compare(left.SortInitial, right.SortInitial, StringComparison.OrdinalIgnoreCase);
                    if (comparison != 0)
                        return comparison;
                    comparison = String.Compare(left.Title, right.Title, StringComparison.CurrentCulture);
                    if (comparison != 0)
                        return comparison;
                    return originalOrder[left.Id].CompareTo(originalOrder[right.Id]);
                });
            }
            else
            {
                list.Sort(delegate(QuickCommand left, QuickCommand right)
                {
                    int comparison = GetUseCount(right.Id).CompareTo(GetUseCount(left.Id));
                    if (comparison != 0)
                        return comparison;
                    comparison = GetLastUsed(right.Id).CompareTo(GetLastUsed(left.Id));
                    if (comparison != 0)
                        return comparison;
                    return originalOrder[left.Id].CompareTo(originalOrder[right.Id]);
                });
            }
            return list;
        }

        public bool RecordUse(string commandId)
        {
            if (String.IsNullOrEmpty(commandId))
                return false;
            CommandUsageEntry entry;
            if (!_entries.TryGetValue(commandId, out entry))
            {
                entry = new CommandUsageEntry { CommandId = commandId };
                _entries[commandId] = entry;
                _data.Commands.Add(entry);
            }
            if (entry.UseCount < Int32.MaxValue)
                entry.UseCount++;
            entry.LastUsedUtcTicks = DateTime.UtcNow.Ticks;
            return Save();
        }

        public bool ToggleSortMode()
        {
            _data.SortMode = IsInitialSort ? FrequencySort : InitialSort;
            return Save();
        }

        private long GetLastUsed(string commandId)
        {
            CommandUsageEntry entry;
            return !String.IsNullOrEmpty(commandId) && _entries.TryGetValue(commandId, out entry) ? entry.LastUsedUtcTicks : 0;
        }

        private bool Save()
        {
            string temporary = UsageFile + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                string directory = Path.GetDirectoryName(UsageFile);
                Directory.CreateDirectory(directory);
                File.WriteAllText(temporary, JsonUtil.Serialize(_data), new UTF8Encoding(false));
                if (File.Exists(UsageFile))
                    File.Replace(temporary, UsageFile, null, true);
                else
                    File.Move(temporary, UsageFile);
                return true;
            }
            catch
            {
                try { if (File.Exists(temporary)) File.Delete(temporary); } catch { }
                return false;
            }
        }

        private static CommandUsageFile Normalize(CommandUsageFile data)
        {
            if (data == null)
                data = new CommandUsageFile();
            if (data.Commands == null)
                data.Commands = new List<CommandUsageEntry>();
            if (String.IsNullOrEmpty(data.SortMode))
                data.SortMode = FrequencySort;
            if (!String.Equals(data.SortMode, FrequencySort, StringComparison.OrdinalIgnoreCase) &&
                !String.Equals(data.SortMode, InitialSort, StringComparison.OrdinalIgnoreCase))
                data.SortMode = FrequencySort;
            if (data.PopupRows < MinimumPopupRows || data.PopupRows > MaximumPopupRows)
                data.PopupRows = DefaultPopupRows;
            List<CommandUsageEntry> valid = new List<CommandUsageEntry>();
            HashSet<string> seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (CommandUsageEntry entry in data.Commands)
            {
                if (entry == null || String.IsNullOrWhiteSpace(entry.CommandId) || seen.Contains(entry.CommandId))
                    continue;
                if (entry.UseCount < 0) entry.UseCount = 0;
                seen.Add(entry.CommandId);
                valid.Add(entry);
            }
            data.Commands = valid;
            return data;
        }
    }
}
