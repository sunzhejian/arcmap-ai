using System;
using System.Collections.Generic;

namespace ArcMapAI
{
    internal static class ThinkingRequest
    {
        public const string ModeAuto = "auto";
        public const string ModeOn = "on";
        public const string ModeOff = "off";
        public const string EffortLow = "low";
        public const string EffortMedium = "medium";
        public const string EffortHigh = "high";

        public static void Apply(IDictionary<string, object> payload, string endpoint, string mode, string effort)
        {
            if (payload == null)
                return;
            mode = NormalizeMode(mode);
            effort = NormalizeEffort(effort);
            if (mode == ModeAuto)
                return;

            string style = DetectStyle(endpoint);
            if (style == "qwen")
            {
                payload["enable_thinking"] = mode == ModeOn;
                if (mode == ModeOn)
                    payload["thinking_budget"] = BudgetFor(effort);
                return;
            }
            if (style == "thinking-object")
            {
                payload["thinking"] = new Dictionary<string, object>
                {
                    { "type", mode == ModeOn ? "enabled" : "disabled" }
                };
                return;
            }
            if (mode == ModeOn)
                payload["reasoning_effort"] = effort;
            // OpenAI-style reasoning models generally cannot be forced off; omit when disabled.
        }

        public static string NormalizeMode(string mode)
        {
            if (String.Equals(mode, ModeOn, StringComparison.OrdinalIgnoreCase))
                return ModeOn;
            if (String.Equals(mode, ModeOff, StringComparison.OrdinalIgnoreCase))
                return ModeOff;
            return ModeAuto;
        }

        public static string NormalizeEffort(string effort)
        {
            if (String.Equals(effort, EffortLow, StringComparison.OrdinalIgnoreCase))
                return EffortLow;
            if (String.Equals(effort, EffortMedium, StringComparison.OrdinalIgnoreCase))
                return EffortMedium;
            return EffortHigh;
        }

        internal static string DetectStyle(string endpoint)
        {
            string host = "";
            try
            {
                Uri uri = new Uri(endpoint ?? "");
                host = uri.Host.ToLowerInvariant();
            }
            catch { }
            if (host.Contains("openai.com"))
                return "openai";
            if (host.Contains("qianwen") || host.Contains("dashscope") || host.Contains("aliyun")
                || host.Contains("siliconflow") || host.Contains("modelscope"))
                return "qwen";
            if (host.Contains("bigmodel") || host.Contains("zhipu") || host.Contains("volces")
                || host.Contains("volcengine") || host.Contains("deepseek"))
                return "thinking-object";
            return "openai";
        }

        private static int BudgetFor(string effort)
        {
            if (effort == EffortLow) return 1024;
            if (effort == EffortHigh) return 16384;
            return 4096;
        }
    }
}
