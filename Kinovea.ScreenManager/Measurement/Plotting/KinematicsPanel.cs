using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using OxyPlot;
using OxyPlot.Annotations;
using OxyPlot.Axes;
using OxyPlot.Series;
using Kinovea.ScreenManager.Languages;
using Kinovea.Services;

namespace Kinovea.ScreenManager
{
    /// <summary>
    /// Panel showing one kinematic time series for a track, with a vertical cursor following the playhead.
    /// 
    /// The data is taken from the kinematics already computed by the selected track, 
    /// and recomputed automatically when the track change, with the Refresh button as a manual fallback.
    /// Only the cursor and the value marker on the curve are updated during playback.
    /// 
    /// Optional statistics: mean line, peak and low markers.
    /// The graph can be exported as an image and the data as CSV, with the helpers shared with the analysis dialogs.
    /// 
    /// Clicking or dragging with the left button in the plot area asks the player to seek to that time,
    /// anywhere within the working zone, even outside the time series range.
    /// </summary>
    public partial class KinematicsPanel : UserControl
    {
        #region Events
        /// <summary>
        /// Raised when the user clicks the close button.
        /// </summary>
        public event EventHandler CloseAsked;

        /// <summary>
        /// Raised when the user clicks or drags in the plot to move the playhead.
        /// The time is a video timestamp within the seek range.
        /// </summary>
        public event EventHandler<TimeEventArgs> SeekAsked;
        #endregion

        #region Properties
        /// <summary>
        /// The trajectory shown in the plot, null if there is none.
        /// </summary>
        public DrawingTrack SelectedTrack
        {
            get { return selectedTrack; }
        }
        #endregion

        #region Members
        // Source of data
        private Metadata metadata;
        private List<DrawingTrack> listedTracks = new List<DrawingTrack>();
        private DrawingTrack selectedTrack;
        private KinematicsChannelDescriptor selectedChannel;
        private long seekStart = -1;
        private long seekEnd = -1;

        // Prepared data for plotting, built from the selected track and channel.
        private KinematicsTimeline timeline;
        private TimeSeriesCollection plottedCollection;
        private Color plottedColor = Color.Empty;

        private long cursorTimestamp = -1;
        private long lastSeekTimestamp = -1;

        // Long lived plot elements.
        private LineAnnotation cursor;
        private PointAnnotation valueMarker;
        private LinearAxis xAxis;

        #region Export menu
        private ContextMenuStrip mnuExport = new ContextMenuStrip();
        private ToolStripMenuItem mnuExportGraph = new ToolStripMenuItem();
        private ToolStripMenuItem mnuExportGraphCopy = new ToolStripMenuItem();
        private ToolStripMenuItem mnuExportGraphSave = new ToolStripMenuItem();
        private ToolStripMenuItem mnuExportData = new ToolStripMenuItem();
        private ToolStripMenuItem mnuExportDataCopy = new ToolStripMenuItem();
        private ToolStripMenuItem mnuExportDataSave = new ToolStripMenuItem();
        #endregion

        private static readonly log4net.ILog log = log4net.LogManager.GetLogger(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);
        #endregion
        
        public KinematicsPanel()
        {
            InitializeComponent();

            BuildExportMenu();

            // Header tool bar
            chkStats.CheckedChanged += (s, e) => RebuildPlot(true);
            btnExport.Click += (s, e) => mnuExport.Show(btnExport, new Point(0, btnExport.Height));
            btnRefresh.Click += (s, e) => ForceUpdateSelectedTrack();
            btnRefit.Click += (s, e) => RefitView();
            btnClose.Click += (s, e) => CloseAsked?.Invoke(this, EventArgs.Empty);

            // Plot
            plotView.Controller = CreatePlotController();

            ReloadCulture();
        }

        public void ReloadCulture()
        {
            toolTips.SetToolTip(chkStats, "Statistics");
            toolTips.SetToolTip(chkDarkMode, "Dark mode");
            toolTips.SetToolTip(btnRefit, ScreenManagerLang.KinematicsPanel_Refit);
            toolTips.SetToolTip(btnRefresh, ScreenManagerLang.KinematicsPanel_Refresh);
            toolTips.SetToolTip(btnClose, ScreenManagerLang.Generic_Close);

            btnExport.Text = ScreenManagerLang.KinematicsPanel_Export;

            mnuExportGraph.Text = ScreenManagerLang.DataAnalysis_ExportGraph;
            mnuExportGraphCopy.Text = ScreenManagerLang.mnuCopyToClipboard;
            mnuExportGraphSave.Text = ScreenManagerLang.DataAnalysis_SaveToFile;
            mnuExportData.Text = ScreenManagerLang.DataAnalysis_ExportData;
            mnuExportDataCopy.Text = ScreenManagerLang.mnuCopyToClipboard;
            mnuExportDataSave.Text = ScreenManagerLang.DataAnalysis_SaveToFile;

            if (metadata == null)
                return;

            // Recreate the channel descriptors with the translated labels,
            // preserving the currently selected channel.
            PopulateKinematicsChannels();

            // Rebuild the plot to update the axis titles, statistics labels,
            // and the hint text if there is no data.
            if (plotView.Model != null)
            {
                RebuildPlot(true);
            }
        }

