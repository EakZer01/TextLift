using System;
using System.IO;
using System.Text;

namespace TextLift.Core
{
    /// <summary>
    /// Minimal thread-safe file logger. Writes to %AppData%\TextLift\logs\textlift.log.
    /// Replaces the codebase's previous "swallow the exception silently" pattern so
    /// failures (OCR, downloads, clipboard) leave a breadcrumb the user can inspect.
    ///
    /// Best-effort by design: logging must never throw and never block the app, so a
    /// failure to write a log line is itself swallowed.
    /// </summary>
    public static class Logger
    {
        private const long MaxBytes = 1_000_000; // ~1 MB before we roll to .old

        private static readonly object _lock = new object();

        public static string LogDirectory
        {
            get
            {
                var dir = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                    "TextLift", "logs");
                if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
                return dir;
            }
        }

        public static string LogFilePath => Path.Combine(LogDirectory, "textlift.log");

        public static void Info(string message) => Write("INFO", message, null);
        public static void Warn(string message) => Write("WARN", message, null);
        public static void Error(string message, Exception ex = null) => Write("ERROR", message, ex);

        private static void Write(string level, string message, Exception ex)
        {
            try
            {
                var sb = new StringBuilder();
                sb.Append(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff"))
                  .Append(" [").Append(level).Append("] ")
                  .Append(message ?? "");
                if (ex != null)
                    sb.Append(" | ").Append(ex.GetType().Name).Append(": ").Append(ex.Message)
                      .Append(Environment.NewLine).Append(ex.StackTrace);
                sb.AppendLine();

                lock (_lock)
                {
                    var path = LogFilePath;
                    RollIfTooLarge(path);
                    File.AppendAllText(path, sb.ToString(), Encoding.UTF8);
                }
            }
            catch { /* logging is best-effort — never throw */ }
        }

        private static void RollIfTooLarge(string path)
        {
            try
            {
                var fi = new FileInfo(path);
                if (fi.Exists && fi.Length > MaxBytes)
                {
                    var old = path + ".old";
                    if (File.Exists(old)) File.Delete(old);
                    File.Move(path, old);
                }
            }
            catch { /* ignore roll failures */ }
        }
    }
}
