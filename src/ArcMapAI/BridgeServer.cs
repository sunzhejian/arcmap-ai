using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace ArcMapAI
{
    public sealed class BridgeServer
    {
        private const int FirstPort = 47653;
        private const int PortAttempts = 10;
        private const int MaxRequestBytes = 1024 * 1024;
        private HttpListener _listener;
        private Control _dispatcher;
        private string _token;
        private int _port;
        private bool _stopping;
        private DateTime _startedUtc;

        public static string DataDirectory
        {
            get
            {
                string root = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                return Path.Combine(root, "ArcMapAI");
            }
        }

        public static string StateFile
        {
            get { return Path.Combine(DataDirectory, "bridge.json"); }
        }

        public int Port { get { return _port; } }

        public void Start(Control dispatcher)
        {
            _dispatcher = dispatcher;
            _token = Guid.NewGuid().ToString("N") + Guid.NewGuid().ToString("N");
            Directory.CreateDirectory(DataDirectory);
            Exception lastError = null;
            for (int i = 0; i < PortAttempts; i++)
            {
                int candidate = FirstPort + i;
                HttpListener listener = new HttpListener();
                listener.Prefixes.Add("http://127.0.0.1:" + candidate + "/");
                try
                {
                    listener.Start();
                    _listener = listener;
                    _port = candidate;
                    break;
                }
                catch (HttpListenerException ex)
                {
                    lastError = ex;
                    try { listener.Close(); } catch { }
                }
            }
            if (_listener == null)
                throw new InvalidOperationException("本地 MCP 桥无法监听端口 47653-47662。", lastError);
            _startedUtc = DateTime.UtcNow;
            WriteStateFile();
            AppLog.Info("bridge", "started " + ArcMapAIInfo.DisplayVersion + " on 127.0.0.1:" + _port);
            Task.Run(() => ListenAsync());
        }

        public void Stop()
        {
            _stopping = true;
            try { if (_listener != null) _listener.Stop(); } catch { }
            try { if (_listener != null) _listener.Close(); } catch { }
            try
            {
                if (File.Exists(StateFile))
                {
                    Dictionary<string, object> state = JsonUtil.Object(File.ReadAllText(StateFile, Encoding.UTF8));
                    if (JsonUtil.String(state, "token", "") == _token)
                        File.Delete(StateFile);
                }
            }
            catch { }
            if (_listener != null)
                AppLog.Info("bridge", "stopped");
        }

        private async Task ListenAsync()
        {
            while (!_stopping && _listener != null && _listener.IsListening)
            {
                HttpListenerContext context;
                try { context = await _listener.GetContextAsync(); }
                catch (Exception ex)
                {
                    if (!_stopping) Log(ex);
                    break;
                }
                try { HandleContext(context); }
                catch (Exception ex)
                {
                    AppLog.Error("http", ex);
                    try { WriteResponse(context.Response, 500, new Dictionary<string, object> { { "ok", false }, { "error", ex.Message } }); } catch { }
                }
            }
        }

        private void HandleContext(HttpListenerContext context)
        {
            HttpListenerRequest request = context.Request;
            if (!request.IsLocal || !String.Equals(request.Headers["X-ArcMapAI-Token"], _token, StringComparison.Ordinal))
            {
                WriteResponse(context.Response, 401, new Dictionary<string, object> { { "ok", false }, { "error", "未授权：仅接受带有效令牌的本地请求。" } });
                return;
            }
            string path = request.Url.AbsolutePath.Trim('/');
            if (request.HttpMethod == "GET" && path == "health")
            {
                object info = ExecuteOnUi("get_map_info",
                    new Dictionary<string, object>(), false);
                WriteResponse(context.Response, 200, new Dictionary<string, object>
                {
                    { "ok", true },
                    { "status", "ready" },
                    { "plugin_version", ArcMapAIInfo.Version },
                    { "tool_count", ToolCatalog.CreateOpenAiTools().Count },
                    { "started_at_utc", _startedUtc.ToString("o") },
                    { "uptime_seconds", (int)(DateTime.UtcNow - _startedUtc).TotalSeconds },
                    { "process_id", Process.GetCurrentProcess().Id },
                    { "arcmap", info },
                    { "performance", ToolPerformanceStats.Snapshot() },
                    { "reference_cache", ReferenceSnapshotCache.Stats() },
                    { "external_tool_calls", ToolExecutionMonitor.Sequence }
                });
                return;
            }
            if (request.HttpMethod == "POST" && path == "v1/execute")
            {
                if (request.ContentLength64 > MaxRequestBytes)
                    throw new InvalidDataException("请求体超过 1 MB 限制。");
                string body;
                using (StreamReader reader = new StreamReader(request.InputStream, Encoding.UTF8))
                    body = reader.ReadToEnd();
                if (Encoding.UTF8.GetByteCount(body) > MaxRequestBytes)
                    throw new InvalidDataException("请求体超过 1 MB 限制。");
                Dictionary<string, object> requestObject = JsonUtil.Object(body);
                if (requestObject == null)
                    throw new InvalidDataException("请求必须是 JSON 对象。");
                string tool = JsonUtil.String(requestObject, "tool", "");
                Dictionary<string, object> args = JsonUtil.Child(requestObject, "arguments") ?? new Dictionary<string, object>();
                try
                {
                    object result = ExecuteOnUi(tool, args);
                    WriteResponse(context.Response, 200, new Dictionary<string, object> { { "ok", true }, { "result", result } });
                }
                catch (Exception ex)
                {
                    AppLog.Error("tool " + tool, ex);
                    WriteResponse(context.Response, 200, new Dictionary<string, object> { { "ok", false }, { "error", ex.GetBaseException().Message + (ex.Data.Contains("ArcMapAI.Stage") ? " [阶段: " + ex.Data["ArcMapAI.Stage"] + "]" : "") } });
                }
                return;
            }
            WriteResponse(context.Response, 404, new Dictionary<string, object> { { "ok", false }, { "error", "接口不存在。" } });
        }

        private object ExecuteOnUi(string tool, IDictionary<string, object> args)
        {
            return ExecuteOnUi(tool, args, true);
        }

        private object ExecuteOnUi(string tool, IDictionary<string, object> args,
            bool publishTrace)
        {
            object result = null;
            Exception failure = null;
            string error = "";
            bool ok = false;
            Stopwatch watch = Stopwatch.StartNew();
            _dispatcher.Invoke(new MethodInvoker(delegate
            {
                try
                {
                    result = new MapToolExecutor().Execute(tool, args);
                    ok = true;
                }
                catch (Exception ex)
                {
                    failure = ex;
                    error = ex.GetBaseException().Message +
                        (ex.Data.Contains("ArcMapAI.Stage")
                            ? " [阶段: " + ex.Data["ArcMapAI.Stage"] + "]" : "");
                }
            }));
            watch.Stop();
            if (publishTrace)
            {
                try
                {
                    ToolExecutionMonitor.PublishExternal(tool, JsonUtil.Serialize(args),
                        ok, error, result, watch.Elapsed.TotalMilliseconds);
                }
                catch (Exception ex) { AppLog.Error("external-tool-trace-publish", ex); }
            }
            if (failure != null)
                throw failure;
            return result;
        }

        private void WriteStateFile()
        {
            Dictionary<string, object> state = new Dictionary<string, object>
            {
                { "schema_version", 1 },
                { "host", "127.0.0.1" },
                { "port", _port },
                { "token", _token },
                { "version", ArcMapAIInfo.Version },
                { "started_at_utc", _startedUtc.ToString("o") },
                { "process_id", Process.GetCurrentProcess().Id },
                { "pid_file", "bridge.json" }
            };
            string temporary = StateFile + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllText(temporary, JsonUtil.Serialize(state), new UTF8Encoding(false));
                if (File.Exists(StateFile))
                    File.Replace(temporary, StateFile, null, true);
                else
                    File.Move(temporary, StateFile);
            }
            finally
            {
                if (File.Exists(temporary))
                    File.Delete(temporary);
            }
        }

        private static void WriteResponse(HttpListenerResponse response, int statusCode, object payload)
        {
            byte[] bytes = Encoding.UTF8.GetBytes(JsonUtil.Serialize(payload));
            response.StatusCode = statusCode;
            response.ContentType = "application/json; charset=utf-8";
            response.ContentEncoding = Encoding.UTF8;
            response.ContentLength64 = bytes.Length;
            response.OutputStream.Write(bytes, 0, bytes.Length);
            response.OutputStream.Close();
        }

        private static void Log(Exception ex)
        {
            AppLog.Error("bridge", ex);
        }
    }
}
