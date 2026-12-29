using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Kinovea.ScreenManager
{
    partial class KinematicsPanel
    {
        /// <summary> 
        /// Required designer variable.
        /// </summary>
        private System.ComponentModel.IContainer components = null;

        /// <summary> 
        /// Clean up any resources being used.
        /// </summary>
        /// <param name="disposing">true if managed resources should be disposed; otherwise, false.</param>
        protected override void Dispose(bool disposing)
        {
            if (disposing && (components != null))
            {
                components.Dispose();
            }
            base.Dispose(disposing);
        }


        #region Component Designer generated code

        /// <summary> 
        /// Required method for Designer support - do not modify 
        /// the contents of this method with the code editor.
        /// </summary>
        private void InitializeComponent()
        {
      this.components = new System.ComponentModel.Container();
      this.cmbTracks = new System.Windows.Forms.ComboBox();
      this.pnlHeader = new System.Windows.Forms.Panel();
      this.chkDarkMode = new System.Windows.Forms.CheckBox();
      this.cmbChannels = new System.Windows.Forms.ComboBox();
      this.chkStats = new System.Windows.Forms.CheckBox();
      this.btnRefit = new System.Windows.Forms.Button();
      this.btnRefresh = new System.Windows.Forms.Button();
      this.btnClose = new System.Windows.Forms.Button();
      this.btnExport = new System.Windows.Forms.Button();
      this.plotView = new OxyPlot.WindowsForms.PlotView();
      this.toolTips = new System.Windows.Forms.ToolTip(this.components);
      this.pnlHeader.SuspendLayout();
      this.SuspendLayout();
      // 
      // cmbTrack
      // 
      this.cmbTracks.DropDownStyle = System.Windows.Forms.ComboBoxStyle.DropDownList;
      this.cmbTracks.FormattingEnabled = true;
      this.cmbTracks.Location = new System.Drawing.Point(21, 2);
      this.cmbTracks.Name = "cmbTrack";
      this.cmbTracks.Size = new System.Drawing.Size(180, 24);
      this.cmbTracks.TabIndex = 0;
      this.cmbTracks.SelectionChangeCommitted += new System.EventHandler(this.cmbTracks_SelectionChangeCommitted);
      // 
      // pnlHeader
      // 
      this.pnlHeader.BackColor = System.Drawing.Color.White;
      this.pnlHeader.Controls.Add(this.chkDarkMode);
      this.pnlHeader.Controls.Add(this.cmbChannels);
      this.pnlHeader.Controls.Add(this.chkStats);
      this.pnlHeader.Controls.Add(this.btnRefit);
      this.pnlHeader.Controls.Add(this.btnRefresh);
      this.pnlHeader.Controls.Add(this.btnClose);
      this.pnlHeader.Controls.Add(this.btnExport);
      this.pnlHeader.Controls.Add(this.cmbTracks);
      this.pnlHeader.Dock = System.Windows.Forms.DockStyle.Top;
      this.pnlHeader.Location = new System.Drawing.Point(0, 0);
      this.pnlHeader.Name = "pnlHeader";
      this.pnlHeader.Padding = new System.Windows.Forms.Padding(4, 3, 4, 3);
      this.pnlHeader.Size = new System.Drawing.Size(783, 28);
      this.pnlHeader.TabIndex = 1;
      // 
      // chkDarkMode
      // 
      this.chkDarkMode.Appearance = System.Windows.Forms.Appearance.Button;
      this.chkDarkMode.FlatAppearance.BorderSize = 0;
      this.chkDarkMode.FlatAppearance.CheckedBackColor = System.Drawing.Color.LightSteelBlue;
      this.chkDarkMode.FlatStyle = System.Windows.Forms.FlatStyle.Flat;
      this.chkDarkMode.Image = global::Kinovea.ScreenManager.Properties.Resources.dark_mode;
      this.chkDarkMode.Location = new System.Drawing.Point(446, 1);
      this.chkDarkMode.Name = "chkDarkMode";
      this.chkDarkMode.Size = new System.Drawing.Size(25, 25);
      this.chkDarkMode.TabIndex = 23;
      this.chkDarkMode.UseVisualStyleBackColor = true;
      this.chkDarkMode.CheckedChanged += new System.EventHandler(this.chkDarkMode_CheckedChanged);
      // 
      // cmbPlotSpec
      // 
      this.cmbChannels.DropDownStyle = System.Windows.Forms.ComboBoxStyle.DropDownList;
      this.cmbChannels.FormattingEnabled = true;
      this.cmbChannels.Location = new System.Drawing.Point(215, 2);
      this.cmbChannels.Name = "cmbPlotSpec";
      this.cmbChannels.Size = new System.Drawing.Size(190, 24);
      this.cmbChannels.TabIndex = 22;
      this.cmbChannels.SelectionChangeCommitted += new System.EventHandler(this.cmbChannel_SelectionChangeCommitted);
      // 
      // chkStats
      // 
      this.chkStats.Appearance = System.Windows.Forms.Appearance.Button;
      this.chkStats.FlatAppearance.BorderSize = 0;
      this.chkStats.FlatAppearance.CheckedBackColor = System.Drawing.Color.LightSteelBlue;
      this.chkStats.FlatStyle = System.Windows.Forms.FlatStyle.Flat;
      this.chkStats.Image = global::Kinovea.ScreenManager.Properties.Resources.bell_curve_16;
      this.chkStats.Location = new System.Drawing.Point(418, 1);
      this.chkStats.Name = "chkStats";
      this.chkStats.Size = new System.Drawing.Size(25, 25);
      this.chkStats.TabIndex = 21;
      this.chkStats.UseVisualStyleBackColor = true;
      // 
      // btnRefit
      // 
      this.btnRefit.BackColor = System.Drawing.Color.Transparent;
      this.btnRefit.BackgroundImage = global::Kinovea.ScreenManager.Properties.Resources.width_16;
      this.btnRefit.BackgroundImageLayout = System.Windows.Forms.ImageLayout.Center;
      this.btnRefit.Cursor = System.Windows.Forms.Cursors.Hand;
      this.btnRefit.FlatAppearance.BorderSize = 0;
      this.btnRefit.FlatAppearance.MouseDownBackColor = System.Drawing.Color.Transparent;
      this.btnRefit.FlatAppearance.MouseOverBackColor = System.Drawing.Color.Transparent;
      this.btnRefit.FlatStyle = System.Windows.Forms.FlatStyle.Flat;
      this.btnRefit.Location = new System.Drawing.Point(475, 3);
      this.btnRefit.Name = "btnRefit";
      this.btnRefit.Size = new System.Drawing.Size(25, 25);
      this.btnRefit.TabIndex = 19;
      this.btnRefit.UseVisualStyleBackColor = false;
      // 
      // btnRefresh
      // 
      this.btnRefresh.BackColor = System.Drawing.Color.Transparent;
      this.btnRefresh.BackgroundImage = global::Kinovea.ScreenManager.Properties.Resources.refresh2_16;
      this.btnRefresh.BackgroundImageLayout = System.Windows.Forms.ImageLayout.Center;
      this.btnRefresh.Cursor = System.Windows.Forms.Cursors.Hand;
      this.btnRefresh.FlatAppearance.BorderSize = 0;
      this.btnRefresh.FlatAppearance.MouseDownBackColor = System.Drawing.Color.Transparent;
      this.btnRefresh.FlatAppearance.MouseOverBackColor = System.Drawing.Color.Transparent;
      this.btnRefresh.FlatStyle = System.Windows.Forms.FlatStyle.Flat;
      this.btnRefresh.Location = new System.Drawing.Point(500, 2);
      this.btnRefresh.Name = "btnRefresh";
      this.btnRefresh.Size = new System.Drawing.Size(25, 25);
      this.btnRefresh.TabIndex = 18;
      this.btnRefresh.UseVisualStyleBackColor = false;
      // 
      // btnClose
      // 
      this.btnClose.Anchor = ((System.Windows.Forms.AnchorStyles)((System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Right)));
      this.btnClose.BackColor = System.Drawing.Color.Transparent;
      this.btnClose.BackgroundImage = global::Kinovea.ScreenManager.Properties.Resources.close2d_16;
      this.btnClose.BackgroundImageLayout = System.Windows.Forms.ImageLayout.Center;
      this.btnClose.Cursor = System.Windows.Forms.Cursors.Hand;
      this.btnClose.FlatAppearance.BorderSize = 0;
      this.btnClose.FlatAppearance.MouseDownBackColor = System.Drawing.Color.Transparent;
      this.btnClose.FlatAppearance.MouseOverBackColor = System.Drawing.Color.Transparent;
      this.btnClose.FlatStyle = System.Windows.Forms.FlatStyle.Flat;
      this.btnClose.Location = new System.Drawing.Point(748, 3);
      this.btnClose.Name = "btnClose";
      this.btnClose.Size = new System.Drawing.Size(25, 25);
      this.btnClose.TabIndex = 17;
      this.btnClose.UseVisualStyleBackColor = false;
      // 
      // btnExport
      // 
      this.btnExport.Location = new System.Drawing.Point(535, 2);
      this.btnExport.Name = "btnExport";
      this.btnExport.Size = new System.Drawing.Size(75, 23);
      this.btnExport.TabIndex = 3;
      this.btnExport.Text = "Export";
      this.btnExport.UseVisualStyleBackColor = true;
      // 
      // plotView
      // 
      this.plotView.BackColor = System.Drawing.Color.White;
      this.plotView.Dock = System.Windows.Forms.DockStyle.Fill;
      this.plotView.Location = new System.Drawing.Point(0, 28);
      this.plotView.Name = "plotView";
      this.plotView.PanCursor = System.Windows.Forms.Cursors.Hand;
      this.plotView.Size = new System.Drawing.Size(783, 170);
      this.plotView.TabIndex = 2;
      this.plotView.Text = "plotView1";
      this.plotView.ZoomHorizontalCursor = System.Windows.Forms.Cursors.SizeWE;
      this.plotView.ZoomRectangleCursor = System.Windows.Forms.Cursors.SizeNWSE;
      this.plotView.ZoomVerticalCursor = System.Windows.Forms.Cursors.SizeNS;
      // 
      // KinematicsPanel
      // 
      this.Controls.Add(this.plotView);
      this.Controls.Add(this.pnlHeader);
      this.Name = "KinematicsPanel";
      this.Size = new System.Drawing.Size(783, 198);
      this.pnlHeader.ResumeLayout(false);
      this.ResumeLayout(false);

        }

        #endregion

        private System.Windows.Forms.ComboBox cmbTracks;
        private System.Windows.Forms.Panel pnlHeader;
        private OxyPlot.WindowsForms.PlotView plotView;
        private System.Windows.Forms.Button btnExport;
        private System.Windows.Forms.Button btnClose;
        private System.Windows.Forms.Button btnRefit;
        private System.Windows.Forms.Button btnRefresh;
        private System.Windows.Forms.ToolTip toolTips;
        private System.Windows.Forms.CheckBox chkStats;
        private System.Windows.Forms.ComboBox cmbChannels;
        private System.Windows.Forms.CheckBox chkDarkMode;
    }
}
