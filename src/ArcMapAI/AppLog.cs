using System;
using System.IO;
using System.Text;

namespace ArcMapAI
{
    internal static class AppLog
    {
        private const long MaxBytes = 1024 * 1024;
        private const int MaxFiles = 3;
        private static readonly object Sync = new object();

        public static string LogDirectory
        {
            get
            {
                string root = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                return Path.Combine(root, "ArcMapAI", "logs");
            }
        }

        public static string LogFile
        {
            get { return Path.Combine(LogDirectory, "arcmap-ai.log"); }
        }

        public static void Info(string area, string message)
        {
            Write("INFO", area, message, null);
        }

        public static void Error(string area, Exception exception)
        {
            Write("ERROR", area, null, exception);
        }

        public static void Error(string area, string message)
        {
            Write("ERROR", area, message, null);
        }

        private static void Write(string level, string area, string message, Exception exception)
        {
            lock (Sync)
            {
                try
                {
                    Directory.CreateDirectory(LogDirectory);
                    Rotate();
                    StringBuilder line = new StringBuilder();
                    line.Append(DateTime.Now.ToString("yyyy-MM-ddTHH:mm:ss.fff"));
                    line.Append(" [").Append(level).Append("] [").Append(area).Append("] ");
                    if (!String.IsNullOrEmpty(message))
                        line.Append(message);
                    if (exception != null)
                    {
                        if (!String.IsNullOrEmpty(message))
                            line.Append(": ");
                        line.Append(exception.GetBaseException().Message);
                        line.AppendLine();
                        line.Append(exception);
                    }
                    line.AppendLine();
                    File.AppendAllText(LogFile, line.ToString(), new UTF8Encoding(false));
                }
                catch
                {
                    // Logging must never break a map operation or startup.
                }
            }
        }

        private static void Rotate()
        {
            if (!File.Exists(LogFile) || new FileInfo(LogFile).Length <= MaxBytes)
                return;
            string oldest = LogFile + "." + MaxFiles;
            if (File.Exists(oldest))
                File.Delete(oldest);
            for (int index = MaxFiles - 1; index >= 1; index--)
            {
                string source = index == 1 ? LogFile : LogFile + "." + (index - 1);
                string target = LogFile + "." + index;
                if (!File.Exists(source))
                    continue;
                if (File.Exists(target))
                    File.Delete(target);
                File.Move(source, target);
            }
        }
    }
}
