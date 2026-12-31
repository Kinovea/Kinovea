#region License
/*
Copyright © Joan Charmant 2008-2009.
jcharmant@gmail.com

This file is part of Kinovea.

Kinovea is free software: you can redistribute it and/or modify
it under the terms of the GNU General Public License version 2
as published by the Free Software Foundation.

Kinovea is distributed in the hope that it will be useful,
but WITHOUT ANY WARRANTY; without even the implied warranty of
MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
GNU General Public License for more details.

You should have received a copy of the GNU General Public License
along with Kinovea. If not, see http://www.gnu.org/licenses/.

 */
#endregion

#region Using directives
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using System.Linq;
using System.Globalization;
using Kinovea.ScreenManager.Languages;
using Kinovea.ScreenManager.Properties;
using Kinovea.Video;
using Kinovea.Services;
using System.Xml;
using System.Text;
using System.Diagnostics;
using System.Runtime.CompilerServices;
#endregion

namespace Kinovea.ScreenManager
{
    public partial class PlayerScreenUserInterface : KinoveaControl, IDrawingHostView
    {
        #region Enums
        private enum PlayingMode
        {
            Once,
            Loop,
            Bounce
        }
        #endregion

        #region Events
        public event EventHandler OpenVideoAsked;
        public event EventHandler<EventArgs<CaptureFolder>> OpenReplayWatcherAsked;
        public event EventHandler LoadAnnotationsAsked;
        public event EventHandler SaveAnnotationsAsked;
        public event EventHandler SaveAnnotationsAsAsked;
        public event EventHandler SaveDefaultPlayerAnnotationsAsked;
        public event EventHandler SaveDefaultCaptureAnnotationsAsked;
        public event EventHandler UnloadAnnotationsAsked;
        public event EventHandler ReloadDefaultPlayerAnnotationsAsked;
        public event EventHandler LoadDefaultAnnotationsAsked;
        public event EventHandler CloseAsked;
        public event EventHandler StopWatcherAsked;
        public event EventHandler<EventArgs<CaptureFolder>> StartWatcherAsked;
        public event EventHandler ScreenActivated;
        public event EventHandler SpeedChanged;
        public event EventHandler TimeOriginChanged;
        public event EventHandler KVAImported;
        public event EventHandler PlayStarted;
        public event EventHandler PauseAsked;
        public event EventHandler ResetAsked;
        public event EventHandler FilterExited;
        public event EventHandler Loaded;
        public event EventHandler<EventArgs<bool>> SelectionChanged;
        public event EventHandler<EventArgs<Bitmap>> ImageChanged;
        public event EventHandler<KeyframeAddEventArgs> KeyframeAdding;
        public event EventHandler<KeyframeEventArgs> KeyframeDeleting;
        public event EventHandler<DrawingEventArgs> DrawingAdding;
        public event EventHandler<DrawingEventArgs> DrawingDeleting;
        public event EventHandler<MultiDrawingItemEventArgs> MultiDrawingItemAdding;
        public event EventHandler<MultiDrawingItemEventArgs> MultiDrawingItemDeleting;
        public event EventHandler<TrackableDrawingEventArgs> TrackableDrawingAdded;
        public event EventHandler<EventArgs<HotkeyCommand>> DualCommandReceived;
        
        public event EventHandler ExportImageAsked;
        public event EventHandler ExportImageSequenceAsked;
        public event EventHandler ExportVideoAsked;
        public event EventHandler ExportVideoWithPausesAsked;
        public event EventHandler ExportVideoSlideshowAsked;
        #endregion

        #region Commands encapsulating domain logic implemented in the presenter.
        public ToggleCommand ToggleTrackingCommand { get; set; }
        #endregion

        #region Properties
        public bool IsCurrentlyPlaying
        {
            get { return isCurrentlyPlaying; }
        }
        public bool IsLoading 
        { 
            get { return isLoading; }
        }

        public bool ImageFill
        {
            get { return m_fill; }
        }

        /// <summary>
        /// Returns the interval between frames in milliseconds, taking slow motion slider into account.
        /// This is suitable for a playback loop timer or metadata in saved file.
        /// </summary>
        public double PlaybackFrameInterval
        {
            get
            {
                return timeMapper.GetRealFrameInterval(sldrSpeed.Value);
            }
        }

        /// <summary>
        /// Returns the speed factor over real time (scene time).
        /// </summary>
        public double SpeedFactorReal
        {
            get
            {
                return timeMapper.GetSpeedFactorReal(sldrSpeed.Value);
            }
            set
            {
                // This happens in the context of synching
                sldrSpeed.Update(timeMapper.GetInputFromSpeedFactorReal(value));

                // Reset timer with new value.
                if (isCurrentlyPlaying)
                {
                    StopMultimediaTimer();
                    StartMultimediaTimer(currentTimestamp);
                }

                UpdateSpeedLabel();
            }
        }

        /// <summary>
        /// Returns the speed factor with regards to the 
        /// original video file frame rate.
        /// Normally this should be very rarely used, as the nominal speed
        /// is considered arbitrary.
        /// </summary>
        public double SpeedFactorNominal
        {
            get { return timeMapper.GetSpeedFactorNominal(sldrSpeed.Value); }
        }

        public ScreenDescriptorPlayback ScreenDescriptor
        {
            get { return screenDescriptor; }
            set 
            {
                screenDescriptor = value; 
                infobar.ScreenDescriptor = value;

                m_bKeyframePanelCollapsedManual = screenDescriptor.KeyframePanelForceCollapsed;
                splitViewport_Properties.SplitterDistance = (int)(splitViewport_Properties.Width * screenDescriptor.SidePanelSplitterRatio);
                isSidePanelVisible = screenDescriptor.SidePanelVisible;
                splitViewport_Properties.Panel2Collapsed = !isSidePanelVisible;
            }
        }

        public long CurrentTimestamp
        {
            get { return currentTimestamp; }
        }

        public Bitmap CurrentImage 
        {
            get { return m_FrameServer?.CurrentImage; }
        }
        
        public bool Shared
        {
            get { return isShared; }
            set
            {
                if (value == isShared)
                    return;

                isShared = value;
                UpdateWorkingZone(CacheLoadMode.Keep);

                if (!Shared)
                {
                    Synched = false;
                }
            }
        }


        #region Synchronization support
        public bool Synched
        {
            //get { return m_bSynched; }
            set
            {
                if (value == isSynchronized)
                    return;

                isSynchronized = value;

                if (!isSynchronized)
                {
                    // We do not reset the time origin.
                    trkFrame.UpdateMetadata(m_FrameServer.Metadata);
                    UpdateCurrentPositionLabels(currentTimestamp);

                    m_bSyncMerge = false;
                    if (m_SyncMergeImage != null)
                        m_SyncMergeImage.Dispose();
                }

                // If we are a replay watcher then consider we are in dual replay context.
                // This is used to ignore the auto-play and wait until the dual player triggers it.
                // If we are no longer synched, disable this to start honoring the auto-play flag again.
                if (screenDescriptor != null && screenDescriptor.IsReplayWatcher)
                {
                    screenDescriptor.IsDualReplay = isSynchronized;
                }
            }
        }

        /// <summary>
        /// Returns the current frame time relative to selection start.
        /// The value is a physical time in microseconds, taking high speed factor into account.
        /// </summary>
        public long LocalTime
        {
            get
            {
                return m_FrameServer.TimestampToRealtime(currentTimestamp - workingZone.Start);
            }
        }

        /// <summary>
        /// Returns the timestamp of the last frame in microseconds.
        /// Takes high speed factor into account.
        /// </summary>
        public long LocalLastTime
        {
            get
            {
                return m_FrameServer.TimestampToRealtime(workingZone.End - workingZone.Start);
            }
        }

        /// <summary>
        /// Returns the average duration of one frame in microseconds.
        /// Takes high speed factor into account.
        /// </summary>
        public long LocalFrameTime
        {
            get
            {
                return m_FrameServer.TimestampToRealtime((long)Math.Round(m_FrameServer.VideoReader.Info.AverageTimeStampsPerFrame));
            }

        }

        /// <summary>
        /// Returns the time origin relative to selection start.
        /// The value is a physical time in microseconds, taking high speed factor into account.
        /// </summary>
        public long LocalTimeOriginPhysical
        {
            get
            {
                return m_FrameServer.TimestampToRealtime(m_FrameServer.Metadata.TimeOrigin - workingZone.Start);
            }
        }

        /// <summary>
        /// Gets or sets whether we should draw the other screen image on top of this one.
        /// </summary>
        public bool SyncMerge
        {
            get { return m_bSyncMerge; }
            set
            {
                m_bSyncMerge = value;

                m_FrameServer.ImageTransform.AllowOutOfScreen = m_bSyncMerge;

                if (!m_bSyncMerge && m_SyncMergeImage != null)
                {
                    m_SyncMergeImage.Dispose();
                }

                DoInvalidate();
            }
        }
        
        public bool DualSaveInProgress
        {
            set { dualSaveInProgress = value; }
        }
        #endregion

        #endregion

        #region Members
        private FrameServerPlayer m_FrameServer;
        private bool isLoading; // true between the first frame request and first idle.
        private bool isConstructed; // false after the first idle.

        // Player state
        private bool isBusyRendering;
        private object lockBusyRendering = new object(); // Guard isBusyRendering between the playback thread and UI thread.
        private bool interactiveFrameTracker = true;
        private bool saveInProgress;

        // Player state requests sent to the reader.
        private PlayerState activePlayerState = PlayerState.MakeInvalid(); // Player state sent to the reader.
        private PlayerState pendingPlayerState = null;             // Player state that couldn't be sent to the reader.
        private bool isTimestampRequestInFlight = false;
        private int nextPlayerStateId = 0;
        private double monitorRefreshRate = 60;
        private uint multimediaTimerID;
        private bool isCurrentlyPlaying;
        private int renderingDrops;
        private NativeMethods.TimerCallback timerCallback;

        // Speed mapping.
        // Time mapper links the speed slider, the nominal video file frame rate and
        // the capture frame rate.
        // The capture frame rate is in Metadata.HighSpeedFactor.
        // The value we show on the speed slider is the final ratio to real time.
        private TimeMapper timeMapper = new TimeMapper();
        private float timeGrabSpeed = 25.0f / 500.0f;       // In frames per pixel.
        private TimecodeFormat timecodeFormat = TimecodeFormat.ClassicTime;

        // Synchronisation
        private bool isShared;          // There is another screen.
        private bool isSynchronized;    // There is another player.
        private bool m_bSyncMerge;
        private Bitmap m_SyncMergeImage;
        private ColorMatrix m_SyncMergeMatrix = new ColorMatrix();
        private ImageAttributes m_SyncMergeImgAttr = new ImageAttributes();
        private float m_SyncAlpha = 0.5f;
        private bool dualSaveInProgress;
        
        // Image
        private ViewportManipulator m_viewportManipulator = new ViewportManipulator();
        private ZoomHelper zoomHelper = new ZoomHelper();
        private Control viewport; // Control where we draw the frame and drawings.
        private Rectangle displayRectangle; // Where we draw the frame and drawings, in viewport coordinates.
        private bool m_fill;
        private double m_lastUserStretch = 1.0f;
        private bool m_bShowImageBorder;
        private bool m_bManualSqueeze = true; // If it's allowed to manually reduce the rendering surface under the aspect ratio size.
        private static readonly Pen m_PenImageBorder = Pens.SteelBlue;
        private static readonly Size m_MinimalSize = new Size(160, 120);
        private bool allowPreScaling = true;

        // Current working zone and position.
        // Everything in media timestamps.
        // trkSelection.minimum and maximum are also in absolute timestamps.
        private VideoSection workingZone = VideoSection.MakeDefault();
        private long currentTimestamp;      // timestamp of the active frame or timestamp of the target frame we want to display.
        private long firstTimestamp;        // Resolved timestamp of the first frame. Might not be 0 and might not equal Info.FirstTimestamp.
        private bool selectionIsLocked;
        private long memoTimestamp;          // Used during export to backup/restore the active frame timestamp.

        // Keyframes, Drawings, etc.
        private string recoveredKVAPath;    // KVA recovered after a crash.
        private bool workingZoneInitializedFromKVA; 
        private List<KeyframeBox> keyframeBoxes = new List<KeyframeBox>();
        private int m_iActiveKeyFrameIndex = -1;	// The index of the keyframe we are on, or -1 if not a KF.
        private AbstractDrawingTool m_ActiveTool;
        private readonly PlanePlacement planePlacement = new PlanePlacement();
        private DrawingToolPointer m_PointerTool;
        private bool m_bKeyframePanelCollapsed = true;
        private bool m_bKeyframePanelCollapsedManual = false;
        private bool m_bTextEdit;
        private PointF m_DescaledMouse;    // The current mouse point expressed in the original image size coordinates.
        private bool showDrawings = true;
        private bool drawOnPlay = true;
        private bool defaultFadingEnabled = true;
        private bool enablePixelFiltering = true;

        // Others
        private ScreenDescriptorPlayback screenDescriptor;
        private bool videoFilterIsActive;
        private System.Windows.Forms.Timer selectionTimer = new System.Windows.Forms.Timer();
        private System.Windows.Forms.Timer cacheSnapshotTimer = new System.Windows.Forms.Timer();
        private MessageToaster m_MessageToaster;
        private float jumpByTimeAcc;
        private TimelineJumpUnit jumpByTimeLastUnit = TimelineJumpUnit.Second;
        
        private ScreenPointerManager cursorManager = new ScreenPointerManager();

        #region Context Menus
        private ContextMenuStrip popMenu = new ContextMenuStrip();
        private ToolStripMenuItem mnuTimeOrigin = new ToolStripMenuItem();
        private ToolStripMenuItem mnuDirectTrack = new ToolStripMenuItem();
        private ToolStripMenuItem mnuBackground = new ToolStripMenuItem();
        private ToolStripMenuItem mnuCopyPic = new ToolStripMenuItem();
        private ToolStripMenuItem mnuCopyTime = new ToolStripMenuItem();
        private ToolStripMenuItem mnuPastePic = new ToolStripMenuItem();
        private ToolStripMenuItem mnuPasteDrawing = new ToolStripMenuItem();
        private ToolStripMenuItem mnuOpenVideo = new ToolStripMenuItem();
        private ToolStripMenuItem mnuOpenReplayWatcher = new ToolStripMenuItem();
        private ToolStripMenuItem mnuOpenReplayWatcherFolder = new ToolStripMenuItem();
        private ToolStripMenuItem mnuLoadAnnotations = new ToolStripMenuItem();
        private ToolStripMenuItem mnuSaveAnnotations = new ToolStripMenuItem();
        private ToolStripMenuItem mnuSaveAnnotationsAs = new ToolStripMenuItem();
        private ToolStripMenuItem mnuSaveDefaultPlayerAnnotations = new ToolStripMenuItem();
        private ToolStripMenuItem mnuSaveDefaultCaptureAnnotations = new ToolStripMenuItem();
        private ToolStripMenuItem mnuUnloadAnnotations = new ToolStripMenuItem();
        private ToolStripMenuItem mnuReloadDefaultPlayerAnnotations = new ToolStripMenuItem();
        private ToolStripMenuItem mnuExportVideo = new ToolStripMenuItem();
        private ToolStripMenuItem mnuExportImage = new ToolStripMenuItem();
        private ToolStripMenuItem mnuCloseScreen = new ToolStripMenuItem();
        private ToolStripMenuItem mnuExitFilter = new ToolStripMenuItem();

        private ContextMenuStrip popMenuDrawings = new ContextMenuStrip();
        private ToolStripMenuItem mnuDrawingTitle = new ToolStripMenuItem();
        private ToolStripMenuItem mnuConfigureDrawing = new ToolStripMenuItem();
        private ToolStripMenuItem mnuVisibility = new ToolStripMenuItem();
        private ToolStripMenuItem mnuVisibilityAlways = new ToolStripMenuItem();
        private ToolStripMenuItem mnuVisibilityDefault = new ToolStripMenuItem();
        private ToolStripMenuItem mnuVisibilityCustom = new ToolStripMenuItem();
        private ToolStripMenuItem mnuVisibilityConfigure = new ToolStripMenuItem();
        private ToolStripMenuItem mnuGotoKeyframe = new ToolStripMenuItem();
        private ToolStripMenuItem mnuDrawingTracking = new ToolStripMenuItem();
        private ToolStripMenuItem mnuDrawingTrackingStart = new ToolStripMenuItem();
        private ToolStripMenuItem mnuDrawingTrackingStop = new ToolStripMenuItem();
        private ToolStripMenuItem mnuDrawingTrackingTrimTracks = new ToolStripMenuItem();
        private ToolStripMenuItem mnuDrawingTrackingDeleteTracks = new ToolStripMenuItem();
        private ToolStripSeparator mnuSepDrawing = new ToolStripSeparator();
        private ToolStripSeparator mnuSepDrawing2 = new ToolStripSeparator();
        private ToolStripSeparator mnuSepDrawing3 = new ToolStripSeparator();
        private ToolStripMenuItem mnuCutDrawing = new ToolStripMenuItem();
        private ToolStripMenuItem mnuCopyDrawing = new ToolStripMenuItem();
        private ToolStripMenuItem mnuDeleteDrawing = new ToolStripMenuItem();

        private ContextMenuStrip popMenuTrack = new ContextMenuStrip();
        private ToolStripMenuItem mnuConfigureTrajectory = new ToolStripMenuItem();
        private ToolStripMenuItem mnuDeleteTrajectory = new ToolStripMenuItem();
        private ToolStripMenuItem mnuShowKinematicsPanel = new ToolStripMenuItem();

        // Kinematics panel below the video.
        private KinematicsPanel kinematicsPanel;
        private Splitter kinematicsSplitter;

        private ContextMenuStrip popMenuMagnifier = new ContextMenuStrip();
        private ToolStripMenuItem mnuMagnifierFreeze = new ToolStripMenuItem();
        private ToolStripMenuItem mnuMagnifierTrack = new ToolStripMenuItem();
        private ToolStripMenuItem mnuMagnifierDirect = new ToolStripMenuItem();
        private ToolStripMenuItem mnuMagnifierQuit = new ToolStripMenuItem();

        private ContextMenuStrip popMenuFilter = new ContextMenuStrip();
        #endregion

        private ToolStripButton btnAddKeyFrame;
        private ToolStripButton btnToggleSidePanel;
        private ToolStripButton btnToggleKinematicsPanel;
        private InfobarPlayer infobar = new InfobarPlayer();
        private bool isSidePanelVisible;
        private SidePanelKeyframes sidePanelKeyframes = new SidePanelKeyframes();
        private SidePanelDrawing sidePanelDrawing = new SidePanelDrawing();
        private SidePanelTracking sidePanelTracking;

        // Instrumentation
        private Stopwatch stopwatchLoad = new Stopwatch();
        private DropWatcher dropWatcher = new DropWatcher(); // Monitors the times we get in the timer tick and we are still busy rendering.
        private TimeWatcher timeWatcher = new TimeWatcher(); // Monitors some milestones during rendering.
        private LoopWatcher loopWatcher = new LoopWatcher(); // Monitors the rendering loop duration.
        private static readonly log4net.ILog log = log4net.LogManager.GetLogger(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);
        #endregion

        #region Constructor
        public PlayerScreenUserInterface(FrameServerPlayer frameServer, DrawingToolbarPresenter drawingToolbarPresenter)
        {
            log.Debug("Constructing the PlayerScreen user interface.");

            stopwatchLoad.Restart();

            m_FrameServer = frameServer;

            m_FrameServer.Metadata = new Metadata(m_FrameServer.HistoryStack, m_FrameServer.TimeStampsToTimecode);
            m_FrameServer.Metadata.KVAImported += (s, e) => AfterKVAImported();
            m_FrameServer.Metadata.KeyframeAdded += (s, e) => AfterKeyframeAdded(e.KeyframeId);
            m_FrameServer.Metadata.KeyframeModified += (s, e) => AfterKeyframeModified(e.KeyframeId);
            m_FrameServer.Metadata.KeyframeDeleted += (s, e) => AfterKeyframeDeleted();
            m_FrameServer.Metadata.DrawingAdded += (s, e) => AfterDrawingAdded(e.Drawing);
            m_FrameServer.Metadata.DrawingModified += (s, e) => AfterDrawingModified(e.Drawing);
            m_FrameServer.Metadata.DrawingDeleted += (s, e) => AfterDrawingDeleted();
            m_FrameServer.Metadata.MultiDrawingItemAdded += (s, e) => AfterMultiDrawingItemAdded();
            m_FrameServer.Metadata.MultiDrawingItemDeleted += (s, e) => AfterMultiDrawingItemDeleted();
            m_FrameServer.Metadata.VideoFilterModified += (s, e) => AfterVideoFilterModified();

            InitializeComponent();
            InitializeInfobar();
            InitializePropertiesPanel();
            InitializeDrawingTools(drawingToolbarPresenter);
            BuildContextMenus();
            BuildExportButtons();
            InitializeKinematicsPanel();
            AfterSyncAlphaChange();
            allowPreScaling = PreferencesManager.PlayerPreferences.EnablePreviewScaling;

            viewport = pbSurfaceScreen;

            m_MessageToaster = new MessageToaster(viewport);

            // Drag & drop between keyframe list and bottom panel.
            trkFrame.KeyframeDropped += trkFrame_KeyframeDropped;
            panelVideoControls.AllowDrop = true;
            panelVideoControls.DragOver += PanelVideoControls_DragOver;
            panelVideoControls.DragDrop += PanelVideoControls_DragDrop;

            // Most members and controls should be initialized with the right value.
            // So we don't need to do an extra ResetData here.

            // Controls that renders differently between run time and design time.
            this.Dock = DockStyle.Fill;
            ShowHideRenderingSurface(false);
            SetupPrimarySelectionPanel();
            pnlThumbnails2.Controls.Clear();
            keyframeBoxes.Clear();
            CollapseKeyframePanel(true);

            timerCallback = MultimediaTimer_Tick;
            selectionTimer.Interval = 10000;
            selectionTimer.Tick += SelectionTimer_OnTick;
            cacheSnapshotTimer.Interval = 100;
            cacheSnapshotTimer.Tick += CacheSnapshotTimer_OnTick;

            // The slider value range is arbitrary [0..1000].
            // The speed factor range corresponds to the factor wrt nominal video playback speed.
            // The time mapper takes values in this range of factors and returns slider values, or vice versa.
            // It uses a piecewise function, mapping [0.0, 1.0] to [0, 500] and [1.0, 10.0] to [500, 1000].
            timeMapper.Initialize(1000, 500, 10.0);
            sldrSpeed.Initialize(0, 1000, 500, timeMapper);

            monitorRefreshRate = UIHelper.GetMonitorFramerate(this.Handle);

            EnableDisableActions(false);

            this.Hotkeys = HotkeySettingsManager.ActiveBindings.GetCommandBindings("PlayerScreen");
        }
        #endregion

        #region Public Methods
        public void ResetToEmptyState() 
        {
            // Called when we load a new video over an already loaded screen.
            // also recalled if the video loaded but the first frame cannot be displayed.
            log.Debug("Reset screen to empty state.");
            stopwatchLoad.Restart();

            // For replay observers we can still keep some state we would like to maintain between loads.
            // The mechanism for this is to backup the data in the screen descriptor before unloading.
            // It will be restored in PostLoadProcess.

            // 1. Reset all data.
            m_FrameServer.VideoReader.RequestFulfilled -= VideoReader_RequestFulfilled;
            m_FrameServer.Unload();
            isLoading = false;
            recoveredKVAPath = null;

            ResetInternalData();
            videoFilterIsActive = false;
            btnExitFilter.Visible = false;

            // 2. Reset interface.
            UpdateTimeLabels();
            ShowHideRenderingSurface(false);
            SetupPrimarySelectionPanel();
            ClearKeyframeBoxes();
            sidePanelKeyframes.Clear();
            sidePanelDrawing.ClearMetadata();
            sidePanelTracking.ClearMetadata();
            CollapseKeyframePanel(true);
            UpdateFramesMarkers();
            EnableDisableAllPlayingControls(true);
            EnableDisableDrawingTools(true);
            EnableDisableExportButtons(true);
            buttonPlay.Image = Resources.flatplay;
            sldrSpeed.Enabled = false;
            UpdateShowCacheInTimeline();
            allowPreScaling = PreferencesManager.PlayerPreferences.EnablePreviewScaling;

            HideKinematicsPanel();

            screenDescriptor = null;
            infobar.ScreenDescriptor = null;
            
            infobar.Visible = false;
            ResetAsked?.Invoke(this, EventArgs.Empty);
            
            log.DebugFormat("Screen reset to empty state: {0} ms.", stopwatchLoad.ElapsedMilliseconds);
            stopwatchLoad.Restart();
        }
        private void ClearKeyframeBoxes()
        {
            for (int i = keyframeBoxes.Count - 1; i >= 0; i--)
            {
                KeyframeBox box = keyframeBoxes[i];

                box.Selected -= KeyframeControl_Selected;
                box.ShowCommentsAsked -= KeyframeControl_ShowCommentsAsked;
                box.MoveToCurrentTimeAsked -= KeyframeControl_MoveToCurrentTimeAsked;
                box.DeleteAsked -= KeyframeControl_DeleteAsked;

                keyframeBoxes.Remove(box);
                pnlThumbnails2.Controls.Remove(box);

                box.Dispose();
            }
        }
        public void EnableDisableActions(bool enable)
        {
            // Called back after a load error.
            // Prevent any actions.
            if (!enable)
                DisablePlayAndDraw();

            EnableDisableDrawingTools(enable);
            EnableDisableExportButtons(enable);

            if (enable && m_FrameServer.Loaded && m_FrameServer.VideoReader.IsSingleFrame)
                EnableDisableAllPlayingControls(false);
            else
                EnableDisableAllPlayingControls(enable);
        }
        public int PostLoadProcess()
        {
            //---------------------------------------------------------------------------
            // Read the first frame and configure the UI.
            // Called from CommandLoadMovie when VideoFile.Load() is successful.
            //---------------------------------------------------------------------------
            log.DebugFormat("Video file loaded: {0} ms --------------------", stopwatchLoad.ElapsedMilliseconds);
            stopwatchLoad.Restart();
            isLoading = true;

            //-----------------------------
            // Read/decode the first frame.
            //-----------------------------
            m_FrameServer.VideoReader.RequestFulfilled += VideoReader_RequestFulfilled;
            PresentFrame(m_FrameServer.VideoReader.Info.FirstTimeStamp);

            // Bail out on any error.
            if (m_FrameServer.VideoReader.Current == null)
            {
                m_FrameServer.Unload();
                log.Error("First frame couldn't be loaded - aborting");
                return -1;
            }
            else if (currentTimestamp < 0)
            {
                // First frame loaded but inconsistency. (Seen with some AVCHD)
                m_FrameServer.Unload();
                log.Error(String.Format("First frame loaded but negative timestamp ({0}) - aborting", currentTimestamp));
                return -2;
            }

            //---------------------------------------------------------------------------------------
            // First frame is now loaded.
            //
            // We will now update the internal data of the screen ui and
            // set up the various child controls (like the timelines).
            // Call order matters.
            // Some bugs come from variations between what the file infos advertised and the reality.
            // We fix what we can with the help of data read from the first frame or
            // from the analysis mode switch if successful.
            //---------------------------------------------------------------------------------------
            //DoInvalidate();
            log.DebugFormat("First frame loaded: [{0}]. {1} ms.", currentTimestamp, stopwatchLoad.ElapsedMilliseconds);
            
            UpdatePositionUI();
            UpdateShowCacheInTimeline();

            firstTimestamp = currentTimestamp;
            workingZone = new VideoSection(firstTimestamp, m_FrameServer.VideoReader.WorkingZone.End);
            UpdateKinematicsPanelSeekRange();
            if (!m_FrameServer.VideoReader.CanChangeWorkingZone)
            {
                EnableDisableWorkingZoneControls(false);
            }

            // Update the control.
            // FIXME - already done in ImportSelectionToMemory ?
            SetupPrimarySelectionPanel();

            // Other various infos.
            m_FrameServer.SetupMetadata(true);
            m_FrameServer.Metadata.VideoPath = m_FrameServer.VideoReader.FilePath;
            m_FrameServer.Metadata.InitTime(workingZone.Start, workingZone.End, workingZone.Start);
            m_PointerTool.SetImageSize(m_FrameServer.VideoReader.Geometry.ReferenceSize);
            m_viewportManipulator.Initialize(m_FrameServer);

            FileInfo fileInfo = new FileInfo(m_FrameServer.VideoReader.FilePath);
            if (fileInfo.Exists)
            {
                m_FrameServer.Metadata.VideoByteLength = fileInfo.Length;
            }

            sidePanelKeyframes.OrganizeContent(m_FrameServer.Metadata);
            sidePanelDrawing.SetMetadata(m_FrameServer.Metadata);
            sidePanelTracking.SetMetadata(m_FrameServer.Metadata);

            // Screen position and size.
            m_FrameServer.ImageTransform.SetReferenceSize(m_FrameServer.VideoReader.Geometry.ReferenceSize);
            m_FrameServer.ImageTransform.ResetZoom();
            zoomHelper.Value = 1.0f;
            m_PointerTool.SetZoomLocation(new Point(-1, -1));
            OnPoke();

            // Check for launch description and startup kva.
            // This is also how we can backup and restore stuff between loads in the same screen.
            if (screenDescriptor != null)
            {
                // Starting the filesystem watcher for .IsReplayWatcher is done in PlayerScreen.
                // Starting the video for .Play is done later at first Idle.
                if (screenDescriptor.Id != Guid.Empty)
                {
                    recoveredKVAPath = m_FrameServer.Metadata.Recover(screenDescriptor.Id);
                }

                if (screenDescriptor.Stretch)
                {
                    m_fill = true;
                    ResizeFinished();
                }
            }

            double speedFactorNominal = 1.0;
            if (screenDescriptor != null)
            {
                speedFactorNominal = screenDescriptor.SpeedFactorNominal;
            }

            UpdateTimebase();
            UpdateTimeLabels();

            sldrSpeed.Update(timeMapper.GetInputFromSpeedFactor(speedFactorNominal));
            sldrSpeed.Enabled = true;

            // We are done.
            // Some of the UI calls take some time and we'll wait until everything 
            // is set up and the UI thread is idle again to continue.
            // Next step is to try to load the working zone to memory.
            log.DebugFormat("End of post load process: {0} ms. -----------------", stopwatchLoad.ElapsedMilliseconds);
            Application.Idle += PostLoad_Idle;
            
            return 0;
        }

        private void AfterKVAImported()
        {
            // Restore things like aspect ratio, image rotation, deinterlacing, stabilization, etc.
            // This may invalidate the cache and switch back to on-demand mode but it will not reload the working zone.
            m_FrameServer.RestoreImageOptions();
            zoomHelper.Value = 1.0f;

            // Update the working zone bounds without actually loading it.
            workingZone = new VideoSection(m_FrameServer.Metadata.SelectionStart, m_FrameServer.Metadata.SelectionEnd);
            UpdateKinematicsPanelSeekRange();

            // Seek to keyframes to get thumbnails.
            // This is time consuming, should be done in another thread and probably only if not loading.
            InitializeKeyframes();
            OrganizeKeyframes();
            if (m_FrameServer.Metadata.Count > 0 && !m_bKeyframePanelCollapsedManual)
                CollapseKeyframePanel(false);

            // Suppress the working zone update if we are still loading the video.
            if (!isLoading)
            {
                // First Working Zone update after KVA import.
                // For replay watchers we disable full caching mode to avoid disrupting the instant-replay feedback loop.
                CacheLoadMode mode = screenDescriptor.IsReplayWatcher ? CacheLoadMode.DoNotLoad : CacheLoadMode.Reload;
                UpdateWorkingZone(mode);
                PresentFrame(workingZone.Start);
            }

            // This will set up the high speed factor.
            m_FrameServer.SetupMetadata(false);
            
            // Time mapper.
            UpdateTimebase();

            ImportEditboxes();
            m_PointerTool.SetImageSize(m_FrameServer.Metadata.ImageSize);

            KVAImported?.Invoke(this, EventArgs.Empty);

            // The imported trajectories replace or join the listed ones.
            if (kinematicsPanel != null && kinematicsPanel.Visible)
                kinematicsPanel.UpdateTrackList();

            // Timeline
            trkFrame.UpdateMetadata(m_FrameServer.Metadata);
            UpdateTimeLabels();

            DoInvalidate();
        }