        /// <summary>
        /// Reset the selected track and invalidate dependent variables.
        /// Does not reset the selected channel.
        /// </summary>
        private void ResetPlotState()
        {
            selectedTrack = null;

            timeline = null;
            plottedCollection = null;
            plottedColor = Color.Empty;

            cursor = null;
            valueMarker = null;
            xAxis = null;

            plotView.Model = null;
        }

        /// <summary>
        /// Forget everything.
        /// </summary>
        public void Clear()
        {
            ResetPlotState();

            metadata = null;
            listedTracks.Clear();
            cmbTracks.Items.Clear();

            selectedChannel = null;
            cmbChannels.Items.Clear();

            seekStart = -1;
            seekEnd = -1;
            lastSeekTimestamp = -1;
            cursorTimestamp = -1;
        }

        #region Update after changes in video/metadata/seek range/track list.

        /// <summary>
        /// Set the metadata and update the list.
        /// </summary>
        public void SetMetadata(Metadata metadata)
        {
            if (this.metadata != metadata)
            {
                // New video: start over.
                // The plot will be rebuilt in UpdateTrackList.
                ResetPlotState();
                selectedChannel = null;
                cmbChannels.Items.Clear();

                seekStart = -1;
                seekEnd = -1;
            }

            // FIXME:
            // The kinematics channel drop down uses the preferred unit from the metadata,
            // so it must be updated even if the metadata instance is still the same.
            // Instead we should have a separate function CalibrationChanged().

            this.metadata = metadata;
            PopulateKinematicsChannels();
            UpdateTrackList();
        }

        /// <summary>
        /// Set the range of timestamps we can seek to in the plot, typically the working zone.
        /// </summary>
        public void SetSeekRange(long start, long end)
        {
            seekStart = start;
            seekEnd = end;
        }

        /// <summary>
        /// Setup the drop-down with the kinematics that can be plotted.
        /// Keep the current selection if available.
        /// This makes use of the preferred unit so should be called after metadata changes.
        /// </summary>
        private void PopulateKinematicsChannels()
        {
            Kinematics memoSelectedChannel = selectedChannel != null ? selectedChannel.Channel : Kinematics.LinearSpeed;
            cmbChannels.Items.Clear();

            KinematicsPlotHelper.PopulateLinearKinematicsChannels(cmbChannels);

            selectedChannel = cmbChannels.Items
                .Cast<KinematicsChannelDescriptor>()
                .FirstOrDefault(s => s.Channel == memoSelectedChannel);

            cmbChannels.SelectedItem = selectedChannel;
        }

        /// <summary>
        /// Rebuild the drop-down from the tracks and choose the one to show.
        /// </summary>
        public void UpdateTrackList()
        {
            Guid preferredTrackId = selectedTrack != null ? selectedTrack.Id : Guid.Empty;
            UpdateTrackList(preferredTrackId);
        }

        /// <summary>
        /// Rebuild the drop-down from the tracks and choose the one to show.
        /// The plot is rebuilt only if the selection or its data changed.
        /// </summary>
        private void UpdateTrackList(Guid preferred)
        {
            // Filter out the stabilization track.
            listedTracks = new List<DrawingTrack>();
            if (metadata != null)
            {
                listedTracks = metadata.Tracks().Where(t => t.Id != metadata.StabilizationTrack).ToList();
            }

            int index = -1;

            // Check if the preferred track is still present.
            if (preferred != Guid.Empty)
            {
                foreach (DrawingTrack track in listedTracks)
                {
                    if (track.Id == preferred)
                    {
                        index = listedTracks.IndexOf(track);
                        break;
                    }
                }
            }
                
            // If not, find the first track with at least two finite values in the selected channel.
            if (index < 0)
            {
                for (int i = 0; i < listedTracks.Count; i++)
                {
                    if (HasEnoughData(listedTracks[i], selectedChannel.Channel))
                    {
                        index = i;
                        break;
                    }
                }
            }

            // If no track is suitable, select the first one if any.
            if (index < 0 && listedTracks.Count > 0)
            {
                index = 0;
            }

            // Build the combo box with the names of the tracks.
            cmbTracks.BeginUpdate();
            cmbTracks.Items.Clear();
            foreach (DrawingTrack track in listedTracks)
            {
                cmbTracks.Items.Add(track.Name ?? "");
            }
            cmbTracks.SelectedIndex = index;
            cmbTracks.EndUpdate();

            DrawingTrack newTrack = index >= 0 ? listedTracks[index] : null;
            bool selectedTrackChanged = newTrack != selectedTrack;
            TimeSeriesCollection newCollection = newTrack != null ? newTrack.TimeSeriesCollection : null;
            bool dataChanged = !ReferenceEquals(plottedCollection, newCollection);

            selectedTrack = newTrack;

            if (selectedTrackChanged || dataChanged)
            {
                bool keepZoom = !selectedTrackChanged;
                RebuildSelectedTimeline(keepZoom);
            }
            else if (plotView.Model == null)
            {
                RebuildPlot(false);
            }
        }

