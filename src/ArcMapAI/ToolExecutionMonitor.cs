using System;
using System.Collections.Generic;

namespace ArcMapAI
{
    // Bridges external MCP/local-HTTP tool calls into the Agent panel without
    // duplicating the Agent's own tool trace. Subscribers must marshal to their
    // UI thread themselves; publishing happens on the local HTTP worker.
    internal static class ToolExecutionMonitor
    {
        private static readonly object Sync = new object();
        private static Action<ToolExecutionTraceEntry> _subscribers;
        private static int _sequence;

        public static IDisposable Subscribe(Action<ToolExecutionTraceEntry> handler)
        {
            if (handler == null)
                throw new ArgumentException("工具轨迹订阅回调不能为空。");
            lock (Sync)
                _subscribers += handler;
            return new Subscription(handler);
        }

        public static void PublishExternal(string tool, string argumentsJson,
            bool ok, string error, object result, double elapsedMs)
        {
            Dictionary<string, object> payload = new Dictionary<string, object>
            {
                { "ok", ok }
            };
            if (ok)
                payload["result"] = result;
            else
                payload["error"] = String.IsNullOrEmpty(error) ? "工具执行失败" : error;
            ToolExecutionTraceEntry entry = ToolExecutionTrace.Create(
                tool, argumentsJson ?? "{}", payload);
            lock (Sync)
            {
                _sequence++;
                entry.Index = _sequence;
            }
            entry.ElapsedMs = elapsedMs;
            entry.Source = "MCP";
            Action<ToolExecutionTraceEntry> handlers;
            lock (Sync)
                handlers = _subscribers;
            if (handlers == null)
                return;
            foreach (Delegate item in handlers.GetInvocationList())
            {
                try { ((Action<ToolExecutionTraceEntry>)item)(entry); }
                catch (Exception ex) { AppLog.Error("external-tool-trace", ex); }
            }
        }

        public static void ResetSequence()
        {
            lock (Sync) { _sequence = 0; }
        }

        public static int Sequence
        {
            get { lock (Sync) { return _sequence; } }
        }

        private static void Unsubscribe(Action<ToolExecutionTraceEntry> handler)
        {
            lock (Sync)
                _subscribers -= handler;
        }

        private sealed class Subscription : IDisposable
        {
            private Action<ToolExecutionTraceEntry> _handler;

            public Subscription(Action<ToolExecutionTraceEntry> handler)
            {
                _handler = handler;
            }

            public void Dispose()
            {
                Action<ToolExecutionTraceEntry> handler = _handler;
                _handler = null;
                if (handler != null)
                    Unsubscribe(handler);
            }
        }
    }
}
