using System;
using System.Collections.Generic;

namespace ArcMapAI
{
    internal sealed class ToolCallRepetition
    {
        public int Count { get; set; }
        public bool LimitReached { get; set; }
    }

    internal sealed class ToolCallGuard
    {
        internal const int RepetitionLimit = 3;
        private string _lastKey = "";
        private int _lastCount;

        public ToolCallRepetition Check(string tool, string argumentsJson)
        {
            string key = (tool ?? "") + "\n" + (argumentsJson ?? "{}");
            return CheckKey(key);
        }

        public ToolCallRepetition Check(string tool, IDictionary<string, object> arguments)
        {
            // Whitespace-only changes must not bypass the repetition guard.
            string argumentsJson = arguments == null ? "{}" : JsonUtil.Serialize(arguments);
            return CheckKey((tool ?? "") + "\n" + argumentsJson);
        }

        private ToolCallRepetition CheckKey(string key)
        {
            _lastCount = key == _lastKey ? _lastCount + 1 : 1;
            _lastKey = key;
            return new ToolCallRepetition
            {
                Count = _lastCount,
                LimitReached = _lastCount >= RepetitionLimit
            };
        }
    }
}