        /// <summary>
        /// The time origin or time scale changed.
        /// </summary>
        public void AfterTimeChanged()
        {
            if (selectedTrack == null || selectedChannel == null)
                return;
            
            RebuildSelectedTimeline(false);
        }
        #endregion

        #region Track and kinematics channel selection
        /// <summary>
        /// Select the passed track in the drop-down and show it.
        /// This is called by the main UI, when using the "Show in kinematics panel" context menu on a track.
        /// </summary>
        public void SelectTrack(DrawingTrack track)
        {
            if (track == null)
                return;

            int index = listedTracks.IndexOf(track);
            if (index < 0)
                return;

            cmbTracks.SelectedIndex = index;

            if (selectedTrack == track)
                return;

            selectedTrack = track;
            bool keepZoom = false;
            RebuildSelectedTimeline(keepZoom);
        }

        /// <summary>
        /// A track was changed outside the panel (name, color, tracking data or tracking status).
        /// Update its name in the drop-down and, if it is the one shown, rebuild the plot only when
        /// its color or data changed, keeping the visible time range.
        /// The kinematics are not recomputed, the track already keeps them up to date.
        /// </summary>
        public void AfterTrackChanged(DrawingTrack track)
        {
            if (metadata == null || track == null)
                return;

            int index = listedTracks.IndexOf(track);
            if (index < 0)
                return;

            string name = track.Name ?? "";
            bool nameChanged = (string)cmbTracks.Items[index] != name;
            if (nameChanged)
            {
                // Update the name of the track in the drop down.
                cmbTracks.Items[index] = name;
            }

            if (track != selectedTrack)
            {
                // The updated track is not the selected one, no need to rebuild the plot.
                // The new data will be used when the user selects it in the drop-down.
                return;
            }

            // When kinematics data are recomputed the track creates a new collection
            // so we can check via reference equality instead of comparing the arrays.
            bool dataChanged = !ReferenceEquals(plottedCollection, track.TimeSeriesCollection);
            bool colorChanged = track.MainColor.ToArgb() != plottedColor.ToArgb();

            if (dataChanged)
            {
                // Reset the zoom to show the whole time series.
                RebuildSelectedTimeline(false);
            }
            else if (plotView.Model == null || nameChanged || colorChanged)
            {
                RebuildPlot(true);
            }
        }

        /// <summary>
        /// The user selected a different track in the drop-down.
        /// </summary>
        private void cmbTracks_SelectionChangeCommitted(object sender, EventArgs e)
        {
            int index = cmbTracks.SelectedIndex;
            if (index < 0 || index >= listedTracks.Count)
                return;

            // Bail out if it's already selected track.
            if (listedTracks[index] == selectedTrack)
                return;

            bool keepZoom = false;
            selectedTrack = listedTracks[index];
            RebuildSelectedTimeline(keepZoom);
            plotView.Focus();
        }

        /// <summary>
        /// The user selected a different kinematics channel in the drop-down.
        /// </summary>
        private void cmbChannel_SelectionChangeCommitted(object sender, EventArgs e)
        {
            if (metadata == null)
                return;

            selectedChannel = cmbChannels.SelectedItem as KinematicsChannelDescriptor;
            if (selectedChannel == null)
                return;

            RebuildSelectedTimeline(false);
            plotView.Focus();
        }

        /// <summary>
        /// Manual refresh in-place requested by the user.
        /// Recompute the kinematics of the selected track and rebuild the plot.
        /// </summary>
        private void ForceUpdateSelectedTrack()
        {
            if (metadata == null || selectedTrack == null || selectedChannel == null)
                return;

            // Force update the data.
            selectedTrack.UpdateKinematics();

            RebuildSelectedTimeline(true);
            plotView.Focus();
        }

