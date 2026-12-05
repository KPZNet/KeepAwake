using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Data;
using System.Drawing;
using System.Linq;
using System.Text;
using System.Windows.Forms;

namespace KSaver
{
    public partial class KeepAwakeAbout : Form
    {
        public KeepAwakeAbout()
        {
            InitializeComponent();
            var version = System.Diagnostics.FileVersionInfo.GetVersionInfo(typeof(KeepAwakeAbout).Assembly.Location);
            label3.Text = version.ProductName + " Version " + version.ProductVersion;
            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;
        }

        private void AboutOK_Click(object sender, EventArgs e)
        {
            this.Close();
        }

        private void textBox1_TextChanged(object sender, EventArgs e)
        {

        }

        private void textBox2_TextChanged(object sender, EventArgs e)
        {

        }

        private void linkLabel1_LinkClicked(object sender, LinkLabelLinkClickedEventArgs e)
        {

        }
    }
}
