using System;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;

namespace SectionBoxManager.Services
{
    /// <summary>
    /// Minimal static file logger for the addin. Writes one file per day to
    /// <c>%LOCALAPPDATA%\SectionBoxManager\logs\sbm-{yyyyMMdd}.log</c>.
    ///
    /// Design constraints, in priority order:
    ///   1. NEVER throw into Revit. Every public method is fail-silent —
    ///      a broken disk, a locked file, or a permissions problem must not
    ///      take a command down with it.
    ///   2. Thread-safe. Commands run on the API thread but the modeless
    ///      panes and the ACC publisher log from worker threads.
    ///   3. Zero configuration. No appenders, no levels file — this exists
    ///      so silent failures (clash-import parse errors, ES round-trip
    ///      problems, APS upload failures) leave a trail we can ask users for.
    /// </summary>
    public static class Log
    {
        private static readonly object Gate = new object();

        /// <summary>Log directory. Overridable for tests; defaults to %LOCALAPPDATA%\SectionBoxManager\logs.</summary>
        public static string Directory { get; set; } = DefaultDirectory();

        public static void Info(string message)  => Write("INFO ", message, null);
        public static void Warn(string message)  => Write("WARN ", message, null);
        public static void Warn(string message, Exception ex)  => Write("WARN ", message, ex);
        public static void Error(string message) => Write("ERROR", message, null);
        public static void Error(string message, Exception ex) => Write("ERROR", message, ex);

        private static string DefaultDirectory()
        {
            try
            {
                return Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "SectionBoxManager", "logs");
            }
            catch
            {
                return null;
            }
        }

        private static void Write(string level, string message, Exception ex)
        {
            try
            {
                string dir = Directory;
                if (string.IsNullOrEmpty(dir)) return;

                var sb = new StringBuilder(160);
                sb.Append(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture))
                  .Append(" [").Append(level).Append("]")
                  .Append(" [t").Append(Thread.CurrentThread.ManagedThreadId).Append("] ")
                  .Append(message ?? string.Empty);
                if (ex != null)
                    sb.AppendLine().Append("  ").Append(ex.ToString().Replace("\n", "\n  "));
                sb.AppendLine();

                string path = Path.Combine(dir,
                    "sbm-" + DateTime.Now.ToString("yyyyMMdd", CultureInfo.InvariantCulture) + ".log");

                lock (Gate)
                {
                    System.IO.Directory.CreateDirectory(dir);
                    File.AppendAllText(path, sb.ToString());
                }
            }
            catch
            {
                // Fail-silent by contract: logging must never throw into Revit.
            }
        }
    }
}