        /// <summary>
        /// True if the selected track has enough samples to draw a curve.
        /// </summary>
        private bool HasData()
        {
            return timeline != null && timeline.Count >= 2;
        }

        private static bool HasEnoughData(DrawingTrack track, Kinematics channel)
        {
            TimeSeriesCollection tsc = track.TimeSeriesCollection;
            if (tsc == null || tsc.Length < 2)
                return false;

            double[] values = tsc[channel];
            int count = 0;

            foreach (double value in values)
            {
                if (double.IsNaN(value) || double.IsInfinity(value))
                    continue;

                if (++count >= 2)
                    return true;
            }

            return false;
        }

        /// <summary>
        /// Rebuild the timeline of the currently selected track and channel, and rebuild the plot.
        /// </summary>
        private void RebuildSelectedTimeline(bool keepZoom)
        {
            timeline = BuildTimeline(metadata, selectedTrack, selectedChannel);
            plottedCollection = selectedTrack != null ? selectedTrack.TimeSeriesCollection : null;
            RebuildPlot(keepZoom);
        }

        /// <summary>
        /// Build a time series ready to be plotted.
        /// </summary>
        private KinematicsTimeline BuildTimeline(Metadata metadata, DrawingTrack track, KinematicsChannelDescriptor spec)
        {
            if (metadata == null || track == null || spec == null)
                return KinematicsTimeline.Empty();

            TimeSeriesCollection tsc = track.TimeSeriesCollection;
            if (tsc == null || tsc.Length == 0)
                return KinematicsTimeline.Empty();

            try
            {
                return KinematicsTimeline.Build(
                    tsc.Times,
                    tsc[spec.Channel],
                    metadata.TimeOrigin,
                    metadata.AverageTimeStampsPerSecond,
                    metadata.HighSpeedFactor);
            }
            catch (Exception e)
            {
                log.ErrorFormat("Could not build kinematics timeline for {0}: {1}", track.Name, e.Message);
                return KinematicsTimeline.Empty();
            }
        }

        #endregion

        #region Updates from the player

        /// <summary>
        /// Move the cursor to the passed video timestamp.
        /// Called on the UI thread every time the current frame changes.
        /// The cursor is drawn even outside the range of the time series.
        /// </summary>
        public void UpdateCursor(long timestamp)
        {
            cursorTimestamp = timestamp;
            if (cursor == null || !HasData())
                return;

            double x = timeline.TimestampToSeconds(timestamp);
            if (x == cursor.X)
                return;

            cursor.X = x;
            UpdateValueMarker(plotView.Model, x);
            plotView.InvalidatePlot(false);
        }

        #endregion

        #region Plot interaction
        /// <summary>
        /// Same mouse interactions as the default OxyPlot controller (pan, zoom, Ctrl/Shift tracker),
        /// except plain left click which seeks the video instead of showing the tracker.
        /// Nothing is shown on hover: the value at the playhead is already displayed on the curve.
        /// All keyboard bindings are removed: once the plot has focus, keys like the arrows must only
        /// drive the player (frame stepping) and not pan or zoom the plot at the same time.
        /// </summary>
        private PlotController CreatePlotController()
        {
            PlotController controller = new PlotController();
            UnbindKeyboard(controller);
            controller.UnbindMouseDown(OxyMouseButton.Left);
            controller.BindMouseDown(OxyMouseButton.Left, new DelegatePlotCommand<OxyMouseDownEventArgs>((view, c, args) =>
            {
                if (!IsInPlotArea(view, args.Position))
                    return;

                c.AddMouseManipulator(view, new SeekManipulator(view, this), args);
            }));

            return controller;
        }

        /// <summary>
        /// Remove all keyboard bindings from the controller, 
        /// so that arrow keys and other shortcuts do not pan or zoom the plot.
        /// </summary>
        private static void UnbindKeyboard(PlotController controller)
        {
            // Keys bound by the default OxyPlot 1.0 controller.
            OxyKey[] keys = { OxyKey.Left, OxyKey.Right, OxyKey.Up, OxyKey.Down, OxyKey.Add, OxyKey.Subtract, OxyKey.PageUp, OxyKey.PageDown };
            foreach (OxyKey key in keys)
            {
                controller.UnbindKeyDown(key);
                controller.UnbindKeyDown(key, OxyModifierKeys.Control);
            }

            controller.UnbindKeyDown(OxyKey.A);
            controller.UnbindKeyDown(OxyKey.Home);
            controller.UnbindKeyDown(OxyKey.C, OxyModifierKeys.Control | OxyModifierKeys.Alt);
            controller.UnbindKeyDown(OxyKey.R, OxyModifierKeys.Control | OxyModifierKeys.Alt);
        }

