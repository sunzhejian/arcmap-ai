using System;

namespace ArcMapAI
{
    // 运行中状态栏文本：最新进度 + 已耗时，让用户在长任务里始终知道请求还活着。
    internal static class RunStatus
    {
        public static string Format(string progress, TimeSpan elapsed)
        {
            string text = String.IsNullOrWhiteSpace(progress) ? "正在处理" : progress.Trim();
            return text + " · " + FormatElapsed(elapsed);
        }

        public static string FormatElapsed(TimeSpan elapsed)
        {
            int totalSeconds = (int)Math.Max(0, Math.Floor(elapsed.TotalSeconds));
            if (totalSeconds < 60)
                return totalSeconds + "s";
            int minutes = totalSeconds / 60;
            int seconds = totalSeconds % 60;
            return minutes + "m" + seconds.ToString("00") + "s";
        }
    }
}
