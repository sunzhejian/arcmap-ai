using System;
using System.Collections.Generic;
using System.Globalization;

namespace ArcMapAI
{
    // In-memory rolling execution statistics. Replaces one synchronous disk log
    // line per tool call; slow calls are still written to the rotating AppLog.
    internal sealed class ToolPerformanceRecord
    {
        public string Tool { get; set; }
        public bool Ok { get; set; }
        public string Outcome { get; set; }
        public double ElapsedMs { get; set; }
        public DateTime Utc { get; set; }
    }

    internal static class ToolPerformanceStats
    {
        internal const int MaximumSamples = 256;
        internal const double SlowCallMilliseconds = 500.0;

        private static readonly object Sync = new object();
        private static readonly Queue<double> Durations = new Queue<double>();
        private static readonly List<ToolPerformanceRecord> Recent = new List<ToolPerformanceRecord>();
        private static long _calls;
        private static long _failures;
        private static long _partial;
        private static long _unsupported;
        private static long _slowCalls;
        private static double _totalMs;
        private static double _maxMs;
        private static string _lastTool = "";
        private static double _lastMs;
        private static bool _lastOk;
        private static string _lastOutcome = "";
        private static DateTime _lastUtc = DateTime.MinValue;

        public static void Record(string tool, double elapsedMs, bool ok)
        {
            Record(tool, elapsedMs, ok ? "done" : "failed");
        }

        public static void Record(string tool, double elapsedMs, string outcome)
        {
            if (outcome != "done" && outcome != "partial" && outcome != "unsupported")
                outcome = "failed";
            if (!DoubleIsFinite(elapsedMs) || elapsedMs < 0)
                elapsedMs = 0;
            lock (Sync)
            {
                _calls++;
                if (outcome == "failed") _failures++;
                else if (outcome == "partial") _partial++;
                else if (outcome == "unsupported") _unsupported++;
                if (elapsedMs >= SlowCallMilliseconds) _slowCalls++;
                _totalMs += elapsedMs;
                if (elapsedMs > _maxMs) _maxMs = elapsedMs;
                _lastTool = tool ?? "";
                _lastMs = elapsedMs;
                _lastOk = outcome == "done";
                _lastOutcome = outcome;
                _lastUtc = DateTime.UtcNow;
                Durations.Enqueue(elapsedMs);
                while (Durations.Count > MaximumSamples)
                    Durations.Dequeue();
                Recent.Add(new ToolPerformanceRecord
                {
                    Tool = tool ?? "",
                    Ok = outcome == "done",
                    Outcome = outcome,
                    ElapsedMs = elapsedMs,
                    Utc = _lastUtc
                });
                while (Recent.Count > MaximumSamples)
                    Recent.RemoveAt(0);
            }
        }

        public static Dictionary<string, object> Snapshot()
        {
            lock (Sync)
            {
                List<double> values = new List<double>(Durations);
                values.Sort();
                double mean = _calls > 0 ? _totalMs / _calls : 0;
                double p95 = 0;
                if (values.Count > 0)
                {
                    int index = (int)Math.Ceiling(values.Count * 0.95) - 1;
                    if (index < 0) index = 0;
                    if (index >= values.Count) index = values.Count - 1;
                    p95 = values[index];
                }
                List<object> recent = new List<object>();
                int start = Math.Max(0, Recent.Count - 12);
                for (int index = start; index < Recent.Count; index++)
                {
                    ToolPerformanceRecord record = Recent[index];
                    recent.Add(new Dictionary<string, object>
                    {
                        { "tool", record.Tool },
                        { "ok", record.Ok },
                        { "outcome", record.Outcome },
                        { "elapsed_ms", Math.Round(record.ElapsedMs, 2, MidpointRounding.AwayFromZero) },
                        { "utc", record.Utc.ToString("o", CultureInfo.InvariantCulture) }
                    });
                }
                return new Dictionary<string, object>
                {
                    { "calls", _calls },
                    { "failures", _failures },
                    { "partial", _partial },
                    { "unsupported", _unsupported },
                    { "slow_calls", _slowCalls },
                    { "slow_threshold_ms", SlowCallMilliseconds },
                    { "success_rate", _calls > 0
                        ? Math.Round((_calls - _failures - _partial - _unsupported) * 100.0 / _calls,
                            2, MidpointRounding.AwayFromZero)
                        : 100.0 },
                    { "mean_ms", Math.Round(mean, 2, MidpointRounding.AwayFromZero) },
                    { "p95_ms", Math.Round(p95, 2, MidpointRounding.AwayFromZero) },
                    { "max_ms", Math.Round(_maxMs, 2, MidpointRounding.AwayFromZero) },
                    { "rolling_samples", Durations.Count },
                    { "last_tool", _lastTool },
                    { "last_ok", _lastOk },
                    { "last_outcome", _lastOutcome },
                    { "last_elapsed_ms", Math.Round(_lastMs, 2, MidpointRounding.AwayFromZero) },
                    { "last_utc", _lastUtc == DateTime.MinValue
                        ? "" : _lastUtc.ToString("o", CultureInfo.InvariantCulture) },
                    { "recent_calls", recent }
                };
            }
        }

        public static void Reset()
        {
            lock (Sync)
            {
                Durations.Clear();
                Recent.Clear();
                _calls = 0;
                _failures = 0;
                _partial = 0;
                _unsupported = 0;
                _slowCalls = 0;
                _totalMs = 0;
                _maxMs = 0;
                _lastTool = "";
                _lastMs = 0;
                _lastOk = false;
                _lastOutcome = "";
                _lastUtc = DateTime.MinValue;
            }
        }

        private static bool DoubleIsFinite(double value)
        {
            return !double.IsNaN(value) && !double.IsInfinity(value);
        }
    }
}
