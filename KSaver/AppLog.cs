using System;
using System.IO;
using System.Linq;
using Microsoft.Win32;

namespace KSaver
{
    [Flags]
    public enum LogCategories
    {
        None = 0,
        App = 1,
        UI = 2,
        Timer = 4,
        Input = 8,
        Power = 16,
        System = 32,
        All = App | UI | Timer | Input | Power | System
    }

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
        private static LogCategories? enabledCategories;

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

        /// <summary>
        /// Categories written to the log. Initialized from the registry on
        /// first use and updated when the user applies new configuration.
        /// </summary>
        public static LogCategories EnabledCategories
        {
            get
            {
                if (!enabledCategories.HasValue)
                    enabledCategories = ReadEnabledCategoriesSetting();
                return enabledCategories.Value;
            }
            set { enabledCategories = SanitizeCategories(value); }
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

        private static LogCategories ReadEnabledCategoriesSetting()
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey("KeepAwake"))
                {
                    object value = key == null ? null : key.GetValue("LoggingCategories");
                    if (value is int && (int)value >= 0 && (int)value <= (int)LogCategories.All)
                        return (LogCategories)(int)value;
                }
            }
            catch
            {
                // Default to all categories if the setting cannot be read.
            }
            return LogCategories.All;
        }

        private static LogCategories SanitizeCategories(LogCategories categories)
        {
            return categories & LogCategories.All;
        }

        private static LogCategories CategoryFromName(string category)
        {
            switch (category)
            {
                case "App": return LogCategories.App;
                case "UI": return LogCategories.UI;
                case "Timer": return LogCategories.Timer;
                case "Input": return LogCategories.Input;
                case "Power": return LogCategories.Power;
                case "System": return LogCategories.System;
                default: return LogCategories.None;
            }
        }

        private static bool IsCategoryEnabled(string category)
        {
            LogCategories flag = CategoryFromName(category);
            return flag == LogCategories.None || (EnabledCategories & flag) != 0;
        }

        /// <summary>
        /// Appends one timestamped entry to the log file.
        /// </summary>
        public static void Log(string category, string message)
        {
            if (!Enabled || !IsCategoryEnabled(category))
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
            if (!Enabled || !IsCategoryEnabled(category))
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

        /// <summary>
        /// Reads the complete log file, returning an empty string when it does
        /// not exist.
        /// </summary>
        public static string ReadAllText()
        {
            lock (Sync)
            {
                return File.Exists(LogPath) ? File.ReadAllText(LogPath) : string.Empty;
            }
        }

        /// <summary>
        /// Deletes the log file and resets the cached entry count.
        /// </summary>
        public static void DeleteLogFile()
        {
            lock (Sync)
            {
                File.Delete(LogPath);
                entryCount = 0;
            }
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