        /// <summary>
        /// Restore the active video filter after KVA import.
        /// </summary>
        private void RestoreActiveVideoFilter()
        {
            if (m_FrameServer.VideoReader.DecodingMode != VideoDecodingMode.Caching)
            {
                // The filter is not allowed to be activated.
                // This may happen if we load a KVA after having lowered the cache size.
                m_FrameServer.DeactivateVideoFilter();
                DeactivateVideoFilter();
            }
            else if (m_FrameServer.Metadata.ActiveVideoFilterType == VideoFilterType.None)
            {
                // Exiting filter.
                m_FrameServer.DeactivateVideoFilter();
                DeactivateVideoFilter();
            }
            else
            {
                // Re-entering filter.
                // It may be a different one so make sure to send it the cached frames.
                m_FrameServer.ActivateVideoFilter(m_FrameServer.Metadata.ActiveVideoFilterType);
                ActivateVideoFilter();
            }
        }
        public void UpdateTimebase()
        {
            timeMapper.UpdateTimebase(
                m_FrameServer.VideoReader.Info.FrameIntervalMilliseconds,
                m_FrameServer.Metadata.BaselineFrameInterval,
                m_FrameServer.Metadata.HighSpeedFactor);
        }

        /// <summary>
        /// Updates all labels displaying time-related info: selection, position, speed, infobar.
        /// </summary>
        public void UpdateTimeLabels()
        {
            UpdateSelectionLabels();
            UpdateCurrentPositionLabels(currentTimestamp);
            UpdateSpeedLabel();
            UpdateInfobar();
        }

        /// <summary>
        /// Enable or disabel the cache snapshot display in the timeline,
        /// by starting/stoping the timer.
        /// </summary>
        private void UpdateShowCacheInTimeline()
        {
            bool show = PreferencesManager.PlayerPreferences.ShowCacheInTimeline;
            bool enable = show && m_FrameServer.Loaded;

            trkFrame.ShowCacheSnapshot = enable;
            cacheSnapshotTimer.Enabled = enable;
            if (enable)
            {
                trkFrame.UpdateCacheSnapshot(m_FrameServer.VideoReader.CacheSnapshot);
                trkFrame.UpdateSeekProgress(m_FrameServer.VideoReader.SeekProgress);
            }
            else
            {
                trkFrame.UpdateCacheSnapshot(null);
                trkFrame.UpdateSeekProgress(null);
            }
        }

        /// <summary>
        /// Update the infobar after switching the screen from replay to normal or vice versa.
        /// watchedFolderPath should be the real folder being watched on the file system, or null.
        /// </summary>
        public void UpdateReplayWatcher(string watchedFolderPath)
        {
            infobar.ScreenDescriptor = screenDescriptor;
            infobar.UpdateReplayWatcher(watchedFolderPath);
            UpdateInfobar();
        }

        /// <summary>
        /// Called after the common controls updated the sync position, impacting time origin in both videos.
        /// </summary>
        public void TimeOriginUpdatedFromSync()
        {
            trkFrame.UpdateMetadata(m_FrameServer.Metadata);
            UpdateCurrentPositionLabels(currentTimestamp);
            RefreshKinematicsPanelTimes();
        }

        /// <summary>
        /// Send a working zone request to the video reader.
        /// This might change the reader caching mode and the decoding size.
        /// </summary>
        public void UpdateWorkingZone(CacheLoadMode loadMode)
        {
            if (!m_FrameServer.Loaded || isLoading)
                return;

            if (!m_FrameServer.VideoReader.CanChangeWorkingZone)
            {
                // We still need to initialize the timeline control.
                workingZone = m_FrameServer.VideoReader.WorkingZone;
                UpdateKinematicsPanelSeekRange();
                trkFrame.SetBounds(workingZone, m_FrameServer.VideoReader.Info.AverageTimeStampsPerFrame);
                return;
            }

            VideoSection newZone = workingZone;
            
            // Remember if we were previously aligned with the start of the working zone.
            // If so, keep it that way, otherwise use the absolute value.
            // A side effect of this approach is that when the start of the zone is moved
            // forward so as to overtake the current time origin, it will scoop it and drag it along with it.
            bool timeOriginWasAligned = m_FrameServer.Metadata.TimeOrigin == workingZone.Start;
            VideoDecodingMode oldCachingMode = m_FrameServer.VideoReader.DecodingMode;
            long oldTimestamp = currentTimestamp;
            
            log.DebugFormat("Working zone update. {0} -> {1}.", m_FrameServer.VideoReader.WorkingZone, newZone);

            BeforeManualMove();
            
            int totalMemoryMB = PreferencesManager.PlayerPreferences.WorkingZoneMemory;
            int availableMemory = isShared ? totalMemoryMB / 2 : totalMemoryMB;
            WorkingZoneRequest request = new WorkingZoneRequest(newZone, loadMode, availableMemory);
            
            // Threading: for full caching the loading happens in a background thread but somewhat synchronously.
            // The control is returned to the UI thread in the modal dialog that shows the progress bar.
            // When the loading is done or cancelled the call below returns and we continue.
            m_FrameServer.VideoReader.WorkingZoneUpdateRequest(request, WorkingZoneCacheLoadWorker);

            // Update our local zone values with the resolved one.
            // Note: the end may still be in "request" space if we are not in caching mode.
            workingZone = m_FrameServer.VideoReader.WorkingZone;
            UpdateKinematicsPanelSeekRange();

            // Move to start if the current frame was evicted.
            if (!workingZone.Contains(oldTimestamp))
            {
                currentTimestamp = m_FrameServer.VideoReader.WorkingZone.Start;
            }

            // If we changed mode the decoding size may have changed.
            VideoDecodingMode newCachingMode = m_FrameServer.VideoReader.DecodingMode;
            if (oldCachingMode != newCachingMode)
            {
                log.DebugFormat("Working zone update changed caching mode: {0} -> {1}.", 
                    oldCachingMode, newCachingMode);
                
                ResizeFinished();
                PresentFrame(currentTimestamp);
            }
            else if (currentTimestamp != oldTimestamp || request.CacheLoadMode == CacheLoadMode.Reload)
            {
                PresentFrame(currentTimestamp);
            }

            // Update metadata.
            if (timeOriginWasAligned)
            {
                m_FrameServer.Metadata.TimeOrigin = workingZone.Start;
            }

            m_FrameServer.Metadata.InitTime(workingZone.Start, workingZone.End, m_FrameServer.Metadata.TimeOrigin);
            RefreshKinematicsPanelTimes();
            
            // Update Timeline and selection UI with resolved values.
            trkSelection.SelStart = workingZone.Start;
            trkSelection.SelEnd = workingZone.End;
            trkFrame.SetBounds(workingZone, m_FrameServer.VideoReader.Info.AverageTimeStampsPerFrame);

            UpdatePositionUI();
            UpdateSelectionLabels();
            OnPoke();
            RestoreActiveVideoFilter();
            RaiseSelectionChanged(true);
        }

        /// <summary>
        /// Function to wrap the loading of the cache in a background worker
        /// and on a progress bar dialog.
        /// </summary>
        private void WorkingZoneCacheLoadWorker(DoWorkEventHandler workEventHandler)
        {
            formProgressBar2 fpb = new formProgressBar2(true, false, workEventHandler);
            fpb.ShowDialog();
            fpb.Dispose();

            // If the load was cancelled, we should now be in on-demand mode.
            // At this point we should have a reliable presentation size to 
            // start the prebuffering thread if possible.
            if (fpb.Cancelled)
            {
                bool cacheInvalidated = StretchSqueezeSurface(true);
                if (!cacheInvalidated)
                {
                    long startTimestamp = m_FrameServer.VideoReader.WorkingZone.Start;
                    m_FrameServer.VideoReader.RestartPrebuffering(startTimestamp);
                }
            }
        }

        public void DisplayAsActiveScreen(bool _bActive)
        {
            // Called from ScreenManager.
            ShowBorder(_bActive);
        }
        
        /// <summary>
        /// Function called by the dual player or dual video exporter.
        /// All calls coming from the dual player/exporter are timestamp based,
        /// there is no next/prev and during playback it computes the target timestamp
        /// itself, so it's like manually dragging each player timeline.
        /// </summary>
        public void DualPlayerRequest(long timestamp, bool synchronous)
        {
            StopPlaying(false);
            
            timestamp = Math.Min(timestamp, workingZone.End);
            PresentFrame(timestamp, synchronous);
        }

        public void GotoTimeOrigin()
        {
            if (!m_FrameServer.Loaded)
                return;

            BeforeManualMove();
            PresentFrame(m_FrameServer.Metadata.TimeOrigin);
        }

        public void RefreshImage()
        {
            // For cases where surfaceScreen.Invalidate() is not enough.
            // Not needed if we are playing.
            if (m_FrameServer.Loaded && !isCurrentlyPlaying)
            {
                PresentFrame(currentTimestamp);
            }
        }
        public void AfterPreferencesChanged()
        {
            // Update from core preferences.
            interactiveFrameTracker = PreferencesManager.PlayerPreferences.InteractiveFrameTracker;
            drawOnPlay = PreferencesManager.PlayerPreferences.DrawOnPlay;
            timecodeFormat = PreferencesManager.PlayerPreferences.TimecodeFormat;
            defaultFadingEnabled = PreferencesManager.PlayerPreferences.DefaultFading.Enabled;
            enablePixelFiltering = PreferencesManager.PlayerPreferences.EnablePixelFiltering;
            UpdateAllowPreScaling();
            UpdateShowCacheInTimeline();

            // Update working zone in case memory allowance changed.
            UpdateWorkingZone(CacheLoadMode.Keep);

            // Update default fading for all drawings.

            // Labels
            lblSelStartSelection.AutoSize = true;
            lblSelDuration.AutoSize = true;

            UpdateTimeLabels();
            sidePanelKeyframes.UpdateTimecodes();
            
            ReloadTooltipsCulture();
            ReloadToolsCulture();
            ReloadMenusCulture();
            for (int i = 0; i < keyframeBoxes.Count; i++)
                keyframeBoxes[i].RefreshUICulture();

            // We may have changed the time format, we need to make sure keyframes
            // that don't have a custom name are showing the right timecode.
            if (m_FrameServer.Metadata.Count > 0)
            {
                UpdateKeyframeControls();
            }

            m_FrameServer.Metadata.CalibrationHelper.RefreshUnits();
            m_FrameServer.Metadata.UpdateTrajectoriesKinematics();
            m_FrameServer.Metadata.UpdateDefaultFading();

            // Refresh image to update timecode in chronos, grids colors, default fading, etc.
            DoInvalidate();
        }
        public void ActivateVideoFilter()
        {
            videoFilterIsActive = true;
            CollapseKeyframePanel(true);
            m_fill = true;
            ResizeFinished();
            UpdateInfobar();
            btnExitFilter.Visible = true;

            string name = VideoFilterFactory.GetFriendlyName(m_FrameServer.Metadata.ActiveVideoFilter.Type);
            m_MessageToaster.Show(name, 750);
        }
        public void DeactivateVideoFilter()
        {
            if (!videoFilterIsActive)
                return;
            
            videoFilterIsActive = false;
            StretchSqueezeSurface(true);
            DoInvalidate();
            UpdateInfobar();
            btnExitFilter.Visible = false;
            
            string name = VideoFilterFactory.GetFriendlyName(VideoFilterType.None);
            m_MessageToaster.Show(name, 750);
        }

        public void SetSyncMergeImage(Bitmap _SyncMergeImage, bool _bUpdateUI)
        {
            m_SyncMergeImage = _SyncMergeImage;

            if (_bUpdateUI)
            {
                // Ask for a repaint. We don't wait for the next frame to be drawn
                // because the user may be manually moving the other video.
                DoInvalidate();
            }
        }
        public void ReferenceImageSizeChanged()
        {
            m_FrameServer.Metadata.ImageSize = m_FrameServer.VideoReader.Geometry.ReferenceSize;
            m_PointerTool.SetImageSize(m_FrameServer.VideoReader.Geometry.ReferenceSize);
            m_FrameServer.ImageTransform.SetReferenceSize(m_FrameServer.VideoReader.Geometry.ReferenceSize);
            UpdateInfobar();
            ResetZoom(false);
        }
        public void FullScreen(bool _bFullScreen)
        {
            if (_bFullScreen && !m_fill)
            {
                m_fill = true;
                ResizeFinished();
            }
        }
        public void BeforeAddImageDrawing()
        {
            if (isCurrentlyPlaying)
            {
                StopPlaying();
                RaisePauseAsked();
            }

            PrepareKeyframesDock();

            m_FrameServer.Metadata.AllDrawingTextToNormalMode();
            m_FrameServer.Metadata.DeselectAll();
            AddKeyframe();
        }
        #endregion

        #region Various Inits & Setups
        private void InitializeInfobar()
        {
            this.panelTop.Controls.Add(infobar);
            infobar.Visible = false;
            infobar.StopWatcherAsked += (s, e) => StopWatcherAsked?.Invoke(s, e);
            infobar.StartWatcherAsked += (s, e) => StartWatcherAsked?.Invoke(s, e);
        }

        private void InitializePropertiesPanel()
        {
            // Restore splitter distance and hook preferences save.
            if (screenDescriptor != null)
                splitViewport_Properties.SplitterDistance = (int)(splitViewport_Properties.Width * screenDescriptor.SidePanelSplitterRatio);
            else
                splitViewport_Properties.SplitterDistance = (int)(splitViewport_Properties.Width * 0.8f);

            splitViewport_Properties.SplitterMoved += (s, e) =>
            {
                screenDescriptor.SidePanelSplitterRatio = (float)e.SplitX / splitViewport_Properties.Width;
            };

            // Create and add all the side panels.
            TabControl annotationPane = splitViewport_Properties.Panel2.Controls[0] as TabControl;
            if (annotationPane == null)
                return;

            annotationPane.TabPages[0].Controls.Add(sidePanelKeyframes);
            sidePanelKeyframes.OrganizeContent(m_FrameServer.Metadata);
            sidePanelKeyframes.Dock = DockStyle.Fill;
            sidePanelKeyframes.KeyframeAddAsked += (s, e) => btnAddKeyframe_Click(null, EventArgs.Empty);
            sidePanelKeyframes.KeyframePrevAsked += (s, e) => GotoPreviousKeyframe();
            sidePanelKeyframes.KeyframeNextAsked += (s, e) => GotoNextKeyframe();
            sidePanelKeyframes.KeyframeSelected += KeyframeControl_Selected;
            sidePanelKeyframes.KeyframeUpdated += KeyframeControl_KeyframeUpdated;
            sidePanelKeyframes.KeyframeDeletionAsked += KeyframeControl_KeyframeDeletionAsked;

            annotationPane.TabPages[1].Controls.Add(sidePanelDrawing);
            sidePanelDrawing.SetMetadata(m_FrameServer.Metadata);
            sidePanelDrawing.Dock = DockStyle.Fill;
            sidePanelDrawing.DrawingModified += DrawingControl_DrawingUpdated;

            sidePanelTracking = new SidePanelTracking(this);
            annotationPane.TabPages[2].Controls.Add(sidePanelTracking);
            sidePanelTracking.SetMetadata(m_FrameServer.Metadata);
            sidePanelTracking.Dock = DockStyle.Fill;
            sidePanelTracking.DrawingModified += DrawingControl_DrawingUpdated;

            
            isSidePanelVisible = screenDescriptor == null ? false : screenDescriptor.SidePanelVisible;
            splitViewport_Properties.Panel2Collapsed = !isSidePanelVisible;
        }

        private void InitializeDrawingTools(DrawingToolbarPresenter drawingToolbarPresenter)
        {
            m_PointerTool = new DrawingToolPointer();
            m_ActiveTool = m_PointerTool;

            drawingToolbarPresenter.ForceView(stripDrawingTools);

            // Hand tool.
            drawingToolbarPresenter.AddToolButton(m_PointerTool, drawingTool_Click);

            // Create key image.
            btnAddKeyFrame = CreateToolButton();
            btnAddKeyFrame.Image = Resources.add_image_16;
            btnAddKeyFrame.Click += btnAddKeyframe_Click;
            btnAddKeyFrame.ToolTipText = ScreenManagerLang.ToolTip_AddKeyframe;
            drawingToolbarPresenter.AddSpecialButton(btnAddKeyFrame);

            // Side panel toggle.
            btnToggleSidePanel = CreateToolButton();
            btnToggleSidePanel.Image = Resources.sidepanel;
            btnToggleSidePanel.Click += (s, e) => ToggleSidePanelVisibility();
            btnToggleSidePanel.ToolTipText = ScreenManagerLang.ToolTip_ShowComments;
            drawingToolbarPresenter.AddSpecialButton(btnToggleSidePanel);

            // Kinematics panel toggle.
            btnToggleKinematicsPanel = CreateToolButton();
            btnToggleKinematicsPanel.Image = Properties.Resources.plot_16;
            btnToggleKinematicsPanel.Click += (s, e) => ToggleKinematicsPanel();
            btnToggleKinematicsPanel.ToolTipText = ScreenManagerLang.ToolTip_ShowKinematicsPanel;
            drawingToolbarPresenter.AddSpecialButton(btnToggleKinematicsPanel);

            drawingToolbarPresenter.AddSeparator();

            // All drawing tools.
            DrawingToolbarImporter importer = new DrawingToolbarImporter();
            importer.Import("player.xml", drawingToolbarPresenter, drawingTool_Click);

            drawingToolbarPresenter.AddToolButton(ToolManager.Tools["Magnifier"], btnMagnifier_Click);

            stripDrawingTools.Left = 3;
        }
        private ToolStripButton CreateToolButton()
        {
            ToolStripButton btn = new ToolStripButton();
            btn.AutoSize = false;
            btn.DisplayStyle = ToolStripItemDisplayStyle.Image;
            btn.ImageScaling = ToolStripItemImageScaling.None;
            btn.Size = new Size(25, 25);
            btn.AutoToolTip = false;
            return btn;
        }

        /// <summary>
        /// Reset internal data after the video is unloaded.
        /// </summary>
        private void ResetInternalData()
        {
            workingZoneInitializedFromKVA = false;

            isCurrentlyPlaying = false;
            m_fill = false;
            m_lastUserStretch = 1.0f;

            // Sync
            isSynchronized = false;
            m_bSyncMerge = false;
            if (m_SyncMergeImage != null)
                m_SyncMergeImage.Dispose();

            m_bShowImageBorder = false;

            workingZone = VideoSection.MakeDefault();
            UpdateKinematicsPanelSeekRange();
            selectionIsLocked = false;
            
            currentTimestamp = 0;
            firstTimestamp = 0;

            m_iActiveKeyFrameIndex = -1;
            planePlacement.Clear();
            m_ActiveTool = m_PointerTool;

            m_bKeyframePanelCollapsed = true;
            m_bTextEdit = false;

            UpdateTimebase();
        }
        
        private void SetupPrimarySelectionPanel()
        {
            trkSelection.Initialize(workingZone.Start, workingZone.End);
            UpdateSelectionLabels();
        }
        
        private void LoadKVA(string path)
        {
            if (!File.Exists(path))
                return;

            MetadataSerializer s = new MetadataSerializer();
            s.Load(m_FrameServer.Metadata, path, true);
        }

        private void UpdateInfobar()
        {
            if (!m_FrameServer.Loaded)
                return;

            int w = m_FrameServer.Metadata.ImageSize.Width;
            int h = m_FrameServer.Metadata.ImageSize.Height;
            string size = string.Format("{0}×{1} px", w, h);
            string captureFps = string.Format("{0:0.00} fps ({1:0.###} ms)", 1000 / timeMapper.CaptureInterval, timeMapper.CaptureInterval);

            infobar.Visible = true;
            infobar.Dock = DockStyle.Fill;
            infobar.UpdateValues(m_FrameServer.VideoReader.FilePath, size, captureFps, m_FrameServer.Metadata.ActiveVideoFilter);
        }
        private void ShowHideRenderingSurface(bool _bShow)
        {
            ImageResizerNE.Visible = _bShow;
            ImageResizerNW.Visible = _bShow;
            ImageResizerSE.Visible = _bShow;
            ImageResizerSW.Visible = _bShow;
            viewport.Visible = _bShow;
        }
        private void BuildContextMenus()
        {
            // Attach the event handlers and build the menus.
            // Depending on the context, more menus are added and configured on the fly in SurfaceScreen_RightDown.

            // Background context menu.
            mnuTimeOrigin.Image = Properties.Resources.marker;
            mnuDirectTrack.Image = Properties.Drawings.tracking;
            mnuBackground.Image = Properties.Resources.shading;
            mnuCopyPic.Image = Properties.Resources.clipboard_block;
            mnuCopyTime.Image = Properties.Resources.clipboard_block;
            mnuPastePic.Image = Properties.Drawings.paste;
            mnuPasteDrawing.Image = Properties.Drawings.paste;
            mnuOpenVideo.Image = Properties.Resources.folder;
            mnuOpenReplayWatcher.Image = Properties.Resources.replaywatcher;
            mnuOpenReplayWatcherFolder.Image = Properties.Resources.folder;
            mnuLoadAnnotations.Image = Properties.Resources.notes2_16;
            mnuSaveAnnotations.Image = Properties.Resources.save_annotations;
            mnuSaveAnnotationsAs.Image = Properties.Resources.save_annotations;
            mnuSaveDefaultPlayerAnnotations.Image = Properties.Resources.save_player_annotations2;
            mnuSaveDefaultCaptureAnnotations.Image = Properties.Resources.save_capture_annotations;
            mnuUnloadAnnotations.Image = Properties.Resources.delete_notes;
            mnuReloadDefaultPlayerAnnotations.Image = Properties.Resources.notes2_16;
            mnuExportVideo.Image = Properties.Resources.film_save;
            mnuExportImage.Image = Properties.Resources.picture_save;
            mnuCloseScreen.Image = Properties.Resources.close_player;
            mnuExitFilter.Image = Properties.Resources.exit_filter;

            mnuTimeOrigin.Click += mnuTimeOrigin_Click;
            mnuDirectTrack.Click += mnuDirectTrack_Click;
            mnuBackground.Click += mnuBackground_Click;
            mnuCopyPic.Click += (s, e) => { CopyImageToClipboard(); };
            mnuCopyTime.Click += (s, e) => { CopyTimeToClipboard(); };
            mnuPastePic.Click += mnuPastePic_Click;
            mnuPasteDrawing.Click += mnuPasteDrawing_Click;
            mnuOpenVideo.Click += (s, e) => OpenVideoAsked?.Invoke(this, EventArgs.Empty);
            mnuOpenReplayWatcherFolder.Click += (s, e) => OpenReplayWatcherAsked?.Invoke(this, new EventArgs<CaptureFolder>(null));
            mnuLoadAnnotations.Click += (s, e) => LoadAnnotationsAsked?.Invoke(this, EventArgs.Empty);
            mnuSaveAnnotations.Click += mnuSaveAnnotations_Click;
            mnuSaveAnnotationsAs.Click += mnuSaveAnnotationsAs_Click;
            mnuSaveDefaultPlayerAnnotations.Click += mnuSaveDefaultPlayerAnnotations_Click;
            mnuSaveDefaultCaptureAnnotations.Click += mnuSaveDefaultCaptureAnnotations_Click;
            mnuUnloadAnnotations.Click += mnuUnloadAnnotations_Click;
            mnuReloadDefaultPlayerAnnotations.Click += mnuReloadDefaultPlayerAnnotations_Click;
            mnuExportVideo.Click += (s, e) => ExportVideoAsked?.Invoke(s, e);
            mnuExportImage.Click += (s, e) => ExportImageAsked?.Invoke(s, e);
            mnuCloseScreen.Click += btnClose_Click;
            mnuExitFilter.Click += MnuExitFilter_Click;

            // Drawings context menu (Name, Configure, Delete, Tracking)
            mnuDrawingTitle.Font = new Font(mnuDrawingTitle.Font, FontStyle.Bold);
            mnuDrawingTitle.Click += mnuConfigureDrawingName_Click;
            mnuConfigureDrawing.Click += mnuConfigureDrawing_Click;
            mnuConfigureDrawing.Image = Properties.Drawings.configure;
            
            mnuVisibility.Image = Properties.Drawings.persistence;
            mnuVisibilityAlways.Image = Properties.Drawings.persistence;
            mnuVisibilityDefault.Image = Properties.Drawings.persistence;
            mnuVisibilityCustom.Image = Properties.Drawings.persistence;
            mnuVisibilityConfigure.Image = Properties.Drawings.configure;
            mnuVisibilityAlways.Click += mnuVisibilityAlways_Click;
            mnuVisibilityDefault.Click += mnuVisibilityDefault_Click;
            mnuVisibilityCustom.Click += mnuVisibilityCustom_Click;
            mnuVisibilityConfigure.Click += mnuVisibilityConfigure_Click;
            mnuVisibility.DropDownItems.AddRange(new ToolStripItem[]
            {
                mnuVisibilityAlways,
                mnuVisibilityDefault,
                mnuVisibilityCustom,
                new ToolStripSeparator(),
                mnuVisibilityConfigure
            });

            mnuGotoKeyframe.Click += new EventHandler(mnuGotoKeyframe_Click);
            mnuGotoKeyframe.Image = Properties.Resources.page_white_go;

            mnuDrawingTracking.Image = Drawings.tracking;
            mnuDrawingTrackingStart.Image = Drawings.tracking_start;
            mnuDrawingTrackingStop.Image = Drawings.tracking_stop;
            mnuDrawingTrackingTrimTracks.Image = Drawings.tracking_trim;
            mnuDrawingTrackingDeleteTracks.Image = Drawings.tracking_delete;
            mnuDrawingTrackingStart.Click += mnuDrawingTrackingToggle_Click;
            mnuDrawingTrackingStop.Click += mnuDrawingTrackingToggle_Click;
            mnuDrawingTrackingTrimTracks.Click += mnuDrawingTrackingTrimTracks_Click;
            mnuDrawingTrackingDeleteTracks.Click += mnuDrawingTrackingDeleteTracks_Click;
            mnuDrawingTracking.DropDownItems.AddRange(new ToolStripItem[] {
                mnuDrawingTrackingStart,
                mnuDrawingTrackingStop,
                new ToolStripSeparator(),
                mnuDrawingTrackingTrimTracks,
                mnuDrawingTrackingDeleteTracks
            });

            mnuCutDrawing.Click += new EventHandler(mnuCutDrawing_Click);
            mnuCutDrawing.Image = Properties.Drawings.cut;
            mnuCopyDrawing.Click += new EventHandler(mnuCopyDrawing_Click);
            mnuCopyDrawing.Image = Properties.Drawings.copy;
            mnuDeleteDrawing.Click += new EventHandler(mnuDeleteDrawing_Click);
            mnuDeleteDrawing.Image = Properties.Drawings.delete;

            // Tracks.
            mnuConfigureTrajectory.Click += new EventHandler(mnuConfigureTrajectory_Click);
            mnuConfigureTrajectory.Image = Properties.Drawings.configure;
            mnuDeleteTrajectory.Click += new EventHandler(mnuDeleteTrajectory_Click);
            mnuDeleteTrajectory.Image = Properties.Drawings.delete;
            mnuShowKinematicsPanel.Click += new EventHandler(mnuShowKinematicsPanel_Click);
            mnuShowKinematicsPanel.Image = Properties.Resources.plot_16;

            // Magnifier
            mnuMagnifierFreeze.Click += mnuMagnifierFreeze_Click;
            mnuMagnifierFreeze.Image = Properties.Resources.image;
            mnuMagnifierTrack.Click += mnuMagnifierTrack_Click;
            mnuMagnifierTrack.Image = Properties.Drawings.tracking;
            mnuMagnifierDirect.Click += mnuMagnifierDirect_Click;
            mnuMagnifierDirect.Image = Properties.Resources.expand_16;
            mnuMagnifierQuit.Click += mnuMagnifierQuit_Click;
            mnuMagnifierQuit.Image = Properties.Resources.hide;

            // The right context menu and its content will be choosen on MouseDown.
            panelCenter.ContextMenuStrip = popMenu;

            // Load the menu labels.
            ReloadMenusCulture();
        }

        private void BuildExportButtons()
        {
            btnExportImage.Click += (s, e) => ExportImageAsked?.Invoke(s, e);
            btnExportImageSequence.Click += (s, e) => ExportImageSequenceAsked?.Invoke(s, e);
            btnExportVideo.Click += (s, e) => ExportVideoAsked?.Invoke(s, e);
            btnExportVideoSlideshow.Click += (s, e) => ExportVideoSlideshowAsked?.Invoke(s, e);
            btnExportVideoWithPauses.Click += (s, e) => ExportVideoWithPausesAsked?.Invoke(s, e);
        }

        private void PostLoad_Idle(object sender, EventArgs e)
        {
            Application.Idle -= PostLoad_Idle;
            isConstructed = true;

            log.DebugFormat("Video ready: {0} ms. -----------------", stopwatchLoad.ElapsedMilliseconds);

            if (!m_FrameServer.Loaded)
                return;

            
            // Since we are still in the loading phase the wz update should be suppressed.
            RestoreKVA();

            isLoading = false;
            
            if (!workingZoneInitializedFromKVA)
            {
                CacheLoadMode mode = CacheLoadMode.Reload;

                // In replay mode we focus on simple playback and synchronization,
                // and we want the video to load as fast as possible so we disable caching on first load.
                if (screenDescriptor != null && screenDescriptor.IsReplayWatcher)
                {
                    mode = CacheLoadMode.DoNotLoad;
                }

                UpdateWorkingZone(mode);
            }

            // On the first call to UpdateWorkingZone prebuffering was disallowed 
            // because we can't reliably know the preferred decoding size.
            // At this point we should be either in full caching mode (only for files 
            // and if it fits in memory), or in on-demand mode.
            // Make sure the reader recalculates the decoding size.
            // TODO: we should probably review this now that initial KVA loading has moved here
            // and update working zone is suppressed during the initial KVA loading.
            bool cacheInvalidated = StretchSqueezeSurface(true);
            if (!cacheInvalidated)
            {
                m_FrameServer.VideoReader.RestartPrebuffering(workingZone.Start);
            }

            // Signal post-load idle event to listeners.
            // This is used to setup synchronization in case of launching a workspace with two videos.
            // This is what might trigger the dual player to finally start playback, if we are in 
            // a dual replay context.
            Loaded?.Invoke(this, EventArgs.Empty);

            UpdateFramesMarkers();
            ShowHideRenderingSurface(true);
            ResizeFinished();
            PresentFrame(currentTimestamp);

            m_FrameServer.Metadata.StartAutosave();

            // Handle auto-playback for replay watchers.
            if (screenDescriptor != null && screenDescriptor.Autoplay)
            {
                // Ignore autoplay for dual replay watchers.
                //
                // We can't know if we are the first video of a dual recording or just a singular event.
                // And even if we are the first video we don't want to start immediately it will desynchronize everything.
                // So it becomes the responsibility of the dual player to start playing when it's sure
                // that it's a dual recording event and both screens are ready.
                //
                // We generally use the "isSynchronized" flag for this, assuming that if one is a replay, both are.
                // The case of a normal video and a replay is not handled and will also ignores auto-play.
                // 
                // A further complication, during the very first load of the first screen, the value of "isSynchronized"
                // is not yet true, but we still don't want to start that video as it will start way before the other. 
                // For this case we use the flag in the descriptor.
                bool dualReplay = isSynchronized || screenDescriptor.IsDualReplay;
                if (!dualReplay)
                {
                    // A new video just loaded in a single replay watcher, start it.
                    buttonPlay.Image = Resources.flatpause3b;
                    StartMultimediaTimer(currentTimestamp);
                    PlayStarted?.Invoke(this, EventArgs.Empty);
                }
            }
        }

