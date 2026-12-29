using System;
using System.Collections.Generic;

namespace Kinovea.ScreenManager
{
    public partial class KinematicsPanel
    {
        // Keep the selection policy independent of the controls and of DrawingTrack.
        // Checking a channel can scan many samples, so only do it as a fallback.
        internal static int SelectTrackIndex<T>(List<T> tracks, Guid preferred, Func<T, Guid> getId, Predicate<T> hasEnoughData)
        {
            if (tracks == null)
                throw new ArgumentNullException(nameof(tracks));
            if (getId == null)
                throw new ArgumentNullException(nameof(getId));
            if (hasEnoughData == null)
                throw new ArgumentNullException(nameof(hasEnoughData));

            if (tracks.Count == 0)
                return -1;

            if (preferred != Guid.Empty)
            {
                int index = tracks.FindIndex(track => getId(track) == preferred);
                if (index >= 0)
                    return index;
            }

            int fallback = tracks.FindIndex(hasEnoughData);
            return fallback >= 0 ? fallback : 0;
        }

        // A curve needs two finite samples in the selected channel.
        internal static bool HasEnoughSamples(double[] values)
        {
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
    }
}
