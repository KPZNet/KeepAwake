using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Data;
using System.Drawing;
using System.Drawing.Imaging;
using System.Linq;
using System.Text;
using System.Windows.Forms;
using System.Threading;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using System.IO;
using System.Threading.Tasks;
using System.Globalization;
using System.Security;


namespace KSaver
{
    /// <summary>
    /// Structure containing the Keep Awake optional schedule
    /// </summary>
    public struct stSchedule
    {
        public ushort UseScheduleOne;
        public ushort UseScheduleTwo;
        public ushort UseScheduleThree;
        public ushort UseScheduleFour;
        public DateTime ScheduleOneFrom;
        public DateTime ScheduleOneTo;
        public DateTime ScheduleTwoFrom;
        public DateTime ScheduleTwoTo;
        public DateTime ScheduleThreeFrom;
        public DateTime ScheduleThreeTo;
        public DateTime ScheduleFourFrom;
        public DateTime ScheduleFourTo;
        public ushort ActiveSunday;
        public ushort ActiveMonday;
        public ushort ActiveTuesday;
        public ushort ActiveWednesday;
        public ushort ActiveThursday;
        public ushort ActiveFriday;
        public ushort ActiveSaturday;
    }

    public enum KeyboardInputMethod
    {
        SendInput = 0,
        KeybdEvent = 1,
        None = 2
    }

    /// <summary>
    /// KeepAwakeMainForm
    /// </summary>
    public partial class KeepAwakeMainForm : Form
    {
        /// <summary>
        /// DLL Imports
        /// </summary>
        [DllImport("user32.dll", SetLastError = true)]
        private static extern uint SendInput(uint count, [In] Input[] inputs, int size);

        [DllImport("user32.dll", ExactSpelling = true)]
        private static extern void keybd_event(byte virtualKey, byte scanCode, uint flags, UIntPtr extraInfo);

        [StructLayout(LayoutKind.Sequential)]
        protected struct Input
        {
            public uint Type;
            public InputUnion Data;
        }

        [StructLayout(LayoutKind.Explicit)]
        protected struct InputUnion
        {
            [FieldOffset(0)] public KeyboardInput Keyboard;
            [FieldOffset(0)] public MouseInput Mouse;
            [FieldOffset(0)] public HardwareInput Hardware;
        }

        [StructLayout(LayoutKind.Sequential)]
        protected struct KeyboardInput
        {
            public ushort VirtualKey;
            public ushort ScanCode;
            public uint Flags;
            public uint Time;
            public UIntPtr ExtraInfo;
        }

        [StructLayout(LayoutKind.Sequential)]
        protected struct MouseInput
        {
            public int X;
            public int Y;
            public uint MouseData;
            public uint Flags;
            public uint Time;
            public UIntPtr ExtraInfo;
        }

        [StructLayout(LayoutKind.Sequential)]
        protected struct HardwareInput
        {
            public uint Message;
            public ushort LowParameter;
            public ushort HighParameter;
        }

        [DllImport("user32.dll", CharSet = CharSet.Auto, SetLastError = true)]
        private static extern bool DestroyIcon(IntPtr hIcon);

        /// <summary>
        /// Constants
        /// </summary>
        public const ushort WM_KEYDOWN = 0x0100;
        public const ushort WM_KEYUP = 0x0101;
        public const byte VK_NUMLOCK = 0x90;
        public const byte VK_SCROLL = 0x91;
        public const byte VK_CAPITAL = 0x14;
        public const byte VK_F24 = 0x87;
        public const byte KEYEVENTF_EXTENDEDKEY = 0x1;
        public const byte KEYEVENTF_KEYUP = 0x2;
        public const byte VER_PLATFORM_WIN32_NT = 2;
        public const byte VER_PLATFORM_WIN32_WINDOWS = 1;
        ushort AppFireRate = 1000;
        ushort AppPauseAfterOn = 0;
        ushort AppPauseAfter = 1000;
        ushort AppEnabled = 1;
        ushort AppUseSchedule = 0;
        stSchedule AppSchedule;

        /// <summary>
        /// Cached original (color) tray icon loaded from resources.
        /// Used as the base for both the active and grayscale tray icons.
        /// </summary>
        private Icon colorIcon;
        /// <summary>
        /// Cached grayscale tray icon shown when the app is not actively
        /// keeping the system awake.
        /// </summary>
        private Icon grayIcon;
        /// <summary>
        /// Timer used to periodically refresh the tray icon so schedule
        /// boundaries are reflected even when no keystroke is being fired.
        /// </summary>
        private System.Windows.Forms.Timer IconRefreshTimer;
        private System.Windows.Forms.Timer flashTimer;
        /// <summary>
        /// Color and grayscale tray icons with a yellow lightning bolt overlay,
        /// shown when the power-management feature is selected.
        /// </summary>
        private Icon colorPowerIcon;
        private Icon grayPowerIcon;
        /// <summary>
        /// Color-inverted copies of the state icons, shown during the
        /// double-click tray-icon flash.
        /// </summary>
        private Icon invertedColorIcon;
        private Icon invertedGrayIcon;
        private Icon invertedColorPowerIcon;
        private Icon invertedGrayPowerIcon;
        private int flashStep;
        private volatile bool shuttingDown;
        private bool systemEventsSubscribed;
        private bool reapplyPowerRequest;
        private bool? lastPowerRequestDesired;
        private DateTime? powerRetryUtc;
        private int powerRetryAttempt;
        private bool wasActive;
        private bool usePowerManagement;
        private bool loggingEnabled = true;
        private LogCategories loggingCategories = LogCategories.All;
        private KeyboardInputMethod inputMethod;
        private bool powerRequestActive;
        private DateTime? pauseDeadlineUtc;
        private string settingsWarning;
        public event EventHandler EnabledStateChanged;
        public bool IsEnabled { get { return AppEnabled == 1; } }

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern uint SetThreadExecutionState(uint flags);

        private const uint Continuous = 0x80000000;
        private const uint SystemRequired = 0x00000001;
        private const uint DisplayRequired = 0x00000002;

        protected virtual DateTime UtcNow { get { return DateTime.UtcNow; } }
        protected virtual TimeZoneInfo ScheduleTimeZone { get { return TimeZoneInfo.Local; } }

