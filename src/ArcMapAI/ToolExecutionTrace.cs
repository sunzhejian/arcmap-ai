using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace ArcMapAI
{
    // Pure trace formatting shared by the Agent UI and tests. It describes only
    // calls which reached the executor or were explicitly rejected by a guard.
    internal sealed class ToolExecutionTraceEntry
    {
        public int Index { get; set; }
        public string Tool { get; set; }
        public string ArgumentsJson { get; set; }
        public string Status { get; set; }
        public string Summary { get; set; }
        public double ElapsedMs { get; set; }
        public string Source { get; set; }
    }

    internal static class ToolExecutionTrace
    {
        internal const int MaximumPreviewLength = 300;
        internal const int MaximumCompactLineLength = 600;

        public static ToolExecutionTraceEntry Create(string tool, string argumentsJson,
            Dictionary<string, object> payload)
        {
            bool ok = payload != null && payload.ContainsKey("ok") &&
                Convert.ToBoolean(payload["ok"], CultureInfo.InvariantCulture);
            string summary = "工具已执行";
            string status = ok ? "done" : "failed";
            if (payload != null && payload.ContainsKey("cancelled") &&
                Convert.ToBoolean(payload["cancelled"], CultureInfo.InvariantCulture))
            {
                status = "blocked";
                summary = "用户已取消，本次未执行";
            }
            else if (payload != null && payload.ContainsKey("blocked_repetition") &&
                Convert.ToBoolean(payload["blocked_repetition"], CultureInfo.InvariantCulture))
            {
                status = "blocked";
                summary = "重复调用已拦截，本次未执行";
            }
            else if (payload != null && JsonUtil.String(payload, "error", "").Length > 0)
            {
                summary = JsonUtil.String(payload, "error", "执行失败");
            }
            else if (ok)
            {
                Dictionary<string, object> result = JsonUtil.Child(payload, "result");
                status = ClassifyOutcome(true, result);
                summary = ResultSummary(result);
            }
            return new ToolExecutionTraceEntry
            {
                Tool = tool ?? "",
                ArgumentsJson = CompactArguments(argumentsJson),
                Status = status,
                Summary = Limit(summary, MaximumPreviewLength),
                ElapsedMs = 0,
                Source = "Agent"
            };
        }

        public static string Format(int index, ToolExecutionTraceEntry entry)
        {
            string timing = entry.ElapsedMs > 0
                ? " · " + entry.ElapsedMs.ToString("0.0", CultureInfo.InvariantCulture) + " ms"
                : "";
            string source = String.IsNullOrEmpty(entry.Source) ? "Agent" : entry.Source;
            return "命令 #" + index.ToString(CultureInfo.InvariantCulture) + " · " +
                entry.Status + " · " + source + timing + "\n" +
                entry.Tool + " " + entry.ArgumentsJson + "\n→ " + entry.Summary;
        }

        public static string FormatExternal(ToolExecutionTraceEntry entry)
        {
            return Format(entry.Index > 0 ? entry.Index : 1, entry);
        }

        // One compact, single-line row for the collapsible tool trace panel.
        // The panel uses a non-wrapping TextBox with scrollbars, so long SQL
        // and JSON previews do not expand into dozens of visual lines.
        public static string FormatCompactLine(int index, ToolExecutionTraceEntry entry)
        {
            string source = String.IsNullOrEmpty(entry.Source) ? "Agent" : entry.Source;
            string role = String.Equals(source, "MCP", StringComparison.Ordinal)
                ? "外部工具执行记录" : "工具执行记录";
            string timing = entry.ElapsedMs > 0
                ? " · " + entry.ElapsedMs.ToString("0.0", CultureInfo.InvariantCulture) + " ms"
                : "";
            string args = Limit(entry.ArgumentsJson, 220);
            string summary = Limit(entry.Summary, 180);
            return Limit(role + " #" + index.ToString(CultureInfo.InvariantCulture) +
                " · " + entry.Status + " · " + source + timing + " | " +
                entry.Tool + " " + args + " → " + summary,
                MaximumCompactLineLength);
        }

        public static string CompactArguments(string json)
        {
            try
            {
                Dictionary<string, object> args = JsonUtil.Object(json ?? "{}");
                if (args == null || args.Count == 0)
                    return "{}";
                Dictionary<string, object> preview = new Dictionary<string, object>();
                foreach (KeyValuePair<string, object> pair in args)
                {
                    if (pair.Key == "layer_style")
                    {
                        Dictionary<string, object> style = JsonUtil.AsObject(pair.Value);
                        preview[pair.Key] = new Dictionary<string, object>
                        {
                            { "name", style == null ? "" : JsonUtil.String(style, "name", "") },
                            { "note", "完整参考图层样式已原样传入；此处省略长载荷" }
                        };
                    }
                    else if (pair.Key == "layout_style")
                    {
                        Dictionary<string, object> style = JsonUtil.AsObject(pair.Value);
                        preview[pair.Key] = new Dictionary<string, object>
                        {
                            { "layout_element_count", style == null ? 0 : JsonUtil.List(style, "layout_elements").Count },
                            { "note", "完整参考布局已原样传入；此处省略长载荷" }
                        };
                    }
                    else if (pair.Key == "native_payload" ||
                        pair.Key == "native_surround_payload")
                    {
                        preview[pair.Key] = "原生样式载荷已原样传入；此处省略 Base64";
                    }
                    else
                        preview[pair.Key] = pair.Value;
                }
                return Limit(JsonUtil.Serialize(preview), MaximumPreviewLength);
            }
            catch
            {
                return Limit("<参数 JSON 无效>", MaximumPreviewLength);
            }
        }

        internal static string ClassifyOutcome(bool ok, object result)
        {
            if (!ok)
                return "failed";
            Dictionary<string, object> values = JsonUtil.AsObject(result);
            if (values == null)
                return "done";
            int applied = Count(values, "applied") + Count(values, "verified") +
                Count(values, "deduplicated");
            int failed = Count(values, "failed");
            int unsupported = Count(values, "unsupported");
            if (failed > 0)
                return applied > 0 ? "partial" : "failed";
            if (unsupported > 0)
                return applied > 0 ? "partial" : "unsupported";
            return "done";
        }

        private static int Count(Dictionary<string, object> values, string key)
        {
            object value;
            if (!values.TryGetValue(key, out value) || value == null)
                return 0;
            try { return Math.Max(0, Convert.ToInt32(value, CultureInfo.InvariantCulture)); }
            catch { return 0; }
        }

        private static string ResultSummary(Dictionary<string, object> result)
        {
            if (result == null)
                return "执行完成";
            List<string> values = new List<string>();
            foreach (string key in new[] { "layer", "applied", "failed", "unsupported",
                "verified", "deduplicated", "final_geometry_enforced",
                "layout_element_count", "document", "active_view", "map_name",
                "plugin_version", "checklist_count", "reference_cache_hit",
                "deferred_refresh", "replaced_previous_elements",
                "output_path", "mxd_path", "selected_features" })
            {
                object value;
                if (result.TryGetValue(key, out value) && value != null &&
                    !(value is System.Collections.IList))
                    values.Add(key + "=" + Convert.ToString(value, CultureInfo.InvariantCulture));
            }
            if (values.Count > 0)
                return String.Join("；", values.ToArray());
            List<object> items = JsonUtil.List(result, "items");
            if (items.Count > 0)
                return "逐项结果 " + items.Count + " 项";
            return "执行完成并返回真实结果";
        }

        internal static string Limit(string value, int length)
        {
            string text = (value ?? "").Replace("\r", " ").Replace("\n", " ");
            return text.Length <= length ? text : text.Substring(0, length - 1) + "…";
        }
    }
}
