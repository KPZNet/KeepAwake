using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Data;
using System.Drawing;
using System.Linq;
using System.Text;
using System.Windows.Forms;
using KSaver;

namespace KSaver
{
    /// <summary>
    /// KeepAwakeConfigurationform
    /// </summary>
    public partial class KeepAwakeConfigurationForm : Form
    {
        ushort cfgFireRate = 6;
        ushort cfgAppEnabled = 1;
        ushort cfgPauseAfterOn = 0;
        ushort cfgPauseAfter = 7;

        ushort cfgUseSchedule = 0;
        bool cfgUsePowerManagement;
        bool cfgLoggingEnabled = true;
        LogCategories cfgLoggingCategories = LogCategories.All;
        KeyboardInputMethod cfgInputMethod;
        stSchedule cfgSchedule;

        KeepAwakeMainForm cfgParent;

        /// <summary>
        /// KeepAwakeConfigurationForm Constructor
        /// </summary>
        public KeepAwakeConfigurationForm()
        {
            InitializeComponent();
            MinutesToFire.Minimum = 1;
            MinutesToFire.Maximum = 100;
            HoursToClose.Minimum = 1;
            HoursToClose.Maximum = 100;
            if (components == null)
                components = new Container();
            ToolTip help = new ToolTip(components);
            help.SetToolTip(InputMethod, "Choose the action for each heartbeat. SendInput is recommended; keybd_event is the legacy option; None disables synthetic keyboard input. Changes take effect with Apply or OK.");
            help.SetToolTip(UsePowerManagement, "Keep the system and display awake while active. Follows the schedule and automatic pause, independently of the keyboard input selection. If unchecked and keyboard input is None, no keep-awake action is performed. Changes take effect with Apply or OK.");
            help.SetToolTip(UseSchedule, "Windows include the start and exclude the end. Overnight windows belong to their starting day.");
            help.SetToolTip(PauseAfter, "Applying unchanged pause settings preserves the current deadline. Changing the duration restarts it.");
            help.SetToolTip(EnableLogging, "Write application events to KeepAwake.log in the application folder. Changes take effect with Apply or OK.");
            help.SetToolTip(ConfigureLogging, "Choose which categories of application events are written to the log. Category changes take effect with Apply or OK.");
            Disposed += (sender, e) =>
            {
                if (cfgParent != null)
                    cfgParent.EnabledStateChanged -= ParentEnabledStateChanged;
            };
        }

        /// <summary>
        /// Initialize
        /// </summary>
        private void Initialize()
        {
            MinutesToFire.Value = cfgFireRate;
            HoursToClose.Value = cfgPauseAfter;

            if (cfgAppEnabled == 0)
            {
                AppIsEnabled.Checked = false;
            }
            else
            {
                AppIsEnabled.Checked = true;
            }

            if (cfgPauseAfterOn == 0)
            {
                PauseAfter.Checked = false;
                HoursToClose.Enabled = false;
            }
            else
            {
                PauseAfter.Checked = true;
                HoursToClose.Enabled = true;
            }

            InputMethod.SelectedIndex = (int)cfgInputMethod;
            UsePowerManagement.Checked = cfgUsePowerManagement;
            EnableLogging.Checked = cfgLoggingEnabled;
            UseSchedule.Checked = cfgUseSchedule == 1 ? true : false;
            ScheduleOneOn.Checked = cfgSchedule.UseScheduleOne == 1 ? true : false;
            ScheduleTwoOn.Checked = cfgSchedule.UseScheduleTwo == 1 ? true : false; 
            ScheduleThreeOn.Checked = cfgSchedule.UseScheduleThree == 1 ? true : false; 
            ScheduleFourOn.Checked = cfgSchedule.UseScheduleFour == 1 ? true : false;

            ScheduleOneTo.Value = cfgSchedule.ScheduleOneTo;
            ScheduleOneFrom.Value = cfgSchedule.ScheduleOneFrom;
            ScheduleTwoTo.Value = cfgSchedule.ScheduleTwoTo;
            ScheduleTwoFrom.Value = cfgSchedule.ScheduleTwoFrom;
            ScheduleThreeTo.Value = cfgSchedule.ScheduleThreeTo;
            ScheduleThreeFrom.Value = cfgSchedule.ScheduleThreeFrom;
            ScheduleFourTo.Value = cfgSchedule.ScheduleFourTo;
            ScheduleFourFrom.Value = cfgSchedule.ScheduleFourFrom;

            DayActiveSunday.Checked = cfgSchedule.ActiveSunday == 1 ? true : false;
            DayActiveMonday.Checked = cfgSchedule.ActiveMonday == 1 ? true : false;
            DayActiveTuesday.Checked = cfgSchedule.ActiveTuesday == 1 ? true : false;
            DayActiveWednesday.Checked = cfgSchedule.ActiveWednesday == 1 ? true : false;
            DayActiveThursday.Checked = cfgSchedule.ActiveThursday == 1 ? true : false;
            DayActiveFriday.Checked = cfgSchedule.ActiveFriday == 1 ? true : false;
            DayActiveSaturday.Checked = cfgSchedule.ActiveSaturday == 1 ? true : false;
        }