        /// <summary>
        /// KeepAwakeMainForm Constructor
        /// </summary>
        public KeepAwakeMainForm()
        {

            InitializeComponent();

            // Cache the original color icon from the designer-loaded tray icon.
            colorIcon = (Icon)KTrayNotifier.Icon.Clone();
            grayIcon = ConvertIconToGrayscale(colorIcon);
            colorPowerIcon = AddPowerBolt(colorIcon);
            grayPowerIcon = AddPowerBolt(grayIcon);
            invertedColorIcon = InvertIconColors(colorIcon);
            invertedGrayIcon = InvertIconColors(grayIcon);
            invertedColorPowerIcon = InvertIconColors(colorPowerIcon);
            invertedGrayPowerIcon = InvertIconColors(grayPowerIcon);
            flashTimer = new System.Windows.Forms.Timer(this.components) { Interval = 100 };
            flashTimer.Tick += FlashTimer_Tick;
            Disposed += MainForm_Disposed;

            ReadRegistry(ref AppFireRate, ref AppEnabled, ref AppPauseAfterOn, ref AppPauseAfter, ref AppUseSchedule, ref AppSchedule);
            AppLog.Enabled = loggingEnabled;
            AppLog.EnabledCategories = loggingCategories;

            AppSplashTimer.Interval = 3000;
            AppSplashTimer.Enabled = true;

            // Refresh the tray icon periodically so schedule state changes
            // (entering/leaving a schedule window or active day) are reflected.
            IconRefreshTimer = new System.Windows.Forms.Timer(this.components);
            IconRefreshTimer.Tick += IconRefreshTimer_Tick;

            Initialize();
            AppLog.Log("App", "KeepAwakeMainForm initialized (Enabled={0}, FireRate={1}m)", AppEnabled, AppFireRate);
        }

        /// <summary>
        /// Initialize
        /// </summary>
        void Initialize()
        {
            ntStop.Enabled = IsEnabled;
            ntStart.Enabled = !IsEnabled;
            int interval = checked(AppFireRate * 60 * 1000);
            if (KeyStrokeTimer.Interval != interval)
                KeyStrokeTimer.Interval = interval;
            if (!IsEnabled || AppPauseAfterOn != 1)
                pauseDeadlineUtc = null;
            else if (!pauseDeadlineUtc.HasValue)
                pauseDeadlineUtc = UtcNow.AddHours(AppPauseAfter);
            RefreshActivity();
        }

        /// <summary>
        /// UpdateValues
        /// </summary>       
        public void UpdateValues(ushort fireRate, ushort keepAwakeEnabled, ushort pauseAfterOn, ushort pauseAfter, ushort useSchedule, stSchedule schedule, bool powerManagementEnabled, KeyboardInputMethod keyboardMethod, bool loggingOn, LogCategories categoriesToLog)
        {
            AppLog.Log("UI", "UpdateValues: fireRate={0}m enabled={1} pauseAfterOn={2} pauseAfter={3}h useSchedule={4} powerMgmt={5} input={6} logging={7} categories={8}",
                fireRate, keepAwakeEnabled, pauseAfterOn, pauseAfter, useSchedule, powerManagementEnabled, keyboardMethod, loggingOn, categoriesToLog);
            if (keyboardMethod != KeyboardInputMethod.SendInput && keyboardMethod != KeyboardInputMethod.KeybdEvent && keyboardMethod != KeyboardInputMethod.None)
                throw new ArgumentException("Choose SendInput, keybd_event, or None for keyboard input.");
            if (((int)categoriesToLog & ~(int)LogCategories.All) != 0)
                throw new ArgumentException("Choose only supported logging categories.");
            ValidateSettings(fireRate, keepAwakeEnabled, pauseAfterOn, pauseAfter, useSchedule, schedule);
            schedule.ScheduleOneFrom = NormalizeTime(schedule.ScheduleOneFrom);
            schedule.ScheduleOneTo = NormalizeTime(schedule.ScheduleOneTo);
            schedule.ScheduleTwoFrom = NormalizeTime(schedule.ScheduleTwoFrom);
            schedule.ScheduleTwoTo = NormalizeTime(schedule.ScheduleTwoTo);
            schedule.ScheduleThreeFrom = NormalizeTime(schedule.ScheduleThreeFrom);
            schedule.ScheduleThreeTo = NormalizeTime(schedule.ScheduleThreeTo);
            schedule.ScheduleFourFrom = NormalizeTime(schedule.ScheduleFourFrom);
            schedule.ScheduleFourTo = NormalizeTime(schedule.ScheduleFourTo);
            bool enabledChanged = AppEnabled != keepAwakeEnabled;
            if (enabledChanged || AppPauseAfterOn != pauseAfterOn || AppPauseAfter != pauseAfter)
                pauseDeadlineUtc = null;
            AppFireRate = fireRate;
            AppPauseAfterOn = pauseAfterOn;
            AppPauseAfter = pauseAfter;
            AppEnabled = keepAwakeEnabled;
            AppUseSchedule = useSchedule;
            AppSchedule = schedule;
            usePowerManagement = powerManagementEnabled;
            inputMethod = keyboardMethod;
            loggingEnabled = loggingOn;
            loggingCategories = categoriesToLog;
            AppLog.Enabled = loggingOn;
            AppLog.EnabledCategories = categoriesToLog;

            Initialize();
            SaveSettings();
            if (enabledChanged)
                EnabledStateChanged?.Invoke(this, EventArgs.Empty);
        }