        /// <summary>
        /// Move the marker on the curve to the passed time and show the value there.
        /// The marker is removed from the plot while the time is outside the range of the time series.
        /// </summary>
        private void UpdateValueMarker(PlotModel model, double x)
        {
            if (model == null || valueMarker == null || timeline == null)
                return;

            double value = timeline.ValueAt(x);
            bool shown = model.Annotations.Contains(valueMarker);

            if (double.IsNaN(value))
            {
                if (shown)
                {
                    model.Annotations.Remove(valueMarker);
                }

                return;
            }

            // Show the text above the point, except near the top of the plot where it would be cut.
            Axis yAxis = model.DefaultYAxis;
            double range = yAxis == null ? 0 : yAxis.ActualMaximum - yAxis.ActualMinimum;
            bool nearTop = range > 0 && value > yAxis.ActualMinimum + 0.85 * range;
            valueMarker.TextVerticalAlignment = nearTop ? VerticalAlignment.Top : VerticalAlignment.Bottom;

            valueMarker.X = x;
            valueMarker.Y = value;
            valueMarker.Text = string.Format("{0} {1}", FormatValue(value), GetUnitAbbreviation());
            
            if (!shown)
            {
                model.Annotations.Add(valueMarker);
            }
        }

        private static bool IsInPlotArea(IPlotView view, ScreenPoint p)
        {
            if (view.ActualModel == null)
                return false;

            OxyRect area = view.ActualModel.PlotArea;
            return p.X >= area.Left && p.X <= area.Right && p.Y >= area.Top && p.Y <= area.Bottom;
        }

        /// <summary>
        /// Convert a horizontal screen position in the plot to a video timestamp and ask the player to go there.
        /// The time is only limited to the seek range, so the playhead can go before or after the time series.
        /// </summary>
        private void SeekToScreenX(double x)
        {
            if (xAxis == null || !HasData() || seekStart < 0 || seekEnd < seekStart)
                return;

            long timestamp = timeline.SecondsToTimestamp(xAxis.InverseTransform(x), seekStart, seekEnd);
            if (timestamp < 0 || timestamp == lastSeekTimestamp)
                return;

            lastSeekTimestamp = timestamp;

            // Move the cursor right away for immediate feedback, the player will confirm the actual frame time.
            UpdateCursor(timestamp);
            SeekAsked?.Invoke(this, new TimeEventArgs(timestamp));
        }

        /// <summary>
        /// Seeks on mouse down and keeps seeking while the mouse is dragged, like scrubbing the main timeline.
        /// </summary>
        private class SeekManipulator : MouseManipulator
        {
            private readonly KinematicsPanel owner;

            public SeekManipulator(IPlotView view, KinematicsPanel owner)
                : base(view)
            {
                this.owner = owner;
            }

            public override void Started(OxyMouseEventArgs e)
            {
                base.Started(e);
                owner.lastSeekTimestamp = -1;
                owner.SeekToScreenX(e.Position.X);
                e.Handled = true;
            }

            public override void Delta(OxyMouseEventArgs e)
            {
                base.Delta(e);
                owner.SeekToScreenX(e.Position.X);
                e.Handled = true;
            }
        }
        #endregion

        #region Plot creation and configuration

