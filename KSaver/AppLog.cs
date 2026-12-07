using System;
using System.IO;
using System.Linq;
using Microsoft.Win32;

namespace KSaver
{
    /// <summary>
    /// Simple bounded file logger for UI, timer, and system events.
    /// Keeps at most 15000 entries; when the limit is exceeded the oldest
    /// 2500 entries are discarded.
    /// </summary>
    static class AppLog
    {
        private const int MaxEntries = 15000;
        private const int EntriesToKeep = 12500;

        private static readonly object Sync = new object();
        private static readonly string LogPath = Path.Combine(
            AppDomain.CurrentDomain.BaseDirectory, "KeepAwake.log");
        private static int? entryCount;
        private static bool? enabled;

        /// <summary>
        /// Whether logging is active. Initialized from the registry on first
        /// use so the very first startup entry already honors the setting;
        /// updated when the user applies new configuration.
        /// </summary>
        public static bool Enabled
        {
            get
            {
                if (!enabled.HasValue)
                    enabled = ReadEnabledSetting();
                return enabled.Value;
            }
            set { enabled = value; }
        }

        private static bool ReadEnabledSetting()
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey("KeepAwake"))
                {
                    object value = key == null ? null : key.GetValue("LoggingEnabled");
                    if (value is int)
                        return (int)value != 0;
                }
            }
            catch
            {
                // Default to enabled if the setting cannot be read.
            }
            return true;
        }

        /// <summary>
        /// Appends one timestamped entry to the log file.
        /// </summary>
        public static void Log(string category, string message)
        {
            if (!Enabled)
                return;
            try
            {
                lock (Sync)
                {
                    File.AppendAllText(LogPath,
                        DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") +
                        " [" + category + "] " + message + Environment.NewLine);
                    entryCount = (entryCount ?? CountLines()) + 1;
                    if (entryCount > MaxEntries)
                        Trim();
                }
            }
            catch
            {
                // Logging must never break the application.
            }
        }

        /// <summary>
        /// Log for format-string messages.
        /// </summary>
        public static void Log(string category, string format, params object[] args)
        {
            if (!Enabled)
                return;
            string message;
            try
            {
                message = string.Format(format, args);
            }
            catch
            {
                // A malformed format string must not break the caller; log
                // the raw template so the problem can still be diagnosed.
                message = "<format error> " + format;
            }
            Log(category, message);
        }

        private static int CountLines()
        {
            try
            {
                return File.Exists(LogPath) ? File.ReadLines(LogPath).Count() : 0;
            }
            catch
            {
                return 0;
            }
        }

        /// <summary>
        /// Drops the oldest entries, keeping only the most recent
        /// EntriesToKeep lines.
        /// </summary>
        private static void Trim()
        {
            string[] lines = File.ReadAllLines(LogPath);
            string tempPath = LogPath + ".tmp";
            File.WriteAllLines(tempPath, lines.Skip(Math.Max(0, lines.Length - EntriesToKeep)));
            File.Copy(tempPath, LogPath, true);
            File.Delete(tempPath);
            entryCount = Math.Min(lines.Length, EntriesToKeep);
        }
    }
}
