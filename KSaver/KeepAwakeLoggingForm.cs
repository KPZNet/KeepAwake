using System;
using System.Drawing;
using System.Windows.Forms;

namespace KSaver
{
    /// <summary>
    /// Popup for choosing which event categories are written to the log.
    /// </summary>
    public class KeepAwakeLoggingForm : Form
    {
        private readonly CheckBox EnableLogging;
        private readonly CheckedListBox CategoryList;
        private readonly Button SelectAllCategories;
        private readonly Button SelectNoCategories;
        private readonly Button OKLogging;
        private readonly Button CancelLogging;

        public bool LoggingEnabled { get; private set; }
        public LogCategories SelectedCategories { get; private set; }

        public KeepAwakeLoggingForm(bool loggingEnabled, LogCategories selectedCategories)
        {
            LoggingEnabled = loggingEnabled;
            SelectedCategories = selectedCategories & LogCategories.All;

            Text = "Logging Settings";
            ClientSize = new Size(520, 360);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;

            EnableLogging = new CheckBox
            {
                AutoSize = true,
                Location = new Point(15, 15),
                Text = "Enable logging",
                Checked = loggingEnabled
            };

            Label categoryLabel = new Label
            {
                AutoSize = true,
                Location = new Point(15, 50),
                Text = "Categories to log"
            };

            CategoryList = new CheckedListBox
            {
                CheckOnClick = true,
                HorizontalScrollbar = true,
                IntegralHeight = false,
                Location = new Point(15, 75),
                Size = new Size(490, 175)
            };
            AddCategory(LogCategories.App, "App - startup, shutdown, and active-state changes");
            AddCategory(LogCategories.UI, "UI - configuration and tray actions");
            AddCategory(LogCategories.Timer, "Timer - heartbeat and schedule timer events");
            AddCategory(LogCategories.Input, "Input - synthetic keyboard successes and failures");
            AddCategory(LogCategories.Power, "Power - Windows power request failures and retries");
            AddCategory(LogCategories.System, "System - time, power mode, and Windows preference changes");

            SelectAllCategories = new Button
            {
                Location = new Point(15, 260),
                Size = new Size(95, 30),
                Text = "Select all"
            };
            SelectAllCategories.Click += (sender, e) => SetAllCategories(true);

            SelectNoCategories = new Button
            {
                Location = new Point(120, 260),
                Size = new Size(95, 30),
                Text = "Select none"
            };
            SelectNoCategories.Click += (sender, e) => SetAllCategories(false);

            Label note = new Label
            {
                AutoSize = true,
                Location = new Point(15, 302),
                Text = "Changes are saved when the main configuration is applied."
            };

            OKLogging = new Button
            {
                Location = new Point(320, 320),
                Size = new Size(85, 30),
                Text = "OK"
            };
            OKLogging.Click += OKLogging_Click;

            CancelLogging = new Button
            {
                DialogResult = DialogResult.Cancel,
                Location = new Point(415, 320),
                Size = new Size(85, 30),
                Text = "Cancel"
            };

            AcceptButton = OKLogging;
            CancelButton = CancelLogging;
            Controls.Add(EnableLogging);
            Controls.Add(categoryLabel);
            Controls.Add(CategoryList);
            Controls.Add(SelectAllCategories);
            Controls.Add(SelectNoCategories);
            Controls.Add(note);
            Controls.Add(OKLogging);
            Controls.Add(CancelLogging);
        }

        private void AddCategory(LogCategories category, string description)
        {
            CategoryList.Items.Add(new CategoryItem(category, description),
                (SelectedCategories & category) == category);
        }

        private void SetAllCategories(bool selected)
        {
            for (int i = 0; i < CategoryList.Items.Count; i++)
                CategoryList.SetItemChecked(i, selected);
        }

        private LogCategories ReadSelectedCategories()
        {
            LogCategories categories = LogCategories.None;
            foreach (object item in CategoryList.CheckedItems)
                categories |= ((CategoryItem)item).Category;
            return categories;
        }

        private void OKLogging_Click(object sender, EventArgs e)
        {
            LoggingEnabled = EnableLogging.Checked;
            SelectedCategories = ReadSelectedCategories();
            DialogResult = DialogResult.OK;
            Close();
        }

        private sealed class CategoryItem
        {
            public readonly LogCategories Category;
            private readonly string description;

            public CategoryItem(LogCategories category, string description)
            {
                Category = category;
                this.description = description;
            }

            public override string ToString()
            {
                return description;
            }
        }
    }
}