        /// <summary>
        /// Create a plot with axes, grid, series and annotations.
        /// </summary>
        private PlotModel CreatePlot()
        {
            PlotModel model = new PlotModel();
            model.PlotType = PlotType.XY;

            xAxis = new LinearAxis();
            xAxis.Position = AxisPosition.Bottom;
            xAxis.Title = ScreenManagerLang.DataAnalysis_TimeAxisSeconds;
            xAxis.MajorGridlineStyle = OxyPlot.LineStyle.Solid;
            xAxis.MinorGridlineStyle = OxyPlot.LineStyle.Dot;
            model.Axes.Add(xAxis);

            string unitAbbreviation = GetUnitAbbreviation();

            LinearAxis yAxis = new LinearAxis();
            yAxis.Position = AxisPosition.Left;
            yAxis.Title = unitAbbreviation;
            yAxis.MajorGridlineStyle = OxyPlot.LineStyle.Solid;
            yAxis.MinorGridlineStyle = OxyPlot.LineStyle.Dot;
            yAxis.MinimumPadding = 0.05;
            yAxis.MaximumPadding = 0.1;
            model.Axes.Add(yAxis);

            bool showStats = chkStats.Checked;
            model.Series.Add(CreateSeries(selectedTrack, timeline, unitAbbreviation, showStats));
            if (showStats)
            {
                AddStatistics(model, selectedTrack, timeline);
            }
            
            // Legend
            model.IsLegendVisible = false;
            // model.IsLegendVisible = true;
            // model.LegendPlacement = LegendPlacement.Inside;
            // model.LegendPosition = LegendPosition.TopRight;
            // model.LegendBackground = OxyColor.FromAColor(200, OxyColors.White);
            // model.LegendBorder = OxyColors.Gray;

            cursor = new LineAnnotation();
            cursor.Type = LineAnnotationType.Vertical;
            cursor.Color = OxyColors.Red;
            cursor.LineStyle = OxyPlot.LineStyle.Solid;
            cursor.StrokeThickness = 1.5;
            cursor.X = cursorTimestamp >= 0 ? timeline.TimestampToSeconds(cursorTimestamp) : 0;
            model.Annotations.Add(cursor);

            // The value marker is added to the model by UpdateValueMarker when the cursor is within the time series range.
            valueMarker = new PointAnnotation();
            valueMarker.Shape = MarkerType.Circle;
            valueMarker.Size = 4;
            valueMarker.Fill = ToOxyColor(selectedTrack.MainColor);
            valueMarker.Stroke = OxyColors.White;
            valueMarker.StrokeThickness = 1;
            valueMarker.FontWeight = FontWeights.Bold;
            valueMarker.TextMargin = 4;

            UpdateValueMarker(model, cursor.X);
            ApplyPlotTheme(model, chkDarkMode.Checked);
            return model;
        }

        /// <summary>
        /// Empty plot with a message in the middle, shown when there is no track or no data to draw.
        /// The axes are hidden and fixed so the message stays centered and the plot cannot be panned or zoomed.
        /// </summary>
        private PlotModel CreateHintPlot(string text)
        {
            PlotModel model = new PlotModel();
            model.Axes.Add(CreateHiddenAxis(AxisPosition.Bottom));
            model.Axes.Add(CreateHiddenAxis(AxisPosition.Left));

            TextAnnotation hint = new TextAnnotation();
            hint.Text = text;
            hint.TextPosition = new DataPoint(0.5, 0.5);
            hint.TextHorizontalAlignment = OxyPlot.HorizontalAlignment.Center;
            hint.TextVerticalAlignment = OxyPlot.VerticalAlignment.Middle;
            hint.TextColor = OxyColors.Gray;
            hint.StrokeThickness = 0;
            model.Annotations.Add(hint);

            ApplyPlotTheme(model, chkDarkMode.Checked);
            model.PlotAreaBorderColor = OxyColors.Transparent;
            return model;
        }

        /// <summary>
        /// Create a hidden axis with a fixed range, used for the empty plot.
        /// </summary>
        private static LinearAxis CreateHiddenAxis(AxisPosition position)
        {
            LinearAxis axis = new LinearAxis();
            axis.Position = position;
            axis.Minimum = 0;
            axis.Maximum = 1;
            axis.IsAxisVisible = false;
            axis.IsPanEnabled = false;
            axis.IsZoomEnabled = false;
            return axis;
        }

        private static LineSeries CreateSeries(DrawingTrack track, KinematicsTimeline timeline, string abbreviation, bool statistics)
        {
            LineSeries series = new LineSeries();
            series.Title = track.Name;
            if (statistics && !timeline.IsEmpty)
            {
                series.Title = string.Format("{0}   \u00D8 {1}   max {2}   min {3}",
                    track.Name, FormatValue(timeline.Mean), FormatValue(timeline.Maximum), FormatValue(timeline.Minimum));
            }

            // The tracker shows the track name, not the title with the statistics.
            series.TrackerFormatString = EscapeFormat(track.Name) + "\n{2:0.000} s\n{4:0.00} " + EscapeFormat(abbreviation);
            series.Color = ToOxyColor(track.MainColor);
            series.StrokeThickness = 1.5;
            series.MarkerType = MarkerType.None;
            for (int i = 0; i < timeline.Count; i++)
                series.Points.Add(new DataPoint(timeline.Times[i], timeline.Values[i]));

            return series;
        }

        /// <summary>
        /// Show the whole time range of the time series. 
        /// </summary>
        private void RefitView()
        {
            if (plotView.Model != null)
            {
                plotView.Model.ResetAllAxes();
                plotView.InvalidatePlot(false);
            }

            plotView.Focus();
        }