        /// <summary>
        /// SetValues
        /// </summary>
        public void SetValues(KeepAwakeMainForm rParent, ushort fireRate, ushort pauseAfterOn, ushort pauseAfter, ushort appEnabled, ushort useSchedule, stSchedule schedule, bool powerManagementEnabled, KeyboardInputMethod keyboardMethod, bool loggingEnabled, LogCategories categoriesToLog)
        {
            cfgFireRate = fireRate;
            cfgPauseAfterOn = pauseAfterOn;
            cfgPauseAfter = pauseAfter;
            cfgAppEnabled = appEnabled;
            cfgUseSchedule = useSchedule;
            cfgSchedule = schedule;
            cfgUsePowerManagement = powerManagementEnabled;
            cfgInputMethod = keyboardMethod;
            cfgLoggingEnabled = loggingEnabled;
            cfgLoggingCategories = categoriesToLog & LogCategories.All;
            if (cfgParent != null)
                cfgParent.EnabledStateChanged -= ParentEnabledStateChanged;
            cfgParent = rParent;
            cfgParent.EnabledStateChanged += ParentEnabledStateChanged;

            Initialize();
        }

        /// <summary>
        /// Apply
        /// </summary>
        private bool Apply()
        {
            cfgFireRate = (ushort)MinutesToFire.Value;
            cfgPauseAfter = (ushort)HoursToClose.Value;

            cfgAppEnabled = AppIsEnabled.Checked == true ? (ushort)1 : (ushort)0;
            cfgPauseAfterOn = PauseAfter.Checked == true ? (ushort)1 : (ushort)0;

            cfgUseSchedule = UseSchedule.Checked == true ? (ushort)1 : (ushort)0;
            cfgUsePowerManagement = UsePowerManagement.Checked;
            cfgLoggingEnabled = EnableLogging.Checked;
            cfgInputMethod = (KeyboardInputMethod)InputMethod.SelectedIndex;

            cfgSchedule.UseScheduleOne = ScheduleOneOn.Checked == true ? (ushort)1 : (ushort)0;
            cfgSchedule.UseScheduleTwo = ScheduleTwoOn.Checked == true ? (ushort)1 : (ushort)0;
            cfgSchedule.UseScheduleThree = ScheduleThreeOn.Checked == true ? (ushort)1 : (ushort)0;
            cfgSchedule.UseScheduleFour = ScheduleFourOn.Checked == true ? (ushort)1 : (ushort)0;

            cfgSchedule.ScheduleOneTo = ScheduleOneTo.Value;
            cfgSchedule.ScheduleOneFrom = ScheduleOneFrom.Value;
            cfgSchedule.ScheduleTwoTo = ScheduleTwoTo.Value;
            cfgSchedule.ScheduleTwoFrom = ScheduleTwoFrom.Value;
            cfgSchedule.ScheduleThreeTo = ScheduleThreeTo.Value;
            cfgSchedule.ScheduleThreeFrom = ScheduleThreeFrom.Value;
            cfgSchedule.ScheduleFourTo = ScheduleFourTo.Value;
            cfgSchedule.ScheduleFourFrom = ScheduleFourFrom.Value;

            cfgSchedule.ActiveSunday = DayActiveSunday.Checked == true ? (ushort)1 : (ushort)0;
            cfgSchedule.ActiveMonday = DayActiveMonday.Checked == true ? (ushort)1 : (ushort)0;
            cfgSchedule.ActiveTuesday = DayActiveTuesday.Checked == true ? (ushort)1 : (ushort)0;
            cfgSchedule.ActiveWednesday = DayActiveWednesday.Checked == true ? (ushort)1 : (ushort)0;
            cfgSchedule.ActiveThursday = DayActiveThursday.Checked == true ? (ushort)1 : (ushort)0;
            cfgSchedule.ActiveFriday = DayActiveFriday.Checked == true ? (ushort)1 : (ushort)0;
            cfgSchedule.ActiveSaturday = DayActiveSaturday.Checked == true ? (ushort)1 : (ushort)0;

            try
            {
                cfgParent.UpdateValues(cfgFireRate, cfgAppEnabled, cfgPauseAfterOn, cfgPauseAfter, cfgUseSchedule, cfgSchedule, cfgUsePowerManagement, cfgInputMethod, cfgLoggingEnabled, cfgLoggingCategories);
                return true;
            }
            catch (ArgumentException ex)
            {
                MessageBox.Show(this, ex.Message, "Invalid configuration", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return false;
            }
        }

        /// <summary>
        /// OKConfiguration_Click
        /// </summary>
        private void OKConfig_Click(object sender, EventArgs e)
        {
            AppLog.Log("UI", "Configuration: OK clicked");
            if (Apply())
                this.Close();
        }

        /// <summary>
        /// ApplyConfig_Click
        /// </summary>
        private void ApplyConfig_Click(object sender, EventArgs e)
        {
            AppLog.Log("UI", "Configuration: Apply clicked");
            Apply();
        }

        private void ConfigureLogging_Click(object sender, EventArgs e)
        {
            AppLog.Log("UI", "Configuration: logging categories opened");
            using (KeepAwakeLoggingForm form = new KeepAwakeLoggingForm(EnableLogging.Checked, cfgLoggingCategories))
            {
                if (form.ShowDialog(this) != DialogResult.OK)
                    return;
                cfgLoggingEnabled = form.LoggingEnabled;
                cfgLoggingCategories = form.SelectedCategories;
                EnableLogging.Checked = cfgLoggingEnabled;
                AppLog.Log("UI", "Configuration: logging categories selected ({0})", cfgLoggingCategories);
            }
        }

        /// <summary>
        /// PauseAfter_CheckedChanged
        /// </summary>
        private void PauseAfter_CheckedChanged(object sender, EventArgs e)
        {
            AppLog.Log("UI", "Configuration: PauseAfter toggled to {0}", PauseAfter.Checked);
            if (PauseAfter.Checked == true)
            {
                HoursToClose.Enabled = true;
            }
            else
            {
                HoursToClose.Enabled = false;
            }
        }

        private void ParentEnabledStateChanged(object sender, EventArgs e)
        {
            AppLog.Log("UI", "Configuration: parent enabled state changed to {0}", cfgParent.IsEnabled);
            cfgAppEnabled = cfgParent.IsEnabled ? (ushort)1 : (ushort)0;
            AppIsEnabled.Checked = cfgParent.IsEnabled;
        }

        /// <summary>
        /// CancelConfig_Click
        /// </summary>
        private void CancelConfig_Click(object sender, EventArgs e)
        {
            AppLog.Log("UI", "Configuration: Cancel clicked");
            this.Close();
        }

    }
}
