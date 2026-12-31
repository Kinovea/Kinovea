using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Text;

namespace Kinovea.ScreenManager
{
    public interface IDrawingHostView
    {
        long CurrentTimestamp { get; }

        Bitmap CurrentImage { get; }

        /// <summary>
        /// A drawing made an update to its data and needs the viewport to be redrawn.
        /// </summary>
        void InvalidateFromDrawing();

        /// <summary>
        /// An initializable drawing has added its last initialization point.
        /// </summary>
        void InitializationCompleted(bool cancelLastPoint);

        /// <summary>
        /// A time-based drawing needs to update its frame markers in the timeline.
        /// </summary>
        void UpdateFrameMarkers();

        /// <summary>
        /// A track trimmed itself.
        /// </summary>
        void TrackTrimmed(DrawingTrack track);

        /// <summary>
        /// A drawing wants to be duplicated as a different type.
        /// </summary>
        void DrawingCopyAs(AbstractDrawing drawing, string target);
    }
}