        /// <summary>
        /// Rebuild the plot from the current data, without recomputing the kinematics.
        /// In case of no usable data the plot only shows a hint and seeking is disabled.
        /// </summary>
        private void RebuildPlot(bool keepZoom)
        {
            double visibleMinimum = double.NaN;
            double visibleMaximum = double.NaN;
            if (keepZoom && xAxis != null)
            {
                visibleMinimum = xAxis.ActualMinimum;
                visibleMaximum = xAxis.ActualMaximum;
            }

            plottedColor = selectedTrack != null ? selectedTrack.MainColor : Color.Empty;

            if (!HasData())
            {
                xAxis = null;
                cursor = null;
                valueMarker = null;
                string hint = selectedTrack == null ? ScreenManagerLang.KinematicsPanel_NoTrajectory : ScreenManagerLang.KinematicsPanel_NoData;
                plotView.Model = CreateHintPlot(hint);
                return;
            }

            PlotModel model = CreatePlot();
            if (!double.IsNaN(visibleMinimum) && !double.IsNaN(visibleMaximum) && visibleMinimum < visibleMaximum)
                xAxis.Zoom(visibleMinimum, visibleMaximum);

            plotView.Model = model;
        }

        /// <summary>
        /// Add markers for extra stats. 
        /// </summary>
        private void AddStatistics(PlotModel model, DrawingTrack track, KinematicsTimeline timeline)
        {
            if (timeline.IsEmpty)
                return;

            OxyColor color = ToOxyColor(track.MainColor);

            LineAnnotation mean = new LineAnnotation();
            mean.Type = LineAnnotationType.Horizontal;
            mean.Y = timeline.Mean;
            mean.Color = color;
            mean.LineStyle = OxyPlot.LineStyle.Dash;
            mean.StrokeThickness = 1;
            mean.Text = FormatValue(timeline.Mean);
            mean.TextColor = color;
            model.Annotations.Add(mean);

            AddExtremumMarker(model, color, MarkerType.Triangle, timeline.MaximumTime, timeline.Maximum, ScreenManagerLang.KinematicsPanel_Max, false);
            AddExtremumMarker(model, color, MarkerType.Square, timeline.MinimumTime, timeline.Minimum, ScreenManagerLang.KinematicsPanel_Min, true);
        }

        private static void AddExtremumMarker(PlotModel model, OxyColor color, MarkerType shape, double x, double y, string label, bool isMinimum)
        {
            PointAnnotation marker = new PointAnnotation();
            marker.X = x;
            marker.Y = y;
            marker.Shape = shape;
            marker.Size = 5;
            marker.Fill = color;
            marker.Stroke = color;
            marker.StrokeThickness = 1.5;
            model.Annotations.Add(marker);

            TextAnnotation text = new TextAnnotation();
            text.Text = label + " " + FormatValue(y);
            text.TextPosition = new DataPoint(x, y);
            text.TextColor = color;
            text.StrokeThickness = 0;
            text.TextHorizontalAlignment = OxyPlot.HorizontalAlignment.Center;
            text.TextVerticalAlignment = isMinimum ? VerticalAlignment.Bottom : VerticalAlignment.Top;
            text.Offset = new ScreenVector(0, isMinimum ? -12 : 12);

            model.Annotations.Add(text);
        }

        private void chkDarkMode_CheckedChanged(object sender, EventArgs e)
        {
            ApplyPlotTheme(plotView.Model, chkDarkMode.Checked);
            plotView.InvalidatePlot(false);
        }

        private void ApplyPlotTheme(PlotModel model, bool dark)
        {
            if (model == null)
                return;

            OxyColor background = dark ? OxyColor.FromRgb(24, 24, 24) : OxyColors.White;
            OxyColor foreground = dark ? OxyColors.White : OxyColors.Black;
            OxyColor majorGrid = dark ? OxyColor.FromRgb(75, 75, 75) : OxyColor.FromRgb(215, 215, 215);
            OxyColor minorGrid = dark ? OxyColor.FromRgb(45, 45, 45) : OxyColor.FromRgb(235, 235, 235);
            
            model.Background = background;
            model.PlotAreaBackground = background;
            model.TextColor = foreground;
            model.PlotAreaBorderColor = foreground;

            foreach (Axis axis in model.Axes)
            {
                axis.TextColor = foreground;
                axis.TicklineColor = foreground;
                axis.AxislineColor = foreground;
                axis.MajorGridlineColor = majorGrid;
                axis.MinorGridlineColor = minorGrid;
            }
        }
        #endregion

