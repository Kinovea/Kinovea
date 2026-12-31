using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Kinovea.ScreenManager
{
    /// <summary>
    /// Type of action for drawing events.
    /// </summary>
    public enum DrawingAction
    {
        Unknown,

        Adding,         // Drawing constructed but not yet added to the metadata.
        Added,          // Drawing added to the metadata.
        Deleting,       // Drawing captured before deletion, to allow undo.
        Deleted,        // Drawing removed from the metadata.
        
        Selected,

        NameChanged,
        StyleChanged,

        DataChanged,
        Moving,
        Moved,
        Resizing,
        Resized,

        TrackingStatusChanged,
        TrackingParametersChanged,
    }
}
