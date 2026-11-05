using System;
using System.Collections.Generic;

namespace ArcMapAI
{
    // Keeps the request payload bounded between user turns. Completed tool
    // traffic is intentionally dropped because OpenAI-compatible APIs require
    // tool_calls and their matching tool responses to stay contiguous; dropping
    // whole completed tool turns is safer than deleting individual results.
    internal static class LlmContext
    {
        internal const int MaximumVisibleMessages = 40;
        internal const int MaximumVisibleCharacters = 40000;
        internal const int MaximumToolResultCharacters = 12000;

        public static int Compact(List<Dictionary<string, object>> messages)
        {
            if (messages == null || messages.Count <= 1)
                return 0;
            Dictionary<string, object> system = messages[0];
            List<Dictionary<string, object>> visible = new List<Dictionary<string, object>>();
            int characters = 0;
            for (int index = 1; index < messages.Count; index++)
            {
                Dictionary<string, object> message = messages[index];
                if (message == null || message.ContainsKey("tool_calls"))
                    continue;
                string role = Role(message);
                if (role == "tool" || (role != "user" && role != "assistant"))
                    continue;
                visible.Add(message);
                characters += ContentLength(message);
            }
            while (visible.Count > 1 &&
                (visible.Count > MaximumVisibleMessages || characters > MaximumVisibleCharacters))
            {
                characters -= ContentLength(visible[0]);
                visible.RemoveAt(0);
            }
            int removed = messages.Count - (1 + visible.Count);
            messages.Clear();
            if (system != null)
                messages.Add(system);
            foreach (Dictionary<string, object> message in visible)
                messages.Add(message);
            return removed;
        }

        public static string LimitToolResult(string value)
        {
            string text = value ?? "";
            if (text.Length <= MaximumToolResultCharacters)
                return text;
            return text.Substring(0, MaximumToolResultCharacters) +
                "\n…（工具结果已截断，完整结果未写入模型上下文）";
        }

        private static string Role(IDictionary<string, object> message)
        {
            object role;
            return message != null && message.TryGetValue("role", out role)
                ? Convert.ToString(role) : "";
        }

        private static int ContentLength(IDictionary<string, object> message)
        {
            object content;
            if (message == null || !message.TryGetValue("content", out content) || content == null)
                return 0;
            string text = content as string;
            if (text != null)
                return text.Length;
            string serialized = JsonUtil.Serialize(content);
            return Math.Min(serialized.Length, MaximumVisibleCharacters);
        }
    }
}
