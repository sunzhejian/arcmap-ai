using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace ArcMapAI
{
    // OpenAI 兼容流式响应的纯增量聚合器。文本立即上抛，工具调用碎片在本地还原。
    internal sealed class OpenAiStreamAccumulator
    {
        private sealed class ToolCallBuilder
        {
            internal string Id = "";
            internal readonly StringBuilder Name = new StringBuilder();
            internal readonly StringBuilder Arguments = new StringBuilder();
        }

        private readonly StringBuilder _content = new StringBuilder();
        private readonly SortedDictionary<int, ToolCallBuilder> _toolCalls =
            new SortedDictionary<int, ToolCallBuilder>();
        private Dictionary<string, object> _error;
        private bool _hasContent;

        internal string AddChunk(Dictionary<string, object> chunk)
        {
            Dictionary<string, object> error = JsonUtil.Child(chunk, "error");
            if (error != null)
                _error = error;
            List<object> choices = JsonUtil.List(chunk, "choices");
            if (choices.Count == 0)
                return "";
            Dictionary<string, object> choice = JsonUtil.AsObject(choices[0]);
            Dictionary<string, object> delta = JsonUtil.Child(choice, "delta");
            if (delta == null)
                return "";

            object rawContent;
            string visible = "";
            if (delta.TryGetValue("content", out rawContent) && rawContent != null)
            {
                visible = JsonUtil.String(delta, "content", "");
                if (visible.Length > 0)
                {
                    _hasContent = true;
                    _content.Append(visible);
                }
            }

            foreach (object callObject in JsonUtil.List(delta, "tool_calls"))
            {
                Dictionary<string, object> call = JsonUtil.AsObject(callObject);
                if (call == null)
                    continue;
                int index = JsonUtil.Int(call, "index", 0);
                ToolCallBuilder builder;
                if (!_toolCalls.TryGetValue(index, out builder))
                {
                    builder = new ToolCallBuilder();
                    _toolCalls.Add(index, builder);
                }
                string id = JsonUtil.String(call, "id", "");
                if (id.Length > 0)
                    builder.Id = id;
                Dictionary<string, object> function = JsonUtil.Child(call, "function");
                if (function != null)
                {
                    builder.Name.Append(JsonUtil.String(function, "name", ""));
                    builder.Arguments.Append(JsonUtil.String(function, "arguments", ""));
                }
            }
            return visible;
        }

        internal Dictionary<string, object> Complete()
        {
            if (_error != null)
                return new Dictionary<string, object> { { "error", _error } };

            Dictionary<string, object> message = new Dictionary<string, object>
            {
                { "role", "assistant" },
                { "content", _hasContent ? _content.ToString() : null }
            };
            if (_toolCalls.Count > 0)
            {
                List<object> calls = new List<object>();
                foreach (KeyValuePair<int, ToolCallBuilder> pair in _toolCalls)
                {
                    ToolCallBuilder builder = pair.Value;
                    calls.Add(new Dictionary<string, object>
                    {
                        { "id", builder.Id },
                        { "type", "function" },
                        { "function", new Dictionary<string, object>
                            {
                                { "name", builder.Name.ToString() },
                                { "arguments", builder.Arguments.Length == 0 ? "{}" : builder.Arguments.ToString() }
                            }
                        }
                    });
                }
                message["tool_calls"] = calls;
            }
            return new Dictionary<string, object>
            {
                { "choices", new List<object>
                    {
                        new Dictionary<string, object> { { "message", message } }
                    }
                }
            };
        }
    }

    // 按 SSE 空行边界组包，允许 data 行和 CRLF 被任意网络分片。
    internal sealed class ServerSentEventParser
    {
        private readonly StringBuilder _pending = new StringBuilder();
        private readonly StringBuilder _data = new StringBuilder();

        internal List<string> Push(string text)
        {
            List<string> events = new List<string>();
            if (!String.IsNullOrEmpty(text))
                _pending.Append(text);
            int consumed = 0;
            for (int i = 0; i < _pending.Length; i++)
            {
                if (_pending[i] != '\n')
                    continue;
                string line = _pending.ToString(consumed, i - consumed);
                if (line.EndsWith("\r", StringComparison.Ordinal))
                    line = line.Substring(0, line.Length - 1);
                ProcessLine(line, events);
                consumed = i + 1;
            }
            if (consumed > 0)
                _pending.Remove(0, consumed);
            return events;
        }

        internal List<string> Finish()
        {
            List<string> events = new List<string>();
            if (_pending.Length > 0)
            {
                string line = _pending.ToString();
                if (line.EndsWith("\r", StringComparison.Ordinal))
                    line = line.Substring(0, line.Length - 1);
                ProcessLine(line, events);
                _pending.Clear();
            }
            FlushEvent(events);
            return events;
        }

        private void ProcessLine(string line, List<string> events)
        {
            if (line.Length == 0)
            {
                FlushEvent(events);
                return;
            }
            if (line[0] == ':' || !line.StartsWith("data:", StringComparison.Ordinal))
                return;
            string value = line.Substring(5);
            if (value.StartsWith(" ", StringComparison.Ordinal))
                value = value.Substring(1);
            if (_data.Length > 0)
                _data.Append('\n');
            _data.Append(value);
        }

        private void FlushEvent(List<string> events)
        {
            if (_data.Length == 0)
                return;
            events.Add(_data.ToString());
            _data.Clear();
        }
    }

    internal static class LlmStreaming
    {
        internal static async Task<Dictionary<string, object>> ReadAsync(Stream stream,
            IProgress<string> contentDelta, CancellationToken cancellationToken)
        {
            OpenAiStreamAccumulator accumulator = new OpenAiStreamAccumulator();
            ServerSentEventParser parser = new ServerSentEventParser();
            byte[] bytes = new byte[4096];
            char[] chars = new char[4096];
            Decoder decoder = Encoding.UTF8.GetDecoder();
            bool finished = false;
            while (!finished)
            {
                int read = await stream.ReadAsync(bytes, 0, bytes.Length, cancellationToken);
                bool end = read == 0;
                int count = decoder.GetChars(bytes, 0, read, chars, 0, end);
                foreach (string data in parser.Push(new string(chars, 0, count)))
                {
                    if (ProcessEvent(data, accumulator, contentDelta))
                    {
                        finished = true;
                        break;
                    }
                }
                if (!end || finished)
                {
                    if (end)
                        break;
                    continue;
                }
                foreach (string data in parser.Finish())
                    ProcessEvent(data, accumulator, contentDelta);
                break;
            }
            return accumulator.Complete();
        }

        private static bool ProcessEvent(string data, OpenAiStreamAccumulator accumulator,
            IProgress<string> contentDelta)
        {
            if (String.Equals(data.Trim(), "[DONE]", StringComparison.Ordinal))
                return true;
            Dictionary<string, object> chunk = JsonUtil.Object(data);
            if (chunk == null)
            {
                string detail = data.Length <= 300 ? data : data.Substring(0, 300) + "…";
                throw new InvalidOperationException("模型流式响应包含无效 JSON: " + detail);
            }
            string visible = accumulator.AddChunk(chunk);
            if (visible.Length > 0 && contentDelta != null)
                contentDelta.Report(visible);
            return false;
        }
    }
}