        #region Export
        private void BuildExportMenu()
        {
            // Same icons as the matching export and copy menus of the player and the main menu.
            mnuExportGraph.Image = Properties.Resources.picture_save;
            mnuExportGraphCopy.Image = Properties.Resources.clipboard_block;
            mnuExportGraphCopy.Click += (s, e) => CopyGraph();
            mnuExportGraphSave.Image = Properties.Resources.disk;
            mnuExportGraphSave.Click += (s, e) => SaveGraph();
            mnuExportGraph.DropDownItems.AddRange(new ToolStripItem[]
            {
                mnuExportGraphCopy,
                mnuExportGraphSave
            });

            mnuExportData.Image = Properties.Resources.export_spreadsheet;
            mnuExportDataCopy.Image = Properties.Resources.clipboard_block;
            mnuExportDataCopy.Click += (s, e) => CopyData();
            mnuExportDataSave.Image = Properties.Resources.file_csv;
            mnuExportDataSave.Click += (s, e) => SaveData();
            mnuExportData.DropDownItems.AddRange(new ToolStripItem[]
            {
                mnuExportDataCopy,
                mnuExportDataSave
            });

            mnuExport.Items.AddRange(new ToolStripItem[]
            {
                mnuExportGraph,
                mnuExportData
            });
        }

        private void CopyGraph()
        {
            if (plotView.Model == null)
                return;

            new PlotHelper(plotView).CopyGraph(ExportWidth(), ExportHeight());
        }

        private void SaveGraph()
        {
            if (plotView.Model == null)
                return;

            new PlotHelper(plotView).ExportGraph(ExportWidth(), ExportHeight());
        }

        /// <summary>
        /// The image keeps the proportions of the panel, with a minimum size so it stays readable in a document.
        /// </summary>
        private int ExportWidth()
        {
            return Math.Max(plotView.Width, 1000);
        }

        private int ExportHeight()
        {
            double ratio = plotView.Width > 0 ? (double)plotView.Height / plotView.Width : 0.4;
            return Math.Max((int)(ExportWidth() * ratio), 300);
        }

        private void CopyData()
        {
            List<string> csv = GetCSV();
            CSVHelper.CopyToClipboard(csv);
        }

        private void SaveData()
        {
            if (!HasData())
                return;

            SaveFileDialog saveFileDialog = new SaveFileDialog();
            saveFileDialog.Title = ScreenManagerLang.DataAnalysis_ExportData;
            saveFileDialog.Filter = FilesystemHelper.SaveCSVFilter();
            saveFileDialog.FilterIndex = 1;
            saveFileDialog.RestoreDirectory = true;

            if (saveFileDialog.ShowDialog() != DialogResult.OK || string.IsNullOrEmpty(saveFileDialog.FileName))
                return;

            try
            {
                List<string> csv = GetCSV();
                if (csv.Count > 1)
                    File.WriteAllLines(saveFileDialog.FileName, csv);
            }
            catch (IOException e)
            {
                MessageBox.Show(e.Message, "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        /// <summary>
        /// One row per sample: time and value of the selected track, using the decimal separator configured in the preferences.
        /// </summary>
        private List<string> GetCSV()
        {
            List<string> csv = new List<string>();
            if (!HasData())
                return csv;

            NumberFormatInfo nfi = CSVHelper.GetCSVNFI();
            string listSeparator = CSVHelper.GetListSeparator(nfi);

            List<string> headers = new List<string>();
            headers.Add(CSVHelper.WriteCell(ScreenManagerLang.DataAnalysis_TimeAxisSeconds));
            headers.Add(CSVHelper.WriteCell(string.Format("{0} ({1})", selectedTrack.Name, GetUnitAbbreviation())));
            csv.Add(CSVHelper.MakeRow(headers, listSeparator));

            for (int i = 0; i < timeline.Count; i++)
            {
                List<string> cells = new List<string>(2);
                cells.Add(CSVHelper.WriteCell(timeline.Times[i].ToString("0.000", nfi)));
                cells.Add(CSVHelper.WriteCell(timeline.Values[i].ToString("0.000", nfi)));
                csv.Add(CSVHelper.MakeRow(cells, listSeparator));
            }

            return csv;
        }
        #endregion

        #region Helpers

        /// <summary>
        /// Get the abbreviation for the currently selected kinematics channel.
        /// </summary>
        private string GetUnitAbbreviation()
        {
            if (selectedChannel == null)
                return string.Empty;

            return KinematicsPlotHelper.GetUnitAbbreviation(selectedChannel.Channel, metadata);
        }

        private static OxyColor ToOxyColor(Color c)
        {
            return OxyColor.FromArgb(255, c.R, c.G, c.B);
        }

        private static string FormatValue(double value)
        {
            return value.ToString("0.00", CultureInfo.CurrentCulture);
        }

        private static string EscapeFormat(string text)
        {
            return (text ?? "").Replace("{", "{{").Replace("}", "}}");
        }
        #endregion

    }
}