        /// <summary>
        /// WriteRegistry
        /// </summary>
        void WriteRegistry(ushort fireRate, ushort appEnabled, ushort pauseAfterOn, ushort pauseAfter, ushort useSchedule, stSchedule schedules)
        {
            using (RegistryKey KSaverKey = Registry.CurrentUser.CreateSubKey("KeepAwake"))
            {
                KSaverKey.SetValue("FireRate", fireRate, RegistryValueKind.DWord);
                KSaverKey.SetValue("AppEnabled", appEnabled, RegistryValueKind.DWord);
                KSaverKey.SetValue("PauseAfterOn", pauseAfterOn, RegistryValueKind.DWord);
                KSaverKey.SetValue("PauseAfter", pauseAfter, RegistryValueKind.DWord);

                KSaverKey.SetValue("UseSchedule", useSchedule, RegistryValueKind.DWord);
                KSaverKey.SetValue("UsePowerManagement", usePowerManagement ? 1 : 0, RegistryValueKind.DWord);
                KSaverKey.SetValue("KeyboardInputMethod", (int)inputMethod, RegistryValueKind.DWord);
                KSaverKey.SetValue("LoggingEnabled", loggingEnabled ? 1 : 0, RegistryValueKind.DWord);
                KSaverKey.SetValue("LoggingCategories", (int)loggingCategories, RegistryValueKind.DWord);

                KSaverKey.SetValue("UseScheduleOne", schedules.UseScheduleOne, RegistryValueKind.DWord);
                KSaverKey.SetValue("UseScheduleTwo", schedules.UseScheduleTwo, RegistryValueKind.DWord);
                KSaverKey.SetValue("UseScheduleThree", schedules.UseScheduleThree, RegistryValueKind.DWord);
                KSaverKey.SetValue("UseScheduleFour", schedules.UseScheduleFour, RegistryValueKind.DWord);

                KSaverKey.SetValue("ScheduleOneFrom", schedules.ScheduleOneFrom.ToString("HH:mm:ss", CultureInfo.InvariantCulture), RegistryValueKind.String);
                KSaverKey.SetValue("ScheduleOneTo", schedules.ScheduleOneTo.ToString("HH:mm:ss", CultureInfo.InvariantCulture), RegistryValueKind.String);
                KSaverKey.SetValue("ScheduleTwoFrom", schedules.ScheduleTwoFrom.ToString("HH:mm:ss", CultureInfo.InvariantCulture), RegistryValueKind.String);
                KSaverKey.SetValue("ScheduleTwoTo", schedules.ScheduleTwoTo.ToString("HH:mm:ss", CultureInfo.InvariantCulture), RegistryValueKind.String);
                KSaverKey.SetValue("ScheduleThreeFrom", schedules.ScheduleThreeFrom.ToString("HH:mm:ss", CultureInfo.InvariantCulture), RegistryValueKind.String);
                KSaverKey.SetValue("ScheduleThreeTo", schedules.ScheduleThreeTo.ToString("HH:mm:ss", CultureInfo.InvariantCulture), RegistryValueKind.String);
                KSaverKey.SetValue("ScheduleFourFrom", schedules.ScheduleFourFrom.ToString("HH:mm:ss", CultureInfo.InvariantCulture), RegistryValueKind.String);
                KSaverKey.SetValue("ScheduleFourTo", schedules.ScheduleFourTo.ToString("HH:mm:ss", CultureInfo.InvariantCulture), RegistryValueKind.String);

                KSaverKey.SetValue("ActiveSunday", schedules.ActiveSunday, RegistryValueKind.DWord);
                KSaverKey.SetValue("ActiveMonday", schedules.ActiveMonday, RegistryValueKind.DWord);
                KSaverKey.SetValue("ActiveTuesday", schedules.ActiveTuesday, RegistryValueKind.DWord);
                KSaverKey.SetValue("ActiveWednesday", schedules.ActiveWednesday, RegistryValueKind.DWord);
                KSaverKey.SetValue("ActiveThursday", schedules.ActiveThursday, RegistryValueKind.DWord);
                KSaverKey.SetValue("ActiveFriday", schedules.ActiveFriday, RegistryValueKind.DWord);
                KSaverKey.SetValue("ActiveSaturday", schedules.ActiveSaturday, RegistryValueKind.DWord);

            }
        }

