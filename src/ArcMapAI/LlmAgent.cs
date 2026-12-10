using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace ArcMapAI
{
    internal sealed class LlmAgent : IDisposable
    {
        private readonly List<Dictionary<string, object>> _messages = new List<Dictionary<string, object>>();
        private readonly List<ManualOperation> _operations = new List<ManualOperation>();
        private readonly HttpClient _http = new HttpClient();

        // 复刻任务结束后的手动复现说明；由实际执行过的写操作生成，UI 读取后单独发一条消息。
        public string LastReplicationManual { get; private set; }

        public LlmAgent()
        {
            _http.Timeout = TimeSpan.FromSeconds(150);
            Reset();
        }

        public void Reset()
        {
            _messages.Clear();
            _messages.Add(new Dictionary<string, object>
            {
                { "role", "system" },
                { "content", "你是 ArcMap 内的 GIS 助手。需要操作地图时必须调用工具，不得凭空声称完成。先读取地图或图层状态再决策；同名图层使用 path。仅在用户明确要求时才可移除图层，移除图层不等于删除磁盘数据。导出文件不得覆盖。可以使用 list_directory 浏览目录、read_text_file 读取文本、inspect_mxd 不切换文档检查 MXD、open_mxd 在用户要求时打开 MXD；可以使用 copy_file 复制到新路径且不覆盖。delete_file 只移入回收站且不支持目录，必须先向用户明确确认具体路径后才能调用。用户只粘贴文件路径或附加文件时，应先判断意图，必要时使用这些工具。可以使用 set_raster_symbology 修改栅格色带、set_vector_symbology 修改矢量符号、set_graduated_colors 按数值字段分级配色、set_unique_value_colors 按分类字段配色、set_layer_labels 添加标注、compose_map_layout 添加布局标题/图例/比例尺/指北针/来源；这些操作只改当前 MXD 显示，不改源数据。工具失败后如实解释并调整参数，不要伪造结果。用户消息含“【全方位复刻任务】”时，严格按其中的参考读取、基准检查、清单、执行、核验与汇报阶段推进，持续调用工具直到完成或遇到真实阻塞，不得只给计划或把未执行步骤写成已完成；复刻结束后插件会自动追加【复刻操作说明】（按实际执行的工具生成的 ArcMap 英文界面步骤加中文对照），你不需要重复写这份说明。用户可能附上截图：先识别界面、地图要素、字段或错误信息再回答；看不清的细节要明确说明，不能臆测。最终用简体中文简洁汇报实际执行结果、选择数量或文件路径。 " + CartographyGuidelines.PromptSummary }
            });
        }

        // Restored turns are user-visible messages only. Tool call details and image
        // bytes are deliberately not replayed into a new session.
        public int RestoreHistory(IEnumerable<ChatMemoryTurn> turns)
        {
            Reset();
            int restored = 0;
            if (turns == null)
                return restored;
            foreach (ChatMemoryTurn turn in turns)
            {
                if (turn == null || String.IsNullOrWhiteSpace(turn.Text))
                    continue;
                string role = String.Equals(turn.Role, "user", StringComparison.OrdinalIgnoreCase)
                    ? "user" : String.Equals(turn.Role, "assistant", StringComparison.OrdinalIgnoreCase)
                    ? "assistant" : "";
                if (role.Length == 0)
                    continue;
                _messages.Add(new Dictionary<string, object>
                {
                    { "role", role },
                    { "content", turn.Text.Trim() }
                });
                restored++;
            }
            return restored;
        }

        public async Task<string> RunAsync(string userText, ChatImageAttachment image,
            IProgress<string> progress, CancellationToken cancellationToken)
        {
            return await RunAsync(userText, image, progress, cancellationToken, null);
        }

        public async Task<string> RunAsync(string userText, ChatImageAttachment image,
            IProgress<string> progress, CancellationToken cancellationToken,
            Action<ToolExecutionTraceEntry> toolTrace, IProgress<string> contentDelta = null)
        {
            LlmSettings settings = LlmSettings.Load();
            string apiKey = settings.GetApiKey();
            if (String.IsNullOrWhiteSpace(apiKey))
                throw new InvalidOperationException("尚未配置模型 API Key。请点击面板右上角“设置”。");
            ModelProfile profile = settings.GetActiveProfile();
            if (String.IsNullOrWhiteSpace(profile.Model))
                throw new InvalidOperationException("模型名称不能为空，请打开设置检查。");

            int compacted = LlmContext.Compact(_messages);
            if (compacted > 0)
                AppLog.Info("context", "completed tool messages compacted: " + compacted);
            _messages.Add(CreateUserMessage(userText, image));
            _operations.Clear();
            LastReplicationManual = null;
            // No artificial tool-round limit. The user can stop at any time; the
            // HttpClient timeout still applies to each individual API request.
            long round = 0;
            long completedToolRounds = 0;
            int replicationNudges = 0;
            ToolCallGuard callGuard = new ToolCallGuard();
            bool replication = userText != null &&
                userText.IndexOf("【全方位复刻任务", StringComparison.Ordinal) >= 0;
            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();
                progress.Report(round == 0 ? "正在思考…" : "正在根据工具结果继续分析…");
                Dictionary<string, object> payload = new Dictionary<string, object>
                {
                    { "model", profile.Model },
                    { "messages", _messages },
                    { "tools", ToolCatalog.CreateOpenAiTools() },
                    { "tool_choice", "auto" }
                };
                if (profile.SendTemperature)
                    payload["temperature"] = profile.Temperature;
                ThinkingRequest.Apply(payload, settings.ChatCompletionsEndpoint, profile.ThinkingMode, profile.ReasoningEffort);
                Dictionary<string, object> responseObject = contentDelta == null
                    ? await SendAsync(settings, apiKey, payload, cancellationToken)
                    : await SendStreamingAsync(settings, apiKey, payload, cancellationToken, contentDelta);
                List<object> choices = JsonUtil.List(responseObject, "choices");
                if (choices.Count == 0)
                {
                    Dictionary<string, object> apiError = JsonUtil.Child(responseObject, "error");
                    string detail = apiError == null ? "" : JsonUtil.String(apiError, "message", JsonUtil.Serialize(apiError));
                    throw new InvalidOperationException(String.IsNullOrEmpty(detail) ? "模型响应中没有 choices。" : "模型 API 错误: " + detail);
                }
                Dictionary<string, object> choice = JsonUtil.AsObject(choices[0]);
                Dictionary<string, object> message = JsonUtil.Child(choice, "message");
                if (message == null)
                    throw new InvalidOperationException("模型响应中没有 message。");
                List<object> toolCalls = JsonUtil.List(message, "tool_calls");
                Dictionary<string, object> historyMessage = new Dictionary<string, object>();
                historyMessage["role"] = "assistant";
                object content;
                historyMessage["content"] = message.TryGetValue("content", out content) ? content : null;
                if (toolCalls.Count > 0)
                {
                    historyMessage["tool_calls"] = toolCalls;
                    // The response above has already consumed the previous tool
                    // round. Compact before appending the new assistant tool call,
                    // so one long agent run cannot grow the request payload forever.
                    int compactedMidRun = LlmContext.Compact(_messages);
                    if (compactedMidRun > 0)
                        AppLog.Info("context", "completed tool messages compacted mid-run: " + compactedMidRun);
                }
                _messages.Add(historyMessage);
                if (toolCalls.Count == 0)
                {
                    string finalContent = JsonUtil.String(message, "content", "模型未返回文本内容。");
                    if (replication && ReplicationWorkflow.ShouldRequestExecution(
                        finalContent, completedToolRounds, replicationNudges))
                    {
                        replicationNudges++;
                        progress.Report("复刻任务尚未执行工具，正在要求模型立即开始…");
                        _messages.Add(new Dictionary<string, object>
                        {
                            { "role", "user" },
                            { "content", "上一轮只是计划或说明。请立即按复刻清单开始调用真实工具：先读取参考材料和当前地图状态，再连续执行并核验；若确需补充材料，明确列出需要什么。" }
                        });
                        round++;
                        continue;
                    }
                    if (replication)
                        LastReplicationManual = ReplicationManual.Build(_operations);
                    return finalContent;
                }

                using (new MapToolExecutor.BatchScope())
                {
                foreach (object callObject in toolCalls)
                {
                    // Every assistant tool_call must receive a tool response, even
                    // when cancellation prevents the remaining calls from running.
                    bool cancelled = cancellationToken.IsCancellationRequested;
                    Dictionary<string, object> call = JsonUtil.AsObject(callObject);
                    Dictionary<string, object> function = JsonUtil.Child(call, "function");
                    string name = function == null ? "" : JsonUtil.String(function, "name", "");
                    string callId = JsonUtil.String(call, "id", "");
                    string argumentsJson = function == null ? "{}" : JsonUtil.String(function, "arguments", "{}");
                    Dictionary<string, object> arguments = null;
                    string argumentError = null;
                    ToolCallRepetition repetition = null;
                    if (!cancelled)
                    {
                        try { arguments = JsonUtil.Object(argumentsJson) ?? new Dictionary<string, object>(); }
                        catch (Exception ex) { argumentError = "工具参数不是有效 JSON 对象: " + ex.Message; }
                        progress.Report("执行 ArcMap 工具: " + name);
                        repetition = callGuard.Check(name, arguments);
                    }
                    object toolPayload;
                    if (cancelled || cancellationToken.IsCancellationRequested)
                    {
                        toolPayload = new Dictionary<string, object>
                        {
                            { "ok", false },
                            { "cancelled", true },
                            { "error", "用户已取消，本次未执行。" }
                        };
                    }
                    else if (repetition.LimitReached)
                    {
                        toolPayload = new Dictionary<string, object>
                        {
                            { "ok", false },
                            { "error", "相同工具与参数已连续调用 " + repetition.Count + " 次，本次未执行，以避免无效循环。请检查上一次结果，调整参数或工具；若任务无法继续，请如实说明阻塞。" },
                            { "blocked_repetition", true },
                            { "repeat_count", repetition.Count }
                        };
                    }
                    else if (argumentError != null)
                    {
                        toolPayload = new Dictionary<string, object> { { "ok", false }, { "error", argumentError } };
                    }
                    else
                    {
                        try
                        {
                            MapToolExecutor executor = new MapToolExecutor();
                            object result = FileTools.CanRunOnBackgroundThread(name)
                                ? await Task.Run(() => executor.Execute(name, arguments))
                                : executor.Execute(name, arguments);
                            toolPayload = new Dictionary<string, object> { { "ok", true }, { "result", result } };
                        }
                        catch (Exception ex)
                        {
                            if (ex is OperationCanceledException && cancellationToken.IsCancellationRequested)
                                throw;
                            toolPayload = new Dictionary<string, object> { { "ok", false }, { "error", ex.GetBaseException().Message } };
                        }
                    }
                    try
                    {
                        _operations.Add(ManualOperation.Create(name, argumentsJson,
                            JsonUtil.AsObject(toolPayload)));
                    }
                    catch (Exception ex) { AppLog.Error("manual-trace", ex); }
                    if (toolTrace != null)
                    {
                        try { toolTrace(ToolExecutionTrace.Create(name, argumentsJson,
                            JsonUtil.AsObject(toolPayload))); }
                        catch (Exception ex) { AppLog.Error("tool-trace", ex); }
                    }
                    _messages.Add(new Dictionary<string, object>
                    {
                        { "role", "tool" },
                        { "tool_call_id", callId },
                        { "content", LlmContext.LimitToolResult(JsonUtil.Serialize(toolPayload)) }
                    });
                }
                }
                cancellationToken.ThrowIfCancellationRequested();
                completedToolRounds++;
                round++;
            }
        }

        private static Dictionary<string, object> CreateUserMessage(string userText, ChatImageAttachment image)
        {
            Dictionary<string, object> message = new Dictionary<string, object> { { "role", "user" } };
            if (image == null)
            {
                message["content"] = userText;
                return message;
            }
            List<object> parts = new List<object>();
            if (!String.IsNullOrWhiteSpace(userText))
            {
                parts.Add(new Dictionary<string, object>
                {
                    { "type", "text" },
                    { "text", userText }
                });
            }
            parts.Add(new Dictionary<string, object>
            {
                { "type", "image_url" },
                { "image_url", new Dictionary<string, object> { { "url", image.DataUrl } } }
            });
            message["content"] = parts;
            return message;
        }

        private async Task<Dictionary<string, object>> SendStreamingAsync(LlmSettings settings,
            string apiKey, Dictionary<string, object> payload, CancellationToken cancellationToken,
            IProgress<string> contentDelta)
        {
            payload["stream"] = true;
            return await SendCoreAsync(settings, apiKey, payload, cancellationToken, contentDelta);
        }

        private async Task<Dictionary<string, object>> SendAsync(LlmSettings settings, string apiKey, Dictionary<string, object> payload, CancellationToken cancellationToken)
        {
            return await SendCoreAsync(settings, apiKey, payload, cancellationToken, null);
        }

        private async Task<Dictionary<string, object>> SendCoreAsync(LlmSettings settings,
            string apiKey, Dictionary<string, object> payload, CancellationToken cancellationToken,
            IProgress<string> contentDelta)
        {
            using (HttpRequestMessage request = new HttpRequestMessage(HttpMethod.Post, settings.ChatCompletionsEndpoint))
            {
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
                request.Content = new StringContent(JsonUtil.Serialize(payload), Encoding.UTF8, "application/json");
                HttpResponseMessage response;
                try
                {
                    response = await _http.SendAsync(request, contentDelta == null
                        ? HttpCompletionOption.ResponseContentRead : HttpCompletionOption.ResponseHeadersRead,
                        cancellationToken);
                }
                catch (OperationCanceledException ex)
                {
                    // HttpClient 超时同样表现为取消异常。只有用户请求的取消才按
                    // “已取消”处理，真正的超时应作为错误上抛，避免误导用户。
                    if (cancellationToken.IsCancellationRequested)
                        throw;
                    throw new TimeoutException("模型 API 请求超时（150 秒无响应），请检查网络或稍后重试。", ex);
                }
                using (response)
                {
                    if (response.IsSuccessStatusCode && contentDelta != null &&
                        response.Content.Headers.ContentType != null &&
                        String.Equals(response.Content.Headers.ContentType.MediaType,
                            "text/event-stream", StringComparison.OrdinalIgnoreCase))
                    {
                        using (Stream stream = await response.Content.ReadAsStreamAsync())
                            return await LlmStreaming.ReadAsync(stream, contentDelta, cancellationToken);
                    }

                    string body = await response.Content.ReadAsStringAsync();
                    if (!response.IsSuccessStatusCode)
                        throw new InvalidOperationException("模型 API 返回 " + (int)response.StatusCode + ": " + Truncate(body, 1000));
                    Dictionary<string, object> parsed = JsonUtil.Object(body);
                    if (parsed == null)
                        throw new InvalidOperationException("模型 API 未返回有效 JSON: " + Truncate(body, 500));
                    return parsed;
                }
            }
        }

        private static string Truncate(string value, int max)
        {
            return String.IsNullOrEmpty(value) || value.Length <= max ? value : value.Substring(0, max) + "…";
        }

        public void Dispose()
        {
            try { _http.CancelPendingRequests(); } catch { }
            _http.Dispose();
        }
    }
}
