using System;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace KSaver
{
    /// <summary>
    /// Simple read-only popup for viewing and deleting the application log.
    /// </summary>
    public class KeepAwakeLogFileForm : Form
    {
        private readonly TextBox LogText;
        private readonly Button DeleteLog;
        private readonly Button CloseLog;

        public KeepAwakeLogFileForm()
        {
            Text = "KeepAwake Log";
            ClientSize = new Size(760, 520);
            MinimizeBox = false;
            MaximizeBox = true;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;

            LogText = new TextBox
            {
                Dock = DockStyle.Fill,
                Font = new Font("Consolas", 9f),
                Multiline = true,
                ReadOnly = true,
                ScrollBars = ScrollBars.Both,
                WordWrap = false
            };

            Panel buttonPanel = new Panel
            {
                Dock = DockStyle.Bottom,
                Height = 44
            };

            DeleteLog = new Button
            {
                Size = new Size(95, 30),
                Text = "Delete"
            };
            DeleteLog.Click += DeleteLog_Click;

            CloseLog = new Button
            {
                DialogResult = DialogResult.Cancel,
                Size = new Size(95, 30),
                Text = "Close"
            };

            FlowLayoutPanel buttonFlow = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.RightToLeft,
                Padding = new Padding(0, 7, 12, 0),
                WrapContents = false
            };
            buttonFlow.Controls.Add(CloseLog);
            buttonFlow.Controls.Add(DeleteLog);
            buttonPanel.Controls.Add(buttonFlow);
            Controls.Add(LogText);
            Controls.Add(buttonPanel);
            AcceptButton = CloseLog;
            CancelButton = CloseLog;

            LoadLog();
            Shown += KeepAwakeLogFileForm_Shown;
        }

        private void KeepAwakeLogFileForm_Shown(object sender, EventArgs e)
        {
            LogText.SelectionStart = 0;
            LogText.SelectionLength = 0;
            CloseLog.Focus();
        }

        private void LoadLog()
        {
            try
            {
                LogText.Text = AppLog.ReadAllText();
                if (LogText.Text.Length == 0)
                    LogText.Text = "The log file is empty or does not exist.";
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                LogText.Text = "The log file could not be read: " + ex.Message;
            }
        }

        private void DeleteLog_Click(object sender, EventArgs e)
        {
            DialogResult confirmation = MessageBox.Show(this,
                "Delete the KeepAwake log file?",
                "Delete Log",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Warning,
                MessageBoxDefaultButton.Button2);
            if (confirmation != DialogResult.Yes)
                return;

            try
            {
                AppLog.DeleteLogFile();
                LogText.Clear();
                DeleteLog.Enabled = false;
                MessageBox.Show(this,
                    "The log file was deleted.",
                    "Delete Log",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Information);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                MessageBox.Show(this,
                    "The log file could not be deleted: " + ex.Message,
                    "Delete Log",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Error);
            }
        }
    }
}