        /// <summary>
        /// ReadRegistry
        /// </summary>
        void ReadRegistry(ref ushort fireRate, ref ushort appEnabled, ref ushort pauseAfterOn, ref ushort pauseAfter, ref ushort useSchedule, ref stSchedule schedule)
        {
            ushort defaultFireRate = 3;
            ushort defaultPauseAfter = 2;
            ushort defaultPauseAfterOn = 1;
            ushort defaultAppEnabled = 1;
            ushort defaultUseSchedule = 0;
            ushort defaultDayActive = 1;
            DateTime defaultFrom = new DateTime(2000, 1, 1, 8, 0, 0);
            DateTime defaultTo = new DateTime(2000, 1, 1, 9, 0, 0);
            schedule = new stSchedule();

            fireRate = defaultFireRate;
            appEnabled = defaultAppEnabled;
            pauseAfterOn = defaultPauseAfterOn;
            pauseAfter = defaultPauseAfter;
 
            useSchedule = defaultUseSchedule;
            usePowerManagement = false;
            loggingEnabled = true;
            loggingCategories = LogCategories.All;
            inputMethod = KeyboardInputMethod.SendInput;
            schedule.ScheduleOneFrom = defaultFrom;
            schedule.ScheduleOneTo = defaultTo;
            schedule.ScheduleTwoFrom = defaultFrom;
            schedule.ScheduleTwoTo = defaultTo;
            schedule.ScheduleThreeFrom = defaultFrom;
            schedule.ScheduleThreeTo = defaultTo;
            schedule.ScheduleFourFrom = defaultFrom;
            schedule.ScheduleFourTo = defaultTo;

            schedule.ActiveSunday = defaultDayActive;
            schedule.ActiveMonday = defaultDayActive;
            schedule.ActiveTuesday = defaultDayActive;
            schedule.ActiveWednesday = defaultDayActive;
            schedule.ActiveThursday = defaultDayActive;
            schedule.ActiveFriday = defaultDayActive;
            schedule.ActiveSaturday = defaultDayActive;

            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey("KeepAwake"))
                {
                    if (key == null)
                        return;
                    fireRate = ReadNumber(key, "FireRate", defaultFireRate, 1, 100);
                    pauseAfterOn = ReadNumber(key, "PauseAfterOn", defaultPauseAfterOn, 0, 1);
                    pauseAfter = ReadNumber(key, "PauseAfter", defaultPauseAfter, 1, 100);
                    appEnabled = ReadNumber(key, "AppEnabled", defaultAppEnabled, 0, 1);
                    useSchedule = ReadNumber(key, "UseSchedule", defaultUseSchedule, 0, 1);
                    usePowerManagement = ReadNumber(key, "UsePowerManagement", 0, 0, 1) == 1;
                    loggingEnabled = ReadNumber(key, "LoggingEnabled", 1, 0, 1) == 1;
                    loggingCategories = (LogCategories)ReadNumber(key, "LoggingCategories", (ushort)LogCategories.All, 0, (int)LogCategories.All);
                    inputMethod = (KeyboardInputMethod)ReadNumber(key, "KeyboardInputMethod", 0, 0, 2);
                    schedule.UseScheduleOne = ReadNumber(key, "UseScheduleOne", 0, 0, 1);
                    schedule.UseScheduleTwo = ReadNumber(key, "UseScheduleTwo", 0, 0, 1);
                    schedule.UseScheduleThree = ReadNumber(key, "UseScheduleThree", 0, 0, 1);
                    schedule.UseScheduleFour = ReadNumber(key, "UseScheduleFour", 0, 0, 1);
                    schedule.ScheduleOneFrom = ReadTime(key, "ScheduleOneFrom", defaultFrom);
                    schedule.ScheduleOneTo = ReadTime(key, "ScheduleOneTo", defaultTo);
                    schedule.ScheduleTwoFrom = ReadTime(key, "ScheduleTwoFrom", defaultFrom);
                    schedule.ScheduleTwoTo = ReadTime(key, "ScheduleTwoTo", defaultTo);
                    schedule.ScheduleThreeFrom = ReadTime(key, "ScheduleThreeFrom", defaultFrom);
                    schedule.ScheduleThreeTo = ReadTime(key, "ScheduleThreeTo", defaultTo);
                    schedule.ScheduleFourFrom = ReadTime(key, "ScheduleFourFrom", defaultFrom);
                    schedule.ScheduleFourTo = ReadTime(key, "ScheduleFourTo", defaultTo);
                    schedule.ActiveSunday = ReadNumber(key, "ActiveSunday", 1, 0, 1);
                    schedule.ActiveMonday = ReadNumber(key, "ActiveMonday", 1, 0, 1);
                    schedule.ActiveTuesday = ReadNumber(key, "ActiveTuesday", 1, 0, 1);
                    schedule.ActiveWednesday = ReadNumber(key, "ActiveWednesday", 1, 0, 1);
                    schedule.ActiveThursday = ReadNumber(key, "ActiveThursday", 1, 0, 1);
                    schedule.ActiveFriday = ReadNumber(key, "ActiveFriday", 1, 0, 1);
                    schedule.ActiveSaturday = ReadNumber(key, "ActiveSaturday", 1, 0, 1);
                }
            }
            catch (Exception ex) when (IsSettingsError(ex))
            {
                settingsWarning = "Some settings could not be loaded. Review the configuration. " + ex.Message;
            }
        }

        private static bool IsSettingsError(Exception ex)
        {
            return ex is IOException || ex is UnauthorizedAccessException || ex is SecurityException;
        }

        protected virtual void SaveSettings()
        {
            try
            {
                WriteRegistry(AppFireRate, AppEnabled, AppPauseAfterOn, AppPauseAfter, AppUseSchedule, AppSchedule);
            }
            catch (Exception ex) when (IsSettingsError(ex))
            {
                MessageBox.Show(this, "Settings could not be saved. Current settings remain active for this session. " +
                    ex.Message, "KeepAwake settings", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        private ushort ReadNumber(RegistryKey key, string name, ushort fallback, int minimum, int maximum)
        {
            object value = key.GetValue(name);
            if (value == null)
                return fallback;
            if (value is int number && number >= minimum && number <= maximum)
                return (ushort)number;
            settingsWarning = "Invalid saved settings were replaced with defaults. Review and apply the configuration to save them.";
            return fallback;
        }

        private DateTime ReadTime(RegistryKey key, string name, DateTime fallback)
        {
            object value = key.GetValue(name);
            if (value == null)
                return fallback;
            DateTime parsed;
            string text = value as string;
            if (text != null && (DateTime.TryParseExact(text, "HH:mm:ss", CultureInfo.InvariantCulture,
                    DateTimeStyles.None, out parsed) ||
                DateTime.TryParse(text, CultureInfo.CurrentCulture, DateTimeStyles.NoCurrentDateDefault, out parsed) ||
                DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.NoCurrentDateDefault, out parsed)))
                return NormalizeTime(parsed);
            settingsWarning = "Invalid saved schedule times were replaced with defaults. Review and apply the configuration to save them.";
            return fallback;
        }

        private static DateTime NormalizeTime(DateTime time)
        {
            return new DateTime(2000, 1, 1).Add(time.TimeOfDay);
        }

        private static void ValidateSettings(ushort fireRate, ushort enabled, ushort pauseOn, ushort pause,
            ushort useSchedule, stSchedule schedule)
        {
            if (fireRate < 1 || fireRate > 100 || pause < 1 || pause > 100)
                throw new ArgumentException("Fire interval and pause duration must be between 1 and 100.");
            ushort[] flags = { enabled, pauseOn, useSchedule, schedule.UseScheduleOne, schedule.UseScheduleTwo,
                schedule.UseScheduleThree, schedule.UseScheduleFour, schedule.ActiveSunday, schedule.ActiveMonday,
                schedule.ActiveTuesday, schedule.ActiveWednesday, schedule.ActiveThursday, schedule.ActiveFriday,
                schedule.ActiveSaturday };
            if (flags.Any(flag => flag > 1))
                throw new ArgumentException("Enabled settings must be zero or one.");
            if ((schedule.UseScheduleOne == 1 && schedule.ScheduleOneFrom.TimeOfDay == schedule.ScheduleOneTo.TimeOfDay) ||
                (schedule.UseScheduleTwo == 1 && schedule.ScheduleTwoFrom.TimeOfDay == schedule.ScheduleTwoTo.TimeOfDay) ||
                (schedule.UseScheduleThree == 1 && schedule.ScheduleThreeFrom.TimeOfDay == schedule.ScheduleThreeTo.TimeOfDay) ||
                (schedule.UseScheduleFour == 1 && schedule.ScheduleFourFrom.TimeOfDay == schedule.ScheduleFourTo.TimeOfDay))
                throw new ArgumentException("Enabled schedule windows must have different start and end times. Overnight windows belong to their starting day.");
        }

        private string shownWarning;
        private bool startupShown;
        private KeepAwakeConfigurationForm configurationForm;

        private void ShowSettingsWarning()
        {
            if (settingsWarning == null || settingsWarning == shownWarning)
                return;
            shownWarning = settingsWarning;
            MessageBox.Show(this, settingsWarning, "KeepAwake settings", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            startupShown = true;
            ShowSettingsWarning();
        }

        private DateTime? GetNextScheduleBoundaryUtc(DateTime nowUtc, TimeZoneInfo zone)
        {
            if (!IsEnabled || AppUseSchedule != 1)
                return null;
            DateTime localDate = TimeZoneInfo.ConvertTimeFromUtc(nowUtc, zone).Date;
            ushort[] enabled = { AppSchedule.UseScheduleOne, AppSchedule.UseScheduleTwo,
                AppSchedule.UseScheduleThree, AppSchedule.UseScheduleFour };
            DateTime[] from = { AppSchedule.ScheduleOneFrom, AppSchedule.ScheduleTwoFrom,
                AppSchedule.ScheduleThreeFrom, AppSchedule.ScheduleFourFrom };
            DateTime[] to = { AppSchedule.ScheduleOneTo, AppSchedule.ScheduleTwoTo,
                AppSchedule.ScheduleThreeTo, AppSchedule.ScheduleFourTo };
            HashSet<DateTime> candidates = new HashSet<DateTime>();
            for (int day = -1; day <= 14; day++)
            {
                DateTime date = DateTime.SpecifyKind(localDate.AddDays(day), DateTimeKind.Unspecified);
                if (!IsDayActive(date.DayOfWeek))
                    continue;
                for (int i = 0; i < enabled.Length; i++)
                {
                    if (enabled[i] != 1 || from[i].TimeOfDay == to[i].TimeOfDay)
                        continue;
                    AddBoundaryCandidates(candidates, date.Add(from[i].TimeOfDay), zone);
                    AddBoundaryCandidates(candidates, date.AddDays(from[i].TimeOfDay > to[i].TimeOfDay ? 1 : 0)
                        .Add(to[i].TimeOfDay), zone);
                }
            }
            if (candidates.Count == 0)
                return null;
            DateTime limit = FindNextScheduleChange(candidates, nowUtc, zone) ?? nowUtc.AddDays(15);
            for (DateTime probe = nowUtc; probe < limit;)
            {
                DateTime end = probe.AddHours(1) < limit ? probe.AddHours(1) : limit;
                TimeSpan offset = zone.GetUtcOffset(probe);
                if (zone.GetUtcOffset(end) != offset)
                {
                    long low = probe.Ticks;
                    long high = end.Ticks;
                    while (high - low > 1)
                    {
                        long middle = low + (high - low) / 2;
                        if (zone.GetUtcOffset(new DateTime(middle, DateTimeKind.Utc)) == offset)
                            low = middle;
                        else
                            high = middle;
                    }
                    candidates.Add(new DateTime(high, DateTimeKind.Utc));
                }
                probe = end;
            }
            return FindNextScheduleChange(candidates, nowUtc, zone);
        }

        private DateTime? FindNextScheduleChange(IEnumerable<DateTime> candidates, DateTime nowUtc, TimeZoneInfo zone)
        {
            bool active = InSchedule(TimeZoneInfo.ConvertTimeFromUtc(nowUtc, zone));
            foreach (DateTime candidate in candidates.Where(time => time > nowUtc).OrderBy(time => time))
            {
                if (InSchedule(TimeZoneInfo.ConvertTimeFromUtc(candidate, zone)) != active)
                    return candidate;
            }
            return null;
        }

        private static void AddBoundaryCandidates(ISet<DateTime> candidates, DateTime local, TimeZoneInfo zone)
        {
            if (zone.IsInvalidTime(local))
            {
                DateTime valid = local.AddHours(1);
                while (zone.IsInvalidTime(valid))
                    valid = valid.AddHours(1);
                long low = local.Ticks;
                long high = valid.Ticks;
                while (high - low > 1)
                {
                    long middle = low + (high - low) / 2;
                    if (zone.IsInvalidTime(new DateTime(middle, DateTimeKind.Unspecified)))
                        low = middle;
                    else
                        high = middle;
                }
                local = new DateTime(high, DateTimeKind.Unspecified);
            }
            if (zone.IsAmbiguousTime(local))
            {
                foreach (TimeSpan offset in zone.GetAmbiguousTimeOffsets(local))
                    candidates.Add(new DateTime(local.Ticks - offset.Ticks, DateTimeKind.Utc));
            }
            else
                candidates.Add(TimeZoneInfo.ConvertTimeToUtc(local, zone));
        }

        private DateTime? GetNextActivityEventUtc(DateTime nowUtc, TimeZoneInfo zone)
        {
            if (!IsEnabled)
                return null;
            DateTime? next = GetNextScheduleBoundaryUtc(nowUtc, zone);
            if (pauseDeadlineUtc.HasValue && (!next.HasValue || pauseDeadlineUtc.Value < next.Value))
                next = pauseDeadlineUtc;
            return next;
        }

        private static int TimerDelayMilliseconds(DateTime nowUtc, DateTime dueUtc)
        {
            return (int)Math.Max(1, Math.Min(int.MaxValue, Math.Ceiling((dueUtc - nowUtc).TotalMilliseconds)));
        }

        private static void ArmTimer(System.Windows.Forms.Timer timer, DateTime? dueUtc, DateTime nowUtc)
        {
            timer.Stop();
            if (!dueUtc.HasValue)
                return;
            timer.Interval = TimerDelayMilliseconds(nowUtc, dueUtc.Value);
            timer.Start();
        }

        /// <summary>
        /// NowInBetween
        /// </summary>
        private bool NowInBetween(DateTime dtFrom, DateTime dtTo, DateTime now)
        {
            TimeSpan from = dtFrom.TimeOfDay;
            TimeSpan to = dtTo.TimeOfDay;
            TimeSpan time = now.TimeOfDay;
            if (from == to)
                return false;
            if (from < to)
                return time >= from && time < to && IsDayActive(now.DayOfWeek);
            return (time >= from && IsDayActive(now.DayOfWeek)) ||
                (time < to && IsDayActive(now.AddDays(-1).DayOfWeek));
        }

        /// <summary>
        /// InSchedule
        /// </summary>
        bool InSchedule(DateTime now)
        {
            bool bRet = false;

            if (AppSchedule.UseScheduleOne == 1)
            {
                if (true == NowInBetween(AppSchedule.ScheduleOneFrom, AppSchedule.ScheduleOneTo, now))
                {
                    bRet = true;
                }
            }
            if (AppSchedule.UseScheduleTwo == 1)
            {
                if (true == NowInBetween(AppSchedule.ScheduleTwoFrom, AppSchedule.ScheduleTwoTo, now))
                {
                    bRet = true;
                }
            }
            if (AppSchedule.UseScheduleThree == 1)
            {
                if (true == NowInBetween(AppSchedule.ScheduleThreeFrom, AppSchedule.ScheduleThreeTo, now))
                {
                    bRet = true;
                }
            }
            if (AppSchedule.UseScheduleFour == 1)
            {
                if (true == NowInBetween(AppSchedule.ScheduleFourFrom, AppSchedule.ScheduleFourTo, now))
                {
                    bRet = true;
                }
            }

            return bRet;
        }

        /// <summary>
        /// IsDayActive
        /// </summary>
        bool IsDayActive(DayOfWeek day)
        {
            switch (day)
            {
                case DayOfWeek.Sunday:
                    return AppSchedule.ActiveSunday == 1;
                case DayOfWeek.Monday:
                    return AppSchedule.ActiveMonday == 1;
                case DayOfWeek.Tuesday:
                    return AppSchedule.ActiveTuesday == 1;
                case DayOfWeek.Wednesday:
                    return AppSchedule.ActiveWednesday == 1;
                case DayOfWeek.Thursday:
                    return AppSchedule.ActiveThursday == 1;
                case DayOfWeek.Friday:
                    return AppSchedule.ActiveFriday == 1;
                case DayOfWeek.Saturday:
                    return AppSchedule.ActiveSaturday == 1;
                default:
                    return true;
            }
        }

        /// <summary>
        /// Fire
        /// </summary>
        protected virtual void Fire(byte vkey, byte scancode)
        {
            if (!shuttingDown && IsActivelyKeepingAwake())
            {
                if (inputMethod == KeyboardInputMethod.None)
                    return;
                if (inputMethod == KeyboardInputMethod.KeybdEvent)
                {
                    SendLegacyKeyboardEvent(vkey, scancode, 0);
                    SendLegacyKeyboardEvent(vkey, scancode, KEYEVENTF_KEYUP);
                    AppLog.Log("Input", "Sent F24 keystroke via keybd_event");
                    FlashTrayIcon();
                    return;
                }
                Input[] inputs = CreateKeyboardInputs(vkey, scancode);
                uint inserted = SendKeyboardInputs(inputs);
                if (inserted != inputs.Length)
                {
                    int error = Marshal.GetLastWin32Error();
                    uint released = inserted == 1 ? SendKeyboardInputs(new[] { inputs[1] }) : 0;
                    AppLog.Log("Input", "SendInput inserted {0} of {1} F24 events (Win32 error {2}); recovery key-up inserted {3} events.",
                        inserted, inputs.Length, error, released);
                    System.Diagnostics.Trace.TraceWarning(
                        "SendInput inserted {0} of {1} F24 events (Win32 error {2}); recovery key-up inserted {3} events.",
                        inserted, inputs.Length, error, released);
                    return;
                }
                AppLog.Log("Input", "Sent F24 keystroke via SendInput");
                FlashTrayIcon();
            }
        }

        private static Input[] CreateKeyboardInputs(byte virtualKey, byte scanCode)
        {
            Input down = new Input
            {
                Type = 1,
                Data = new InputUnion { Keyboard = new KeyboardInput { VirtualKey = virtualKey, ScanCode = scanCode } }
            };
            Input up = down;
            up.Data.Keyboard.Flags = KEYEVENTF_KEYUP;
            return new[] { down, up };
        }

        protected virtual uint SendKeyboardInputs(Input[] inputs)
        {
            return SendInput((uint)inputs.Length, inputs, Marshal.SizeOf(typeof(Input)));
        }

        protected virtual void SendLegacyKeyboardEvent(byte virtualKey, byte scanCode, uint flags)
        {
            keybd_event(virtualKey, scanCode, flags, UIntPtr.Zero);
        }

        /// <summary>
        /// KeyStrokeTimer_Tick
        /// </summary>
        private void KeyStrokeTimer_Tick(object sender, EventArgs e)
        {
            AppLog.Log("Timer", "KeyStrokeTimer tick");
            bool previouslyActive = wasActive;
            RefreshActivity();
            if (previouslyActive && wasActive)
                Fire(VK_F24, 0);
        }

        /// <summary>
        /// IconRefreshTimer_Tick
        /// </summary>
        private void IconRefreshTimer_Tick(object sender, EventArgs e)
        {
            AppLog.Log("Timer", "IconRefreshTimer tick (schedule/pause boundary reached)");
            IconRefreshTimer.Stop();
            RefreshActivity();
        }

        private void RefreshActivity()
        {
            if (shuttingDown)
                return;
            DateTime nowUtc = UtcNow;
            if (pauseDeadlineUtc.HasValue && nowUtc >= pauseDeadlineUtc.Value)
            {
                SetEnabled(false);
                return;
            }
            bool active = IsActivelyKeepingAwake();
            KeyStrokeTimer.Enabled = active && inputMethod != KeyboardInputMethod.None;
            UpdatePowerRequest(active);
            if (active != wasActive)
            {
                wasActive = active;
                AppLog.Log("App", "Keep-awake activity changed: {0}", active ? "active" : "inactive");
                if (active)
                    Fire(VK_F24, 0);
            }
            UpdateTrayIcon();
            ArmTimer(IconRefreshTimer, GetNextActivityEventUtc(nowUtc, ScheduleTimeZone), UtcNow);
        }

        private void UpdatePowerRequest(bool active)
        {
            bool requested = usePowerManagement && active;
            DateTime nowUtc = UtcNow;
            if (lastPowerRequestDesired != requested)
            {
                lastPowerRequestDesired = requested;
                powerRetryUtc = null;
                powerRetryAttempt = 0;
            }
            if (!requested)
                reapplyPowerRequest = false;
            if (requested == powerRequestActive && !reapplyPowerRequest)
            {
                powerRetryUtc = null;
                powerRetryAttempt = 0;
                PauseAfterTimer.Stop();
                KTrayNotifier.Text = "Keep Awake!";
                return;
            }
            if (powerRetryUtc.HasValue && nowUtc < powerRetryUtc.Value)
            {
                ArmTimer(PauseAfterTimer, powerRetryUtc, nowUtc);
                return;
            }
            if (SetPowerExecutionState(requested ? Continuous | SystemRequired | DisplayRequired : Continuous) == 0)
            {
                AppLog.Log("Power", "SetThreadExecutionState failed (requested={0}), retry attempt {1}", requested, powerRetryAttempt + 1);
                settingsWarning = "Windows rejected the power request. Sleep prevention may be unavailable.";
                KTrayNotifier.Text = "KeepAwake: power request failed";
                powerRetryUtc = nowUtc.AddSeconds(Math.Min(60, 5 << powerRetryAttempt));
                powerRetryAttempt = Math.Min(4, powerRetryAttempt + 1);
                ArmTimer(PauseAfterTimer, powerRetryUtc, UtcNow);
                if (startupShown && powerRetryAttempt == 1)
                    KTrayNotifier.ShowBalloonTip(10000, "KeepAwake", settingsWarning, ToolTipIcon.Warning);
                return;
            }
            powerRequestActive = requested;
            reapplyPowerRequest = false;
            powerRetryUtc = null;
            powerRetryAttempt = 0;
            PauseAfterTimer.Stop();
            KTrayNotifier.Text = "Keep Awake!";
        }

        protected virtual uint SetPowerExecutionState(uint flags)
        {
            return SetThreadExecutionState(flags);
        }

        /// <summary>
        /// Returns true when the app is actively keeping the system awake,
        /// i.e. enabled and either not using a schedule or currently inside
        /// an active schedule window on an active day.
        /// </summary>
        private bool IsActivelyKeepingAwake()
        {
            if (AppEnabled != 1)
            {
                return false;
            }

            if (AppUseSchedule != 1)
            {
                return true;
            }

            return InSchedule(TimeZoneInfo.ConvertTimeFromUtc(UtcNow, ScheduleTimeZone));
        }

        /// <summary>
        /// Updates the tray icon to reflect the current application state.
        /// Shows the grayscale icon when not actively keeping awake, and the
        /// original color icon otherwise.
        /// </summary>
        private void UpdateTrayIcon()
        {
            if (shuttingDown || KTrayNotifier == null)
                return;
            bool active = IsActivelyKeepingAwake();
            bool flashOn = flashTimer.Enabled && flashStep % 2 == 0;
            Icon icon;
            if (usePowerManagement)
                icon = flashOn
                    ? (active ? invertedColorPowerIcon ?? invertedColorIcon ?? colorPowerIcon ?? colorIcon
                              : invertedGrayPowerIcon ?? invertedGrayIcon ?? grayPowerIcon ?? grayIcon)
                    : (active ? colorPowerIcon ?? colorIcon : grayPowerIcon ?? grayIcon);
            else
                icon = flashOn
                    ? (active ? invertedColorIcon ?? colorIcon : invertedGrayIcon ?? grayIcon)
                    : (active ? colorIcon : grayIcon);
            if (KTrayNotifier.Icon != icon)
                KTrayNotifier.Icon = icon;
        }

        /// <summary>
        /// Returns a copy of the icon with a small yellow lightning bolt drawn
        /// in the upper-left corner, indicating power management is selected.
        /// </summary>
        private static Icon AddPowerBolt(Icon originalIcon)
        {
            using (Bitmap originalBitmap = originalIcon.ToBitmap())
            using (Bitmap boltBitmap = new Bitmap(originalBitmap.Width, originalBitmap.Height, PixelFormat.Format32bppArgb))
            using (Graphics graphics = Graphics.FromImage(boltBitmap))
            {
                graphics.Clear(Color.Transparent);
                graphics.DrawImage(originalBitmap, 0, 0, originalBitmap.Width, originalBitmap.Height);
                graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;

                float size = Math.Max(8f, Math.Min(originalBitmap.Width, originalBitmap.Height) * 0.5f);
                PointF[] bolt =
                {
                    new PointF(0.60f * size, 0.00f),
                    new PointF(0.10f * size, 0.58f * size),
                    new PointF(0.42f * size, 0.58f * size),
                    new PointF(0.28f * size, 1.00f * size),
                    new PointF(0.88f * size, 0.40f * size),
                    new PointF(0.56f * size, 0.40f * size),
                    new PointF(0.78f * size, 0.00f)
                };
                using (Brush fill = new SolidBrush(Color.Yellow))
                using (Pen outline = new Pen(Color.FromArgb(160, 90, 0), Math.Max(1f, size / 12f)) { LineJoin = System.Drawing.Drawing2D.LineJoin.Round })
                {
                    graphics.FillPolygon(fill, bolt);
                    graphics.DrawPolygon(outline, bolt);
                }
                return CloneBitmapIcon(boltBitmap);
            }
        }

        /// <summary>
        /// Converts an icon to a disabled-style grayscale image and returns a
        /// detached icon instance.
        /// </summary>
        private Icon ConvertIconToGrayscale(Icon originalIcon)
        {
            using (Bitmap originalBitmap = originalIcon.ToBitmap())
            using (Bitmap grayBitmap = new Bitmap(originalBitmap.Width, originalBitmap.Height, PixelFormat.Format32bppArgb))
            using (Graphics graphics = Graphics.FromImage(grayBitmap))
            {
                graphics.Clear(Color.Transparent);
                ControlPaint.DrawImageDisabled(graphics, originalBitmap, 0, 0, Color.Transparent);

                IntPtr hIcon = grayBitmap.GetHicon();
                try
                {
                    using (Icon temporaryIcon = Icon.FromHandle(hIcon))
                    {
                        return (Icon)temporaryIcon.Clone();
                    }
                }
                finally
                {
                    DestroyIcon(hIcon);
                }
            }
        }

        /// <summary>
        /// PauseAfterTimer_Tick
        /// </summary>
        private void PauseAfterTimer_Tick(object sender, EventArgs e)
        {
            AppLog.Log("Timer", "PauseAfterTimer tick (power-request retry)");
            PauseAfterTimer.Stop();
            RefreshActivity();
        }

        private void SetEnabled(bool enabled)
        {
            AppLog.Log("UI", "Enabled state set to {0}", enabled);
            AppEnabled = enabled ? (ushort)1 : (ushort)0;
            pauseDeadlineUtc = null;
            Initialize();
            EnabledStateChanged?.Invoke(this, EventArgs.Empty);
            SaveSettings();
        }

        /// <summary>
        /// AppSplashTimer_Tick
        /// </summary>
        private void AppSplashTimer_Tick(object sender, EventArgs e)
        {
            AppLog.Log("Timer", "AppSplashTimer tick (splash hidden)");
            this.Visible = false;
            AppSplashTimer.Enabled = false;
        }

        /// <summary>
        /// ntExit_Click
        /// </summary>
        private void ntExit_Click(object sender, EventArgs e)
        {
            AppLog.Log("UI", "Tray menu: Exit clicked");
            this.Close();
        }

        /// <summary>
        /// ntConfigure_Click
        /// </summary>
        private void ntConfigure_Click(object sender, EventArgs e)
        {
            AppLog.Log("UI", "Tray menu: Configure clicked");
            ShowConfiguration();
        }

        /// <summary>
        /// ntViewLog_Click
        /// </summary>
        private void ntViewLog_Click(object sender, EventArgs e)
        {
            AppLog.Log("UI", "Tray menu: View Log clicked");
            using (KeepAwakeLogFileForm form = new KeepAwakeLogFileForm())
                form.ShowDialog(this);
        }

        private void ShowConfiguration()
        {
            if (configurationForm != null)
            {
                configurationForm.Activate();
                return;
            }
            using (KeepAwakeConfigurationForm Frm = new KeepAwakeConfigurationForm())
            {
                Frm.SetValues(this, AppFireRate, AppPauseAfterOn, AppPauseAfter, AppEnabled, AppUseSchedule, AppSchedule, usePowerManagement, inputMethod, loggingEnabled, loggingCategories);
                configurationForm = Frm;
                try
                {
                    Frm.ShowDialog(this);
                }
                finally
                {
                    configurationForm = null;
                }
            }
        }

        /// <summary>
        /// ntAbout_Click
        /// </summary>
        private void ntAbout_Click(object sender, EventArgs e)
        {
            AppLog.Log("UI", "Tray menu: About clicked");
            using (KeepAwakeAbout Frm = new KeepAwakeAbout())
                Frm.ShowDialog(this);
        }

        private void ntStop_Click(object sender, EventArgs e)
        {
            AppLog.Log("UI", "Tray menu: Stop clicked");
            SetEnabled(false);
        }

        private void ntStart_Click(object sender, EventArgs e)
        {
            AppLog.Log("UI", "Tray menu: Start clicked");
            SetEnabled(true);
        }

        private void KTrayNotifier_MouseDoubleClick(object sender, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left)
                return;
            AppLog.Log("UI", "Tray icon double-clicked (button={0}); opening configuration", e.Button);
            FlashTrayIcon();
            ShowConfiguration();
        }

        private void FlashTrayIcon()
        {
            NotifyIcon trayIcon = KTrayNotifier; // Assuming KTrayNotifier is a NotifyIcon
            if (shuttingDown || trayIcon == null || flashTimer.Enabled)
                return;
            AppLog.Log("UI", "Tray icon flash started");
            flashStep = 0;
            flashTimer.Start();
            UpdateTrayIcon();
        }
        /// <summary>
        /// Returns a copy of the icon with each pixel's RGB channels inverted,
        /// preserving transparency. Used for the flash animation.
        /// </summary>
        private Icon InvertIconColors(Icon originalIcon)
        {
            using (Bitmap originalBitmap = originalIcon.ToBitmap())
            using (Bitmap invertedBitmap = new Bitmap(originalBitmap.Width, originalBitmap.Height))
            {
                for (int x = 0; x < originalBitmap.Width; x++)
                {
                    for (int y = 0; y < originalBitmap.Height; y++)
                    {
                        Color originalColor = originalBitmap.GetPixel(x, y);
                        Color invertedColor = Color.FromArgb(originalColor.A, 255 - originalColor.R, 255 - originalColor.G, 255 - originalColor.B);
                        invertedBitmap.SetPixel(x, y, invertedColor);
                    }
                }
                return CloneBitmapIcon(invertedBitmap);
            }
        }

        private static Icon CloneBitmapIcon(Bitmap bitmap)
        {
            IntPtr handle = bitmap.GetHicon();
            try
            {
                using (Icon icon = Icon.FromHandle(handle))
                    return (Icon)icon.Clone();
            }
            finally
            {
                DestroyIcon(handle);
            }
        }

        private void FlashTimer_Tick(object sender, EventArgs e)
        {
            if (shuttingDown)
                return;
            if (++flashStep >= 4)
                flashTimer.Stop();
            UpdateTrayIcon();
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            if (systemEventsSubscribed || DesignMode)
                return;
            SystemEvents.TimeChanged += SystemTimeChanged;
            SystemEvents.PowerModeChanged += SystemPowerModeChanged;
            SystemEvents.UserPreferenceChanged += SystemUserPreferenceChanged;
            systemEventsSubscribed = true;
        }

        protected override void OnHandleDestroyed(EventArgs e)
        {
            UnsubscribeSystemEvents();
            base.OnHandleDestroyed(e);
        }

        private void UnsubscribeSystemEvents()
        {
            if (!systemEventsSubscribed)
                return;
            SystemEvents.TimeChanged -= SystemTimeChanged;
            SystemEvents.PowerModeChanged -= SystemPowerModeChanged;
            SystemEvents.UserPreferenceChanged -= SystemUserPreferenceChanged;
            systemEventsSubscribed = false;
        }

        private void SystemTimeChanged(object sender, EventArgs e)
        {
            AppLog.Log("System", "System time changed");
            QueueSystemRefresh(false);
        }

        private void SystemPowerModeChanged(object sender, PowerModeChangedEventArgs e)
        {
            AppLog.Log("System", "Power mode changed: {0}", e.Mode);
            if (e.Mode == PowerModes.Resume)
                QueueSystemRefresh(true);
        }

        private void SystemUserPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
        {
            AppLog.Log("System", "User preference changed: {0}", e.Category);
            if (e.Category == UserPreferenceCategory.General || e.Category == UserPreferenceCategory.Locale)
                QueueSystemRefresh(false);
        }

        private void QueueSystemRefresh(bool resume)
        {
            if (shuttingDown || !IsHandleCreated)
                return;
            try
            {
                BeginInvoke((MethodInvoker)(() => RecalculateAfterSystemChange(resume)));
            }
            catch (InvalidOperationException) when (shuttingDown || IsDisposed || !IsHandleCreated)
            {
            }
        }

        private void RecalculateAfterSystemChange(bool resume)
        {
            if (shuttingDown)
                return;
            TimeZoneInfo.ClearCachedData();
            reapplyPowerRequest |= resume;
            powerRetryUtc = null;
            powerRetryAttempt = 0;
            RefreshActivity();
        }

        private void MainForm_Disposed(object sender, EventArgs e)
        {
            AppLog.Log("App", "Main form disposed, shutting down");
            shuttingDown = true;
            UnsubscribeSystemEvents();
            if (powerRequestActive)
                SetPowerExecutionState(Continuous);
            colorIcon?.Dispose();
            grayIcon?.Dispose();
            colorPowerIcon?.Dispose();
            grayPowerIcon?.Dispose();
            invertedColorIcon?.Dispose();
            invertedGrayIcon?.Dispose();
            invertedColorPowerIcon?.Dispose();
            invertedGrayPowerIcon?.Dispose();
        }
    }
}