        /// <summary>
        /// Restore KVA from crash recovery, default KVA or sidecar KVA.
        /// </summary>
        private void RestoreKVA()
        {
            // Loading a KVA will trigger AfterKVAImported() before coming back here.
            if (!string.IsNullOrWhiteSpace(recoveredKVAPath))
            {
                LoadKVA(recoveredKVAPath);

                // Do not reset the content hash, we just recovered this data, it's not saved anywhere else. 
                // If the user closes now they will get asked to save.
            }
            else
            {
                // The loading order between the default player kva and the sidecar KVA is important.
                // Generally we want to load the more general file first (default kva) and the more specific one later, 
                // as the last to load overwrites the values.
                // This is not relevant for drawings because keyframes and detached drawings are merged, not replaced.
                // It is important for the top level data like time origin, working zone, calibration, etc. as well 
                // as the singleton drawings like the coordinate system.
                // If the overwrite is undesirable the file should not contain the info in the first place.
                // See for example the case of capture recording, things like working zone bounds are not 
                // included, and attached drawings and calibration are optionally included according to preferences.

                // 1. Load the default player KVA.
                LoadDefaultAnnotationsAsked?.Invoke(this, EventArgs.Empty);

                // 2. Load the sidecar KVA if it exists.
                // Note: we don't stop at the first one found, load all of them.
                foreach (string extension in MetadataSerializer.SupportedFileFormats())
                {
                    string pathSidecar = Path.Combine(
                        Path.GetDirectoryName(m_FrameServer.VideoReader.FilePath),
                        Path.GetFileNameWithoutExtension(m_FrameServer.VideoReader.FilePath) + extension);

                    LoadKVA(pathSidecar);
                }

                // Save reference hash.
                m_FrameServer.Metadata.ResetContentHash();
            }
        }

        #endregion

        #region Commands
        protected override bool ExecuteCommand(string name)
        {
            // Method called by KinoveaControl in the context of preprocessing hotkeys.
            // If the hotkey can be handled by the dual player, we defer to it instead.

            if (m_FrameServer.Metadata.TextEditingInProgress)
                return false;

            if (keyframeBoxes.Any(t => t.Editing))
                return false;

            if (sidePanelKeyframes.Editing || sidePanelDrawing.Editing || sidePanelTracking.Editing)
                return false;

            // If we are not in a dual screen context just run the command for this screen.
            if (!isSynchronized || DualCommandReceived == null)
                return ExecuteScreenCommand(name);

            // Try to see if that command is handled by the dual capture controller.
            // At this point the command code is still the one from the single screen context.
            // Get the full command with the target shortcut key.
            HotkeyCommand command = Hotkeys.FirstOrDefault(h => h != null && h.Name == name);
            if (command == null)
                return false;

            // Look for a matching handler in the dual player context.
            HotkeyCommand command2 = HotkeySettingsManager.ActiveBindings.FindByKeyData("DualPlayer", command.KeyData);
            if (command2 == null)
            {
                // The shortcut isn't handled at the dual screen level, run it normally.
                return ExecuteScreenCommand(name);
            }
            else
            {
                DualCommandReceived(this, new EventArgs<HotkeyCommand>(command2));
                return true;
            }
        }

        public bool ExecuteScreenCommand(string name)
        {
            if (!m_FrameServer.Loaded)
                return false;

            PlayerScreenCommands command = (PlayerScreenCommands)Enum.Parse(typeof(PlayerScreenCommands), name);

            switch (command)
            {
                // General
                case PlayerScreenCommands.ResetViewport:
                    // Escape cancels the unfinished plane without losing the zoom.
                    if (planePlacement.InProgress)
                        OnPoke();
                    else
                        DisablePlayAndDraw();
                    DoInvalidate();
                    break;
                case PlayerScreenCommands.Close:
                    btnClose_Click(this, EventArgs.Empty);
                    break;

                // Playback control
                case PlayerScreenCommands.TogglePlay:
                    OnButtonPlay();
                    break;
                case PlayerScreenCommands.IncreaseSpeed1:
                    ChangeSpeed(false, true);
                    break;
                case PlayerScreenCommands.IncreaseSpeed10:
                    ChangeSpeed(true, true);
                    break;
                case PlayerScreenCommands.DecreaseSpeed1:
                    ChangeSpeed(false, false);
                    break;
                case PlayerScreenCommands.DecreaseSpeed10:
                    ChangeSpeed(true, false);
                    break;

                // Frame by frame navigation
                case PlayerScreenCommands.GotoPreviousImage:
                    buttonGotoPrevious_Click(null, EventArgs.Empty);
                    break;
                case PlayerScreenCommands.GotoNextImage:
                    buttonGotoNext_Click(null, EventArgs.Empty);
                    break;
                case PlayerScreenCommands.GotoFirstImage:
                    buttonGotoFirst_Click(null, EventArgs.Empty);
                    break;
                case PlayerScreenCommands.GotoLastImage:
                    buttonGotoLast_Click(null, EventArgs.Empty);
                    break;
                case PlayerScreenCommands.GotoPreviousImageForceLoop:
                    if (currentTimestamp <= workingZone.Start)
                        buttonGotoLast_Click(null, EventArgs.Empty);
                    else
                        buttonGotoPrevious_Click(null, EventArgs.Empty);
                    break;
                case PlayerScreenCommands.LargeJumpBackward:
                    TimelineJump(true, false);
                    break;
                case PlayerScreenCommands.LargeJumpForward:
                    TimelineJump(true, true);
                    break;
                case PlayerScreenCommands.SmallJumpBackward:
                    TimelineJump(false, false);
                    break;
                case PlayerScreenCommands.SmallJumpForward:
                    TimelineJump(false, true);
                    break;
                case PlayerScreenCommands.GotoPreviousKeyframe:
                    GotoPreviousKeyframe();
                    break;
                case PlayerScreenCommands.GotoNextKeyframe:
                    GotoNextKeyframe();
                    break;
                case PlayerScreenCommands.GotoSyncPoint:
                    GotoTimeOrigin();
                    break;

                // Synchronization
                case PlayerScreenCommands.IncreaseSyncAlpha:
                    IncreaseSyncAlpha();
                    break;
                case PlayerScreenCommands.DecreaseSyncAlpha:
                    DecreaseSyncAlpha();
                    break;

                // Zoom
                case PlayerScreenCommands.IncreaseZoom:
                    IncreaseDirectZoom(new Point(displayRectangle.Width / 2, displayRectangle.Height / 2));
                    break;
                case PlayerScreenCommands.DecreaseZoom:
                    DecreaseDirectZoom(new Point(displayRectangle.Width / 2, displayRectangle.Height / 2));
                    break;
                case PlayerScreenCommands.ResetZoom:
                    ResetZoom(true);
                    break;

                // Keyframes
                case PlayerScreenCommands.AddKeyframe:
                    AddKeyframe();
                    break;
                case PlayerScreenCommands.DeleteKeyframe:
                    if (m_iActiveKeyFrameIndex >= 0)
                    {
                        Guid id = m_FrameServer.Metadata.GetKeyframeId(m_iActiveKeyFrameIndex);
                        DeleteKeyframe(id);
                    }
                    break;
                case PlayerScreenCommands.Preset1:
                case PlayerScreenCommands.Preset2:
                case PlayerScreenCommands.Preset3:
                case PlayerScreenCommands.Preset4:
                case PlayerScreenCommands.Preset5:
                case PlayerScreenCommands.Preset6:
                case PlayerScreenCommands.Preset7:
                case PlayerScreenCommands.Preset8:
                case PlayerScreenCommands.Preset9:
                case PlayerScreenCommands.Preset10:
                    // Get user-defined keyframe preset.
                    KeyframePreset preset = PreferencesManager.PlayerPreferences.KeyframePresets.GetPreset(command);
                    AddPresetKeyframe(preset.Name, preset.Color);
                    break;

                // Annotations
                case PlayerScreenCommands.CutDrawing:
                    CutDrawing();
                    break;
                case PlayerScreenCommands.CopyDrawing:
                    CopyDrawing();
                    break;
                case PlayerScreenCommands.PasteDrawing:
                    PasteDrawing(false);
                    break;
                case PlayerScreenCommands.PasteInPlaceDrawing:
                    PasteDrawing(true);
                    break;
                case PlayerScreenCommands.DeleteDrawing:
                    DeleteSelectedDrawing();
                    break;
                case PlayerScreenCommands.ValidateDrawing:
                    ValidateDrawing();
                    break;
                case PlayerScreenCommands.CopyImage:
                    CopyImageToClipboard();
                    break;
                case PlayerScreenCommands.CopyTime:
                    CopyTimeToClipboard();
                    break;
                case PlayerScreenCommands.ToggleDrawingsVisibility:
                    showDrawings = !showDrawings;
                    DoInvalidate();
                    break;
                case PlayerScreenCommands.ChronometerStartStop:
                    ChronometerStartStop();
                    break;
                case PlayerScreenCommands.ChronometerSplit:
                    ChronometerSplit();
                    break;
                case PlayerScreenCommands.CadenceBeat:
                    CadenceBeat();
                    break;
                case PlayerScreenCommands.StartAllTracking:
                    StartAllTracking();
                    break;
                default:
                    return base.ExecuteCommand(name);
            }

            return true;
        }

        public void AfterClose()
        {
            selectionTimer.Tick -= SelectionTimer_OnTick;
            selectionTimer.Dispose();
            cacheSnapshotTimer.Tick -= CacheSnapshotTimer_OnTick;
            cacheSnapshotTimer.Dispose();
        }

        /// <summary>
        /// Clean up any resources being used.
        /// </summary>
        /// <param name="disposing">true if managed resources should be disposed; otherwise, false.</param>
        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                if (components != null)
                    components.Dispose();

                panelCenter.ContextMenuStrip = null;

                popMenu.Dispose();
                popMenuDrawings.Dispose();
                popMenuTrack.Dispose();
                popMenuMagnifier.Dispose();
                popMenuFilter.Dispose();
            }

