#region License
/*
Copyright � Joan Charmant 2008-2009.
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

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Reflection;
using System.Resources;
using System.Threading;
using System.Windows.Forms;
using System.Xml;
using System.Xml.Serialization;

using Kinovea.ScreenManager.Languages;
using Kinovea.Services;

namespace Kinovea.ScreenManager
{
    /// <summary>
    /// This is the original Chronometer object.
    /// Chronometer mode: single time span.
    /// Clock mode: video time based on the time origin or a drawing specific time origin.
    ///
    /// The chronometer mode is superceded by the ChronoMulti object.
    /// </summary>
    [XmlType ("Chrono")]
    public class DrawingChrono : AbstractDrawing, IDecorable, IKvaSerializable, ITimeable
    {
        #region Properties
        public override string ToolDisplayName
        {
            get {  return ScreenManagerLang.ToolTip_DrawingToolChrono; }
        }
        public override int ContentHash
        {
            get
            {
                int iHash = visibleTimestamp.GetHashCode();
                iHash ^= invisibleTimestamp.GetHashCode();
                iHash ^= startCountingTimestamp.GetHashCode();
                iHash ^= stopCountingTimestamp.GetHashCode();
                iHash ^= clockOriginTimestamp.GetHashCode();
                iHash ^= styleData.ContentHash;
                iHash ^= showLabel.GetHashCode();

                return iHash;
            }
        }
        public StyleElements StyleElements
        {
            get { return styleElements;}
        }
        public Color Color
        {
            get { return styleData.GetBackgroundColor(); }
        }
        public Font Font
        {
            get { return styleData.Font; }
        }

        public override InfosFading  InfosFading
        {
            // Fading is not modifiable from outside for chrono.
            // The chrono visibility uses its own mechanism.
            get { return null; }
            set { }
        }
        public override DrawingCapabilities Caps
        {
            get { return DrawingCapabilities.ConfigureColorSize | DrawingCapabilities.CopyPaste; }
        }
        public override List<ToolStripItem> ContextMenu
        {
            get
            {
                throw new InvalidProgramException();
            }
        }

        public long TimeStart
        {
            get { return startCountingTimestamp; }
        }
        public long TimeStop
        {
            get { return stopCountingTimestamp; }
        }
        public long VisibleStart
        {
            get { return visibleTimestamp; }
        }
        public long VisibleStop
        {
            get { return invisibleTimestamp; }
        }
        #endregion

        #region Members
        // Core
        private long visibleTimestamp;               	// chrono becomes visible.
        private long invisibleTimestamp;             	// chrono stops being visible.
        private long startCountingTimestamp;         	// chrono starts counting.
        private long stopCountingTimestamp;          	// chrono stops counting.
        private long clockOriginTimestamp;              // time origin for clock mode.
        private string timecode;
        private bool showLabel;
        // Decoration
        private StyleElements styleElements = new StyleElements();
        private StyleData styleData = new StyleData();
        private InfosFading infosFading;
        private static readonly int allowedFramesOver = 12;  // Number of frames the chrono stays visible after the 'Hiding' point.
        private RoundedRectangle mainBackground = new RoundedRectangle();
        private RoundedRectangle lblBackground = new RoundedRectangle();
        private int backgroundOpacity = 225;

        #region Menu
        private ToolStripMenuItem mnuVisibility = new ToolStripMenuItem();
        private ToolStripMenuItem mnuHideBefore = new ToolStripMenuItem();
        private ToolStripMenuItem mnuShowBefore = new ToolStripMenuItem();
        private ToolStripMenuItem mnuHideAfter = new ToolStripMenuItem();
        private ToolStripMenuItem mnuShowAfter = new ToolStripMenuItem();

        private ToolStripMenuItem mnuAction = new ToolStripMenuItem();
        private ToolStripMenuItem mnuStart = new ToolStripMenuItem();
        private ToolStripMenuItem mnuStop = new ToolStripMenuItem();
        private ToolStripMenuItem mnuDeleteTimes = new ToolStripMenuItem();
        private ToolStripMenuItem mnuMarkOrigin = new ToolStripMenuItem();

        private ToolStripMenuItem mnuShowLabel = new ToolStripMenuItem();
        private ToolStripMenuItem mnuCopyAsAdvanced = new ToolStripMenuItem();
        #endregion

        private static readonly log4net.ILog log = log4net.LogManager.GetLogger(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);
        #endregion

        #region Constructors
        public DrawingChrono(PointF p, long start, double averageTimeStampsPerFrame, StyleElements preset = null)
        {
            // Core
            visibleTimestamp = 0;
            startCountingTimestamp = long.MaxValue;
            stopCountingTimestamp = long.MaxValue;
            invisibleTimestamp = long.MaxValue;
            clockOriginTimestamp = long.MaxValue;
            mainBackground.Rectangle = new RectangleF(p, SizeF.Empty);

            timecode = "error";

            styleData.BackgroundColor = Color.Black;
            styleData.Font = new Font("Arial", 16, FontStyle.Bold);
            styleData.Clock = false;
            if (preset == null)
            {
                preset = ToolManager.GetDefaultStyleElements("Chrono");
            }

            styleElements = preset.Clone();
            BindStyle();

            // We use the InfosFading utility to fade the chrono away.
            // The refererence frame will be the frame at which fading start.
            // Must be updated on "Hide" menu.
            infosFading = new InfosFading(invisibleTimestamp, averageTimeStampsPerFrame);
            infosFading.FadingFrames = allowedFramesOver;
            infosFading.UseDefault = false;

            InitializeMenus();
        }

        public DrawingChrono(XmlReader xmlReader, PointF scale, TimestampMapper timestampMapper, Metadata metadata)
            : this(PointF.Empty, 0, 1, null)
        {
            ReadXml(xmlReader, scale, timestampMapper);
        }
        private void InitializeMenus()
        {
            // Visibility menus.
            mnuShowBefore.Image = Properties.Drawings.showbefore;
            mnuShowAfter.Image = Properties.Drawings.showafter;
            mnuHideBefore.Image = Properties.Drawings.hidebefore;
            mnuHideAfter.Image = Properties.Drawings.hideafter;
            mnuShowBefore.Click += MnuShowBefore_Click;
            mnuShowAfter.Click += MnuShowAfter_Click;
            mnuHideBefore.Click += MnuHideBefore_Click;
            mnuHideAfter.Click += MnuHideAfter_Click;
            mnuVisibility.Image = Properties.Drawings.persistence;
            mnuVisibility.DropDownItems.AddRange(new ToolStripItem[] {
                mnuShowBefore,
                mnuShowAfter,
                new ToolStripSeparator(),
                mnuHideBefore,
                mnuHideAfter
            });

            // Action
            mnuAction.Image = Properties.Resources.action;
            mnuStart.Image = Properties.Drawings.chronostart;
            mnuStop.Image = Properties.Drawings.chronostop;
            
            mnuDeleteTimes.Image = Properties.Resources.bin_empty;
            mnuMarkOrigin.Image = Properties.Resources.marker;
            mnuStart.Click += mnuStart_Click;
            mnuStop.Click += mnuStop_Click;
            mnuDeleteTimes.Click += mnuDeleteSection_Click;
            mnuMarkOrigin.Click += mnuMarkOrigin_Click;

            // Options
            mnuShowLabel.Image = Properties.Drawings.label;
            mnuShowLabel.Click += mnuShowLabel_Click;
            
            mnuCopyAsAdvanced.Image = Properties.Drawings.copy;
            mnuCopyAsAdvanced.Click += mnuCopyAs_Click;
        }
        #endregion

        #region AbstractDrawing Implementation
        public override void Draw(Graphics canvas, DistortionHelper distorter, CameraTransformer cameraTransformer, IImageToViewportTransformer transformer, bool selected, long currentTimestamp)
        {
            if (currentTimestamp < visibleTimestamp)
                return;

            double opacityFactor = 1.0;
            if (currentTimestamp > invisibleTimestamp)
                opacityFactor = infosFading.GetOpacityFactor(currentTimestamp);

            if (opacityFactor <= 0)
                return;

            timecode = GetTimecode(currentTimestamp);
            string text = timecode;

            using (SolidBrush brushBack = styleData.GetBackgroundBrush((int)(opacityFactor * backgroundOpacity)))
            using (SolidBrush brushText = styleData.GetForegroundBrush((int)(opacityFactor * 255)))
            using (Font fontText = styleData.GetFont((float)transformer.Scale))
            {
                SizeF textSize = canvas.MeasureString(text, fontText);
                Point bgLocation = transformer.Transform(mainBackground.Rectangle.Location);
                Size bgSize = new Size((int)textSize.Width, (int)textSize.Height);

                SizeF untransformed = transformer.Untransform(textSize);
                mainBackground.Rectangle = new RectangleF(mainBackground.Rectangle.Location, untransformed);

                Rectangle rect = new Rectangle(bgLocation, bgSize);
                int roundingRadius = fontText.Height / 4;
                RoundedRectangle.Draw(canvas, rect, brushBack, roundingRadius, false, false, null);
                canvas.DrawString(text, fontText, brushText, rect.Location);

                if (showLabel && name.Length > 0)
                {
                    using (Font fontLabel = styleData.GetFont((float)transformer.Scale * 0.5f))
                    {
                        // Note: the alignment here assumes fixed margins of the rounded rectangle class.
                        SizeF lblTextSize = canvas.MeasureString(name, fontLabel);
                        int labelRoundingRadius = fontLabel.Height / 3;
                        int top = rect.Location.Y - (int)lblTextSize.Height - roundingRadius - labelRoundingRadius;
                        Rectangle lblRect = new Rectangle(rect.Location.X, top, (int)lblTextSize.Width, (int)lblTextSize.Height);
                        RoundedRectangle.Draw(canvas, lblRect, brushBack, labelRoundingRadius, true, false, null);
                        canvas.DrawString(name, fontLabel, brushText, lblRect.Location);

                        // Update the rectangle for hit testing.
                        lblBackground.Rectangle = transformer.Untransform(lblRect);
                    }
                }
            }
        }
        public override int HitTest(PointF point, long currentTimestamp, DistortionHelper distorter, IImageToViewportTransformer transformer)
        {
            // Convention: miss = -1, object = 0, handle = n.
            int result = -1;
            long maxHitTimeStamp = invisibleTimestamp;
            if (maxHitTimeStamp != long.MaxValue)
            {
                maxHitTimeStamp = (long)Math.Round(maxHitTimeStamp + (allowedFramesOver * parentMetadata.AverageTimeStampsPerFrame));
            }

            if (currentTimestamp >= visibleTimestamp && currentTimestamp <= maxHitTimeStamp)
            {
                using (Font fontText = styleData.GetFont(1.0f))
                {
                    int roundingRadius = fontText.Height / 4;
                    result = mainBackground.HitTest(point, true, (int)(roundingRadius * 1.8f), transformer);
                }

                if(result < 0)
                    result = lblBackground.HitTest(point, false, 0, transformer);
            }

            return result;
        }
        public override void MoveHandle(PointF point, int handleNumber, Keys modifiers)
        {
            // Invisible handler to change font size.
            int targetHeight = (int)(point.Y - mainBackground.Rectangle.Location.Y);
            StyleElementFontSize elem = styleElements.Elements["font size"] as StyleElementFontSize;
            elem.ForceSize(targetHeight, timecode, styleData.Font);
            UpdateLabelRectangle();
        }
        public override void MoveDrawing(float dx, float dy, Keys modifierKeys)
        {
            mainBackground.Move(dx, dy);
            lblBackground.Move(dx, dy);
        }
        public override PointF GetCopyPoint()
        {
            return mainBackground.Rectangle.Center();
        }
        #endregion

        #region KVA Serialization
        public void WriteXml(XmlWriter w, SerializationFilter filter)
        {
            if (ShouldSerializeCore(filter))
            {
                w.WriteElementString("Position", XmlHelper.WritePointF(mainBackground.Rectangle.Location));

                w.WriteStartElement("Values");

                w.WriteElementString("Visible", (visibleTimestamp == long.MaxValue) ? "-1" : visibleTimestamp.ToString());
                w.WriteElementString("Invisible", (invisibleTimestamp == long.MaxValue) ? "-1" : invisibleTimestamp.ToString());
                w.WriteElementString("StartCounting", (startCountingTimestamp == long.MaxValue) ? "-1" : startCountingTimestamp.ToString());
                w.WriteElementString("StopCounting", (stopCountingTimestamp == long.MaxValue) ? "-1" : stopCountingTimestamp.ToString());
                w.WriteElementString("ClockOrigin", (clockOriginTimestamp == long.MaxValue) ? "-1" : clockOriginTimestamp.ToString());

                // </values>
                w.WriteEndElement();
            }

            if (ShouldSerializeStyle(filter))
            {
                // Label
                w.WriteStartElement("Label");
                w.WriteElementString("Show", showLabel.ToString().ToLower());
                w.WriteEndElement();

                w.WriteStartElement("DrawingStyle");
                styleElements.WriteXml(w);
                w.WriteEndElement();
            }
        }

        public MeasuredDataTime CollectMeasuredData()
        {
            MeasuredDataTime mdt = new MeasuredDataTime();
            mdt.Name = name;
            mdt.VisibleColumns = new HashSet<ChronoColumns>();
            mdt.VisibleColumns.Add(ChronoColumns.Duration);

            MeasuredDataTimeSection mdts = new MeasuredDataTimeSection();
            mdts.Name = "";

            if (!styleData.Clock && startCountingTimestamp != long.MaxValue && stopCountingTimestamp != long.MaxValue)
            {
                float userStart = parentMetadata.GetNumericalTime(startCountingTimestamp, TimeType.UserOrigin);
                float userStop = parentMetadata.GetNumericalTime(stopCountingTimestamp, TimeType.UserOrigin);
                float userDuration = parentMetadata.GetNumericalTime(stopCountingTimestamp - startCountingTimestamp, TimeType.Absolute);

                mdts.Start = userStart;
                mdts.Stop = userStop;
                mdts.Duration = userDuration;
                mdts.Cumul = userDuration;
            }
            else if (styleData.Clock)
            {
                // For clocks using custom time origin return the time of that origin in the global time axis.
                float userStart = 0;
                if (clockOriginTimestamp == long.MaxValue)
                    userStart = parentMetadata.GetNumericalTime(0, TimeType.Absolute);
                else
                    userStart = parentMetadata.GetNumericalTime(clockOriginTimestamp, TimeType.UserOrigin);

                mdts.Start = userStart;
            }

            mdt.Sections.Add(mdts);

            return mdt;
        }


        public void ReadXml(XmlReader xmlReader, PointF scale, TimestampMapper timestampMapper)
        {
            if (xmlReader.MoveToAttribute("id"))
                identifier = new Guid(xmlReader.ReadContentAsString());

            if (xmlReader.MoveToAttribute("name"))
                name = xmlReader.ReadContentAsString();

            xmlReader.ReadStartElement();

            while(xmlReader.NodeType == XmlNodeType.Element)
            {
                switch(xmlReader.Name)
                {
                    case "Position":
                        PointF p = XmlHelper.ParsePointF(xmlReader.ReadElementContentAsString());
                        mainBackground.Rectangle = new RectangleF(p.Scale(scale.X, scale.Y), SizeF.Empty);
                        break;
                    case "Values":
                        ParseWorkingValues(xmlReader, timestampMapper);
                        break;
                    case "DrawingStyle":
                        styleElements.ImportXML(xmlReader);
                        BindStyle();
                        break;
                    case "Label":
                        ParseLabel(xmlReader);
                        break;
                    default:
                        string unparsed = xmlReader.ReadOuterXml();
                        log.DebugFormat("Unparsed content in KVA XML: {0}", unparsed);
                        break;
                }
            }

            xmlReader.ReadEndElement();
            SanityCheckValues();
        }
        private void ParseWorkingValues(XmlReader xmlReader, TimestampMapper timestampMapper)
        {
            if(timestampMapper == null)
            {
                xmlReader.ReadOuterXml();
                return;
            }

            xmlReader.ReadStartElement();

            while(xmlReader.NodeType == XmlNodeType.Element)
            {
                switch(xmlReader.Name)
                {
                    case "Visible":
                        visibleTimestamp = timestampMapper(xmlReader.ReadElementContentAsLong());
                        break;
                    case "Invisible":
                        long hide = xmlReader.ReadElementContentAsLong();
                        invisibleTimestamp = (hide == -1) ? long.MaxValue : timestampMapper(hide);
                        break;
                    case "StartCounting":
                        long start = xmlReader.ReadElementContentAsLong();
                        startCountingTimestamp = (start == -1) ? long.MaxValue : timestampMapper(start);
                        break;
                    case "StopCounting":
                        long stop = xmlReader.ReadElementContentAsLong();
                        stopCountingTimestamp = (stop == -1) ? long.MaxValue : timestampMapper(stop);
                        break;
                    case "ClockOrigin":
                        long origin = xmlReader.ReadElementContentAsLong();
                        clockOriginTimestamp = (origin == -1) ? long.MaxValue : timestampMapper(origin);
                        break;
                    case "UserDuration":
                        xmlReader.ReadOuterXml();
                        break;
                    default:
                        string unparsed = xmlReader.ReadOuterXml();
                        log.DebugFormat("Unparsed content in KVA XML: {0}", unparsed);
                        break;
                }
            }

            xmlReader.ReadEndElement();
        }
        private void SanityCheckValues()
        {
            visibleTimestamp = Math.Max(visibleTimestamp, 0);
            invisibleTimestamp = Math.Max(invisibleTimestamp, 0);
            startCountingTimestamp = Math.Max(startCountingTimestamp, 0);
            stopCountingTimestamp = Math.Max(stopCountingTimestamp, 0);

            if (styleData.Clock)
                return;

            if (stopCountingTimestamp < startCountingTimestamp)
                stopCountingTimestamp = long.MaxValue;
        }
        private void ParseLabel(XmlReader xmlReader)
        {
            xmlReader.ReadStartElement();

            while(xmlReader.NodeType == XmlNodeType.Element)
            {
                switch(xmlReader.Name)
                {
                    // In older versions chronos used to have a label property. It was later merged with the general name property of drawings.
                    // 0.8.27 should already store the label in the name property.
                    // For older formats we import it here.
                    // The current format doesn't export this "Text" tag at all.
                    case "Text":
                        string label = xmlReader.ReadElementContentAsString();
                        if (!string.IsNullOrEmpty(label) && label != name)
                            name = label;
                        break;
                    case "Show":
                        showLabel = XmlHelper.ParseBoolean(xmlReader.ReadElementContentAsString());
                        break;
                    default:
                        string unparsed = xmlReader.ReadOuterXml();
                        log.DebugFormat("Unparsed content in KVA XML: {0}", unparsed);
                        break;
                }
            }

            xmlReader.ReadEndElement();
        }
        #endregion

        # region ITimeable

        public void StartStop(long timestamp)
        {
            if (styleData.Clock)
                return;

            if (timestamp < visibleTimestamp || timestamp > invisibleTimestamp)
                return;

            // There are two general approaches to deal with existing data.
            // 1. respect: ignore the command if there is already the same event in the future.
            // 2. overwrite: move existing start/stop points to the current time.
            //
            // Current approach: respect.
            // The rationale is that we can't really do a proper overwrite just with the shortcut anyway,
            // we can't move the start further for example, as it's a combo start/stop command,
            // when we are within the live section we don't know if the user wants to push the start or pull the end.
            if (startCountingTimestamp == long.MaxValue)
            {
                // There is no section yet: start one now.
                CaptureMemento(SerializationFilter.Core);
                startCountingTimestamp = timestamp;
            }
            else if (timestamp < startCountingTimestamp)
            {
                // We are before the start: do nothing.
                return;
            }
            else if (stopCountingTimestamp != long.MaxValue)
            {
                // The section already has an ending: do nothing.
                // Simplest and most conservative approach.
                return;
            }
            else
            {
                // The section is opened: close it now.
                CaptureMemento(SerializationFilter.Core);
                stopCountingTimestamp = timestamp;
            }
        }

        public void Split(long timestamp)
        {
            // Nothing to do, the basic chronometer doesn't support split times.
        }

        public void Beat(long timestamp)
        {
            // Nothing to do.
        }

        #endregion

        #region Tool-specific context menu

        /// <summary>
        /// Get the context menu.
        /// </summary>
        public List<ToolStripItem> GetContextMenu(long timestamp)
        {
            List<ToolStripItem> contextMenu = new List<ToolStripItem>();
            ReloadMenusCulture();

            mnuAction.DropDownItems.Clear();

            if (styleData.Clock)
            {
                mnuAction.DropDownItems.AddRange(new ToolStripItem[] {
                    mnuMarkOrigin,
                });
            }
            else
            {
                mnuAction.DropDownItems.AddRange(new ToolStripItem[] {
                    mnuStart,
                    mnuStop,
                    new ToolStripSeparator(),
                    mnuDeleteTimes,
                });
            }

            mnuShowLabel.Checked = showLabel;

            contextMenu.AddRange(new ToolStripItem[] {
                mnuVisibility,
                mnuAction,
                mnuShowLabel,
            });

            return contextMenu;
        }

        public ToolStripMenuItem GetCopyAsMenu()
        {
            return styleData.Clock ? null : mnuCopyAsAdvanced;
        }

        private void ReloadMenusCulture()
        {
            // Visibility
            mnuVisibility.Text = ScreenManagerLang.Generic_Visibility;
            mnuHideBefore.Text = ScreenManagerLang.mnuHideBefore;
            mnuShowBefore.Text = ScreenManagerLang.mnuShowBefore;
            mnuHideAfter.Text = ScreenManagerLang.mnuHideAfter;
            mnuShowAfter.Text = ScreenManagerLang.mnuShowAfter;

            // Action
            mnuAction.Text = ScreenManagerLang.mnuAction;
            mnuStart.Text = ScreenManagerLang.mnuChronoStart;
            mnuStop.Text = ScreenManagerLang.mnuChronoStop;
            mnuDeleteTimes.Text = ScreenManagerLang.mnuAction_Chrono_DeleteTimes;
            mnuMarkOrigin.Text = ScreenManagerLang.mnuMarkTimeAsOriginClock;
            
            // Options
            mnuShowLabel.Text = ScreenManagerLang.mnuShowLabel;
            
            mnuCopyAsAdvanced.Text = "Duplicate as advanced stopwatch";
        }

        private void MnuShowBefore_Click(object sender, EventArgs e)
        {
            CaptureMemento(SerializationFilter.Core);
            visibleTimestamp = 0;
            infosFading.DisableAlwaysVisible();
            InvalidateFromMenu(sender);
        }

        private void MnuShowAfter_Click(object sender, EventArgs e)
        {
            CaptureMemento(SerializationFilter.Core);
            invisibleTimestamp = long.MaxValue;
            infosFading.DisableAlwaysVisible();
            infosFading.ReferenceTimestamp = invisibleTimestamp;
            InvalidateFromMenu(sender);
        }

        private void MnuHideBefore_Click(object sender, EventArgs e)
        {
            CaptureMemento(SerializationFilter.Core);
            visibleTimestamp = CurrentTimestampFromMenu(sender);
            infosFading.DisableAlwaysVisible();
            InvalidateFromMenu(sender);
        }

        private void MnuHideAfter_Click(object sender, EventArgs e)
        {
            CaptureMemento(SerializationFilter.Core);
            invisibleTimestamp = CurrentTimestampFromMenu(sender);
            infosFading.DisableAlwaysVisible();
            infosFading.ReferenceTimestamp = invisibleTimestamp;
            InvalidateFromMenu(sender);
        }

        private void mnuStart_Click(object sender, EventArgs e)
        {
            CaptureMemento(SerializationFilter.Core);
            startCountingTimestamp = CurrentTimestampFromMenu(sender);

            if (stopCountingTimestamp < startCountingTimestamp)
                stopCountingTimestamp = long.MaxValue;

            InvalidateFromMenu(sender);
            UpdateFramesMarkersFromMenu(sender);
        }

        private void mnuStop_Click(object sender, EventArgs e)
        {
            CaptureMemento(SerializationFilter.Core);
            stopCountingTimestamp = CurrentTimestampFromMenu(sender);

            if (stopCountingTimestamp <= startCountingTimestamp)
                startCountingTimestamp = stopCountingTimestamp;

            if (stopCountingTimestamp > invisibleTimestamp)
                invisibleTimestamp = stopCountingTimestamp;

            InvalidateFromMenu(sender);
            UpdateFramesMarkersFromMenu(sender);
        }

        private void mnuCopyAs_Click(object sender, EventArgs e)
        {
            CopyAsFromMenu(sender, this, "ChronoMulti");
        }

        private void mnuDeleteSection_Click(object sender, EventArgs e)
        {
            CaptureMemento(SerializationFilter.Core);

            startCountingTimestamp = long.MaxValue;
            stopCountingTimestamp = long.MaxValue;

            InvalidateFromMenu(sender);
            UpdateFramesMarkersFromMenu(sender);
        }

        private void mnuMarkOrigin_Click(object sender, EventArgs e)
        {
            CaptureMemento(SerializationFilter.Core);
            clockOriginTimestamp = CurrentTimestampFromMenu(sender);
            InvalidateFromMenu(sender);
        }

        private void mnuShowLabel_Click(object sender, EventArgs e)
        {
            CaptureMemento(SerializationFilter.Style);
            showLabel = !mnuShowLabel.Checked;
            InvalidateFromMenu(sender);
        }
        #endregion

        #region Lower level helpers
        private void BindStyle()
        {
            StyleElements.SanityCheck(styleElements, ToolManager.GetDefaultStyleElements("Chrono"));
            styleElements.Bind(styleData, "Bicolor", "color");
            styleElements.Bind(styleData, "Font", "font size");
            styleElements.Bind(styleData, "Toggles/Clock", "clock");
        }
        private void UpdateLabelRectangle()
        {
            using(Font f = styleData.GetFont(0.5F))
            {
                SizeF size = TextHelper.MeasureString(name, f);
                lblBackground.Rectangle = new RectangleF(
                    mainBackground.X, mainBackground.Y - lblBackground.Rectangle.Height, size.Width + 11, size.Height);
            }
        }
        private string GetTimecode(long currentTimestamp)
        {
            if (styleData.Clock)
            {
                // Relative clock mode: video time relative to origin.
                // Origin is either the drawing-specific origin, or this hasn't been set yet, the video-wide origin.
                if (clockOriginTimestamp == long.MaxValue)
                    return parentMetadata.TimeCodeBuilder(currentTimestamp, TimeType.UserOrigin, TimecodeFormat.Unknown, true);
                else
                    return parentMetadata.TimeCodeBuilder(currentTimestamp - clockOriginTimestamp, TimeType.Absolute, TimecodeFormat.Unknown, true);
            }

            // Stopwatch mode.
            long durationTimestamps;
            if (currentTimestamp <= startCountingTimestamp)
            {
                // Before start. Keep min value.
                durationTimestamps = 0;
            }
            else if (currentTimestamp > stopCountingTimestamp)
            {
                // After stop. Keep max value.
                durationTimestamps = stopCountingTimestamp - startCountingTimestamp;
            }
            else
            {
                durationTimestamps = currentTimestamp - startCountingTimestamp;
            }

            return parentMetadata.TimeCodeBuilder(durationTimestamps, TimeType.Absolute, TimecodeFormat.Unknown, true);
        }

        /// <summary>
        /// Capture the current state to the undo/redo stack.
        /// </summary>
        private void CaptureMemento(SerializationFilter filter)
        {
            var memento = new HistoryMementoModifyDrawing(parentMetadata, parentMetadata.ChronoManager.Id, this.Id, this.Name, filter);
            parentMetadata.HistoryStack.PushNewCommand(memento);
        }
        #endregion
    }
}