            base.Dispose(disposing);
        }
        #endregion

        #region Misc Events
        private void btnClose_Click(object sender, EventArgs e)
        {
            // Propagate to PlayerScreen which will report to ScreenManager.
            CloseAsked?.Invoke(this, EventArgs.Empty);
        }
        private void btnSidePanel_Click(object sender, EventArgs e)
        {
            ToggleSidePanelVisibility();
        }
        private void btnExitFilter_Click(object sender, EventArgs e)
        {
            m_FrameServer.DeactivateVideoFilter();
            DeactivateVideoFilter();
            FilterExited?.Invoke(this, EventArgs.Empty);
        }

        private void PanelVideoControls_MouseEnter(object sender, EventArgs e)
        {
            // Set focus to enable mouse scroll
            panelVideoControls.Focus();
        }
        private void MnuExitFilter_Click(object sender, EventArgs e)
        {
            m_FrameServer.DeactivateVideoFilter();
            DeactivateVideoFilter();
            FilterExited?.Invoke(this, EventArgs.Empty);
        }
        #endregion

        #region Misc private helpers
        private void RaisePauseAsked()
        {
            PauseAsked?.Invoke(this, EventArgs.Empty);
        }
        private void RaiseSelectionChanged(bool initialization)
        {
            SelectionChanged?.Invoke(this, new EventArgs<bool>(initialization));
        }
        private void RaiseScreenActivated()
        {
            ScreenActivated?.Invoke(this, EventArgs.Empty);
        }

        private void OnPoke()
        {
            //------------------------------------------------------------------------------
            // This function is a hub event handler for all button press, mouse clicks, etc.
            // Signal itself as the active screen to the ScreenManager
            // This will trigger an update of the top-level menu to enable/disable specific menus.
            //---------------------------------------------------------------------
            RaiseScreenActivated();

            // 1. Ensure no DrawingText is in edit mode.
            m_FrameServer.Metadata.AllDrawingTextToNormalMode();

            planePlacement.Clear();
            m_ActiveTool = m_ActiveTool.KeepToolFrameChanged ? m_ActiveTool : m_PointerTool;
            if (m_ActiveTool == m_PointerTool)
            {
                SetCursor(m_PointerTool.GetCursor(-1));
            }

            // 3. Dock Keyf panel if nothing to see.
            if (m_FrameServer.Metadata.Count < 1)
            {
                CollapseKeyframePanel(true);
            }
        }

        /// <summary>
        /// Update the markers in the main timeline.
        /// </summary>
        public void UpdateFramesMarkers()
        {
            trkFrame.UpdateMetadata(m_FrameServer.Metadata);
        }
        private void ShowBorder(bool _bShow)
        {
            m_bShowImageBorder = _bShow;
            DoInvalidate();
        }
        private void DrawImageBorder(Graphics g)
        {
            // Draw the border around the screen to mark it as selected.
            // Called back from main drawing routine.
            RectangleF bounds = g.VisibleClipBounds;
            g.DrawRectangle(
                m_PenImageBorder, 
                bounds.X, 
                bounds.Y,
                bounds.Width - m_PenImageBorder.Width,
                bounds.Height - m_PenImageBorder.Width);
        }
        private void DisablePlayAndDraw()
        {
            planePlacement.Clear();
            StopPlaying();
            m_ActiveTool = m_PointerTool;
            SetCursor(m_PointerTool.GetCursor(0));
            DisableMagnifier();
            ResetZoom(false);
            m_FrameServer.Metadata.InitializeEnd(true);
            m_FrameServer.Metadata.StopAllTracking();
            m_FrameServer.Metadata.DeselectAll();
            UpdateAllowPreScaling();
        }
        private void ValidateDrawing()
        {
            if (m_FrameServer.Metadata.DrawingInitializing)
            {
                m_FrameServer.Metadata.InitializeEnd(true);
                DoInvalidate();
            }
        }

        private void ChronometerStartStop()
        {
            foreach (var drawing in m_FrameServer.Metadata.ChronoManager.Drawings)
            {
                var timeable = drawing as ITimeable;
                if (timeable == null)
                    continue;

                timeable.StartStop(currentTimestamp);
            }

            DoInvalidate();
            UpdateFramesMarkers();
        }

        private void ChronometerSplit()
        {
            foreach (var drawing in m_FrameServer.Metadata.ChronoManager.Drawings)
            {
                var timeable = drawing as ITimeable;
                if (timeable == null)
                    continue;

                timeable.Split(currentTimestamp);
            }

            DoInvalidate();
            UpdateFramesMarkers();
        }

        private void CadenceBeat()
        {
            foreach (var drawing in m_FrameServer.Metadata.ChronoManager.Drawings)
            {
                var timeable = drawing as ITimeable;
                if (timeable == null)
                    continue;

                timeable.Beat(currentTimestamp);
            }

            DoInvalidate();
            UpdateFramesMarkers();
        }

        private void StartAllTracking()
        {
            if (!m_FrameServer.Loaded)
                return;
            
            m_FrameServer.Metadata.StartAllTracking();
            DoInvalidate();
        }
        #endregion

        #region Video Controls

        #region Player buttons
        public void buttonGotoFirst_Click(object sender, EventArgs e)
        {
            if (!m_FrameServer.Loaded)
                return;

            BeforeManualMove();
            PresentFrame(workingZone.Start);
        }
        public void buttonGotoPrevious_Click(object sender, EventArgs e)
        {
            if (!m_FrameServer.Loaded)
                return;

            BeforeManualMove();

            if (currentTimestamp > workingZone.Start)
            {
                PresentFrameStep(false);
            }
        }
        private void buttonPlay_Click(object sender, EventArgs e)
        {
            if (!m_FrameServer.Loaded)
                return;
            
            OnPoke();
            OnButtonPlay();
        }
        public void buttonGotoNext_Click(object sender, EventArgs e)
        {
            if (!m_FrameServer.Loaded)
                return;

            BeforeManualMove();

            // Remember that the "end" of the zone is an approximation
            // based on duration and the avgtspf.
            TimestampRelation rel = m_FrameServer.VideoReader.RelateTimestamps(currentTimestamp, workingZone.End);
            bool isBeforeEnd = rel == TimestampRelation.Behind || rel == TimestampRelation.FarBehind;
            if (currentTimestamp >= workingZone.Start && isBeforeEnd)
            {
                bool forceSynchronous = m_FrameServer.Metadata.AnyTracking;
                PresentFrameStep(true, forceSynchronous);
            }
            else
            {
                PresentFrame(workingZone.Start);
            }
        }
        public void buttonGotoLast_Click(object sender, EventArgs e)
        {
            if (!m_FrameServer.Loaded)
                return;

            BeforeManualMove();
            PresentFrame(workingZone.End);
        }

        /// <summary>
        /// Perform a timeline jump.
        /// </summary>
        public void TimelineJump(bool largeJump, bool forward)
        {
            if (!m_FrameServer.Loaded)
                return;

            bool wasPlaying = isCurrentlyPlaying;
            BeforeManualMove();

            float value = largeJump ? 
                PreferencesManager.PlayerPreferences.TimelineJumpLargeSize :
                PreferencesManager.PlayerPreferences.TimelineJumpSmallSize;

            TimelineJumpUnit unit = largeJump ? 
                PreferencesManager.PlayerPreferences.TimelineJumpLargeUnit :
                PreferencesManager.PlayerPreferences.TimelineJumpSmallUnit;

            long targetTimestamp = currentTimestamp;
            bool showToast = true;
            if (unit == TimelineJumpUnit.SnapPercent)
            {
                targetTimestamp = SnapToPercent(value, forward, showToast);
            }
            else
            {
                targetTimestamp = JumpByTime(value, forward, unit, showToast);
            }

            // Clamp to working zone.
            bool eof = false;
            targetTimestamp = Math.Max(targetTimestamp, workingZone.Start);
            if (targetTimestamp > workingZone.End)
            {
                eof = true;
                targetTimestamp = workingZone.End;
            }

            if (wasPlaying && !eof)
            {
                // Make sure we go to the new location before restarting playback.
                PresentFrame(targetTimestamp, true);
                EnsurePlaying();
            }
            else
            {
                PresentFrame(targetTimestamp, true);
            }

            // Finally, show the toast message.
            m_MessageToaster.Show();
        }


        /// <summary>
        /// Jump to the next/previous step point on the timeline.
        /// </summary>
        private long SnapToPercent(float stepSizePercent, bool forward, bool showToast)
        {
            double range = Math.Round(workingZone.End - workingZone.Start + m_FrameServer.VideoReader.Info.AverageTimeStampsPerFrame);
            double steps = 100 / stepSizePercent;
            double step = stepSizePercent / 100.0;
            double currentNormalized = (currentTimestamp - workingZone.Start) / range;
            double currentIndex = currentNormalized * steps;
            double roundedStep = Math.Round(currentIndex);
            double epsilon = m_FrameServer.VideoReader.Info.AverageTimeStampsPerFrame / range / step;
            if (Math.Abs(currentIndex - roundedStep) < epsilon)
            {
                currentIndex = roundedStep;
            }
            
            double snapIndex = forward ? Math.Floor(currentIndex) + 1 : Math.Ceiling(currentIndex) - 1;
            snapIndex = Math.Max(Math.Min(snapIndex, steps), 0);
            long snappedTimestamp = workingZone.Start + (long)Math.Round(snapIndex * step * range);
            double snapPercent = snapIndex * stepSizePercent;
            
            log.DebugFormat("Snap to percent. Current: {0}%. Snapped: {1}%.",
                currentNormalized * stepSizePercent, snapPercent);

            if (showToast)
            {
                string message = "";
                HorizontalAlignment alignment = HorizontalAlignment.Center;
                if (forward)
                {
                    message = string.Format("{0:0}%", snapPercent);
                    alignment = HorizontalAlignment.Right;
                }
                else
                {
                    message = string.Format("{0:0}%", snapPercent);
                    alignment = HorizontalAlignment.Left;
                }

                m_MessageToaster.Configure(message, 750, alignment);
            }

            return snappedTimestamp;
        }

        private long JumpByTime(float value, bool forward, TimelineJumpUnit unit, bool showToast)
        {
            float sign = forward ? 1.0f : -1.0f;
            double deltaTimestamps = 0;
            string unitStr = "";
            switch (unit)
            {
                case TimelineJumpUnit.Second:
                {
                    double seconds = value * m_FrameServer.Metadata.HighSpeedFactor;
                    deltaTimestamps = seconds * m_FrameServer.VideoReader.Info.AverageTimeStampsPerSeconds;
                    unitStr = "s";
                    break;
                }
                case TimelineJumpUnit.Millisecond:
                {
                    double seconds = (value / 1000) * m_FrameServer.Metadata.HighSpeedFactor;
                    deltaTimestamps = seconds * m_FrameServer.VideoReader.Info.AverageTimeStampsPerSeconds;
                    unitStr = "ms";
                    break;
                }
                case TimelineJumpUnit.Frame:
                {
                    deltaTimestamps = Math.Ceiling(value) * m_FrameServer.VideoReader.Info.AverageTimeStampsPerFrame;
                    unitStr = "f";
                    break;
                }
            }

            long newTimestamp = (long)Math.Round(currentTimestamp + (sign * deltaTimestamps));
            newTimestamp = Math.Min(Math.Max(newTimestamp, workingZone.Start), workingZone.End);
            bool changed = newTimestamp != currentTimestamp;
            
            if (showToast && changed)
            {
                // Send a toast message on the side.
                // Accumulate the value if we are already showing the toast and
                // still going in the same direction and same unit.
                if (m_MessageToaster.Enabled && 
                    Math.Sign(jumpByTimeAcc) == sign &&
                    jumpByTimeLastUnit == unit)
                {
                    jumpByTimeAcc += (sign * value);
                }
                else
                {
                    jumpByTimeAcc = (sign * value);
                    jumpByTimeLastUnit = unit;
                }

                string message = "";
                HorizontalAlignment alignment = HorizontalAlignment.Center;
                if (jumpByTimeAcc > 0)
                {
                    message = string.Format("+{0:0.###} {1}", jumpByTimeAcc, unitStr);
                    alignment = HorizontalAlignment.Right;
                }
                else
                {
                    message = string.Format("-{0:0.###} {1}", -jumpByTimeAcc, unitStr);
                    alignment = HorizontalAlignment.Left;
                }

                m_MessageToaster.Configure(message, 750, alignment);
            }

            return newTimestamp;   
        }

        /// <summary>
        /// Signal this screen as the active one, stop playback and raise pause event.
        /// </summary>
        private void BeforeManualMove()
        {
            OnPoke();
            StopPlaying(false);
            RaisePauseAsked();
        }

        public void OnButtonPlay()
        {
            //--------------------------------------------------------------
            // This function is accessed from ScreenManager.
            // Eventually from a worker thread. (no SetAsActiveScreen here).
            //--------------------------------------------------------------
            if (!m_FrameServer.Loaded)
                return;

            if (m_FrameServer.Metadata.DrawingInitializing)
                return;

            if (isCurrentlyPlaying)
            {
                StopPlaying();
                RaisePauseAsked();
            }
            else
            {
                buttonPlay.Image = Resources.flatpause3b;
                StartMultimediaTimer(currentTimestamp);
                PlayStarted?.Invoke(this, EventArgs.Empty);
            }
        }

        /// <summary>
        /// Make sure we are playing.
        /// Does not raise the play asked event.
        /// Used for continuing playback after a jump or synchronization.
        /// </summary>
        public void EnsurePlaying()
        {
            if (!m_FrameServer.Loaded || m_FrameServer.Metadata.DrawingInitializing || isCurrentlyPlaying)
                return;

            buttonPlay.Image = Resources.flatpause3b;
            StartMultimediaTimer(currentTimestamp);
        }

        public void Common_MouseWheel(object sender, MouseEventArgs e)
        {
            // MouseWheel was recorded on one of the controls.
            int steps = e.Delta * SystemInformation.MouseWheelScrollLines / 120;
            bool isAlt = (ModifierKeys & Keys.Alt) == Keys.Alt;
            bool isCtrl = (ModifierKeys & Keys.Control) == Keys.Control;

            if (videoFilterIsActive && isAlt)
            {
                PointF descaledMouse = m_FrameServer.ImageTransform.Untransform(e.Location);
                m_FrameServer.Metadata.ActiveVideoFilter.Scroll(steps, descaledMouse, ModifierKeys);
                DoInvalidate();
            }
            else if (isCtrl)
            {
                if (steps > 0)
                    IncreaseDirectZoom(e.Location);
                else
                    DecreaseDirectZoom(e.Location);

            }
            else if (isAlt)
            {
                if (steps > 0)
                    IncreaseSyncAlpha();
                else
                    DecreaseSyncAlpha();
            }
            else
            {
                if (steps > 0)
                {
                    buttonGotoNext_Click(null, EventArgs.Empty);
                }
                else
                {
                    // Shift + Left on first => loop backward.
                    if (((ModifierKeys & Keys.Shift) == Keys.Shift) && currentTimestamp <= workingZone.Start)
                        buttonGotoLast_Click(null, EventArgs.Empty);
                    else
                        buttonGotoPrevious_Click(null, EventArgs.Empty);
                }
            }
        }
        #endregion

        #region Working zone UI
        private void BtnTimeOrigin_Click(object sender, EventArgs e)
        {
            MarkTimeOrigin();
        }

        private void MarkTimeOrigin()
        {
            // Set time origin to current time.
            log.DebugFormat("Changing time origin from player. {0} -> {1}.", m_FrameServer.Metadata.TimeOrigin, currentTimestamp);

            m_FrameServer.Metadata.TimeOrigin = currentTimestamp;
            trkFrame.UpdateMetadata(m_FrameServer.Metadata);
            UpdateCurrentPositionLabels(currentTimestamp);
            sidePanelKeyframes.UpdateTimecodes();
            if (videoFilterIsActive)
                m_FrameServer.Metadata.ActiveVideoFilter.UpdateTimeOrigin(m_FrameServer.Metadata.TimeOrigin);

            // Keyframes that don't have a custom name use the relative time
            // as their label in the UI so we must update them here.
            UpdateKeyframeControls();
            RefreshKinematicsPanelTimes();

            // This will update the timecode on any clock object still using the overall time origin.
            DoInvalidate();

            TimeOriginChanged?.Invoke(this, EventArgs.Empty);
        }

        private void trkSelection_SelectionChanging(object sender, EventArgs e)
        {
            if (!m_FrameServer.Loaded)
                return;
            
            StopPlaying();
            RaisePauseAsked();

            // Update selection timestamps and labels.
            UpdateWorkingZoneDataFromControl();
            UpdateSelectionLabels();

            // Update the frame tracker internal timestamps (including position if needed).
            trkFrame.SetBounds(workingZone, m_FrameServer.VideoReader.Info.AverageTimeStampsPerFrame);
        }

        private void trkSelection_SelectionChanged(object sender, EventArgs e)
        {
            // Actual update.
            if (!m_FrameServer.Loaded)
                return;
            
            UpdateWorkingZoneDataFromControl();
            UpdateWorkingZone(CacheLoadMode.Keep);

            AfterWorkingZoneChanged();
        }

        private void trkSelection_TargetAcquired(object sender, EventArgs e)
        {
            // User clicked inside selection: Jump to position.
            if (!m_FrameServer.Loaded)
                return;

            BeforeManualMove();         
            PresentFrame(trkSelection.SelPos);
        }
        private void btn_HandlersLock_Click(object sender, EventArgs e)
        {
            // Lock the selection handlers.
            if (m_FrameServer.Loaded)
            {
                selectionIsLocked = !selectionIsLocked;
                trkSelection.SelLocked = selectionIsLocked;

                // Update UI accordingly.
                if (selectionIsLocked)
                {
                    btn_HandlersLock.Image = Resources.primselec_locked3;
                    toolTips.SetToolTip(btn_HandlersLock, ScreenManagerLang.LockSelectionUnlock);
                }
                else
                {
                    btn_HandlersLock.Image = Resources.primselec_unlocked3;
                    toolTips.SetToolTip(btn_HandlersLock, ScreenManagerLang.LockSelectionLock);
                }
            }
        }
        private void btnSetHandlerLeft_Click(object sender, EventArgs e)
        {
            if (!m_FrameServer.Loaded || selectionIsLocked)
                return;
            
            trkSelection.SelStart = currentTimestamp;

            UpdateWorkingZoneDataFromControl();
            UpdateSelectionLabels();
            UpdateWorkingZone(CacheLoadMode.Keep);
            trkFrame.SetBounds(workingZone, m_FrameServer.VideoReader.Info.AverageTimeStampsPerFrame);

            AfterWorkingZoneChanged();
        }

        private void btnSetHandlerRight_Click(object sender, EventArgs e)
        {
            if (!m_FrameServer.Loaded || selectionIsLocked)
                return;

            trkSelection.SelEnd = currentTimestamp;
            
            UpdateWorkingZoneDataFromControl();
            UpdateSelectionLabels();
            UpdateWorkingZone(CacheLoadMode.Keep);
            trkFrame.SetBounds(workingZone, m_FrameServer.VideoReader.Info.AverageTimeStampsPerFrame);
            
            AfterWorkingZoneChanged();
        }

        private void btnHandlersReset_Click(object sender, EventArgs e)
        {
            // Reset both selection sentinels to their max values.
            if (!m_FrameServer.Loaded || selectionIsLocked)
                return;
            
            trkSelection.Reset();
         
            UpdateWorkingZoneDataFromControl();
            UpdateSelectionLabels();

            // Force the reloading of all frames.
            // Note: We could just add the missing frames on both sides,
            // but we use this button as a manual "reset" button.
            UpdateWorkingZone(CacheLoadMode.Reload);
            trkFrame.SetBounds(workingZone, m_FrameServer.VideoReader.Info.AverageTimeStampsPerFrame);

            AfterWorkingZoneChanged();
        }

        private void UpdateSelectionLabels()
        {
            long start = 0;
            double duration = 0;

            if (m_FrameServer.Loaded)
            {
                start = workingZone.Start - firstTimestamp;
                duration = Math.Round(workingZone.End - workingZone.Start + m_FrameServer.VideoReader.Info.AverageTimeStampsPerFrame);
            }

            string startTimecode = m_FrameServer.TimeStampsToTimecode(start, TimeType.Absolute, timecodeFormat, true);
            lblSelStartSelection.Text = "◢ " + startTimecode;

            if (m_FrameServer.VideoReader != null)
            {
                duration = Math.Round(duration - m_FrameServer.VideoReader.Info.AverageTimeStampsPerFrame);
            }

            string durationTimecode = m_FrameServer.TimeStampsToTimecode((long)duration, TimeType.Duration, timecodeFormat, true);
            int right = lblSelDuration.Right;
            lblSelDuration.Text = "[" + durationTimecode + "]";
            lblSelDuration.Left = right - lblSelDuration.Width;
        }
        private void UpdateWorkingZoneDataFromControl()
        {
            if (workingZone.Start == trkSelection.SelStart && workingZone.End == trkSelection.SelEnd)
                return;

            // Time origin: we try to maintain user-defined time origin,
            // but we don't want the origin to stay at the video zero when the zone changes.
            // Check if we were previously aligned with the start of the zone, if so, keep it that way,
            // otherwise keep the absolute value.
            if (m_FrameServer.Metadata.TimeOrigin == workingZone.Start)
            {
                m_FrameServer.Metadata.TimeOrigin = trkSelection.SelStart;
            }

            workingZone = new VideoSection(trkSelection.SelStart, trkSelection.SelEnd);
            UpdateKinematicsPanelSeekRange();
        }

        private void AfterWorkingZoneChanged()
        {
            // Update everything as if we moved the handlers manually.
            m_FrameServer.Metadata.SelectionStart = workingZone.Start;
            m_FrameServer.Metadata.SelectionEnd = workingZone.End;

            UpdateFramesMarkers();

            OnPoke();
            RaiseSelectionChanged(true);

            // Update current image and keyframe status (enabled and relative time code).
            //UpdateFramePrimarySelection();
            UpdateKeyframeControls();
            ActivateKeyframe(currentTimestamp);
            RefreshKinematicsPanelTimes();
        }
        #endregion

        #region Kinematics panel
        /// <summary>
        /// Create the kinematics panel below the video.
        /// The controls are added in code rather than in the designer file to keep the change isolated.
        /// They are docked at the bottom of the viewport area, next to panelCenter which is docked Fill.
        /// </summary>
        private void InitializeKinematicsPanel()
        {
            kinematicsPanel = new KinematicsPanel();
            kinematicsPanel.Dock = DockStyle.Bottom;
            kinematicsPanel.Height = 180;
            kinematicsPanel.Visible = false;
            kinematicsPanel.CloseAsked += (s, e) => HideKinematicsPanel();
            kinematicsPanel.SeekAsked += KinematicsPanel_SeekAsked;

            kinematicsSplitter = new Splitter();
            kinematicsSplitter.Dock = DockStyle.Bottom;
            kinematicsSplitter.Height = 4;
            kinematicsSplitter.MinSize = 80;
            kinematicsSplitter.Visible = false;

            // Docking is resolved in reverse order of addition:
            // the panel ends up at the very bottom, the splitter right above it and panelCenter fills the rest.
            splitViewport_Properties.Panel1.Controls.Add(kinematicsSplitter);
            splitViewport_Properties.Panel1.Controls.Add(kinematicsPanel);
        }

        /// <summary>
        /// Show the kinematics panel if it is hidden, then select the track if one is passed.
        /// Without a track the panel keeps its current selection or picks a trajectory itself.
        /// </summary>
        private void ShowKinematicsPanel(DrawingTrack track)
        {
            if (kinematicsPanel == null)
                return;

            if (!kinematicsPanel.Visible)
            {
                kinematicsPanel.SetMetadata(m_FrameServer.Metadata);
                kinematicsPanel.SetSeekRange(workingZone.Start, workingZone.End);
                kinematicsSplitter.Visible = true;
                kinematicsPanel.Visible = true;
            }

            if (track != null)
                kinematicsPanel.SelectTrack(track);

            kinematicsPanel.UpdateCursor(currentTimestamp);
            btnToggleKinematicsPanel.Checked = true;
        }

        /// <summary>
        /// Show or hide the kinematics panel, from the drawings toolbar.
        /// </summary>
        private void ToggleKinematicsPanel()
        {
            if (kinematicsPanel == null)
                return;

            if (kinematicsPanel.Visible)
                HideKinematicsPanel();
            else
                ShowKinematicsPanel(null);
        }

        /// <summary>
        /// Pass the working zone to the kinematics panel so seeking from the plot stays inside it.
        /// </summary>
        private void UpdateKinematicsPanelSeekRange()
        {
            if (kinematicsPanel != null)
                kinematicsPanel.SetSeekRange(workingZone.Start, workingZone.End);
        }

        /// <summary>
        /// The time origin or the time mapping changed: the times of the trajectories shift,
        /// rebuild the plot so the x-axis keeps matching the main timeline. The zoom is kept.
        /// </summary>
        private void RefreshKinematicsPanelTimes()
        {
            if (kinematicsPanel != null && kinematicsPanel.Visible)
                kinematicsPanel.UpdateTrackList();
        }

        /// <summary>
        /// A trajectory changed (name, style, data or tracking status): update its name in the drop-down
        /// and, if it is the one shown, its color and data. The zoom of the plot is kept.
        /// </summary>
        private void RefreshKinematicsPanel(AbstractDrawing drawing)
        {
            if (kinematicsPanel == null || !kinematicsPanel.Visible)
                return;

            DrawingTrack track = drawing as DrawingTrack;
            if (track == null)
                return;

            kinematicsPanel.AfterTrackChanged(track);
        }

        /// <summary>
        /// Tracking was started or stopped, from the tracking side panel, the context menu of the trajectory
        /// or automatically when the tracker loses the target. The kinematics are up to date at this point.
        /// The automatic stop happens inside the parallel tracking step, possibly on a worker thread,
        /// so the refresh is always posted to the UI thread and runs after the tracking step.
        /// </summary>
        private void Track_TrackingStatusChanged(object sender, EventArgs e)
        {
            DrawingTrack track = sender as DrawingTrack;
            if (track == null || !IsHandleCreated || IsDisposed)
                return;

            BeginInvoke((Action)(() => RefreshKinematicsPanel(track)));
        }

        /// <summary>
        /// The user clicked or dragged in the kinematics panel: move the playhead there, like the main timeline.
        /// </summary>
        private void KinematicsPanel_SeekAsked(object sender, TimeEventArgs e)
        {
            if (!m_FrameServer.Loaded)
                return;

            BeforeManualMove();

            if (e.Time != currentTimestamp)
                PresentFrame(e.Time);
        }

        private void HideKinematicsPanel()
        {
            if (kinematicsPanel == null)
                return;

            kinematicsPanel.Visible = false;
            kinematicsSplitter.Visible = false;
            kinematicsPanel.Clear();
            btnToggleKinematicsPanel.Checked = false;
        }
        #endregion

        #region Frame Tracker / Main timeline
        private void trkFrame_PositionChanging(object sender, TimeEventArgs e)
        {
            if (!interactiveFrameTracker)
                return;

            if (!m_FrameServer.Loaded)
                return;
            
            StopPlaying(false);

            if (trkFrame.Position != activePlayerState.ReferenceTimestamp)
            {
                PresentFrame(trkFrame.Position);
            }

            // Update image but try to not touch cursor, as the user is still manipulating it.
            // The position will be readjusted to the resolved timestamp later.
            lblTimeTip.Visible = true;
            UpdateCurrentPositionLabels(trkFrame.Position);
        }
        private void trkFrame_PositionChanged(object sender, TimeEventArgs e)
        {
            if (!m_FrameServer.Loaded)
                return;
            
            BeforeManualMove();

            // Temporary set the "resolved" timestamp to our position.
            //currentTimestamp = trkFrame.Position;

            // Final update to timestamps.
            if (trkFrame.Position != activePlayerState.ReferenceTimestamp)
            {
                PresentFrame(trkFrame.Position);
            }

            lblTimeTip.Visible = false;
        }
        private void trkFrame_KeyframeDropped(object sender, EventArgs e)
        {
            // A keyframe was dropped on the frame timeline.
            // By this point we should be on the target time.
            // This is now similar to the "move keyframe here" action.
            KeyframeControl_MoveToCurrentTimeAsked(sender, e);
        }

        private void UpdateCurrentPositionLabels(long timestamp)
        {
            // Note: among other places, this is run inside the playloop.
            string timecode = m_FrameServer.TimeStampsToTimecode(timestamp, TimeType.UserOrigin, timecodeFormat, true);
            lblTimeCode.Text = "▼ " + timecode;
            if (lblTimeTip.Visible)
            {
                lblTimeTip.Text = timecode;
                lblTimeTip.Left = trkFrame.CursorBlockCenter;
            }
        }

        /// <summary>
        /// Update the part of the UI showing the current time.
        /// Main timeline location, selection timeline,
        /// time tip, labels.
        /// </summary>
        private void UpdatePositionUI()
        {
            // Update markers and label for position.
            trkFrame.Position = currentTimestamp;
            trkFrame.Invalidate();
            trkSelection.SelPos = currentTimestamp;
            trkSelection.Invalidate();
            UpdateCurrentPositionLabels(currentTimestamp);

            if (kinematicsPanel != null && kinematicsPanel.Visible)
                kinematicsPanel.UpdateCursor(currentTimestamp);
        }

        private void PanelVideoControls_DragDrop(object sender, DragEventArgs e)
        {
            // Dropping a keyframe somewhere in the bottom part.
            trkFrame.Commit();

            // Handle the drop.
            object keyframeBox = e.Data.GetData(typeof(KeyframeBox));
            if (keyframeBox != null && keyframeBox is KeyframeBox)
            {
                KeyframeControl_MoveToCurrentTimeAsked(keyframeBox, EventArgs.Empty);
            }
        }

        private void PanelVideoControls_DragOver(object sender, DragEventArgs e)
        {
            // Dragging a keyframe anywhere on the video controls panel.
            // We turn the whole panel into a timeline.
            e.Effect = DragDropEffects.Move;
            trkFrame.Scrub();
        }
        #endregion

        #region Speed Slider
        private void sldrSpeed_ValueChanged(object sender, EventArgs e)
        {
            if (m_FrameServer.Loaded)
            {
                // Reset timer with new value.
                if (isCurrentlyPlaying)
                {
                    StopMultimediaTimer();
                    StartMultimediaTimer(currentTimestamp);
                }

                SpeedChanged?.Invoke(this, EventArgs.Empty);
            }

            UpdateSpeedLabel();
        }
        private void ChangeSpeed(bool large, bool up)
        {
            double sldrValue = timeMapper.ChangeSpeed(sldrSpeed.Value, large, up);
            sldrSpeed.Force(sldrValue);
        }
        private void lblSpeedTuner_DoubleClick(object sender, EventArgs e)
        {
            double sldrValue = timeMapper.GetInputForNominalSpeed();
            sldrSpeed.Force(sldrValue);
        }
        private void UpdateSpeedLabel()
        {
            double speedFactorReal = timeMapper.GetSpeedFactorReal(sldrSpeed.Value);
            double frameInterval = timeMapper.GetRealFrameInterval(sldrSpeed.Value);

            List<string> tokens = new List<string>();
            if (PreferencesManager.PlayerPreferences.SpeedLabelFactor)
            {
                if (speedFactorReal < 1.0)
                {
                    tokens.Add(string.Format(" {0:0}% ", speedFactorReal * 100));
                }
                else
                {
                    tokens.Add(string.Format(" {0:0.#}x ", speedFactorReal));
                }
            }

            if (PreferencesManager.PlayerPreferences.SpeedLabelFramerate)
            {
                tokens.Add(string.Format(" {0:0.##} fps ", 1000.0 / frameInterval));
            }

            string speedLabel = string.Join("|", tokens);

            lblSpeedTuner.Text = speedLabel;
        }
        #endregion

        #endregion

        #region Auto Stretch & Manual Resize

        /// <summary>
        /// Recompute the presentation size and replace resizers.
        /// If the operation is finished, signal the change to the reader and update the decoding size.
        /// Returns true if the reader has been invalidate and restarted already.
        /// Does NOT trigger a present frame by itself.
        /// </summary>
        private bool StretchSqueezeSurface(bool finished)
        {
            if (!m_FrameServer.Loaded)
                return false;

            double targetStretch = m_FrameServer.ImageTransform.Stretch;

            // If we have been forced to a different stretch (due to application resizing or minimizing),
            // make sure we aim for the user's last requested value.
            if (!m_fill && m_lastUserStretch != m_viewportManipulator.PresentationScale)
                targetStretch = m_lastUserStretch;

            // Stretch factor, zoom, or container size have been updated.
            // Update the presentation size and signal the change to the reader.
            // During the process, stretch may be forced to a different value.
            
            //m_viewportManipulator.Manipulate(panelCenter.Size, targetStretch, m_fill);
            //m_viewportManipulator.Manipulate2(panelCenter.Size, targetStretch, m_fill);
            m_viewportManipulator.Manipulate3(panelCenter.Size, targetStretch, m_fill);

            // Refactoring in progress. Ultimately only the displayRectangle will remain.
            pbSurfaceScreen.Location = m_viewportManipulator.RenderingLocation;
            pbSurfaceScreen.Size = m_viewportManipulator.RenderingSize;
            displayRectangle.Location = m_viewportManipulator.RenderingLocation;
            displayRectangle.Size = m_viewportManipulator.RenderingSize;
            ReplaceResizers();

            bool cacheInvalidated = false;
            if (finished)
            {
                // Signal the change to the reader.
                // This may stop the prebuffering thread.
                // The full cache mode should never be invalidated by this
                // since it's always using full reference size.

                // Memorize the timestamp and reload it after the decoding size change.
                long memoTimestamp = m_FrameServer.VideoReader.Current == null ?
                    workingZone.Start :
                    m_FrameServer.VideoReader.Current.Timestamp;

                cacheInvalidated = m_FrameServer.ChangePresentationSize(
                    m_viewportManipulator.RenderingSize, 
                    m_viewportManipulator.PresentationScale, 
                    m_viewportManipulator.ViewportFitScale);

                if (cacheInvalidated)
                {
                    m_FrameServer.VideoReader.RestartPrebuffering(memoTimestamp);
                }

                // Stretch is between the reference and what we draw.
                // Scale is between the reference and what we get from the reader.
                m_FrameServer.ImageTransform.Stretch = m_viewportManipulator.PresentationScale;
                m_FrameServer.ImageTransform.DecodingScale = m_FrameServer.VideoReader.Geometry.Scale;
            }

            return cacheInvalidated;
        }
        private void ReplaceResizers()
        {
            // The resizers are drawn on the panel center.

            ImageResizerSE.Left = displayRectangle.Right - (ImageResizerSE.Width / 2);
            ImageResizerSE.Top = displayRectangle.Bottom - (ImageResizerSE.Height / 2);

            ImageResizerSW.Left = displayRectangle.Left - (ImageResizerSW.Width / 2);
            ImageResizerSW.Top = displayRectangle.Bottom - (ImageResizerSW.Height / 2);

            ImageResizerNE.Left = displayRectangle.Right - (ImageResizerNE.Width / 2);
            ImageResizerNE.Top = displayRectangle.Top - (ImageResizerNE.Height / 2);

            ImageResizerNW.Left = displayRectangle.Left - ImageResizerNW.Width / 2;
            ImageResizerNW.Top = displayRectangle.Top - ImageResizerNW.Height / 2;
        }
        private void ToggleImageFillMode()
        {
            if (!m_fill)
            {
                m_fill = true;
            }
            else
            {
                // If the image doesn't fit in the container, we stay in fill mode.
                if (m_FrameServer.ImageTransform.Stretch >= 1)
                {
                    m_FrameServer.ImageTransform.Stretch = 1;
                    m_fill = false;
                }
            }

            ResetZoom(false);
        }
        private void ImageResizerSE_MouseMove(object sender, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left)
                return;

            int iTargetHeight = (ImageResizerSE.Top - displayRectangle.Top + e.Y);
            int iTargetWidth = (ImageResizerSE.Left - displayRectangle.Left + e.X);
            ManualResizeImage(iTargetWidth, iTargetHeight);
        }
        private void ImageResizerSW_MouseMove(object sender, MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left)
            {
                int iTargetHeight = (ImageResizerSW.Top - displayRectangle.Top + e.Y);
                int iTargetWidth = displayRectangle.Width + (displayRectangle.Left - (ImageResizerSW.Left + e.X));
                ManualResizeImage(iTargetWidth, iTargetHeight);
            }
        }
        private void ImageResizerNW_MouseMove(object sender, MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left)
            {
                int iTargetHeight = displayRectangle.Height + (displayRectangle.Top - (ImageResizerNW.Top + e.Y));
                int iTargetWidth = displayRectangle.Width + (displayRectangle.Left - (ImageResizerNW.Left + e.X));
                ManualResizeImage(iTargetWidth, iTargetHeight);
            }
        }
        private void ImageResizerNE_MouseMove(object sender, MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left)
            {
                int iTargetHeight = displayRectangle.Height + (displayRectangle.Top - (ImageResizerNE.Top + e.Y));
                int iTargetWidth = (ImageResizerNE.Left - displayRectangle.Left + e.X);
                ManualResizeImage(iTargetWidth, iTargetHeight);
            }
        }
        private void ManualResizeImage(int _iTargetWidth, int _iTargetHeight)
        {
            Size targetSize = new Size(_iTargetWidth, _iTargetHeight);
            if (!targetSize.FitsIn(panelCenter.Size))
                return;

            Size referenceSize = m_FrameServer.VideoReader.Geometry.ReferenceSize;

            if (!m_bManualSqueeze && !referenceSize.FitsIn(targetSize))
            {
                return;
            }

            // Area of the original size is sticky on the inside.
            if (!referenceSize.FitsIn(targetSize) &&
               (referenceSize.Width - _iTargetWidth < 40 &&
                referenceSize.Height - _iTargetHeight < 40))
            {
                _iTargetWidth = referenceSize.Width;
                _iTargetHeight = referenceSize.Height;
            }

            if (!m_MinimalSize.FitsIn(targetSize))
                return;

            double fHeightFactor = ((_iTargetHeight) / (double)referenceSize.Height);
            double fWidthFactor = ((_iTargetWidth) / (double)referenceSize.Width);

            m_FrameServer.ImageTransform.Stretch = (fWidthFactor + fHeightFactor) / 2;
            m_fill = false;
            m_lastUserStretch = m_FrameServer.ImageTransform.Stretch;

            StretchSqueezeSurface(false);
            DoInvalidate();
        }
        private void Resizers_MouseDoubleClick(object sender, MouseEventArgs e)
        {
            ToggleImageFillMode();
        }
        private void Resizers_MouseUp(object sender, MouseEventArgs e)
        {
            ResizeFinished();
        }

        /// <summary>
        /// Resize the image in the viewport based on current presentation geometry.
        /// May trigger a decoding size change at the reader level.
        /// </summary>
        private void ResizeFinished()
        {
            if (!m_FrameServer.Loaded)
                return;

            bool cacheInvalidated = StretchSqueezeSurface(true);

            m_FrameServer.Metadata.ResizeFinished();
            if (cacheInvalidated)
            {
                PresentFrame(currentTimestamp);
            }
            else
            {
                // Make sure we always refresh the image.
                DoInvalidate();
            }
        }

        /// <summary>
        /// Allow or disallow prescaling depending on current player state and prefs.
        /// Prescaling is not compatible with tracking or video export.
        /// </summary>
        private void UpdateAllowPreScaling()
        {
            if (!m_FrameServer.Loaded)
                return;

            bool wasAllowed = allowPreScaling;

            allowPreScaling = 
                !saveInProgress && 
                !m_FrameServer.Metadata.AnyTracking &&
                PreferencesManager.PlayerPreferences.EnablePreviewScaling;

            // Note: only do the resize update if the status has changed, 
            // otherwise it will go recursive and stack overflows.

            bool hasChanged = wasAllowed != allowPreScaling;

            if (!hasChanged)
                return;
            
            log.DebugFormat("Prescaling is now {0} in the player.", allowPreScaling ? "ALLOWED" : "DISALLOWED");

            long memoTimestamp = m_FrameServer.VideoReader.Current == null ?
                workingZone.Start :
                m_FrameServer.VideoReader.Current.Timestamp;

            bool cacheInvalidated = m_FrameServer.ChangeAllowPrescaling(allowPreScaling);
            if (cacheInvalidated)
            {
                m_FrameServer.VideoReader.RestartPrebuffering(memoTimestamp);
            }

            ResizeFinished();
        }
        #endregion

        #region Timers & Playloop

        /// <summary>
        /// Start playback.
        /// </summary>
        private void StartMultimediaTimer(long startTimestamp)
        {
            ActivateKeyframe(-1);
            dropWatcher.Restart();
            loopWatcher.Restart();

            Application.Idle += Application_Idle;
            m_FrameServer.Metadata.PauseAutosave();
            if (m_FrameServer.VideoReader.Current != null && 
                m_FrameServer.VideoReader.DecodingMode == VideoDecodingMode.OnDemand)
            {
                m_FrameServer.VideoReader.RestartPrebuffering(m_FrameServer.VideoReader.Current.Timestamp);
            }

            // Time keeping.
            // The timer itself doesn't need to be high frequency.
            // We translate from elapsed real clock time to elapsed video time based on the playback speed.
            // Cap it at the monitor refresh rate.
            double playbackFrameInterval = timeMapper.GetRealFrameInterval(sldrSpeed.Value);
            uint refreshInterval = (uint)Math.Round(Math.Max(playbackFrameInterval, (1000.0 / monitorRefreshRate)));
            
            log.DebugFormat("Starting playback on [{0}]. Frame interval:{1:0.000} ms, refresh interval:{2} ms.",
                startTimestamp, playbackFrameInterval, refreshInterval);

            // Allow or disallow frame skipping based on preferences and whether we are tracking.
            bool allowFrameSkipping = 
                PreferencesManager.PlayerPreferences.EnableFrameSkipping && 
                !m_FrameServer.Metadata.AnyTracking;

            m_FrameServer.VideoReader.UpdateAllowFrameSkipping(allowFrameSkipping);

            // Snapshot the playback state and publish it to the reader.
            // This is a synchronous request, it can only come back after the decoder is relocated
            // to the start of the playback. This is important for wrapping around the end of the
            // working zone, as the first frame might be in the middle of a GOP and take some time 
            // to get there.
            bool synchronous = true;
            PlayerState state = new PlayerState(
                GetNextPlayerStateId(),
                PlayerAction.Playback,
                synchronous,
                startTimestamp,
                playbackFrameInterval,
                refreshInterval);

            SubmitPlaybackRequest(state);

            if (m_FrameServer.VideoReader.Current != null)
            {
                currentTimestamp = m_FrameServer.VideoReader.Current.Timestamp;
            }
            else
            {
                currentTimestamp = startTimestamp;
            }


            // Publish the sync mark for both player and decoder to independently compute elapsed time.
            m_FrameServer.VideoReader.StartPlaybackEpoch = Stopwatch.GetTimestamp();
            
            isCurrentlyPlaying = true;
            renderingDrops = 0;
            uint eventType = NativeMethods.TIME_PERIODIC | NativeMethods.TIME_KILL_SYNCHRONOUS;
            multimediaTimerID = NativeMethods.timeSetEvent(refreshInterval, refreshInterval, timerCallback, UIntPtr.Zero, eventType);
        }

        /// <summary>
        /// Stop the playback timer.
        /// Does not create a player request by itself, the caller is responsible
        /// for this as it knows whether the playback is really being stopped
        /// or just briefly paused while we change the framerate or go back to the start.
        /// </summary>
        private void StopMultimediaTimer()
        {
            if (multimediaTimerID != 0)
            {
                NativeMethods.timeKillEvent(multimediaTimerID);
            }

            multimediaTimerID = 0;
            isCurrentlyPlaying = false;
            Application.Idle -= Application_Idle;
            m_FrameServer.Metadata.UnpauseAutosave();

            // Whoever called this should move the playhead to the right place if needed.
            
            log.DebugFormat("Avg frame time: {0:0.000} ms. <<<<<<<<<", loopWatcher.Average);
        }

        /// <summary>
        /// Compute expected timestamp for the next frame to be presented. 
        /// </summary>
        private double GetPlaybackElapsedTimestamps()
        {
            if (activePlayerState.Action != PlayerAction.Playback)
            {
                return 0;
            }

            double avgtspf = m_FrameServer.VideoReader.Info.AverageTimeStampsPerFrame;
            long now = Stopwatch.GetTimestamp();
            double realElapsedSeconds = (double)(now - m_FrameServer.VideoReader.StartPlaybackEpoch) / Stopwatch.Frequency;
            double elapsedFrames = realElapsedSeconds * 1000.0 / activePlayerState.PlaybackFrameInterval;
            double elapsedTimestamps = elapsedFrames * avgtspf;

            return elapsedTimestamps;
        }
        
        private void MultimediaTimer_Tick(uint uTimerID, uint uMsg, UIntPtr dwUser, UIntPtr dw1, UIntPtr dw2)
        {
            if (!m_FrameServer.Loaded)
                return;

            //------------------------------
            // Runs in the playback timer thread.
            //------------------------------

            lock (lockBusyRendering)
            {
                // Bail out if busy.
                if (isBusyRendering)
                {
                    renderingDrops++;
                    return;
                }

                // The flag will be set to false in the Application.Idle event handler or when pausing playback.
                isBusyRendering = true;

                // Recomputing the target timestamp is done later on the UI thread
                // to account for any delay between posting and execution.
                BeginInvoke((Action)delegate { PresentPlayback(); });
            }
        }

        /// <summary>
        /// Present the next frame to be rendered during playback based on the current time.
        /// </summary>
        private void PresentPlayback()
        {
            //------------------------------
            // Runs in UI thread, in the context of playback.
            //------------------------------
            timeWatcher.Restart();

            if (!isCurrentlyPlaying)
            {
                // Playback was stopped while the multimedia timer thread was asleep.
                return;
            }

            //-------------------------------------------------------------
            // Frame skipping policy.
            //
            // We have two modes of operation:
            // 1. frame skipping: we compute the expected timestamp based on the elapsed time and jump to it.
            // 2. frame by frame: we just move to the next frame in the cache, regardless of the expected timestamp.
            // 
            // The second mode is mandatory if we are tracking, to ensure contiguity.
            // Since we ONLY send MoveNext() requests, we are guaranteed that the 
            // cache is contiguous and we don't have to worry about missing frames and the
            // sparsness of the prebuffer.
            //
            // The result is that the playback speed ignores the speed slider and just 
            // process frames as fast as it can, (still based on the multimedia timer 
            // interval).
            //
            // In frame skipping mode, both the player and the decoder compute the expected timestamp
            // based on the elapsed time and the playback speed.
            // The decoder will apply its own frame skipping heuristics and decide to not store some 
            // frames in the cache, not decode B-frames, or even seek ahead by several frames, in 
            // an attempt to mainain the correct playback speed.
            //-------------------------------------------------------------

            long oldTimestamp = currentTimestamp;

            bool isTracking = m_FrameServer.Metadata.AnyTracking;
            bool allowFrameSkipping = PreferencesManager.PlayerPreferences.EnableFrameSkipping;

            if (allowFrameSkipping && !isTracking)
            {
                // Frame skipping mode:
                // - On the player side we may drop frames during rendering and
                //   the next request will try to catch up.
                // - On the decoder side it compares the expected timestamp of the player
                //   with what it is able to decode + store in the cache, and applies various
                //   levels of frame skipping based on the lag.
                double elapsedTimestamps = GetPlaybackElapsedTimestamps();
                long expectedTimestamp = (long)Math.Round(activePlayerState.ReferenceTimestamp + elapsedTimestamps);

                // Bail out if we are already there somehow.
                if (expectedTimestamp == currentTimestamp)
                {
                    return;
                }

                // Detect EOF based on projected timestamp.
                // Note that this means that if the decoder is late it will wrap around from
                // a location that is not at the end of the working zone. 
                if (expectedTimestamp > workingZone.End)
                {
                    EOFDuringPlayback();
                    return;
                }

                // Get the best cached frame for the expected timestamp.
                // It may be late but that's ok, we are in "best effort" mode.
                m_FrameServer.VideoReader.MoveTo(expectedTimestamp);
            }
            else
            {
                // Contiguous frame by frame mode.
                // Disregard synchronization with the clock.

                // Detect EOF based on current frame.
                long expectedTimestamp = (long)(currentTimestamp + m_FrameServer.VideoReader.Info.AverageTimeStampsPerFrame);
                if (expectedTimestamp > workingZone.End)
                {
                    EOFDuringPlayback();
                    return;
                }

                m_FrameServer.VideoReader.MoveNext();
            }

            // Bail out on error.
            if (m_FrameServer.VideoReader.Current == null)
            {
                return;
            }

            // Update to the resolved timestamp.
            currentTimestamp = m_FrameServer.VideoReader.Current.Timestamp;
            
            if (videoFilterIsActive)
            {
                m_FrameServer.Metadata.ActiveVideoFilter.UpdateTime(currentTimestamp);
            }

            // Perform the tracking step (tracks and camera).
            // This updates the tracks based on their stored data or performs
            // the tracking for the active tracks.
            ComputeOrStopTracking(isTracking);

            DoInvalidate();



            UpdatePositionUI();

            ReportForSyncMerge();

            // In dual playback, double check if we have looped back.
            // Just go to start, the dual player is responsible for restarting.
            if (isSynchronized && currentTimestamp < oldTimestamp)
            {
                StopPlaying();
                PresentFrame(workingZone.Start);
            }
        }

        /// <summary>
        /// EOF reached during playback or dual playback.
        /// Stop tracking and playback, go back to the start and restart playing.
        /// </summary>
        private void EOFDuringPlayback()
        {
            m_FrameServer.Metadata.StopAllTracking();

            bool loopPlayback = PreferencesManager.PlayerPreferences.LoopPlayback;

            if (isSynchronized)
            {
                // Stop and wait at start.
                StopPlaying(false);
                PresentFrame(workingZone.Start, true);
            }
            else if (loopPlayback)
            {
                // Stop and restart.
                StopMultimediaTimer();
                StartMultimediaTimer(workingZone.Start);
            }
            else
            {
                // Stop and wait at end.
                StopPlaying(false);
                PresentFrame(workingZone.End, true);
            }
        }
        
        /// <summary>
        /// Update tracks and trackable drawings for the new timestamp.
        /// At the end of this all drawings bound to tracks must have been 
        /// updated to the underlying position from the track, even if we are not actively tracking.
        /// This handles both object tracking and camera tracking.
        /// </summary>
        private void ComputeOrStopTracking(bool contiguous)
        {
            // Subtlety: when at least one track is actively tracking we go through 
            // the tracking step in a parallel-for. In this case all the points in all trackable drawings
            // are updated via this loop, whether they are actively tracking or not.
            // (updated means synched to the track data at that timestamp).
            // This is done in `PerformTracking()`.
            //
            // When no track is actively tracking, we sync the drawings to the tracks sequentially.
            // This is done in `SyncTrackableDrawings()`.
            //
            // If we have camera tracking active, we must go through all trackable points again,
            // and apply the camera transform to them (only if they are not doing object tracking).
            // This is done in `CameraTrackingStep`.
            // At the end of this function all trackable drawings are up to date with the current timestamp.

            if (m_FrameServer.VideoReader.Current == null)
            {
                return;
            }

            long timestamp = m_FrameServer.VideoReader.Current.Timestamp;

            if (!m_FrameServer.Metadata.AnyTracking)
            {
                m_FrameServer.Metadata.BeforeTrackingStep(timestamp);
                m_FrameServer.Metadata.SyncTrackableDrawings(timestamp);
                m_FrameServer.Metadata.CameraTrackingStep();

                sidePanelTracking.UpdateContent();
                return;
            }

            if (contiguous)
            {
                m_FrameServer.Metadata.BeforeTrackingStep(timestamp);
                m_FrameServer.Metadata.PerformTracking(m_FrameServer.VideoReader.Current);
                m_FrameServer.Metadata.CameraTrackingStep();
            }
            else
            {
                m_FrameServer.Metadata.StopAllTracking();

                m_FrameServer.Metadata.BeforeTrackingStep(timestamp);
                m_FrameServer.Metadata.SyncTrackableDrawings(timestamp);
                m_FrameServer.Metadata.CameraTrackingStep();
            }

            sidePanelTracking.UpdateContent();
            UpdateFramesMarkers();

            // If a track fails stop the playback immediately so the user can 
            // fix the problem without letting the tracking go rogue.
            if (isCurrentlyPlaying && m_FrameServer.Metadata.AnyTrackFailed())
            {
                StopPlaying();
            }

            UpdateAllowPreScaling();
        }

        private void Application_Idle(object sender, EventArgs e)
        {
            // This event fires when the window has consumed all its messages.
            // Forcing the rendering to synchronize with this event allows
            // the UI to have a chance to process non-rendering related events like
            // button clicks, mouse move, etc.
            lock (lockBusyRendering)
            {
                isBusyRendering = false;
                renderingDrops = 0;
            }

            timeWatcher.LogTime("Back to idleness");
            //m_TimeWatcher.DumpTimes();
            loopWatcher.AddLoopTime(timeWatcher.RawTime("Back to idleness"));
        }

        /// <summary>
        /// Create and post a player state that asks the reader to move to the passed timestamp,
        /// or the closest it has in store.
        /// 
        /// If synchronous is false this typically doesn't triggers a decode, 
        /// the frame should already be waiting in a cache.
        /// 
        /// If the frame needs to be exact and/or needs to be available when control is returned,
        /// pass forceSynchronous = true.
        /// 
        /// This is only called for frame by frame navigation. For playback see PresentPlayback().
        /// </summary>
        private void PresentFrame(long targetTimestamp, bool forceSynchronous = false, [CallerMemberName] string caller = "")
        {
            if (!m_FrameServer.VideoReader.Loaded)
                return;

            targetTimestamp = Math.Min(targetTimestamp, workingZone.End);

            PlayerState state = new PlayerState(
                GetNextPlayerStateId(),
                PlayerAction.Timestamp,
                forceSynchronous,
                targetTimestamp);
            
            log.DebugFormat("PresentFrame. Target: [~{0}]. Current: [{1}]. Sync: {2}. Mode: {3}. Caller: {4}.", 
                targetTimestamp, 
                currentTimestamp, 
                forceSynchronous, 
                m_FrameServer.VideoReader.DecodingMode,
                caller);

            bool acquired = false;

            if (!forceSynchronous && isTimestampRequestInFlight)
            {
                log.DebugFormat("Queuing player request #{0} (inFlight=#{1}).", state.Id, activePlayerState.Id);
                pendingPlayerState = state;
                acquired = false;
            }
            else
            {
                acquired = SubmitTimestampRequest(state);
            }

            if (acquired)
            {
                AfterFrameAcquired(state);
            }
        }

        /// <summary>
        /// Same as PresentFrame but for next/previous type requests.
        /// </summary>
        private void PresentFrameStep(bool forward, bool forceSynchronous = false)
        {
            if (!m_FrameServer.VideoReader.Loaded)
                return;

            PlayerState state = new PlayerState(
                GetNextPlayerStateId(),
                forward ? PlayerAction.StepForward : PlayerAction.StepBackward,
                forceSynchronous,
                currentTimestamp);

            log.DebugFormat("PresentFrameStep. Target: [{0}]. Current: [{1}]. Sync: {2}. Mode: {3}",
                forward ? "NEXT" : "PREV", currentTimestamp, forceSynchronous, 
                m_FrameServer.VideoReader.DecodingMode);

            bool acquired = false;

            if (!forceSynchronous && isTimestampRequestInFlight)
            {
                log.DebugFormat("Queuing player request #{0} (inFlight=#{1}).", state.Id, activePlayerState.Id);
                pendingPlayerState = state;
                acquired = false;
            }
            else
            {
                acquired = SubmitTimestampRequest(state);
            }

            if (acquired)
            {
                AfterFrameAcquired(state);
            }
        }

        private void VideoReader_RequestFulfilled(object sender, RequestFulfilledEventArgs e)
        {
            //---------------------
            // Runs in decoder/prebuffer thread
            //---------------------

            BeginInvoke((Action)delegate { AfterRequestFulfilled(e.PlayerState, e.Fulfilled, e.Timestamp); });
        }

        private void AfterRequestFulfilled(PlayerState state, bool fulfilled, long timestamp)
        {
            if (fulfilled)
            {
                // The frame is now ready in the cache, acquire it.
                // The timestamp passed here is the resolved timestamp we should acquire.
                // For example requests for next/prev don't have the exact timestamp beforehand.
                // In the case the decoder needed to seek or advance this should generally be the 
                // same as the original request, so that the closest frame is acquired, which 
                // may be either the ultimate or penultimate to be decoded.
                m_FrameServer.VideoReader.MoveTo(timestamp);
                AfterFrameAcquired(state);
            }
            else
            {
                AfterRequestFailed(state);
            }
        }

        /// <summary>
        /// The frame of a timestamp request was acquired by the reader.
        /// Either synchronously or asynchronously.
        /// </summary>
        private void AfterFrameAcquired(PlayerState state)
        {
            log.DebugFormat("After frame acquired for request #{0}. In flight: #{1}. Pending: #{2}.",
                state.Id, 
                activePlayerState.Id, 
                pendingPlayerState == null ? "-" : pendingPlayerState.Id.ToString());

            if (state.Action == PlayerAction.Playback)
            {
                // This happens when the player loops around and the decoder goes through an
                // initialization phase again because it jumps asynchronously to the start of the video.
                // We don't care about this event here, the true updates goes through PresentPlayback().
                return;
            }

            // Bail out if it's not the one in flight.
            if (state.Id != activePlayerState.Id)
            {
                // This can happen if we make a first request that requires async decoding,
                // then make a second one that is acquired synchronously.
                log.WarnFormat("Frame acquired for obsolete request #{0}", state.Id);
                AfterRequestCompleted(state);
                return;
            }

            // Bail out if there is no frame.
            if (m_FrameServer.VideoReader.Current == null)
            {
                log.Error("No frame available");
                currentTimestamp = 0;
                AfterRequestCompleted(state);
                return;
            }

            long oldTimestamp = currentTimestamp;

            // Get the resolved timestamp from the file.
            // It may differ from the one in the request.
            currentTimestamp = m_FrameServer.VideoReader.Current.Timestamp;

            bool isOnUIThread = !InvokeRequired;
            if (isOnUIThread)
            {
                DoInvalidate();
                UpdatePositionUI();
                ActivateKeyframe(currentTimestamp);
            }

            if (videoFilterIsActive)
            {
                m_FrameServer.Metadata.ActiveVideoFilter.UpdateTime(currentTimestamp);
            }

            bool contiguous =
                state.Action == PlayerAction.StepForward ||
                state.Action == PlayerAction.StepBackward;

            TimestampRelation relPrev = m_FrameServer.VideoReader.RelateTimestamps(oldTimestamp, currentTimestamp);
            contiguous = contiguous || relPrev == TimestampRelation.Match;
            contiguous = contiguous || m_FrameServer.VideoReader.Current.PreviousTimestamp == oldTimestamp;

            ComputeOrStopTracking(contiguous);

            ReportForSyncMerge();

            AfterRequestCompleted(state);
        }

        /// <summary>
        /// A timestamp request failed.
        /// </summary>
        private void AfterRequestFailed(PlayerState state)
        {
            if (state.Action == PlayerAction.Playback)
                return;

            AfterRequestCompleted(state);
        }

        /// <summary>
        /// A timestamp request completed.
        /// Check if a pending request is waiting and submit it.
        /// </summary>
        private void AfterRequestCompleted(PlayerState state)
        {
            log.DebugFormat("After request completed: #{0}.", state.Id);

            isTimestampRequestInFlight = false;

            if (state.Action == PlayerAction.Playback)
                return;

            // Note: only timestamps requests can be marked pending.
            if (pendingPlayerState != null && pendingPlayerState.Id > state.Id)
            {
                PlayerState newState = pendingPlayerState;
                pendingPlayerState = null;

                log.DebugFormat("Found pending request #{0}.", newState.Id);
                bool acquired = SubmitTimestampRequest(newState);
                if (acquired)
                {
                    AfterFrameAcquired(newState);
                }
            }
        }

        /// <summary>
        /// Submits a timestamp player request and returns immediately.
        /// Returns true if the request was acquired synchronously.
        /// </summary>
        private bool SubmitTimestampRequest(PlayerState state)
        {
            log.DebugFormat("Submitting timestamp player request #{0}", state.Id);
            activePlayerState = state;
            pendingPlayerState = null;
            isTimestampRequestInFlight = true;
            return m_FrameServer.VideoReader.PlayerRequest(state.Clone()); ;
        }

        /// <summary>
        /// Submits a playback start request and returns immediately.
        /// </summary>
        private bool SubmitPlaybackRequest(PlayerState state)
        {
            // Note: this request is only for "starting" playback.
            // During the actual playback we send lightweight requests.
            // These requests should always be marked as "synchronous fulfillment",
            // thus they are not considered "in flight".
            log.DebugFormat("Submitting playback player request #{0}", state.Id);
            activePlayerState = state;
            pendingPlayerState = null;
            isTimestampRequestInFlight = false;
            return m_FrameServer.VideoReader.PlayerRequest(state.Clone());
        }

        private int GetNextPlayerStateId()
        {
            return ++nextPlayerStateId;
        }

        /// <summary>
        /// Stop the playback if running.
        /// If playback was indeed running, optionally present the frame at the expected timestamp.
        /// This should normally be true unless the caller knows it's going to 
        /// present another frame immediately after.
        /// </summary>
        public void StopPlaying(bool present = true)
        {
            if (!m_FrameServer.Loaded)
                return;

            if (!isCurrentlyPlaying || activePlayerState.Action != PlayerAction.Playback)
                return;
            
            // Compute final expected timestamp.
            double elapsedTimestamps = GetPlaybackElapsedTimestamps();
            long expectedTimestamp = (long)Math.Round(activePlayerState.ReferenceTimestamp + elapsedTimestamps);
            expectedTimestamp = Math.Min(expectedTimestamp, workingZone.End);

            log.DebugFormat("Playback paused. Expected: [~{0}], Current: [{1}].", 
                expectedTimestamp, currentTimestamp);
            
            StopMultimediaTimer();
            buttonPlay.Image = Resources.flatplay;

            lock (lockBusyRendering)
            {
                isBusyRendering = false;
            }

            if (present)
            {
                // If we show the "expected" and we were late, it creates a jump.
                // It's better to just show the last frame we were on.
                // This Present is still necessary to switch off the playback request.
                PresentFrame(currentTimestamp);
            }
        }

        private void SelectionTimer_OnTick(object sender, EventArgs e)
        {
            if (m_FrameServer.Metadata.TextEditingInProgress)
            {
                // Ignore the timer if we are editing text, so we don't close the text editor under the user.
                selectionTimer.Stop();
                return;
            }

            // Deselect the currently selected drawing.
            // This is used for drawings that must show extra stuff for being transformed, but we
            // don't want to show the extra stuff all the time for clarity.
            m_FrameServer.Metadata.DeselectAll();
            selectionTimer.Stop();
            DoInvalidate();
            OnPoke();
        }

        private void CacheSnapshotTimer_OnTick(object sender, EventArgs e)
        {
            if (!m_FrameServer.Loaded)
                return;

            trkFrame.UpdateCacheSnapshot(m_FrameServer.VideoReader.CacheSnapshot);
            trkFrame.UpdateSeekProgress(m_FrameServer.VideoReader.SeekProgress);
        }
        #endregion

        #region Culture
        private void ReloadMenusCulture()
        {
            // Reload the text for each menu.
            // this is done at construction time and at RefreshUICulture time.

            // Background context menu.
            mnuTimeOrigin.Text = ScreenManagerLang.mnuMarkTimeAsOrigin;
            mnuDirectTrack.Text = ScreenManagerLang.mnuTrackTrajectory;
            mnuBackground.Text = ScreenManagerLang.PlayerScreenUserInterface_Background;
            mnuPasteDrawing.Text = ScreenManagerLang.mnuPasteDrawing;
            mnuPasteDrawing.ShortcutKeys = HotkeySettingsManager.GetMenuShortcut("PlayerScreen", "PasteDrawing");
            mnuOpenVideo.Text = ScreenManagerLang.mnuOpenVideo;
            mnuOpenReplayWatcher.Text = ScreenManagerLang.mnuOpenReplayWatcher;
            mnuOpenReplayWatcherFolder.Text = Kinovea.ScreenManager.Languages.ScreenManagerLang.mnuOpenFolder;
            mnuLoadAnnotations.Text = ScreenManagerLang.mnuLoadAnalysis;
            mnuSaveAnnotations.Text = ScreenManagerLang.Generic_SaveKVA;
            mnuSaveAnnotationsAs.Text = ScreenManagerLang.Generic_SaveKVAAs;
            mnuSaveDefaultPlayerAnnotations.Text = Kinovea.ScreenManager.Languages.ScreenManagerLang.mnuSaveAsDefaultPlayerAnnotations;
            mnuSaveDefaultCaptureAnnotations.Text = Kinovea.ScreenManager.Languages.ScreenManagerLang.mnuSaveAsDefaultCaptureAnnotations;
            mnuUnloadAnnotations.Text = Kinovea.ScreenManager.Languages.ScreenManagerLang.mnuUnloadAnnotations;
            mnuReloadDefaultPlayerAnnotations.Text = Kinovea.ScreenManager.Languages.ScreenManagerLang.mnuReloadDefaultPlayerAnnotations;
            mnuExportVideo.Text = ScreenManagerLang.Generic_ExportVideo;
            mnuExportImage.Text = ScreenManagerLang.Generic_SaveImage;
            mnuCopyPic.Text = ScreenManagerLang.mnuCopyImageToClipboard;
            mnuCopyPic.ShortcutKeys = HotkeySettingsManager.GetMenuShortcut("PlayerScreen", "CopyImage");
            mnuCopyTime.Text = "Copy time";
            mnuCopyTime.ShortcutKeys = HotkeySettingsManager.GetMenuShortcut("PlayerScreen", "CopyTime");
            mnuPastePic.Text = ScreenManagerLang.mnuPasteImage;
            mnuCloseScreen.Text = ScreenManagerLang.mnuCloseScreen;
            mnuCloseScreen.ShortcutKeys = HotkeySettingsManager.GetMenuShortcut("PlayerScreen", "Close");

            // Drawings context menu.
            mnuConfigureDrawing.Text = ScreenManagerLang.Generic_ConfigurationElipsis;
            mnuVisibility.Text = ScreenManagerLang.Generic_Visibility;
            mnuVisibilityAlways.Text = ScreenManagerLang.dlgConfigureFading_chkAlwaysVisible;
            mnuVisibilityDefault.Text = ScreenManagerLang.mnuVisibilityDefault;
            mnuVisibilityCustom.Text = ScreenManagerLang.mnuVisibilityCustom;
            mnuVisibilityConfigure.Text = ScreenManagerLang.mnuVisibilityConfigure;
            mnuGotoKeyframe.Text = ScreenManagerLang.mnuGotoKeyframe;
            mnuCutDrawing.Text = ScreenManagerLang.Generic_Cut;
            mnuCutDrawing.ShortcutKeys = HotkeySettingsManager.GetMenuShortcut("PlayerScreen", "CutDrawing");
            mnuCopyDrawing.Text = ScreenManagerLang.Generic_Copy;
            mnuCopyDrawing.ShortcutKeys = HotkeySettingsManager.GetMenuShortcut("PlayerScreen", "CopyDrawing");
            mnuDeleteDrawing.Text = ScreenManagerLang.mnuDeleteDrawing;
            mnuDeleteDrawing.ShortcutKeys = HotkeySettingsManager.GetMenuShortcut("PlayerScreen", "DeleteDrawing");

            mnuDrawingTracking.Text = ScreenManagerLang.tracking_Tracking;
            mnuDrawingTrackingTrimTracks.Text = Kinovea.ScreenManager.Languages.ScreenManagerLang.tracking_DeleteEndOfTracks;
            mnuDrawingTrackingDeleteTracks.Text = Kinovea.ScreenManager.Languages.ScreenManagerLang.tracking_DeleteTracks;
            mnuDrawingTrackingStart.Text = ScreenManagerLang.tracking_Start;
            mnuDrawingTrackingStop.Text = ScreenManagerLang.tracking_Stop;

            // Tracking pop menu (Restart, Stop tracking)
            mnuConfigureTrajectory.Text = ScreenManagerLang.Generic_ConfigurationElipsis;
            mnuDeleteTrajectory.Text = ScreenManagerLang.mnuDeleteDrawing;
            mnuShowKinematicsPanel.Text = ScreenManagerLang.mnuShowInKinematicsPanel;
            if (kinematicsPanel != null)
                kinematicsPanel.ReloadCulture();
            mnuDeleteTrajectory.ShortcutKeys = HotkeySettingsManager.GetMenuShortcut("PlayerScreen", "DeleteDrawing");

            // Magnifier.
            mnuMagnifierFreeze.Text = ScreenManagerLang.mnuMagnifierFreeze;
            mnuMagnifierTrack.Text = ScreenManagerLang.mnuTrackTrajectory;
            mnuMagnifierDirect.Text = ScreenManagerLang.mnuMagnifierDirect;
            mnuMagnifierQuit.Text = ScreenManagerLang.mnuMagnifierQuit;
        }


        private void ReloadTooltipsCulture()
        {
            // Video controls
            toolTips.SetToolTip(buttonPlay, ScreenManagerLang.Generic_PlayPause);
            toolTips.SetToolTip(buttonGotoPrevious, ScreenManagerLang.ToolTip_Back);
            toolTips.SetToolTip(buttonGotoNext, ScreenManagerLang.ToolTip_Next);
            toolTips.SetToolTip(buttonGotoFirst, ScreenManagerLang.ToolTip_First);
            toolTips.SetToolTip(buttonGotoLast, ScreenManagerLang.ToolTip_Last);

            // Export buttons
            toolTips.SetToolTip(btnExportImage, ScreenManagerLang.Generic_SaveImage);
            toolTips.SetToolTip(btnExportImageSequence, ScreenManagerLang.ToolTip_Rafale);
            toolTips.SetToolTip(btnExportVideo, ScreenManagerLang.CommandExportVideo_FriendlyName);
            toolTips.SetToolTip(btnExportVideoSlideshow, ScreenManagerLang.ToolTip_SaveDiaporama);
            toolTips.SetToolTip(btnExportVideoWithPauses, ScreenManagerLang.ToolTip_SavePausedVideo);

            // Working zone and sliders.
            if (selectionIsLocked)
            {
                toolTips.SetToolTip(btn_HandlersLock, ScreenManagerLang.LockSelectionUnlock);
            }
            else
            {
                toolTips.SetToolTip(btn_HandlersLock, ScreenManagerLang.LockSelectionLock);
            }
            toolTips.SetToolTip(btnSetHandlerLeft, ScreenManagerLang.ToolTip_SetHandlerLeft);
            toolTips.SetToolTip(btnSetHandlerRight, ScreenManagerLang.ToolTip_SetHandlerRight);
            toolTips.SetToolTip(btnHandlersReset, ScreenManagerLang.ToolTip_ResetWorkingZone);
            trkSelection.ToolTip = ScreenManagerLang.ToolTip_trkSelection;

            toolTips.SetToolTip(btnTimeOrigin, ScreenManagerLang.mnuMarkTimeAsOrigin);

            toolTips.SetToolTip(lblTimeCode, ScreenManagerLang.lblTimeCode_Text);
            toolTips.SetToolTip(lblSpeedTuner, ScreenManagerLang.toolTip_Speed);
            toolTips.SetToolTip(sldrSpeed, ScreenManagerLang.toolTip_Speed);
            toolTips.SetToolTip(lblSelStartSelection, ScreenManagerLang.lblSelStartSelection_Text);
            toolTips.SetToolTip(lblSelDuration, ScreenManagerLang.lblSelDuration_Text);
        }
        private void ReloadToolsCulture()
        {
            foreach (ToolStripItem tsi in stripDrawingTools.Items)
            {
                if (tsi is ToolStripSeparator)
                    continue;

                if (tsi is ToolStripButtonWithDropDown)
                {
                    foreach (ToolStripItem subItem in ((ToolStripButtonWithDropDown)tsi).DropDownItems)
                    {
                        if (!(subItem is ToolStripMenuItem))
                            continue;

                        AbstractDrawingTool tool = subItem.Tag as AbstractDrawingTool;
                        if (tool != null)
                        {
                            subItem.Text = tool.DisplayName;
                            subItem.ToolTipText = tool.DisplayName;
                        }
                    }

                    ((ToolStripButtonWithDropDown)tsi).UpdateToolTip();
                }
                else if (tsi is ToolStripButton)
                {
                    AbstractDrawingTool tool = tsi.Tag as AbstractDrawingTool;
                    if (tool != null)
                        tsi.ToolTipText = tool.DisplayName;
                }
            }

            btnAddKeyFrame.ToolTipText = ScreenManagerLang.ToolTip_AddKeyframe;
            btnToggleSidePanel.ToolTipText = ScreenManagerLang.ToolTip_ShowComments;
            btnToggleKinematicsPanel.ToolTipText = ScreenManagerLang.ToolTip_ShowKinematicsPanel;
        }
        #endregion

        #region SurfaceScreen Events
        private void SurfaceScreen_MouseDown(object sender, MouseEventArgs e)
        {
            RaiseScreenActivated();

            if (!m_FrameServer.Loaded)
            {
                if (e.Button == MouseButtons.Right)
                {
                    PrepareEmptyScreenContextMenu(popMenu);
                    panelCenter.ContextMenuStrip = popMenu;
                }
                return;
            }

            selectionTimer.Stop();
            m_DescaledMouse = m_FrameServer.ImageTransform.Untransform(e.Location);

            if (e.Button == MouseButtons.Left)
                SurfaceScreen_LeftDown();
            else if (e.Button == MouseButtons.Middle)
                SurfaceScreen_MiddleDown();
            else if (e.Button == MouseButtons.Right)
                SurfaceScreen_RightDown();

            DoInvalidate();
        }
        private void SurfaceScreen_LeftDown()
        {
            if (isCurrentlyPlaying)
            {
                // MouseDown while playing: pause the video.
                StopPlaying();
                RaisePauseAsked();
            }

            m_FrameServer.Metadata.AllDrawingTextToNormalMode();

            if (m_ActiveTool == m_PointerTool)
            {
                HandToolDown();
            }
            else if (m_ActiveTool == ToolManager.Tools["Spotlight"])
            {
                CreateNewMultiDrawingItem(m_FrameServer.Metadata.DrawingSpotlight);
            }
            else if (m_ActiveTool == ToolManager.Tools["NumberSequence"])
            {
                CreateNewMultiDrawingItem(m_FrameServer.Metadata.DrawingNumberSequence);
            }
            else if (m_ActiveTool == ToolManager.Tools["Chrono"] || 
                m_ActiveTool == ToolManager.Tools["Clock"] || 
                m_ActiveTool == ToolManager.Tools["ChronoMulti"] || 
                m_ActiveTool == ToolManager.Tools["Counter"])
            {
                CreateNewDrawing(m_FrameServer.Metadata.ChronoManager.Id);
            }
            else
            {
                // Note: if the active drawing is at initialization stage, it will receive the point commit during mouse up.
                if (!m_FrameServer.Metadata.DrawingInitializing)
                {
                    PointF[] corners = null;
                    if (m_ActiveTool.Name == "Plane")
                    {
                        corners = planePlacement.Add(m_DescaledMouse, currentTimestamp);
                        if (corners == null)
                            return;
                    }

                    AddKeyframe();
                    if (m_iActiveKeyFrameIndex >= 0)
                    {
                        CreateNewDrawing(m_FrameServer.Metadata.GetKeyframeId(m_iActiveKeyFrameIndex), corners);
                    }
                }
            }
        }

        private void SurfaceScreen_MiddleDown()
        {
            // Middle mouse button is a shortcut to temporary use the hand tool, disregarding the selected tool.
            // It should provide exactly the same interaction mechanics as if we were using Left mouse button with hand tool selected.

            if (isCurrentlyPlaying)
            {
                // MouseDown while playing: Halt the video.
                StopPlaying();
                RaisePauseAsked();
            }

            HandToolDown();
        }

        private void HandToolDown()
        {
            IImageToViewportTransformer transformer = m_FrameServer.Metadata.ImageTransform;

            m_PointerTool.OnMouseDown(m_FrameServer.Metadata, transformer, m_iActiveKeyFrameIndex, m_DescaledMouse, currentTimestamp, defaultFadingEnabled);

            if (m_FrameServer.Metadata.HitDrawing != null)
            {
                SetCursor(cursorManager.GetManipulationCursor(m_FrameServer.Metadata.HitDrawing));
            }
            else
            {
                SetCursor(m_PointerTool.GetCursor(1));

                bool hitMagnifier = false;
                if (m_FrameServer.Metadata.Magnifier.Mode == MagnifierMode.Active)
                {
                    hitMagnifier = m_FrameServer.Metadata.Magnifier.OnMouseDown(m_DescaledMouse, m_FrameServer.Metadata.ImageTransform);
                }

                if (!hitMagnifier)
                {
                    if (videoFilterIsActive)
                        m_FrameServer.Metadata.ActiveVideoFilter.StartMove(m_DescaledMouse);
                }
            }
        }

        private void CreateNewDrawing(Guid managerId, PointF[] planeCorners = null)
        {
            m_FrameServer.Metadata.DeselectAll();

            IImageToViewportTransformer transformer = m_FrameServer.Metadata.ImageTransform;
            DistortionHelper distorter = m_FrameServer.Metadata.CalibrationHelper.DistortionHelper;

            // Special case for the text tool: if we hit on another label we go into edit mode instead of adding a new one on top of it.
            bool editingLabel = false;
            if (m_ActiveTool == ToolManager.Tools["Label"])
            {
                foreach (DrawingText label in m_FrameServer.Metadata.Labels())
                {
                    int hit = label.HitTest(m_DescaledMouse, currentTimestamp, distorter, transformer);
                    if (hit < 0)
                        continue;

                    label.SetEditMode(true, m_DescaledMouse, m_FrameServer.ImageTransform);
                    editingLabel = true;
                    break;
                }
            }

            if (!editingLabel)
            {
                AbstractDrawing drawing = m_ActiveTool.GetNewDrawing(m_DescaledMouse, currentTimestamp, m_FrameServer.Metadata.AverageTimeStampsPerFrame, m_FrameServer.Metadata.ImageTransform);
                if (planeCorners != null && drawing is DrawingPlane plane)
                    plane.InitializeCorners(planeCorners);

                if (DrawingAdding != null)
                    DrawingAdding(this, new DrawingEventArgs(drawing, managerId));
            }
        }
        private void AfterDrawingAdded(AbstractDrawing drawing)
        {
            if (drawing is DrawingText)
            {
                DrawingText drawingText = drawing as DrawingText;
                drawingText.InitializeText();
                ImportEditbox(drawingText);
            }

            if (drawing is DrawingTrack)
            {
                ((DrawingTrack)drawing).DisplayClosestFrame = DisplayClosestFrame;
                ((DrawingTrack)drawing).UpdateAllowPreScaling = UpdateAllowPreScaling;

                // The same track object comes back here on undo of a deletion, avoid subscribing twice.
                ((DrawingTrack)drawing).TrackingStatusChanged -= Track_TrackingStatusChanged;
                ((DrawingTrack)drawing).TrackingStatusChanged += Track_TrackingStatusChanged;

                // TODO: move this to a tool.
                m_ActiveTool = m_PointerTool;
                SetCursor(m_PointerTool.GetCursor(0));
            }

            if (!m_FrameServer.Metadata.KVAImporting)
            {
                m_FrameServer.Metadata.UpdateTrackPoint(m_FrameServer.CurrentImage);
                UpdateFramesMarkers();
                RefreshImage();

                // During KVA import the list is updated once at the end, in AfterKVAImported.
                if (drawing is DrawingTrack && kinematicsPanel != null && kinematicsPanel.Visible)
                    kinematicsPanel.UpdateTrackList();
            }
        }

        /// <summary>
        /// A drawing was modified without user interaction (undo/redo).
        /// </summary>
        private void AfterDrawingModified(AbstractDrawing drawing)
        {
            if (drawing == null)
                return;

            UpdateFramesMarkers();
            RefreshImage();

            // Update the side panel.
            // We don't really care if it's the same drawing or not.
            // This means that when the restored state is for another drawing 
            // that drawing will be pushed to the side panel. This feels natural 
            // in the sense that it reverts the selection action itself.
            var drawingId = drawing.Id;
            var metadata = m_FrameServer.Metadata;
            var managerId = metadata.FindManagerId(drawing);
            sidePanelDrawing.SetDrawing(drawing, managerId, drawingId);
            sidePanelTracking.SetDrawing(drawing, managerId, drawingId);

            RefreshKinematicsPanel(drawing);
        }
        private void AfterVideoFilterModified()
        {
            RefreshImage();
        }
        private void ImportEditboxes()
        {
            // Import edit boxes of all drawing text after a KVA import.
            foreach (DrawingText drawingText in m_FrameServer.Metadata.Labels())
            {
                ImportEditbox(drawingText);
            }
        }
        private void ImportEditbox(DrawingText drawing)
        {
            if (panelCenter.Controls.Contains(drawing.EditBox))
                return;

            drawing.ViewportControl = viewport;
            panelCenter.Controls.Add(drawing.EditBox);
            drawing.EditBox.BringToFront();
            drawing.EditBox.Focus();
            drawing.EditBox.Tag = this;
        }
        private void AfterDrawingDeleted()
        {
            if (!m_FrameServer.Metadata.KVAImporting)
            {
                UpdateFramesMarkers();
                RefreshImage();
            }

            if (kinematicsPanel != null && kinematicsPanel.Visible)
                kinematicsPanel.UpdateTrackList();
        }
        private void CreateNewMultiDrawingItem(AbstractMultiDrawing manager)
        {
            m_FrameServer.Metadata.DeselectAll();
            AddKeyframe();

            AbstractMultiDrawingItem item = manager.GetNewItem(m_DescaledMouse, currentTimestamp, m_FrameServer.Metadata.AverageTimeStampsPerFrame);

            if (MultiDrawingItemAdding != null)
                MultiDrawingItemAdding(this, new MultiDrawingItemEventArgs(item, manager));
        }
        private void AfterMultiDrawingItemAdded()
        {
            if (!m_FrameServer.Metadata.KVAImporting)
                RefreshImage();
        }
        private void AfterMultiDrawingItemDeleted()
        {
            if (!m_FrameServer.Metadata.KVAImporting)
                RefreshImage();
        }
        private void SurfaceScreen_RightDown()
        {
            // Show the right Pop Menu depending on context.
            // (Drawing, Trajectory, Chronometer, Magnifier, Nothing)
            if (isCurrentlyPlaying)
            {
                PrepareBackgroundContextMenu(popMenu);

                mnuTimeOrigin.Enabled = false;
                mnuDirectTrack.Enabled = false;
                mnuBackground.Enabled = false;
                mnuPasteDrawing.Enabled = false;
                mnuPastePic.Enabled = false;
                panelCenter.ContextMenuStrip = popMenu;
                return;
            }

            m_FrameServer.Metadata.DeselectAll();
            AbstractDrawing hitDrawing = null;

            if (m_FrameServer.Metadata.IsOnDrawing(m_iActiveKeyFrameIndex, m_DescaledMouse, currentTimestamp))
            {
                AbstractDrawing drawing = m_FrameServer.Metadata.HitDrawing;
                PrepareDrawingContextMenu(drawing, popMenuDrawings);

                popMenuDrawings.Items.Add(mnuDeleteDrawing);
                panelCenter.ContextMenuStrip = popMenuDrawings;
            }
            else if ((hitDrawing = m_FrameServer.Metadata.IsOnDetachedDrawing(m_DescaledMouse, currentTimestamp)) != null)
            {
                // Some extra drawing types have their own context menu for now.
                // TODO: Always use the custom menus system to host these menus inside the drawing instead of here.
                // Only the drawing itself knows what to do upon click anyway.

                if (m_FrameServer.Metadata.IsChronoLike(hitDrawing))
                {
                    AbstractDrawing drawing = hitDrawing;
                    PrepareDrawingContextMenu(drawing, popMenuDrawings);
                    popMenuDrawings.Items.Add(mnuDeleteDrawing);
                    panelCenter.ContextMenuStrip = popMenuDrawings;
                }
                else if (hitDrawing is DrawingTrack)
                {
                    DrawingTrack track = (DrawingTrack)hitDrawing;
                    PrepareTrackContextMenu(track, popMenuTrack);
                    popMenuTrack.Items.Add(mnuDeleteTrajectory);
                    panelCenter.ContextMenuStrip = popMenuTrack;
                }
                else if (hitDrawing is DrawingCoordinateSystem || hitDrawing is DrawingTestGrid)
                {
                    PrepareDrawingContextMenu(hitDrawing, popMenuDrawings);
                    panelCenter.ContextMenuStrip = popMenuDrawings;
                }
                else if (hitDrawing is AbstractMultiDrawing)
                {
                    PrepareDrawingContextMenu(hitDrawing, popMenuDrawings);
                    popMenuDrawings.Items.Add(mnuDeleteDrawing);
                    panelCenter.ContextMenuStrip = popMenuDrawings;
                }
            }
            else if (m_FrameServer.Metadata.IsOnMagnifier(m_DescaledMouse))
            {
                PrepareMagnifierContextMenu(popMenuMagnifier);

                popMenuMagnifier.Items.AddRange(new ToolStripItem[] {
                    new ToolStripSeparator(),
                    mnuMagnifierFreeze,
                    mnuMagnifierTrack,
                    new ToolStripSeparator(),
                    mnuMagnifierDirect,
                    mnuMagnifierQuit });

                panelCenter.ContextMenuStrip = popMenuMagnifier;
            }
            else if (m_ActiveTool != m_PointerTool)
            {
                // Right click in the background with tool active: tool preset configuration.
                FormToolPresets ftp = new FormToolPresets(m_ActiveTool);
                FormsHelper.Locate(ftp);
                ftp.ShowDialog();
                ftp.Dispose();
                UpdateCursor();
            }
            else
            {
                // Right click in the background with hand tool.
                if (videoFilterIsActive)
                {
                    PrepareFilterContextMenu(m_FrameServer.Metadata.ActiveVideoFilter, popMenuFilter);

                    popMenuFilter.Items.Add(new ToolStripSeparator());
                    
                    if (m_FrameServer.Metadata.ActiveVideoFilter.CanExportData)
                    {
                        List<ToolStripItem> items = m_FrameServer.Metadata.ActiveVideoFilter.GetExportDataMenu();
                        popMenuFilter.Items.AddRange(items.ToArray());
                    }
                        
                    popMenuFilter.Items.Add(mnuSaveAnnotations);
                    popMenuFilter.Items.Add(mnuSaveAnnotationsAs);

                    if (m_FrameServer.Metadata.ActiveVideoFilter.CanExportVideo)
                        popMenuFilter.Items.Add(mnuExportVideo);

                    if (m_FrameServer.Metadata.ActiveVideoFilter.CanExportImage)
                        popMenuFilter.Items.Add(mnuExportImage);

                    popMenuFilter.Items.Add(new ToolStripSeparator());
                    string filterName = VideoFilterFactory.GetFriendlyName(m_FrameServer.Metadata.ActiveVideoFilter.Type);
                    mnuExitFilter.Text = string.Format(ScreenManagerLang.mnuExitFilter, filterName);
                    popMenuFilter.Items.Add(mnuExitFilter);
                    popMenuFilter.Items.Add(mnuCloseScreen);
                    panelCenter.ContextMenuStrip = popMenuFilter;
                }
                else
                {
                    PrepareBackgroundContextMenu(popMenu);

                    mnuTimeOrigin.Visible = true;
                    mnuDirectTrack.Visible = true;
                    mnuDirectTrack.Enabled = true;
                    mnuBackground.Visible = true;
                    mnuBackground.Enabled = true;
                    mnuPasteDrawing.Visible = true;
                    mnuPasteDrawing.Enabled = DrawingClipboard.HasContent;
                    mnuPastePic.Visible = true;
                    mnuPastePic.Enabled = Clipboard.ContainsImage();

                    panelCenter.ContextMenuStrip = popMenu;
                }
            }
        }
        private void PrepareEmptyScreenContextMenu(ContextMenuStrip popMenu)
        {
            BuildReplayWatcherMenus();

            // Menu when no video is loaded
            popMenu.Items.Clear();
            popMenu.Items.AddRange(new ToolStripItem[]
            {
                mnuOpenVideo,
                mnuOpenReplayWatcher,
                new ToolStripSeparator(),
                mnuCloseScreen
            });

        }

        private void BuildReplayWatcherMenus()
        {
            mnuOpenReplayWatcher.DropDown.Items.Clear();
            mnuOpenReplayWatcher.DropDown.Items.Add(mnuOpenReplayWatcherFolder);
            mnuOpenReplayWatcher.DropDown.Items.Add(new ToolStripSeparator());

            List<CaptureFolder> ccff = PreferencesManager.CapturePreferences.CapturePathConfiguration.CaptureFolders;
            if (ccff.Count == 0)
            {
                AddConfigureCaptureFoldersMenu(mnuOpenReplayWatcher);
                return;
            }

            foreach (var cf in ccff)
            {
                CaptureFolder captureFolder = cf;
                ToolStripMenuItem mnuCaptureFolder = new ToolStripMenuItem();
                mnuCaptureFolder.Image = Properties.Resources.camera_video;
                mnuCaptureFolder.Text = captureFolder.FriendlyName;
                
                // Note: instead of hiding the corresponding menu we just check it.
                // This provides feedback of which capture folder is being watched.
                if (screenDescriptor != null && screenDescriptor.IsReplayWatcher && screenDescriptor.FullPath == captureFolder.Id.ToString())
                {
                    mnuCaptureFolder.Checked = true;
                }
                else
                {
                    mnuCaptureFolder.Click += (s, e) => OpenReplayWatcherAsked?.Invoke(this, new EventArgs<CaptureFolder>(captureFolder));
                }

                mnuOpenReplayWatcher.DropDown.Items.Add(mnuCaptureFolder);
            }

            AddConfigureCaptureFoldersMenu(mnuOpenReplayWatcher);
        }

        private void AddConfigureCaptureFoldersMenu(ToolStripMenuItem mnu)
        {
            ToolStripMenuItem mnuConfigureCaptureFolders = new ToolStripMenuItem();
            mnuConfigureCaptureFolders.Image = Properties.Capture.explorer_video;
            mnuConfigureCaptureFolders.Text = Kinovea.ScreenManager.Languages.ScreenManagerLang.mnuConfigureCaptureFolders;

            mnuConfigureCaptureFolders.Click += (s, e) => {
                NotificationCenter.RaisePreferenceTabAsked(PreferenceTab.Capture_Paths);
            };

            mnu.DropDown.Items.Add(new ToolStripSeparator());
            mnu.DropDown.Items.Add(mnuConfigureCaptureFolders);
        }

        private void PrepareBackgroundContextMenu(ContextMenuStrip popMenu)
        {
            // Inject the target file name to avoid surprises.
            if (!string.IsNullOrEmpty(m_FrameServer.Metadata.LastKVAPath))
            {
                string filename = Path.GetFileName(m_FrameServer.Metadata.LastKVAPath);
                mnuSaveAnnotations.Text = string.Format("{0} ({1})",
                    ScreenManagerLang.Generic_SaveKVA, filename);
            }
            else
            {
                mnuSaveAnnotations.Text = ScreenManagerLang.Generic_SaveKVA;
            }

            bool hasDefaultPlayerKVA = !string.IsNullOrEmpty(PreferencesManager.PlayerPreferences.PlaybackKVA);
            mnuReloadDefaultPlayerAnnotations.Enabled = hasDefaultPlayerKVA;
            
            BuildReplayWatcherMenus();

            popMenu.Items.Clear();
            popMenu.Items.AddRange(new ToolStripItem[]
            {
                mnuTimeOrigin,
                mnuDirectTrack,
                mnuBackground,
                new ToolStripSeparator(),
                mnuCopyPic,
                mnuCopyTime,
                mnuPastePic,
                mnuPasteDrawing,
                new ToolStripSeparator(),
                mnuOpenVideo,
                mnuOpenReplayWatcher,
                new ToolStripSeparator(),
                mnuExportVideo,
                mnuExportImage,
                new ToolStripSeparator(),
                mnuLoadAnnotations,
                mnuReloadDefaultPlayerAnnotations,
                new ToolStripSeparator(),
                mnuSaveAnnotations,
                mnuSaveAnnotationsAs,
                mnuSaveDefaultPlayerAnnotations,
                mnuSaveDefaultCaptureAnnotations,
                new ToolStripSeparator(),
                mnuUnloadAnnotations,
                new ToolStripSeparator(),
                mnuCloseScreen
            });

            mnuSaveDefaultCaptureAnnotations.Available = DynamicPathResolver.CanSaveCrossDefaultKVA(true);
        }
        private void PrepareDrawingContextMenu(AbstractDrawing drawing, ContextMenuStrip popMenu)
        {
            popMenu.Items.Clear();
            AddDrawingTitleMenu(drawing, popMenu);

            // Generic menus based on the drawing capabilities: configuration (style), visibility, tracking.
            if (!m_FrameServer.Metadata.DrawingInitializing)
                PrepareDrawingContextMenuCapabilities(drawing, popMenu);

            // Custom menu handlers implemented by the drawing itself.
            // These change the drawing core state. (ex: angle orientation, measurement display option, start/stop chrono, etc.).
            bool hasExtraMenus = AddDrawingCustomMenus(drawing, popMenu.Items);

            // "Goto parent keyframe" menu.
            if (!m_FrameServer.Metadata.DrawingInitializing && drawing.InfosFading != null && m_FrameServer.Metadata.IsAttachedDrawing(drawing))
            {
                bool gotoVisible = defaultFadingEnabled && (drawing.InfosFading.ReferenceTimestamp != currentTimestamp);
                if (gotoVisible)
                {
                    popMenu.Items.Add(mnuGotoKeyframe);
                    hasExtraMenus = true;
                }
            }

            // Below the custom menus and the goto keyframe we have the generic copy-paste and the delete menu.
            // Some singleton drawings cannot be deleted nor copy-pasted, so they don't need this.
            if (drawing is DrawingCoordinateSystem || drawing is DrawingTestGrid)
                return;

            popMenu.Items.Add(mnuSepDrawing2);

            if (drawing.IsCopyPasteable)
            {
                popMenuDrawings.Items.Add(mnuCutDrawing);
                popMenuDrawings.Items.Add(mnuCopyDrawing);

                if (drawing is DrawingChrono)
                {
                    // Special menu to duplicate as advanced chrono.
                    ToolStripMenuItem copyAs = ((DrawingChrono)drawing).GetCopyAsMenu();
                    if (copyAs != null)
                    {
                        copyAs.Tag = this;
                        popMenuDrawings.Items.Add(copyAs);
                    }
                }

                popMenuDrawings.Items.Add(mnuSepDrawing3);
            }
        }
        private void AddDrawingTitleMenu(AbstractDrawing drawing, ContextMenuStrip popMenu)
        {
            mnuDrawingTitle.Text = string.Format("{0} ({1})", drawing.Name, drawing.ToolDisplayName); 
            popMenu.Items.Add(mnuDrawingTitle);
            popMenu.Items.Add(new ToolStripSeparator());
        }
        private void PrepareDrawingContextMenuCapabilities(AbstractDrawing drawing, ContextMenuStrip popMenu)
        {
            // Generic context menu from drawing capabilities.
            if ((drawing.Caps & DrawingCapabilities.ConfigureColor) == DrawingCapabilities.ConfigureColor ||
               (drawing.Caps & DrawingCapabilities.ConfigureColorSize) == DrawingCapabilities.ConfigureColorSize)
            {
                mnuConfigureDrawing.Text = ScreenManagerLang.Generic_ConfigurationElipsis;
                popMenu.Items.Add(mnuConfigureDrawing);
                popMenu.Items.Add(mnuSepDrawing);
            }

            if (defaultFadingEnabled && ((drawing.Caps & DrawingCapabilities.Fading) == DrawingCapabilities.Fading))
            {
                mnuVisibilityDefault.Checked = drawing.InfosFading.UseDefault;
                mnuVisibilityAlways.Checked = !drawing.InfosFading.UseDefault && drawing.InfosFading.AlwaysVisible;
                mnuVisibilityCustom.Checked = !drawing.InfosFading.UseDefault && !drawing.InfosFading.AlwaysVisible;
                popMenu.Items.Add(mnuVisibility);
            }

            if ((drawing.Caps & DrawingCapabilities.Opacity) == DrawingCapabilities.Opacity)
            {
                popMenu.Items.Add(mnuVisibility);
            }

            if ((drawing.Caps & DrawingCapabilities.Track) == DrawingCapabilities.Track)
            {
                bool isObjectTrackingInitialized = m_FrameServer.Metadata.TrackabilityManager.IsObjectTrackingInitialized(drawing.Id);
                bool isTracking = m_FrameServer.Metadata.TrackabilityManager.IsTracking(drawing as ITrackable);
                mnuDrawingTrackingStart.Visible = !isTracking;
                mnuDrawingTrackingStop.Visible = isTracking;
                mnuDrawingTrackingTrimTracks.Enabled = isObjectTrackingInitialized;
                mnuDrawingTrackingDeleteTracks.Enabled = isObjectTrackingInitialized;
                popMenu.Items.Add(mnuDrawingTracking);
            }
        }
        private bool AddDrawingCustomMenus(AbstractDrawing drawing, ToolStripItemCollection menuItems)
        {
            List<ToolStripItem> extraMenu;

            // FIXME: some drawings use the ContextMenu property and others have a GetContextMenu function.
            // Generalize the usage of the function, it gives more room in the implementation.
            if (drawing is DrawingChrono)
                extraMenu = ((DrawingChrono)drawing).GetContextMenu(currentTimestamp);
            else if (drawing is DrawingChronoMulti)
                extraMenu = ((DrawingChronoMulti)drawing).GetContextMenu(currentTimestamp);
            else if (drawing is DrawingCounter)
                extraMenu = ((DrawingCounter)drawing).GetContextMenu(currentTimestamp);
            else
                extraMenu = drawing.ContextMenu;

            bool hasExtraMenu = (extraMenu != null && extraMenu.Count > 0);
            if (!hasExtraMenu)
                return false;

            foreach (ToolStripItem tsmi in extraMenu)
            {
                ToolStripMenuItem menuItem = tsmi as ToolStripMenuItem;

                // Inject a dependency on this screen into the drawing.
                // Since the drawing now owns a piece of the UI, it may need to call back into functions here.
                // This is used to invalidate the view and complete operations that are normally handled here and
                // require calls to other objects that the drawing itself doesn't have access to, like when the
                // polyline drawing handles InitializeEnd and needs to remove the last point added to tracking.
                tsmi.Tag = this;

                // Also inject for all the sub menus.
                if (menuItem != null && menuItem.DropDownItems.Count > 0)
                {
                    foreach (ToolStripItem subMenu in menuItem.DropDownItems)
                        subMenu.Tag = this;
                }

                if (tsmi.MergeIndex >= 0)
                    menuItems.Insert(tsmi.MergeIndex, tsmi);
                else
                    menuItems.Add(tsmi);
            }

            return true;
        }
        private void PrepareTrackContextMenu(DrawingTrack track, ContextMenuStrip popMenu)
        {
            popMenu.Items.Clear();
            AddDrawingTitleMenu(track, popMenu);
            popMenu.Items.Add(mnuConfigureTrajectory);
            popMenu.Items.Add(new ToolStripSeparator());

            AddDrawingCustomMenus(track, popMenu.Items);

            mnuShowKinematicsPanel.Checked = kinematicsPanel != null && kinematicsPanel.Visible && kinematicsPanel.SelectedTrack == track;
            popMenu.Items.Add(mnuShowKinematicsPanel);
            popMenu.Items.Add(new ToolStripSeparator());
        }
        private void PrepareMagnifierContextMenu(ContextMenuStrip popMenu)
        {
            popMenu.Items.Clear();
            Magnifier magnifier = m_FrameServer.Metadata.Magnifier;

            foreach (ToolStripItem tsmi in magnifier.ContextMenu)
            {
                ToolStripMenuItem menuItem = tsmi as ToolStripMenuItem;

                // Inject dependency on the UI for invalidation.
                tsmi.Tag = this;
                if (menuItem != null && menuItem.DropDownItems.Count > 0)
                {
                    foreach (ToolStripItem subMenu in menuItem.DropDownItems)
                        subMenu.Tag = this;
                }

                popMenu.Items.Add(tsmi);
            }

            mnuMagnifierFreeze.Text = magnifier.Frozen ? ScreenManagerLang.mnuMagnifierUnfreeze : ScreenManagerLang.mnuMagnifierFreeze;
            mnuMagnifierTrack.Checked = ToggleTrackingCommand.CurrentState(m_FrameServer.Metadata.Magnifier);
        }
        private void PrepareFilterContextMenu(IVideoFilter filter, ContextMenuStrip popMenu)
        {
            popMenu.Items.Clear();

            if (filter == null || !filter.HasContextMenu)
                return;

            List< ToolStripItem> menus = filter.GetContextMenu(m_DescaledMouse, currentTimestamp);
            foreach (ToolStripItem tsmi in menus)
            {
                ToolStripMenuItem menuItem = tsmi as ToolStripMenuItem;

                // Inject dependency on the UI into the menu for invalidation.
                tsmi.Tag = this;
                if (menuItem != null && menuItem.DropDownItems.Count > 0)
                {
                    foreach (ToolStripItem subMenu in menuItem.DropDownItems)
                        subMenu.Tag = this;
                }

                if (tsmi.MergeIndex >= 0)
                    popMenu.Items.Insert(tsmi.MergeIndex, tsmi);
                else
                    popMenu.Items.Add(tsmi);
            }
        }
        private void SurfaceScreen_MouseMove(object sender, MouseEventArgs e)
        {
            // We must keep the same Z order.
            // 1:Magnifier, 2:Drawings, 3:Chronos/Tracks
            // When creating a drawing, the active tool will stay on this drawing until its setup is over.
            // After the drawing is created, we either fall back to Pointer tool or stay on the same tool.

            if (!m_FrameServer.Loaded)
                return;

            m_DescaledMouse = m_FrameServer.ImageTransform.Untransform(e.Location);

            if (planePlacement.InProgress && (e.Button == MouseButtons.None || e.Button == MouseButtons.Left))
            {
                DoInvalidate();
                return;
            }

            if (e.Button == MouseButtons.None && m_FrameServer.Metadata.Magnifier.Initializing)
            {
                // Moving the magnifier source area around.
                m_FrameServer.Metadata.Magnifier.InitializeMove(m_DescaledMouse, ModifierKeys);
                DoInvalidate();
            }
            else if (e.Button == MouseButtons.None && m_FrameServer.Metadata.DrawingInitializing)
            {
                // Moving the third+ point of a drawing that was just created.
                IInitializable initializableDrawing = m_FrameServer.Metadata.HitDrawing as IInitializable;
                if (initializableDrawing != null)
                {
                    initializableDrawing.InitializeMove(m_DescaledMouse, ModifierKeys);
                    DoInvalidate();
                }
            }
            else if (e.Button == MouseButtons.Left)
            {
                if (m_ActiveTool != m_PointerTool)
                {
                    // Moving the second point of a drawing that was just created.
                    // Tools that are not IInitializable should reset to Pointer tool right after creation.
                    if (m_ActiveTool == ToolManager.Tools["Spotlight"])
                    {
                        IInitializable initializableDrawing = m_FrameServer.Metadata.DrawingSpotlight as IInitializable;
                        initializableDrawing.InitializeMove(m_DescaledMouse, ModifierKeys);
                    }
                    else if (!isCurrentlyPlaying && m_iActiveKeyFrameIndex >= 0 && m_FrameServer.Metadata.HitDrawing != null)
                    {
                        IInitializable initializableDrawing = m_FrameServer.Metadata.HitDrawing as IInitializable;
                        if (initializableDrawing != null)
                            initializableDrawing.InitializeMove(m_DescaledMouse, ModifierKeys);
                    }

                    if (!isCurrentlyPlaying)
                    {
                        DoInvalidate();
                    }
                }
                else if (!isCurrentlyPlaying)
                {
                    HandMove();
                }
            }
            else if (e.Button == MouseButtons.Middle)
            {
                // Middle mouse button: supercedes the selected tool to provide manipulation.
                if (!isCurrentlyPlaying)
                {
                    HandMove();
                }
            }
        }

        private void HandMove()
        {
            // Hand tool interaction.
            // - Manipulation of an existing drawing via a handle.
            // - Time grab.
            // - Manipulation in a video filter.
            // - Panning the video while zoomed in.

            bool movedObject = m_PointerTool.OnMouseMove(m_FrameServer.Metadata, m_DescaledMouse, m_FrameServer.ImageTransform.ZoomWindow.Location, ModifierKeys);
            if (movedObject)
            {
                DoInvalidate();
                return;
            }

            if (m_FrameServer.Metadata.Magnifier.Mode == MagnifierMode.Active)
            {
                movedObject = m_FrameServer.Metadata.Magnifier.OnMouseMove(m_DescaledMouse, ModifierKeys);
                if (movedObject)
                {
                    DoInvalidate();
                    return;
                }
            }

            // User is not moving any object.
            // May be: time-grab, filter interaction, pan.
            bool isAlt = (ModifierKeys & Keys.Alt) == Keys.Alt;
            bool isCtrl = (ModifierKeys & Keys.Control) == Keys.Control;
            if (isAlt)
            {
                // Time grab.
                float dtx = m_PointerTool.MouseDeltaOrigin.X * timeGrabSpeed;
                float dty = m_PointerTool.MouseDeltaOrigin.Y * timeGrabSpeed;
                float dt = Math.Abs(dtx) > Math.Abs(dty) ? dtx : dty;
                long target = m_PointerTool.OriginTime - (long)(dt * m_FrameServer.Metadata.AverageTimeStampsPerFrame);
                target = Math.Min(Math.Max(workingZone.Start, target), workingZone.End);

                PresentFrame(target);
            }
            else if (videoFilterIsActive && !isCtrl)
            {
                // Filter-specific.
                float dx = m_PointerTool.MouseDelta.X;
                float dy = m_PointerTool.MouseDelta.Y;
                m_FrameServer.Metadata.ActiveVideoFilter.Move(dx, dy, ModifierKeys);
            }
            else
            {
                // CTRL or no modifiers on background: pan.
                float dx = m_PointerTool.MouseDelta.X;
                float dy = m_PointerTool.MouseDelta.Y;
                bool contain = m_FrameServer.Metadata.Magnifier.Mode != MagnifierMode.Inactive;
                m_FrameServer.ImageTransform.MoveZoomWindow(dx, dy, contain);
            }

            DoInvalidate();
        }

        private void SurfaceScreen_MouseUp(object sender, MouseEventArgs e)
        {
            // End of an action.
            // Depending on the active tool we have various things to do.

            if (!m_FrameServer.Loaded)
                return;

            if (m_FrameServer.VideoReader.Current == null)
                return;

            if (videoFilterIsActive && (e.Button == MouseButtons.Left || e.Button == MouseButtons.Middle))
                m_FrameServer.Metadata.ActiveVideoFilter.StopMove();

            if (e.Button == MouseButtons.Middle)
            {
                // Special case where we pan around with an active tool that is not the hand tool.
                // Restore the cursor of the active tool.
                UpdateCursor();
                return;
            }

            if (e.Button != MouseButtons.Left || planePlacement.InProgress)
                return;

            m_DescaledMouse = m_FrameServer.ImageTransform.Untransform(e.Location);

            if (m_ActiveTool == m_PointerTool)
            {
                OnPoke();
                m_FrameServer.Metadata.UpdateTrackPoint(m_FrameServer.CurrentImage);
                ReportForSyncMerge();
            }

            m_FrameServer.Metadata.InitializeCommit(m_FrameServer.VideoReader.Current.Timestamp, m_DescaledMouse);

            if (m_bTextEdit && m_ActiveTool != m_PointerTool && m_iActiveKeyFrameIndex >= 0)
                m_bTextEdit = false;

            // The fact that we stay on this tool or fall back to pointer tool, depends on the tool.
            m_ActiveTool = m_ActiveTool.KeepTool ? m_ActiveTool : m_PointerTool;

            if (m_ActiveTool == m_PointerTool)
            {
                SetCursor(m_PointerTool.GetCursor(0));
                m_PointerTool.OnMouseUp(m_FrameServer.Metadata);
                m_FrameServer.Metadata.Magnifier.OnMouseUp();

                // If we were resizing an SVG drawing, trigger a render.
                // TODO: this is currently triggered on every mouse up, not only on resize !
                DrawingSVG d = m_FrameServer.Metadata.HitDrawing as DrawingSVG;
                if (d != null)
                    d.ResizeFinished();
            }

            if (m_FrameServer.Metadata.HitDrawing != null && !m_FrameServer.Metadata.DrawingInitializing)
            {
                // A drawing was just selected.
                selectionTimer.Start();
            }

            DoInvalidate();
        }
        private void SurfaceScreen_MouseDoubleClick(object sender, MouseEventArgs e)
        {
            if (!m_FrameServer.Loaded || e.Button != MouseButtons.Left || m_ActiveTool != m_PointerTool)
                return;

            OnPoke();

            m_DescaledMouse = m_FrameServer.ImageTransform.Untransform(e.Location);
            m_FrameServer.Metadata.AllDrawingTextToNormalMode();
            m_FrameServer.Metadata.DeselectAll();

            AbstractDrawing hitDrawing = null;

            //------------------------------------------------------------------------------------
            // - If on text, switch to edit mode.
            // - If on sticker, show sticker selector.
            // - If on other drawing, launch the configuration dialog.
            // - Otherwise -> Maximize/Reduce image.
            //------------------------------------------------------------------------------------
            if (m_FrameServer.Metadata.IsOnDrawing(m_iActiveKeyFrameIndex, m_DescaledMouse, currentTimestamp))
            {
                // Double click on a drawing:
                // turn text tool into edit mode, launch config for others.
                AbstractDrawing drawing = m_FrameServer.Metadata.HitDrawing;
                if (drawing is DrawingText)
                {
                    ((DrawingText)drawing).SetEditMode(true, m_DescaledMouse, m_FrameServer.ImageTransform);
                    m_ActiveTool = ToolManager.Tools["Label"];
                    m_bTextEdit = true;
                }
                else if (drawing is DrawingBitmap)
                {
                    DrawingBitmap db = drawing as DrawingBitmap;
                    if (db.IsSticker)
                    {
                        // TODO: UNDO/REDO support.
                        //var drawingId = metadata.HitDrawing.Id;
                        //var managerId = metadata.FindManagerId(metadata.HitDrawing);
                        //var memento = new HistoryMementoModifyDrawing(metadata, managerId, drawingId, metadata.HitDrawing.Name, SerializationFilter.Style);

                        bool changed = db.SelectSticker();
                        DoInvalidate();
                        //m_FrameServer.HistoryStack.PushNewCommand(memento);
                    }
                }
                else
                {
                    ShowSidePanel(1);
                }
            }
            else if ((hitDrawing = m_FrameServer.Metadata.IsOnDetachedDrawing(m_DescaledMouse, currentTimestamp)) != null)
            {
                if (m_FrameServer.Metadata.IsChronoLike(hitDrawing))
                {
                    ShowSidePanel(1);
                }
                else if (hitDrawing is DrawingTrack)
                {
                    ShowSidePanel(2);
                }
            }
            else
            {
                ToggleImageFillMode();
            }
        }
        // Draw only on the player surface, never in exported frames.
        private void DrawPlanePreview(Graphics canvas, IImageToViewportTransformer transform)
        {
            List<Point> points = transform.Transform(planePlacement.Corners);
            Point cursor = viewport.PointToClient(Control.MousePosition);
            if (viewport.ClientRectangle.Contains(cursor))
            {
                Color color = planePlacement.CanAdd(transform.Untransform(cursor)) ? Color.White : Color.Red;
                using (Pen guide = new Pen(color, 2) { DashStyle = DashStyle.Dash })
                {
                    canvas.DrawLine(guide, points[points.Count - 1], cursor);
                    if (points.Count == 3)
                        canvas.DrawLine(guide, cursor, points[0]);
                }
            }

            for (int i = 0; i < points.Count; i++)
            {
                Point p = points[i];
                if (i > 0)
                    canvas.DrawLine(Pens.White, points[i - 1], p);
                canvas.FillEllipse(Brushes.White, p.X - 4, p.Y - 4, 8, 8);
                canvas.DrawEllipse(Pens.Black, p.X - 4, p.Y - 4, 8, 8);
            }
        }

        private void SurfaceScreen_Paint(object sender, PaintEventArgs e)
        {
            //-------------------------------------------------------------------
            // We always draw at full SurfaceScreen size.
            // It is the SurfaceScreen itself that is resized if needed.
            //-------------------------------------------------------------------
            if (!m_FrameServer.Loaded || saveInProgress || dualSaveInProgress)
                return;

            timeWatcher.LogTime("Actual start of paint");

            if (m_FrameServer.CurrentImage != null)
            {
                try
                {
                    // If we are on a keyframe, see if it has any drawing.
                    int iKeyFrameIndex = -1;
                    if (m_iActiveKeyFrameIndex >= 0)
                    {
                        var keyframe = m_FrameServer.Metadata[m_iActiveKeyFrameIndex];
                        if (keyframe != null && keyframe.Drawings.Count > 0)
                        {
                            iKeyFrameIndex = m_iActiveKeyFrameIndex;
                        }
                    }

                    FlushOnGraphics(m_FrameServer.CurrentImage, e.Graphics, m_viewportManipulator.RenderingSize, iKeyFrameIndex, currentTimestamp, m_FrameServer.ImageTransform);

                    if (planePlacement.InProgress)
                        DrawPlanePreview(e.Graphics, m_FrameServer.ImageTransform);

                    if (m_MessageToaster.Enabled)
                    {
                        m_MessageToaster.Draw(e.Graphics);
                    }

                    //log.DebugFormat("play loop to end of paint: {0}/{1}", m_Stopwatch.ElapsedMilliseconds, m_FrameServer.VideoReader.Info.FrameIntervalMilliseconds);
                }
                catch (System.InvalidOperationException)
                {
                    log.Error("Error while painting image. Object is currently in use elsewhere.");
                }
                catch
                {
                    log.Error("Error while painting image.");
                }
            }
            else
            {
                log.Error("Painting screen - no image to display.");
            }

            // Draw Selection Border if needed.
            if (m_bShowImageBorder)
            {
                DrawImageBorder(e.Graphics);
            }

            timeWatcher.LogTime("Finished painting.");
        }
        private void SurfaceScreen_MouseEnter(object sender, EventArgs e)
        {
            // Set focus to surfacescreen to enable mouse scroll
            if (!m_FrameServer.Metadata.TextEditingInProgress)
                viewport.Focus();
        }

        /// <summary>
        /// Paint the current video frame, synched video frame and drawings.
        /// Used by the main rendering loop and all image and video export functions.
        /// </summary>
        private void FlushOnGraphics(Bitmap _sourceImage, Graphics g, Size _renderingSize, int _iKeyFrameIndex, long _iPosition, ImageTransform _transform)
        {
            // Performances:
            // - The global performance depends on the size of the *source* image. Not destination.
            //   (rendering 1 pixel from a 4K source will be slow)
            // What makes the most difference is being able to render the image without scaling.
            // Using unmanaged BitBlt or StretchBlt doesn't seem to do much, DrawingUnscaled() must already do that.
            // The scaling better be done directly in ffmpeg, this cuts on memory usage too.
            // This is why we try to pre-scale the image directly in the reader.
            // This is incompatible with some states like tracking being active or enumerating frames for export.
            // If rescaling is still required:
            // - Using a matrix transform instead of the buit-in interpolation doesn't seem to do much.
            // - InterpolationMode has a sensible effect, but nearest neighbor can look bad.

            long frameTimestamp = m_FrameServer.VideoReader.Current.Timestamp;
            //log.DebugFormat("Rendering frame [{0}].", frameTimestamp);

            // 1. Image
            // Using PixelOffsetMode.Half aligns the pixels as expected.
            g.InterpolationMode = enablePixelFiltering ? InterpolationMode.Bilinear : InterpolationMode.NearestNeighbor;
            g.PixelOffsetMode = PixelOffsetMode.Half;
            //g.CompositingQuality = CompositingQuality.HighSpeed;
            //g.SmoothingMode = SmoothingMode.None;

            timeWatcher.LogTime("Before DrawImage");

            Rectangle rDst = new Rectangle(Point.Empty, _renderingSize);
            bool mirrored = m_FrameServer.Metadata.Mirrored;
            Rectangle zoomWindow = _transform.ZoomWindowInDecodedImage;

            bool drawn = false;
            if (!mirrored && m_FrameServer.VideoReader.Geometry.IsPreScaled)
            {
                // Source image should be at the right size, unless it has been temporarily disabled.
                if (zoomWindow.Size.CloseTo(_renderingSize, 4))
                {
                    g.DrawImageUnscaled(_sourceImage, -zoomWindow.Left, -zoomWindow.Top);
                    drawn = true;
                }
            }
            else if (!mirrored && !_transform.Zooming && _transform.Stretch == 1.0f && _transform.DecodingScale == 1.0)
            {
                // This allow to draw unscaled while tracking or caching for example, provided we are rendering at original size.
                g.DrawImageUnscaled(_sourceImage, - zoomWindow.Left, -zoomWindow.Top);
                drawn = true;
            }

            if (!drawn)
            {
                Rectangle rSrc;
                if (mirrored)
                {
                    rSrc = new Rectangle(
                        _sourceImage.Width - 1 - zoomWindow.X,
                        zoomWindow.Top,
                        -zoomWindow.Width,
                        zoomWindow.Height
                     );
                }
                else
                {
                    rSrc = zoomWindow;
                }

                g.DrawImage(_sourceImage, rDst, rSrc, GraphicsUnit.Pixel);
            }

            timeWatcher.LogTime("After DrawImage");

            // .Sync superposition.
            if (isSynchronized && m_bSyncMerge && m_SyncMergeImage != null)
            {
                // The mirroring, if any, will have been done already and applied to the sync image.
                // (because to draw the other image, we take into account its own mirroring option,
                // not the option in this screen.)
                Rectangle rSyncDst = new Rectangle(0, 0, _renderingSize.Width, _renderingSize.Height);
                g.DrawImage(m_SyncMergeImage, rSyncDst, 0, 0, m_SyncMergeImage.Width, m_SyncMergeImage.Height, GraphicsUnit.Pixel, m_SyncMergeImgAttr);
            }

            // Background color and alpha.
            Color backgroundColor = m_FrameServer.Metadata.BackgroundColor;
            if (backgroundColor.A != 0)
            {
                using (SolidBrush brush = new SolidBrush(backgroundColor))
                    g.FillRectangle(brush, rDst);
            }

            // Drawings.
            if (
                (showDrawings && isCurrentlyPlaying && drawOnPlay) ||
                (showDrawings && !isCurrentlyPlaying))
            {
                // First draw the magnifier, this includes drawing the objects that are under
                // the source area onto the destination area, and then draw the objects on the
                // image. This way we can still have drawings on top of the magnifier destination area.
                FlushMagnifierOnGraphics(_sourceImage, g, _transform, _iKeyFrameIndex, _iPosition);
                FlushDrawingsOnGraphics(g, _transform, _iKeyFrameIndex, _iPosition);
            }

            //log.DebugFormat("Finished rendering frame [{0}].", frameTimestamp);
        }
        private void FlushDrawingsOnGraphics(Graphics canvas, IImageToViewportTransformer transformer, int keyFrameIndex, long timestamp)
        {
            DistortionHelper distorter = m_FrameServer.Metadata.CalibrationHelper.DistortionHelper;
            CameraTransformer camTransformer = m_FrameServer.Metadata.CameraTransformer;

            // Prepare for drawings
            canvas.SmoothingMode = SmoothingMode.AntiAlias;
            canvas.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAlias;
            bool drawAttached = true;
            bool drawDetached = true;
            if (m_FrameServer.Metadata.ActiveVideoFilter != null)
            {
                m_FrameServer.Metadata.ActiveVideoFilter.DrawExtra(canvas, distorter, transformer, timestamp, false);
                drawAttached = m_FrameServer.Metadata.ActiveVideoFilter.DrawAttachedDrawings;
                drawDetached = m_FrameServer.Metadata.ActiveVideoFilter.DrawDetachedDrawings;
            }

            if (drawDetached)
            {
                foreach (AbstractDrawing chrono in m_FrameServer.Metadata.ChronoManager.Drawings)
                {
                    bool selected = m_FrameServer.Metadata.HitDrawing == chrono;
                    chrono.Draw(canvas, distorter, camTransformer, transformer, selected, timestamp);
                }

                foreach (DrawingTrack track in m_FrameServer.Metadata.TrackManager.Drawings)
                {
                    bool selected = m_FrameServer.Metadata.HitDrawing == track;
                    track.Draw(canvas, distorter, camTransformer, transformer, selected, timestamp);
                }

                foreach (AbstractDrawing drawing in m_FrameServer.Metadata.SingletonDrawingsManager.Drawings)
                {
                    bool selected = m_FrameServer.Metadata.HitDrawing == drawing;
                    drawing.Draw(canvas, distorter, camTransformer, transformer, selected, timestamp);
                }
            }

            if (drawAttached)
            {
                if (defaultFadingEnabled)
                {
                    // If fading is on, we ask all drawings to draw themselves with their respective
                    // fading factor for this position.

                    int[] zOrder = m_FrameServer.Metadata.GetKeyframesZOrder(timestamp);

                    // Draw in reverse keyframes z order so the closest next keyframe gets drawn on top (last).
                    for (int kfIndex = zOrder.Length - 1; kfIndex >= 0; kfIndex--)
                    {
                        Keyframe keyframe = m_FrameServer.Metadata.Keyframes[zOrder[kfIndex]];
                        for (int drawingIndex = keyframe.Drawings.Count - 1; drawingIndex >= 0; drawingIndex--)
                        {
                            bool selected = keyframe.Drawings[drawingIndex] == m_FrameServer.Metadata.HitDrawing;
                            keyframe.Drawings[drawingIndex].Draw(canvas, distorter, camTransformer, transformer, selected, timestamp);
                        }
                    }
                }
                else if (keyFrameIndex >= 0)
                {
                    // if fading is off, only draw the current keyframe.
                    // Draw all drawings in reverse order to get first object on the top of Z-order.
                    Keyframe keyframe = m_FrameServer.Metadata.Keyframes[keyFrameIndex];
                    for (int drawingIndex = keyframe.Drawings.Count - 1; drawingIndex >= 0; drawingIndex--)
                    {
                        bool selected = keyframe.Drawings[drawingIndex] == m_FrameServer.Metadata.HitDrawing;
                        keyframe.Drawings[drawingIndex].Draw(canvas, distorter, camTransformer, transformer, selected, timestamp);
                    }
                }
                else
                {
                    // This is not a Keyframe, and fading is off.
                    // Hence, there is no drawings to draw here.
                }
            }
        }
        private void FlushMagnifierOnGraphics(Bitmap currentImage, Graphics canvas, ImageTransform transform, int keyFrameIndex, long timestamp)
        {
            // Note: the Graphics object must not be the one extracted from the image itself.
            // If needed, clone the image.
            if (currentImage == null || m_FrameServer.Metadata.Magnifier.Mode == MagnifierMode.Inactive)
                return;

            // Draw the magnifier source rectangle and magnified area.
            m_FrameServer.Metadata.Magnifier.Draw(
                currentImage, 
                canvas, 
                transform, 
                m_FrameServer.Metadata.Mirrored, 
                m_FrameServer.VideoReader.Geometry.ReferenceSize);

            // Redraw the annotations on top of the magnified area.
            m_FrameServer.Metadata.Magnifier.TransformCanvas(canvas, transform);

            FlushDrawingsOnGraphics(canvas, transform, keyFrameIndex, timestamp);
            canvas.ResetTransform();
            canvas.ResetClip();
        }
        public void DoInvalidate()
        {
            // This function should be the single point where we call for rendering.
            // Here we can decide to render directly on the surface,
            // go through the Windows message pump, force the refresh, etc.
            // Invalidate is asynchronous and several Invalidate calls will be grouped together.
            // Only one repaint will be done.
            viewport.Invalidate();
        }
        public void InvalidateFromMenu()
        {
            ScreenActivated?.Invoke(this, EventArgs.Empty);

            DoInvalidate();
        }
        public void InitializeEndFromMenu(bool cancelLastPoint)
        {
            m_FrameServer.Metadata.InitializeEnd(cancelLastPoint);
        }
        #endregion

        #region PanelCenter Events
        private void PanelCenter_MouseEnter(object sender, EventArgs e)
        {
            panelCenter.Focus();
        }
        private void PanelCenter_MouseClick(object sender, MouseEventArgs e)
        {
            OnPoke();
        }
        private void PanelCenter_Resize(object sender, EventArgs e)
        {
            if (!isConstructed)
                return;
            
            ResizeFinished();
        }
        private void PanelCenter_MouseDown(object sender, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Right)
            {
                RaiseScreenActivated();
                return;
            }

            SurfaceScreen_MouseDown(sender, e);
            
            // The following only make sense if the mouse is somewhere above the image.
            mnuDirectTrack.Enabled = false;
            mnuPasteDrawing.Enabled = false;
            mnuPastePic.Enabled = false;
        }
        #endregion

        #region Keyframes Panel
        private void pnlThumbnails_MouseEnter(object sender, EventArgs e)
        {
            // Give focus to disable keyframe box editing.
            pnlThumbnails2.Focus();
        }
        private void splitKeyframes_Resize(object sender, EventArgs e)
        {
            // Redo the dock/undock if needed to be at the right place.
            // (Could be handled by layout ?)
            CollapseKeyframePanel(m_bKeyframePanelCollapsed);
        }
        private void btnAddKeyframe_Click(object sender, EventArgs e)
        {
            if (m_FrameServer.Loaded)
            {
                AddKeyframe();

                // Set as active screen is done afterwards, so the export as pdf menu is activated
                // even if we had no keyframes yet.
                OnPoke();
            }
        }

        /// <summary>
        /// Update the keyframe controls.
        /// </summary>
        public void OrganizeKeyframes()
        {
            //-----------------------------------------------------------------    
            // We come here after loading the initial batch of keyframes but more likely
            // after an add, delete, or "manual sort" operation.
            // In any case we need to handle multiple add/delete/move, 
            // and add/delete in the middle of the list.
            //
            // We recycle the existing controls as much as possible.
            // Just change the keyframe they are pointing to.
            // Also we don't delete controls, it's costly to recreate, just hide them.
            //-----------------------------------------------------------------
            Stopwatch sw = Stopwatch.StartNew();
            pnlThumbnails2.SuspendLayout();
            keyframeBoxes.Clear();
            m_FrameServer.Metadata.EnableDisableKeyframes();
            var keyframes = m_FrameServer.Metadata.Keyframes;
            int ctrlIndex = 0;
            for (int i = 0; i < keyframes.Count; i++)
            {
                var kf = keyframes[i];
                
                KeyframeBox box;

                // Add a control if needed.
                if (pnlThumbnails2.Controls.Count < ctrlIndex + 1)
                {
                    box = new KeyframeBox(kf);
                    box.Selected += KeyframeControl_Selected;
                    box.ShowCommentsAsked += KeyframeControl_ShowCommentsAsked;
                    box.MoveToCurrentTimeAsked += KeyframeControl_MoveToCurrentTimeAsked;
                    box.DeleteAsked += KeyframeControl_DeleteAsked;
                    box.UpdateProperties();

                    pnlThumbnails2.Controls.Add(box);
                    keyframeBoxes.Add(box);
                    ctrlIndex++;
                    continue;
                }

                // Replace the keyframe in that control if needed.
                box = pnlThumbnails2.Controls[ctrlIndex] as KeyframeBox;
                if (box.Keyframe.Id != kf.Id)
                {
                    box.SetKeyframe(kf);
                }

                box.Visible = true;
                box.UpdateProperties();
                keyframeBoxes.Add(box);
                ctrlIndex++;
            }

            // Hide leftover controls.
            for (int i = keyframes.Count; i < pnlThumbnails2.Controls.Count; i++)
            {
                var oldBox = pnlThumbnails2.Controls[i] as KeyframeBox;
                oldBox.Visible = false;
            }

            log.DebugFormat("Organized {0}/{1} keyframes in {2} ms.", 
                keyframeBoxes.Count, keyframes.Count, sw.ElapsedMilliseconds);

            pnlThumbnails2.ResumeLayout();
            
            if (keyframes.Count == 0)
            {
                CollapseKeyframePanel(true);
            }

            sidePanelKeyframes.OrganizeContent(m_FrameServer.Metadata);

            ActivateKeyframe(currentTimestamp);

            UpdateFramesMarkers();
            DoInvalidate(); // Because of trajectories with keyframes labels.
        }

        /// <summary>
        /// Select the keyframe at the passed timestamp.
        /// Or deselect all if passed -1.
        /// </summary>
        private void ActivateKeyframe(long timestamp)
        {
            // This method is called on each frame during frame-by-frame navigation.
            // keep it fast or fix the strategy.
            planePlacement.ChangeFrame(timestamp);
            sidePanelKeyframes.HighlightKeyframe(timestamp);
            m_iActiveKeyFrameIndex = -1;
            
            for (int i = 0; i < keyframeBoxes.Count; i++)
            {
                var box = keyframeBoxes[i];
                var kf = box.Keyframe;

                if (kf.Timestamp != timestamp)
                {
                    box.UpdateSelected(false);
                    continue;
                }

                m_iActiveKeyFrameIndex = i;

                box.UpdateSelected(true);
                pnlThumbnails2.ScrollControlIntoView(box);

                // If we haven't loaded the thumbnail yet, do it now.
                // This happens when we open files with more than 20 keyframes. 
                if (!kf.HasThumbnails && m_FrameServer.CurrentImage != null)
                {
                    kf.InitializeImage(m_FrameServer.CurrentImage);
                    box.UpdateImage();
                    sidePanelKeyframes.UpdateImage(kf.Id);
                }
            }
        }
        
        /// <summary>
        /// Update keyframe controls visual aspect after a change in
        /// time origin, working zone, time format.
        /// </summary>
        private void UpdateKeyframeControls()
        {
            // FIXME: calling UpdateProperties on the controls should be enough.
            // No need to go through organize.
            OrganizeKeyframes();
        }

        public void GotoNextKeyframe()
        {
            if (m_FrameServer.Metadata.Count == 0)
                return;

            bool wasPlaying = isCurrentlyPlaying;
            int next = -1;
            for (int i = 0; i < m_FrameServer.Metadata.Count; i++)
            {
                if (currentTimestamp < m_FrameServer.Metadata[i].Timestamp)
                {
                    next = i;
                    break;
                }
            }

            if (next >= 0 && m_FrameServer.Metadata[next].Timestamp <= workingZone.End)
                KeyframeControl_Selected(null, new TimeEventArgs(m_FrameServer.Metadata[next].Timestamp));

            if (wasPlaying)
                EnsurePlaying();
        }
        public void GotoPreviousKeyframe()
        {
            if (m_FrameServer.Metadata.Count == 0)
                return;

            bool wasPlaying = isCurrentlyPlaying;
            int prev = -1;
            for (int i = m_FrameServer.Metadata.Count - 1; i >= 0; i--)
            {
                if (currentTimestamp > m_FrameServer.Metadata[i].Timestamp)
                {
                    prev = i;
                    break;
                }
            }

            if (prev >= 0 && m_FrameServer.Metadata[prev].Timestamp >= workingZone.Start)
                KeyframeControl_Selected(null, new TimeEventArgs(m_FrameServer.Metadata[prev].Timestamp));

            if (wasPlaying)
                EnsurePlaying();
        }

        public void AddKeyframe()
        {
            int keyframeIndex = m_FrameServer.Metadata.GetKeyframeIndex(currentTimestamp);
            if (keyframeIndex >= 0)
            {
                // There is already a keyframe here, just select it.
                m_iActiveKeyFrameIndex = keyframeIndex;
                Keyframe keyframe = m_FrameServer.Metadata.GetKeyframe(m_FrameServer.Metadata.GetKeyframeId(keyframeIndex));
                m_FrameServer.Metadata.SelectKeyframe(keyframe);
                return;
            }

            if (KeyframeAdding != null)
                KeyframeAdding(this, new KeyframeAddEventArgs(currentTimestamp, null, Keyframe.DefaultColor));
        }

        public void AddPresetKeyframe(string name, Color color)
        {
            int keyframeIndex = m_FrameServer.Metadata.GetKeyframeIndex(currentTimestamp);
            if (keyframeIndex >= 0)
            {
                // If there is already a keyframe here, do not overwrite it.
                return;
            }

            if (KeyframeAdding != null)
                KeyframeAdding(this, new KeyframeAddEventArgs(currentTimestamp, name, color));
        }

        private void AfterKeyframeAdded(Guid keyframeId)
        {
            if (m_FrameServer.Metadata.KVAImporting)
                return;

            Keyframe keyframe = m_FrameServer.Metadata.GetKeyframe(keyframeId);
            if (keyframe == null)
                return;

            if (!keyframe.HasThumbnails)
                InitializeKeyframe(keyframe);

            OrganizeKeyframes();
            UpdateFramesMarkers();

            if (m_FrameServer.Metadata.Count == 1 && !m_bKeyframePanelCollapsedManual)
                CollapseKeyframePanel(false);

            if (!isCurrentlyPlaying)
                ActivateKeyframe(currentTimestamp);
        }

        private void AfterKeyframeModified(Guid id)
        {
            // A keyframe was modified from the outside. This happens on undo for example.
            // Update the UI version of the keyframe.
            sidePanelKeyframes.UpdateKeyframe(id);
            KeyframeControl_KeyframeUpdated(null, new EventArgs<Guid>(id));
        }

        /// <summary>
        /// Initialize keyframes after KVA file import.
        /// </summary>
        private void InitializeKeyframes()
        {
            int firstOutOfRange = -1;
            int currentKeyframe = -1;
            long lastTimestamp = m_FrameServer.VideoReader.Info.FirstTimeStamp + m_FrameServer.VideoReader.Info.DurationTimeStamps;

            // We only create thumbnails for a few keyframes to avoid freezing on large load.
            // The other ones will be initialized later when the play head lands on them.
            int preloaded = 0;
            int maxPreload = PreferencesManager.PlayerPreferences.PreloadKeyframes;
            foreach (Keyframe kf in m_FrameServer.Metadata.Keyframes)
            {
                currentKeyframe++;

                if (kf.Timestamp < lastTimestamp)
                {
                    if (!kf.HasThumbnails && preloaded < maxPreload)
                        InitializeKeyframe(kf);

                    preloaded++;
                    continue;
                }

                if (firstOutOfRange < 0)
                {
                    firstOutOfRange = currentKeyframe;
                    break;
                }
            }

            if (firstOutOfRange != -1)
                m_FrameServer.Metadata.Keyframes.RemoveRange(firstOutOfRange, m_FrameServer.Metadata.Keyframes.Count - firstOutOfRange);
        }

        /// <summary>
        /// Fully initialize a keyframe thunbmail by seeking to the keyframe position and getting the image.
        /// </summary>
        private void InitializeKeyframe(Keyframe keyframe)
        {
            if (currentTimestamp != keyframe.Timestamp)
            {
                PresentFrame(keyframe.Timestamp);
            }

            if (m_FrameServer.CurrentImage == null)
                return;

            // The actual position may differ from what was originally stored in the keyframe.
            keyframe.InitializePosition(currentTimestamp);
            keyframe.InitializeImage(m_FrameServer.CurrentImage);
        }
        private void DeleteKeyframe(Guid keyframeId)
        {
            if (KeyframeDeleting != null)
                KeyframeDeleting(this, new KeyframeEventArgs(keyframeId));
        }
        private void AfterKeyframeDeleted()
        {
            m_iActiveKeyFrameIndex = m_FrameServer.Metadata.GetKeyframeIndex(currentTimestamp);
            OrganizeKeyframes();
            UpdateFramesMarkers();
            DoInvalidate();
        }
        public void UpdateKeyframes()
        {
            // Primary selection has been image-adjusted,
            // some keyframes may have been impacted.

            bool bAtLeastOne = false;

            foreach (Keyframe kf in m_FrameServer.Metadata.Keyframes)
            {
                if (workingZone.Contains(kf.Timestamp))
                {
                    //kf.ImportImage(m_FrameServer.VideoReader.FrameList[(int)m_FrameServer.VideoReader.GetFrameNumber(kf.Position)].BmpImage);
                    //kf.GenerateDisabledThumbnail();
                    bAtLeastOne = true;
                }
                else
                {
                    // Outside selection : couldn't possibly be impacted.
                }
            }

            if (bAtLeastOne)
                OrganizeKeyframes();

        }
        private void pnlThumbnails_DoubleClick(object sender, EventArgs e)
        {
            if (m_FrameServer.Loaded)
            {
                // On double click in the thumbs panel : Add a keyframe at current pos.
                AddKeyframe();
                OnPoke();
            }
        }

        #region Thumbnail box event Handlers
        private void KeyframeControl_DeleteAsked(object sender, EventArgs e)
        {
            KeyframeBox keyframeBox = sender as KeyframeBox;
            if (keyframeBox == null)
                return;

            DeleteKeyframe(keyframeBox.Keyframe.Id);

            // Set as active screen is done after in case we don't have any keyframes left.
            OnPoke();
        }

        private void KeyframeControl_MoveToCurrentTimeAsked(object sender, EventArgs e)
        {
            log.DebugFormat("Moving existing keyframe to a new time.");

            KeyframeBox keyframeBox = sender as KeyframeBox;
            if (keyframeBox == null)
                return;

            Keyframe keyframe = keyframeBox.Keyframe;
            if (keyframe == null)
                return;

            // If there is already a keyframe at the current time we ignore the request.
            int keyframeIndex = m_FrameServer.Metadata.GetKeyframeIndex(currentTimestamp);
            if (keyframeIndex >= 0)
            {
                log.WarnFormat("Ignored move request: there is already a keyframe at the current time.");
                return;
            }

            // Check if this keyframe is ours.
            var knownKeyframe = m_FrameServer.Metadata.GetKeyframe(keyframe.Id);
            if (knownKeyframe == null)
            {
                // The keyframe is coming from outside.
                // Create a brand new one here and import the data.
                log.DebugFormat("Keyframe move: importing an external keyframe.");

                AddKeyframe();
                Keyframe newKf = m_FrameServer.Metadata.HitKeyframe;
                if (newKf == null)
                {
                    log.ErrorFormat("Keyframe move: a problem occurred while creating the recipient keyframe.");
                    return;
                }

                // Serialize the external keyframe.
                // This is mainly to get a clean clone of the drawing list.
                string serialized = "";
                XmlWriterSettings writerSettings = new XmlWriterSettings();
                writerSettings.Indent = false;
                writerSettings.CloseOutput = true;
                StringBuilder builder = new StringBuilder();
                using (XmlWriter w = XmlWriter.Create(builder, writerSettings))
                {
                    w.WriteStartElement("KeyframeMemento");
                    KeyframeSerializer.Serialize(w, keyframe, SerializationFilter.KVA);
                    w.WriteEndElement();
                    w.Flush();
                    serialized = builder.ToString();
                }

                // Deserialize it back.
                Keyframe copy = KeyframeSerializer.DeserializeMemento(serialized, m_FrameServer.Metadata);
                if (copy == null)
                {
                    log.ErrorFormat("Keyframe move: a problem occurred while deserializing the imported keyframe.");
                    return;
                }

                // Import the data manually.
                // Doing a global Metadata.MergeInsertKeyframe wouldn't work as the original keyframe has a different timestamp.
                newKf.Name = copy.Name;
                newKf.Color = copy.Color;
                newKf.Comments = copy.Comments;
                foreach (var d in copy.Drawings)
                    newKf.Drawings.Add(d);

                // Make sure the drawings are anchored to the right time for fading.
                newKf.Timestamp = currentTimestamp;
            }
            else
            {
                // Change the keyframe reference time.
                keyframe.Timestamp = currentTimestamp;
            }

            m_FrameServer.Metadata.Keyframes.Sort();
            OrganizeKeyframes();
            ActivateKeyframe(currentTimestamp);
            UpdateFramesMarkers();
            DoInvalidate();
        }

        private void KeyframeControl_Selected(object sender, TimeEventArgs e)
        {
            // A keyframe was selected from a keyframe control (thumbnail or side panel),
            // or from a command jumping from keyframe to keyframe.
            // Move to the corresponding time.
            if (!workingZone.Contains(e.Time))
                return;

            BeforeManualMove();

            long targetPosition = e.Time;
            trkSelection.SelPos = targetPosition;
            
            PresentFrame(targetPosition);
        }

        private void KeyframeControl_ShowCommentsAsked(object sender, EventArgs e)
        {
            // Make sure the properties panel is visible.
            if (!isSidePanelVisible)
                ToggleSidePanelVisibility();
        }

        /// <summary>
        /// A keyframe core data was updated from a keyframe control (side panel).
        /// This is raised when we change the name, color or comment from the side panel.
        /// Update whatever is impacted by this.
        /// </summary>
        private void KeyframeControl_KeyframeUpdated(object sender, EventArgs<Guid> e)
        {
            UpdateKeyframeBox(e.Value);
            UpdateFramesMarkers();
            m_FrameServer.Metadata.UpdateTrajectoriesForKeyframes();

            Invalidate();
        }

        private void KeyframeControl_KeyframeDeletionAsked(object sender, EventArgs<Guid> e)
        {
            DeleteKeyframe(e.Value);

            // Set as active screen is done after in case we don't have any keyframes left.
            OnPoke();
        }

        /// <summary>
        /// A drawing was modified from the style tab or tracking tab of the annotation pane.
        /// Update the preset and the drawing on the screen.
        /// </summary>
        private void DrawingControl_DrawingUpdated(object sender, DrawingEventArgs e)
        {
            // Sanity check (should be invalid program if fails).
            if (!(e.Drawing is IDecorable))
                return;

            // The sender is either the drawing side panel or the tracking side panel.
            // They both can change the drawing name so make sure they are updated.
            if (sender == sidePanelDrawing)
            {
                // Auto save the drawing style as the new preset (for this drawing tool).
                ToolManager.SetToolStyleFromDrawing(e.Drawing, ((IDecorable)e.Drawing).StyleElements);
                ToolManager.SavePresets();

                // Possibly update cursor color.
                UpdateCursor();

                if (e.Drawing is DrawingTrack)
                {
                    // Synchronize with the tracking panel.
                    sidePanelTracking.UpdateName();

                    // Update track color in main navbar.
                    UpdateFramesMarkers();
                }
            }
            else if (sender == sidePanelTracking)
            {
                if (e.DrawingAction == DrawingAction.StateChanged)
                {
                    // Synchronize with the style panel.
                    sidePanelDrawing.UpdateName();

                    // Update track length in main navbar.
                    UpdateFramesMarkers();
                }
                else if (e.DrawingAction == DrawingAction.Resized || e.DrawingAction == DrawingAction.TrackingParametersChanged)
                {
                    // Auto save the tracking parameters as the new preset.
                    if (e.Drawing is DrawingTrack)
                    {
                        DrawingTrack track = e.Drawing as DrawingTrack;
                        if (PreferencesManager.PlayerPreferences.TrackingParameters.ContentHash != track.TrackingParameters.ContentHash)
                        {
                            PreferencesManager.PlayerPreferences.TrackingParameters = track.TrackingParameters.Clone();
                        }
                    }
                }
                else 
                {
                    // Moving, Moved, etc. nothing else to do, just invalidate the viewport.
                }
            }

            // Kinematics panel: name, color or data change.
            // Skip the events raised for every mouse move while dragging in the mini viewport,
            // and the tracking status changes, handled by Track_TrackingStatusChanged.
            if (e.DrawingAction != DrawingAction.Moving &&
                e.DrawingAction != DrawingAction.Resizing &&
                e.DrawingAction != DrawingAction.TrackingStatusChanged)
            {
                RefreshKinematicsPanel(e.Drawing);
            }

            // Update the image.
            DoInvalidate();
        }

        /// <summary>
        /// Update the keyframe box holding this keyframe after an external change.
        /// </summary>
        private void UpdateKeyframeBox(Guid id)
        {
            // FIXME: keep a dict of controls indexed by id.
            var box = keyframeBoxes.FirstOrDefault(b => b.Keyframe.Id == id);
            if (box != null)
                box.UpdateProperties();
        }
        #endregion

        #region Docking Undocking
        private void btnDockBottom_Click(object sender, EventArgs e)
        {
            m_bKeyframePanelCollapsedManual = !m_bKeyframePanelCollapsed;
            screenDescriptor.KeyframePanelForceCollapsed = m_bKeyframePanelCollapsedManual;
            CollapseKeyframePanel(!m_bKeyframePanelCollapsed);
        }
        private void splitKeyframes_Panel2_DoubleClick(object sender, EventArgs e)
        {
            m_bKeyframePanelCollapsedManual = !m_bKeyframePanelCollapsed;
            screenDescriptor.KeyframePanelForceCollapsed = m_bKeyframePanelCollapsedManual;
            CollapseKeyframePanel(!m_bKeyframePanelCollapsed);
        }
        private void CollapseKeyframePanel(bool collapse)
        {
            if (collapse)
            {
                // hide the keyframes, change image.
                splitKeyframes.SplitterDistance = splitKeyframes.Height - 25;
                btnDockBottom.BackgroundImage = Resources.undock16x16;
                btnDockBottom.Visible = m_FrameServer.Metadata.Count > 0;
            }
            else
            {
                // show the keyframes, change image.
                splitKeyframes.SplitterDistance = splitKeyframes.Height - 140;
                btnDockBottom.BackgroundImage = Resources.dock16x16;
                btnDockBottom.Visible = true;
            }

            m_bKeyframePanelCollapsed = collapse;
        }
        private void PrepareKeyframesDock()
        {
            // If there's no keyframe, and we will be using a tool,
            // the keyframes dock should be raised.
            // This way we don't surprise the user when he click the screen and the image moves around.
            // (especially problematic when using the Pencil).

            // this is only done for the very first keyframe.
            if (m_FrameServer.Metadata.Count < 1 && !m_bKeyframePanelCollapsedManual)
            {
                CollapseKeyframePanel(false);
            }
        }
        #endregion

        #endregion

        #region Drawings Toolbar Events
        private void drawingTool_Click(object sender, EventArgs e)
        {
            // User clicked on a drawing tool button. A reference to the tool is stored in .Tag
            // Set this tool as the active tool (waiting for the actual use) and set the cursor accordingly.

            // Deactivate magnifier if not commited.
            if (m_FrameServer.Metadata.Magnifier.Initializing)
                DisableMagnifier();

            OnPoke();

            AbstractDrawingTool tool = ((ToolStripItem)sender).Tag as AbstractDrawingTool;
            m_ActiveTool = tool ?? m_PointerTool;
            UpdateCursor();

            // Ensure there's a key image at this position, unless the tool creates unattached drawings.
            if (m_ActiveTool == m_PointerTool && m_FrameServer.Metadata.Count < 1)
                CollapseKeyframePanel(true);
            else if (m_ActiveTool.Attached)
                PrepareKeyframesDock();

            DoInvalidate();
        }
        private void btnMagnifier_Click(object sender, EventArgs e)
        {
            if (!m_FrameServer.Loaded)
                return;

            planePlacement.Clear();
            m_ActiveTool = m_PointerTool;

            switch (m_FrameServer.Metadata.Magnifier.Mode)
            {
                case MagnifierMode.Inactive:
                {
                    ResetZoom(false);
                    m_FrameServer.Metadata.Magnifier.Mode = MagnifierMode.Initializing;
                    SetCursor(cursorManager.GetManipulationCursorMagnifier());

                    if (TrackableDrawingAdded != null)
                        TrackableDrawingAdded(this, new TrackableDrawingEventArgs(m_FrameServer.Metadata.Magnifier as ITrackable));

                    break;
                }
                case MagnifierMode.Initializing:
                {
                    // Revert to no magnification.
                    ResetZoom(false);
                    m_FrameServer.Metadata.Magnifier.Mode = MagnifierMode.Inactive;
                    //btnMagnifier.Image = Drawings.magnifier;
                    SetCursor(m_PointerTool.GetCursor(0));
                    DoInvalidate();
                    break;
                }
                case MagnifierMode.Active:
                default:
                {
                    DisableMagnifier();
                    DoInvalidate();
                    break;
                }
            }
        }
        private void ToggleSidePanelVisibility()
        {
            OnPoke();

            if (!m_FrameServer.Loaded)
                return;

            isSidePanelVisible = !isSidePanelVisible;
            splitViewport_Properties.Panel2Collapsed = !isSidePanelVisible;
            screenDescriptor.SidePanelVisible = isSidePanelVisible;
        }
        /// <summary>
        /// Force show the side panel at the drawing properties tab.
        /// 0: keyframes, 1: drawings, 2: tracking.
        /// </summary>
        private void ShowSidePanel(int index)
        {
            if (!isSidePanelVisible)
                ToggleSidePanelVisibility();

            TabControl tabContainer = splitViewport_Properties.Panel2.Controls[0] as TabControl;
            tabContainer.SelectedIndex = index;
        }
        private void btnColorProfile_Click(object sender, EventArgs e)
        {
            OnPoke();

            // Load, save or modify current profile.
            FormToolPresets ftp = new FormToolPresets();
            FormsHelper.Locate(ftp);
            ftp.ShowDialog();
            ftp.Dispose();

            UpdateCursor();
            DoInvalidate();
        }
        private void UpdateCursor()
        {
            if (m_ActiveTool == m_PointerTool)
            {
                SetCursor(m_PointerTool.GetCursor(0));
            }
            else
            {
                Cursor cursor = m_ActiveTool.Name == "Plane" ? Cursors.Cross :
                    cursorManager.GetToolCursor(m_ActiveTool, m_FrameServer.ImageTransform.Scale);
                SetCursor(cursor);
            }
        }
        private void SetCursor(Cursor _cur)
        {
            viewport.Cursor = _cur;
        }
        #endregion

        #region Context Menus Events

        #region Main
        private void mnuTimeOrigin_Click(object sender, EventArgs e)
        {
            MarkTimeOrigin();
        }
        private void mnuDirectTrack_Click(object sender, EventArgs e)
        {
            // Track the point.
            // m_DescaledMouse would have been set during the MouseDown event.

            DrawingTrack track = new DrawingTrack(m_DescaledMouse, currentTimestamp, m_FrameServer.VideoReader.Info.AverageTimeStampsPerFrame);
            track.Status = TrackStatus.Edit;
            DrawingAdding?.Invoke(this, new DrawingEventArgs(track, m_FrameServer.Metadata.TrackManager.Id));
            
            UpdateAllowPreScaling();
        }

        private void mnuBackground_Click(object sender, EventArgs e)
        {
            Color memo = m_FrameServer.Metadata.BackgroundColor;
            FormBackgroundColor ffc = new FormBackgroundColor(m_FrameServer.Metadata, this);
            ffc.StartPosition = FormStartPosition.CenterScreen;
            ffc.ShowDialog();
            if (ffc.DialogResult != DialogResult.OK)
            {
                m_FrameServer.ChangeBackgroundColor(memo);
            }

            ffc.Dispose();

            DoInvalidate();
        }


        private void mnuPastePic_Click(object sender, EventArgs e)
        {
            if (!Clipboard.ContainsImage())
                return;

            Image img = Clipboard.GetImage();
            if (img == null)
                return;

            Bitmap bmp = new Bitmap(img);

            BeforeAddImageDrawing();
            if (m_FrameServer.Metadata.HitKeyframe == null)
                return;

            AbstractDrawing drawing = new DrawingBitmap(m_FrameServer.VideoReader.Current.Timestamp, m_FrameServer.VideoReader.Info.AverageTimeStampsPerFrame, bmp);

            if (drawing != null && DrawingAdding != null)
                DrawingAdding(this, new DrawingEventArgs(drawing, m_FrameServer.Metadata.HitKeyframe.Id));
        }
        #endregion

        #region Drawings Menus
        private void mnuConfigureDrawingName_Click(object sender, EventArgs e)
        {
            Metadata metadata = m_FrameServer.Metadata;
            AbstractDrawing drawing = metadata.HitDrawing;
            if (drawing == null)
                return;

            var drawingId = metadata.HitDrawing.Id;
            var managerId = metadata.FindManagerId(metadata.HitDrawing);
            var memento = new HistoryMementoModifyDrawing(metadata, managerId, drawingId, metadata.HitDrawing.Name, SerializationFilter.Style);

            FormConfigureDrawingName fcd = new FormConfigureDrawingName(metadata.HitDrawing);
            FormsHelper.Locate(fcd);
            fcd.ShowDialog();

            if (fcd.DialogResult == DialogResult.OK)
            {
                memento.UpdateCommandName(drawing.Name);
                m_FrameServer.HistoryStack.PushNewCommand(memento);

                sidePanelDrawing.SetDrawing(metadata.HitDrawing, managerId, drawingId);
                sidePanelTracking.SetDrawing(metadata.HitDrawing, managerId, drawingId);
            }

            fcd.Dispose();
            DoInvalidate();
        }
        private void mnuConfigureDrawing_Click(object sender, EventArgs e)
        {
            Metadata metadata = m_FrameServer.Metadata;
            Keyframe kf = metadata.HitKeyframe;
            IDecorable drawing = metadata.HitDrawing as IDecorable;
            if (drawing == null || drawing.StyleElements == null || drawing.StyleElements.Elements.Count == 0)
                return;

            var drawingId = metadata.HitDrawing.Id;
            var managerId = metadata.FindManagerId(metadata.HitDrawing);
            var memento = new HistoryMementoModifyDrawing(metadata, managerId, drawingId, metadata.HitDrawing.Name, SerializationFilter.Style);

            FormConfigureDrawing2 fcd = new FormConfigureDrawing2(drawing, DoInvalidate);
            FormsHelper.Locate(fcd);
            fcd.ShowDialog();

            if (fcd.DialogResult == DialogResult.OK)
            {
                memento.UpdateCommandName(drawing.Name);
                metadata.HistoryStack.PushNewCommand(memento);

                // Update the style preset for the parent tool of this drawing
                // so the next time we use this tool it will have the style we just set.
                ToolManager.SetToolStyleFromDrawing(metadata.HitDrawing, drawing.StyleElements);
                ToolManager.SavePresets();
                UpdateCursor();

                sidePanelDrawing.SetDrawing(metadata.HitDrawing, managerId, drawingId);
                sidePanelTracking.SetDrawing(metadata.HitDrawing, managerId, drawingId);
            }

            fcd.Dispose();
            DoInvalidate();
            UpdateFramesMarkers();
        }

        private void mnuVisibilityAlways_Click(object sender, EventArgs e)
        {
            if (mnuVisibilityAlways.Checked)
                return;

            AbstractDrawing drawing = m_FrameServer.Metadata.HitDrawing;
            Guid managerId = m_FrameServer.Metadata.FindManagerId(drawing);
            HistoryMemento memento = new HistoryMementoModifyDrawing(m_FrameServer.Metadata, managerId, drawing.Id, drawing.Name, SerializationFilter.Fading);
            m_FrameServer.HistoryStack.PushNewCommand(memento);

            drawing.InfosFading.AlwaysVisible = true;
            drawing.InfosFading.UseDefault = false;

            mnuVisibilityAlways.Checked = true;
            mnuVisibilityDefault.Checked = false;
            mnuVisibilityCustom.Checked = false;
            DoInvalidate();
        }
        private void mnuVisibilityDefault_Click(object sender, EventArgs e)
        {
            if (mnuVisibilityDefault.Checked)
                return;

            AbstractDrawing drawing = m_FrameServer.Metadata.HitDrawing;
            Guid managerId = m_FrameServer.Metadata.FindManagerId(drawing);
            HistoryMemento memento = new HistoryMementoModifyDrawing(m_FrameServer.Metadata, managerId, drawing.Id, drawing.Name, SerializationFilter.Fading);
            m_FrameServer.HistoryStack.PushNewCommand(memento);

            drawing.InfosFading.AlwaysVisible = false;
            drawing.InfosFading.UseDefault = true;

            mnuVisibilityAlways.Checked = false;
            mnuVisibilityDefault.Checked = true;
            mnuVisibilityCustom.Checked = false;
            DoInvalidate();
        }
        private void mnuVisibilityCustom_Click(object sender, EventArgs e)
        {
            if (mnuVisibilityCustom.Checked)
            {
                mnuVisibilityConfigure_Click(sender, e);
                return;
            }

            AbstractDrawing drawing = m_FrameServer.Metadata.HitDrawing;
            Guid managerId = m_FrameServer.Metadata.FindManagerId(drawing);
            HistoryMemento memento = new HistoryMementoModifyDrawing(m_FrameServer.Metadata, managerId, drawing.Id, drawing.Name, SerializationFilter.Fading);
            m_FrameServer.HistoryStack.PushNewCommand(memento);

            drawing.InfosFading.AlwaysVisible = false;
            drawing.InfosFading.UseDefault = false;

            mnuVisibilityAlways.Checked = false;
            mnuVisibilityDefault.Checked = false;
            mnuVisibilityCustom.Checked = true;
            DoInvalidate();

            // Go to configuration immediately.
            mnuVisibilityConfigure_Click(sender, e);
        }
        private void mnuVisibilityConfigure_Click(object sender, EventArgs e)
        {
            AbstractDrawing drawing = m_FrameServer.Metadata.HitDrawing;

            FormConfigureVisibility f = new FormConfigureVisibility(drawing, viewport);
            FormsHelper.Locate(f);
            f.ShowDialog();
            f.Dispose();
            DoInvalidate();
        }

        private void mnuGotoKeyframe_Click(object sender, EventArgs e)
        {
            AbstractDrawing drawing = m_FrameServer.Metadata.HitDrawing;
            if(drawing.InfosFading == null)
                return;

            long target = drawing.InfosFading.ReferenceTimestamp;
            PresentFrame(target);
        }
        private void mnuDrawingTrackingToggle_Click(object sender, EventArgs e)
        {
            AbstractDrawing drawing = m_FrameServer.Metadata.HitDrawing;
            ToggleTrackingCommand.Execute(drawing);
            
            UpdateAllowPreScaling();
            RefreshImage();
        }

        private void mnuDrawingTrackingTrimTracks_Click(object sender, EventArgs e)
        {
            ITrackable drawing = m_FrameServer.Metadata.HitDrawing as ITrackable;
            if (drawing == null)
                return;

            m_FrameServer.Metadata.TrimAttachedTracks(drawing, currentTimestamp);
            UpdateFramesMarkers();
            RefreshImage();
        }

        private void mnuDrawingTrackingDeleteTracks_Click(object sender, EventArgs e)
        {
            ITrackable drawing = m_FrameServer.Metadata.HitDrawing as ITrackable;
            if (drawing == null)
                return;

            m_FrameServer.Metadata.DeleteAttachedTracks(drawing);
            UpdateFramesMarkers();
            RefreshImage();
        }

        private void mnuCutDrawing_Click(object sender, EventArgs e)
        {
            CutDrawing();
        }

        private void CutDrawing()
        {
            AbstractDrawing drawing = m_FrameServer.Metadata.HitDrawing;
            if (drawing == null || !drawing.IsCopyPasteable)
                return;

            Guid managerId = m_FrameServer.Metadata.FindManagerId(m_FrameServer.Metadata.HitDrawing);
            AbstractDrawingManager manager = m_FrameServer.Metadata.GetDrawingManager(managerId);
            string data = DrawingSerializer.SerializeMemento(m_FrameServer.Metadata, manager.GetDrawing(drawing.Id), SerializationFilter.KVA, false);

            DrawingClipboard.Put(data, drawing.GetCopyPoint(), drawing.Name);

            if (DrawingDeleting != null)
                DrawingDeleting(this, new DrawingEventArgs(drawing, managerId));

            OnPoke();
        }

        private void mnuCopyDrawing_Click(object sender, EventArgs e)
        {
            CopyDrawing();
        }

        private void CopyDrawing()
        {
            AbstractDrawing drawing = m_FrameServer.Metadata.HitDrawing;
            if (drawing == null || !drawing.IsCopyPasteable)
                return;

            Guid managerId = m_FrameServer.Metadata.FindManagerId(m_FrameServer.Metadata.HitDrawing);
            AbstractDrawingManager manager = m_FrameServer.Metadata.GetDrawingManager(managerId);
            string data = DrawingSerializer.SerializeMemento(m_FrameServer.Metadata, manager.GetDrawing(drawing.Id), SerializationFilter.KVA, false);

            DrawingClipboard.Put(data, drawing.GetCopyPoint(), drawing.Name);

            OnPoke();
        }

        private void mnuPasteDrawing_Click(object sender, EventArgs e)
        {
            PasteDrawing(false);
        }
        private void PasteDrawing(bool inPlace)
        {
            string data = DrawingClipboard.Content;
            if (data == null)
                return;

            AbstractDrawing drawing = DrawingSerializer.DeserializeMemento(data, m_FrameServer.Metadata);
            if (drawing == null || !drawing.IsCopyPasteable)
                return;

            Guid managerId = m_FrameServer.Metadata.FindManagerId(drawing);

            // Create a new keyframe if needed.
            if (m_FrameServer.Metadata.IsAttachedDrawing(drawing))
            {
                AddKeyframe();
                Keyframe kf = m_FrameServer.Metadata.HitKeyframe;
                managerId = kf.Id;
            }

            drawing.AfterCopy();

            if (!inPlace)
            {
                // Relocate the drawing under the mouse based on relative motion since the "copy" or "cut" action.
                float dx = m_DescaledMouse.X - DrawingClipboard.Position.X;
                float dy = m_DescaledMouse.Y - DrawingClipboard.Position.Y;
                drawing.MoveDrawing(dx, dy, Keys.None);
                log.DebugFormat("Pasted drawing [{0}] under the mouse.", DrawingClipboard.Name);
            }
            else
            {
                log.DebugFormat("Pasted drawing [{0}] in place.", DrawingClipboard.Name);
            }

            if (DrawingAdding != null)
                DrawingAdding(this, new DrawingEventArgs(drawing, managerId));
        }

        private void mnuDeleteDrawing_Click(object sender, EventArgs e)
        {
            DeleteSelectedDrawing();
        }
        private void DeleteSelectedDrawing()
        {
            AbstractDrawing drawing = m_FrameServer.Metadata.HitDrawing;
            if(drawing == null)
                return;

            if(drawing is AbstractMultiDrawing)
            {
                AbstractMultiDrawing manager = drawing as AbstractMultiDrawing;

                if (MultiDrawingItemDeleting != null)
                    MultiDrawingItemDeleting(this, new MultiDrawingItemEventArgs(manager.SelectedItem, manager));
            }
            else
            {
                Guid managerId = m_FrameServer.Metadata.FindManagerId(m_FrameServer.Metadata.HitDrawing);
                if (DrawingDeleting != null)
                    DrawingDeleting(this, new DrawingEventArgs(drawing, managerId));
            }
        }
        
        public void DrawingCopyAs(AbstractDrawing drawing, string target)
        {
            m_FrameServer.Metadata.DrawingCopyAs(drawing, target);
        }

        #endregion

        #region Trajectory tool menus
        private void mnuDeleteTrajectory_Click(object sender, EventArgs e)
        {
            AbstractDrawing drawing = m_FrameServer.Metadata.HitDrawing;
            if (drawing == null || !(drawing is DrawingTrack))
                return;

            if (DrawingDeleting != null)
                DrawingDeleting(this, new DrawingEventArgs(drawing, m_FrameServer.Metadata.TrackManager.Id));

            // Trigger a refresh of the export to spreadsheet menu, in case we don't have any more trajectory left to export.
            OnPoke();

            // This track no longer disallows pre-scaling.
            // This will still test if any other track is open.
            UpdateAllowPreScaling();
        }
        private void mnuShowKinematicsPanel_Click(object sender, EventArgs e)
        {
            DrawingTrack track = m_FrameServer.Metadata.HitDrawing as DrawingTrack;
            if (track == null)
                return;

            ShowKinematicsPanel(track);
        }
        private void mnuConfigureTrajectory_Click(object sender, EventArgs e)
        {
            DrawingTrack track = m_FrameServer.Metadata.HitDrawing as DrawingTrack;
            if(track == null)
                return;

            // Note that we use SerializationFilter.KVA to backup all data as the dialog allows to modify not only style option but also tracker parameters.
            HistoryMementoModifyDrawing memento = new HistoryMementoModifyDrawing(
                m_FrameServer.Metadata, 
                m_FrameServer.Metadata.TrackManager.Id, 
                track.Id, 
                track.Name, 
                SerializationFilter.KVA);

            formConfigureTrajectoryDisplay fctd = new formConfigureTrajectoryDisplay(
                track, 
                m_FrameServer.Metadata, 
                m_FrameServer.CurrentImage, 
                currentTimestamp, 
                DoInvalidate);

            fctd.StartPosition = FormStartPosition.CenterScreen;
            fctd.ShowDialog();

            if (fctd.DialogResult == DialogResult.OK)
            {
                memento.UpdateCommandName(track.Name);
                m_FrameServer.HistoryStack.PushNewCommand(memento);

                // The dialog may have changed the name or color of the trajectory.
                RefreshKinematicsPanel(track);
            }

            fctd.Dispose();
            DoInvalidate();
            UpdateFramesMarkers();
        }
        private void DisplayClosestFrame(Point p, List<TimedPoint> trackPoints, float timeScale, bool use3D)
        {
            //--------------------------------------------------------------------------
            // This is where the interactivity of the trajectory is done.
            // The user has draged or clicked the trajectory, we find the closest point
            // and we update to the corresponding frame.
            //--------------------------------------------------------------------------

            // Compute the 3D distance (x,y,t) of each point in the path.

            float minDistance = float.MaxValue;
            int closestPointIndex = 0;

            if (use3D)
            {
                // Find closest location on screen in 3D (X, Y, T).
                for (int i = 0; i < trackPoints.Count; i++)
                {
                    float dx = p.X - trackPoints[i].X;
                    float dy = p.Y - trackPoints[i].Y;
                    float dt = currentTimestamp - trackPoints[i].T;
                    dt /= timeScale;

                    float dist = (float)Math.Sqrt((dx * dx) + (dy * dy) + (dt * dt));
                    if (dist < minDistance)
                    {
                        minDistance = dist;
                        closestPointIndex = i;
                    }
                }
            }
            else
            {
                // Find closest location on screen in 2D.
                for (int i = 0; i < trackPoints.Count; i++)
                {
                    float dx = p.X - trackPoints[i].X;
                    float dy = p.Y - trackPoints[i].Y;
                    float dist = (float)Math.Sqrt((dx * dx) + (dy * dy));

                    if (dist < minDistance)
                    {
                        minDistance = dist;
                        closestPointIndex = i;
                    }
                }
            }

            // move to corresponding timestamp.
            PresentFrame(trackPoints[closestPointIndex].T);
        }
        #endregion

        #region Magnifier Menus
        private void mnuMagnifierQuit_Click(object sender, EventArgs e)
        {
            DisableMagnifier();
            DoInvalidate();
        }
        private void mnuMagnifierDirect_Click(object sender, EventArgs e)
        {
            // Use position and magnification to Direct Zoom.
            // Go to direct zoom, at magnifier zoom factor, centered on same point as magnifier.
            m_FrameServer.ImageTransform.Zoom = m_FrameServer.Metadata.Magnifier.Zoom;
            m_FrameServer.ImageTransform.UpdateZoomWindow(m_FrameServer.Metadata.Magnifier.Center, false);
            DisableMagnifier();
            ToastZoom();

            ResizeFinished();
        }
        private void mnuMagnifierFreeze_Click(object sender, EventArgs e)
        {
            Magnifier m = m_FrameServer.Metadata.Magnifier;
            if (m.Frozen)
                m.Unfreeze();
            else
                m.Freeze(m_FrameServer.CurrentImage);

            DoInvalidate();
        }

        private void mnuMagnifierTrack_Click(object sender, EventArgs e)
        {
            ITrackable drawing = m_FrameServer.Metadata.Magnifier as ITrackable;
            ToggleTrackingCommand.Execute(drawing);

            UpdateAllowPreScaling();
            RefreshImage();
        }

        private void DisableMagnifier()
        {
            // Revert to no magnification.
            m_FrameServer.Metadata.Magnifier.Mode = MagnifierMode.Inactive;
            SetCursor(m_PointerTool.GetCursor(0));
        }
        #endregion

        #endregion

        #region DirectZoom
        private void ResetZoom(bool toast)
        {
            m_FrameServer.ImageTransform.ResetZoom();
            zoomHelper.Value = 1.0f;

            m_PointerTool.SetZoomLocation(m_FrameServer.ImageTransform.ZoomWindow.Location);

            if(toast)
                ToastZoom();

            ReportForSyncMerge();
            ResizeFinished();
        }
        private void IncreaseDirectZoom(Point mouseLocation)
        {
            if (m_FrameServer.Metadata.Magnifier.Mode != MagnifierMode.Inactive)
                DisableMagnifier();

            zoomHelper.Increase();
            m_FrameServer.ImageTransform.Zoom = zoomHelper.Value;
            AfterZoomChange(mouseLocation);
        }
        private void DecreaseDirectZoom(Point mouseLocation)
        {
            if (!m_FrameServer.ImageTransform.Zooming)
            {
                // If we are already at the lowest zoom level, recenter the window.
                ResetZoom(false);
                return;
            }

            zoomHelper.Decrease();
            m_FrameServer.ImageTransform.Zoom = zoomHelper.Value;
            AfterZoomChange(mouseLocation);
        }
        private void AfterZoomChange(Point mouseLocation)
        {
            // Mouse location is given in the system of the picture box control.
            m_FrameServer.ImageTransform.UpdateZoomWindow(mouseLocation, false);
            m_PointerTool.SetZoomLocation(m_FrameServer.ImageTransform.ZoomWindow.Location);
            ToastZoom();
            UpdateCursor();
            ReportForSyncMerge();
            ResizeFinished();
        }
        #endregion

        #region Toasts
        private void ToastZoom()
        {
            string message = string.Format("Zoom:{0}", zoomHelper.GetLabel());
            m_MessageToaster.Show(message, 750);
        }
        public void ToastMessage(string message, int duration)
        {
            m_MessageToaster.Show(message, duration);
        }
        #endregion

        #region Synchronisation specifics
        private void AfterSyncAlphaChange()
        {
            m_SyncMergeMatrix.Matrix00 = 1.0f;
            m_SyncMergeMatrix.Matrix11 = 1.0f;
            m_SyncMergeMatrix.Matrix22 = 1.0f;
            m_SyncMergeMatrix.Matrix33 = m_SyncAlpha;
            m_SyncMergeMatrix.Matrix44 = 1.0f;
            m_SyncMergeImgAttr.SetColorMatrix(m_SyncMergeMatrix, ColorMatrixFlag.Default, ColorAdjustType.Bitmap);
        }
        private void IncreaseSyncAlpha()
        {
            if(!m_bSyncMerge)
                return;
            m_SyncAlpha = Math.Max(m_SyncAlpha - 0.1f, 0.0f);
            AfterSyncAlphaChange();
            DoInvalidate();
        }
        private void DecreaseSyncAlpha()
        {
            if(!m_bSyncMerge)
                return;
            m_SyncAlpha = Math.Min(m_SyncAlpha + 0.1f, 1.0f);
            AfterSyncAlphaChange();
            DoInvalidate();
        }
        private void ReportForSyncMerge()
        {
            if(!isSynchronized)
                return;

            // If we are not actually merging, we don't need to clone and send the image.
            // But we still need to report to the screen manager to trigger sync operations.
            Bitmap img = null;

            if(m_bSyncMerge && m_FrameServer.CurrentImage != null)
            {
                // We have to re-apply the transformations here, because when drawing in this screen we draw directly on the canvas.
                // (there is no intermediate image that we could reuse here, this might be a future optimization).
                // We need to clone it anyway, so we might aswell do the transform.
                img = CloneTransformedImage();
            }

            if (ImageChanged != null)
                ImageChanged(this, new EventArgs<Bitmap>(img));
        }
        private Bitmap CloneTransformedImage()
        {
            // TODO: try to render unscaled here as well when possible.
            Size copySize = m_viewportManipulator.RenderingSize;
            Bitmap copy = new Bitmap(copySize.Width, copySize.Height);
            Graphics g = Graphics.FromImage(copy);

            Rectangle rDst;
            if(m_FrameServer.Metadata.Mirrored)
                rDst = new Rectangle(copySize.Width, 0, -copySize.Width, copySize.Height);
            else
                rDst = new Rectangle(0, 0, copySize.Width, copySize.Height);

            if(m_FrameServer.VideoReader.Geometry.IsPreScaled)
                g.DrawImage(m_FrameServer.CurrentImage, rDst, m_FrameServer.ImageTransform.ZoomWindowInDecodedImage, GraphicsUnit.Pixel);
            else
                g.DrawImage(m_FrameServer.CurrentImage, rDst, m_FrameServer.ImageTransform.ZoomWindow, GraphicsUnit.Pixel);

            return copy;
        }
        #endregion

        #region VideoFilters Management
        private void EnableDisableAllPlayingControls(bool enable)
        {
            // Disable playback controls and some other controls for the case
            // of a one-frame rendering. (mosaic, single image)

            if(m_FrameServer.Loaded && !m_FrameServer.VideoReader.CanChangeWorkingZone)
                EnableDisableWorkingZoneControls(false);
            else
                EnableDisableWorkingZoneControls(enable);

            buttonGotoFirst.Enabled = enable;
            buttonGotoLast.Enabled = enable;
            buttonGotoNext.Enabled = enable;
            buttonGotoPrevious.Enabled = enable;
            buttonPlay.Enabled = enable;

            lblSpeedTuner.Enabled = enable;
            trkFrame.EnableDisable(enable);

            trkFrame.Enabled = enable;
            trkSelection.Enabled = enable;
            sldrSpeed.Enabled = enable;

            mnuTimeOrigin.Enabled = enable;
            mnuDirectTrack.Enabled = enable;
            mnuBackground.Enabled = enable;
        }
        private void EnableDisableWorkingZoneControls(bool enable)
        {
            btnSetHandlerLeft.Enabled = enable;
            btnSetHandlerRight.Enabled = enable;
            btnHandlersReset.Enabled = enable;
            btn_HandlersLock.Enabled = enable;
            btnTimeOrigin.Enabled = enable;
            trkSelection.EnableDisable(enable);
        }
        private void EnableDisableExportButtons(bool enable)
        {
            btnExportImage.Enabled = enable;
            btnExportImageSequence.Enabled = enable;
            btnExportVideo.Enabled = enable;
            btnExportVideoSlideshow.Enabled = enable;
            btnExportVideoWithPauses.Enabled = enable;
        }
        private void EnableDisableDrawingTools(bool enable)
        {
            foreach(ToolStripItem tsi in stripDrawingTools.Items)
            {
                tsi.Enabled = enable;
            }
        }
        #endregion

        #region Saving annotations
        private void mnuSaveAnnotations_Click(object sender, EventArgs e)
        {
            if (!m_FrameServer.Loaded)
                return;

            BeforeAnnotationsFileOp();
            SaveAnnotationsAsked?.Invoke(this, EventArgs.Empty);
            AfterAnnotationsFileOp();
        }

        private void mnuSaveAnnotationsAs_Click(object sender, EventArgs e)
        {
            if (!m_FrameServer.Loaded)
                return;

            BeforeAnnotationsFileOp();
            SaveAnnotationsAsAsked?.Invoke(this, EventArgs.Empty);
            AfterAnnotationsFileOp();
        }

        private void mnuSaveDefaultPlayerAnnotations_Click(object sender, EventArgs e)
        {
            if (!m_FrameServer.Loaded)
                return;

            BeforeAnnotationsFileOp();
            SaveDefaultPlayerAnnotationsAsked?.Invoke(this, EventArgs.Empty);
            AfterAnnotationsFileOp();
        }

        private void mnuSaveDefaultCaptureAnnotations_Click(object sender, EventArgs e)
        {
            if (!m_FrameServer.Loaded)
                return;

            BeforeAnnotationsFileOp();
            SaveDefaultCaptureAnnotationsAsked?.Invoke(this, EventArgs.Empty);
            AfterAnnotationsFileOp();
        }

        private void mnuUnloadAnnotations_Click(object sender, EventArgs e)
        {
            if (!m_FrameServer.Loaded)
                return;

            BeforeAnnotationsFileOp();
            UnloadAnnotationsAsked?.Invoke(this, EventArgs.Empty);
            AfterAnnotationsFileOp();
        }

        private void mnuReloadDefaultPlayerAnnotations_Click(object sender, EventArgs e)
        {
            if (!m_FrameServer.Loaded)
                return;

            BeforeAnnotationsFileOp();
            ReloadDefaultPlayerAnnotationsAsked?.Invoke(this, EventArgs.Empty);
            m_iActiveKeyFrameIndex = -1;
            AfterAnnotationsFileOp();
        }

        private void BeforeAnnotationsFileOp()
        {
            StopPlaying();
            RaisePauseAsked();
        }

        private void AfterAnnotationsFileOp()
        {
            PresentFrame(workingZone.Start);
        }
        #endregion

        #region Export

        /// <summary>
        /// Export the current frame with drawings to the clipboard.
        /// </summary>
        private void CopyImageToClipboard()
        {
            if (!m_FrameServer.Loaded || m_FrameServer.CurrentImage == null)
                return;

            BeforeExportVideo();
            Size size = m_FrameServer.VideoReader.Geometry.ReferenceSize;
            Bitmap bmp = new Bitmap(size.Width, size.Height, PixelFormat.Format24bppRgb);
            PaintFlushedImage(bmp);
            Clipboard.SetImage(bmp);
            bmp.Dispose();
            AfterExportVideo();
        }

        private void CopyTimeToClipboard()
        {
            if (!m_FrameServer.Loaded || m_FrameServer.CurrentImage == null)
                return;

            string timecode = m_FrameServer.TimeStampsToTimecode(
                currentTimestamp, 
                TimeType.UserOrigin, 
                timecodeFormat, 
                true);

            Clipboard.SetText(timecode);
        }

        /// <summary>
        /// Called before we start exporting video.
        /// Stop playing and disable custom decoding size.
        /// </summary>
        public void BeforeExportVideo()
        {
            StopPlaying();
            RaisePauseAsked();

            // Force disable pre-scaling as we want to export at the original size.
            memoTimestamp = currentTimestamp;
            saveInProgress = true;
            UpdateAllowPreScaling();
        }

        /// <summary>
        /// Called after we finish exporting video.
        /// </summary>
        public void AfterExportVideo()
        {
            saveInProgress = false;
            dualSaveInProgress = false;

            UpdateAllowPreScaling();
            PresentFrame(memoTimestamp);
        }

        /// <summary>
        /// Paint the current frame with all drawings flushed, at the reference size, onto the passed Bitmap.
        /// </summary>
        public void PaintFlushedImage(Bitmap output)
        {
            Size inputSize = m_FrameServer.VideoReader.Geometry.ReferenceSize;
            if (inputSize != output.Size)
            {
                log.ErrorFormat("Exporting unscaled images: passed bitmap has the wrong size.");
                return;
            }

            int keyframeIndex = m_FrameServer.Metadata.GetKeyframeIndex(currentTimestamp);
            
            using (Graphics canvas = Graphics.FromImage(output))
            {
                canvas.Clear(Color.Black);
                FlushOnGraphics(m_FrameServer.CurrentImage, canvas, output.Size, keyframeIndex, currentTimestamp, m_FrameServer.ImageTransform.Identity);
            }
        }

        /// <summary>
        /// Paint the passed bitmap with the content of video frame passed in, plus the complete compositing pipeline.
        /// The painting is done without zoom.
        /// The passed bitmap should have the same size as the video frame.
        /// This is used to export videos or sequence of images.
        /// Returns true if the passed frame is a keyframe.
        /// </summary>
        public bool GetFlushedImage(VideoFrame vf, Bitmap output)
        {
            if (vf.Image.Size.Width > output.Size.Width || vf.Image.Size.Height > output.Size.Height)
            {
                log.ErrorFormat("Exporting unscaled images: passed bitmap is too small.");
                return false;
            }

            int keyframeIndex = m_FrameServer.Metadata.GetKeyframeIndex(vf.Timestamp);

            // Make sure the trackable drawings are on the right frame.
            m_FrameServer.Metadata.BeforeTrackingStep(vf.Timestamp);
            m_FrameServer.Metadata.SyncTrackableDrawings(vf.Timestamp);
            m_FrameServer.Metadata.CameraTrackingStep();

            using (Graphics canvas = Graphics.FromImage(output))
            {
                canvas.Clear(Color.Black);
                FlushOnGraphics(vf.Image, canvas, output.Size, keyframeIndex, vf.Timestamp, m_FrameServer.ImageTransform.Identity);
            }

            return keyframeIndex != -1;
        }


        #endregion

    }
}
