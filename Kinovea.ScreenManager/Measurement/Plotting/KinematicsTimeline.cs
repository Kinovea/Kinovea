using System;
using System.Collections.Generic;

namespace Kinovea.ScreenManager
{
    /// <summary>
    /// A plot-friendly version of one selected kinematics time series.
    /// 
    /// Times are stored seconds relative to the time origin captured at build time,
    /// so the curve and the playhead cursor always use the same reference,
    /// even if the user changes the time origin before the next refresh.
    ///
    /// Smoothing is not done here: the input values come from the existing kinematics pipeline
    /// (Butterworth filtering of coordinates when enabled in preferences).
    /// </summary>
    public class KinematicsTimeline
    {
        #region Properties
        /// <summary>
        /// Time of each valid sample, in seconds relative to the time origin.
        /// </summary>
        public double[] Times { get; private set; }

        /// <summary>
        /// Value of each valid sample, in the calibrated unit.
        /// </summary>
        public double[] Values { get; private set; }

        /// <summary>
        /// Number of samples.
        /// </summary>
        public int Count
        {
            get { return Times.Length; }
        }

        /// <summary>
        /// Whether the timeline has no samples.
        /// </summary>
        public bool IsEmpty
        {
            get { return Times.Length == 0; }
        }

        /// <summary>
        /// Mean value over the samples (each sample has the same weight). 
        /// NaN if empty.
        /// </summary>
        public double Mean { get; private set; }

        /// <summary>
        /// Maximum value. 
        /// NaN if empty.
        /// </summary>
        public double Maximum { get; private set; }

        /// <summary>
        /// Time of the maximum value, in seconds. 
        /// The first occurrence wins. 
        /// NaN if empty.
        /// </summary>
        public double MaximumTime { get; private set; }

        /// <summary>
        /// Minimum value. 
        /// NaN if empty.
        /// </summary>
        public double Minimum { get; private set; }

        /// <summary>
        /// Time of the minimum value, in seconds. 
        /// The first occurrence wins. 
        /// NaN if empty.
        /// </summary>
        public double MinimumTime { get; private set; }
        #endregion

        #region Members
        private readonly long timeOrigin;
        private readonly double timestampsPerSecond;
        private readonly double highSpeedFactor;
        #endregion

        #region Construction
        private KinematicsTimeline(double[] times, double[] values, long timeOrigin, double timestampsPerSecond, double highSpeedFactor)
        {
            this.Times = times;
            this.Values = values;
            this.timeOrigin = timeOrigin;
            this.timestampsPerSecond = timestampsPerSecond;
            this.highSpeedFactor = highSpeedFactor;
            ComputeStatistics();
        }

        /// <summary>
        /// Factory method to build a timeline from raw timestamps and values.
        /// Drops samples with non finite values are dropped (NaN, infinity).
        /// Converts timestamps to seconds relative to the time origin.
        /// </summary>
        public static KinematicsTimeline Build(long[] timestamps, double[] inputValues, long timeOrigin, double timestampsPerSecond, double highSpeedFactor)
        {
            if (timestamps == null || inputValues == null)
                throw new ArgumentNullException();

            if (timestamps.Length != inputValues.Length)
                throw new ArgumentException("timestamps and values must have the same length.");

            if (!IsPositiveFinite(timestampsPerSecond))
                throw new ArgumentOutOfRangeException("timestampsPerSecond");

            if (!IsPositiveFinite(highSpeedFactor))
                throw new ArgumentOutOfRangeException("highSpeedFactor");

            // Drop invalid samples and convert timestamps to seconds relative to the time origin.
            List<double> times = new List<double>(timestamps.Length);
            List<double> values = new List<double>(timestamps.Length);
            for (int i = 0; i < timestamps.Length; i++)
            {
                double v = inputValues[i];
                if (double.IsNaN(v) || double.IsInfinity(v))
                    continue;

                times.Add(ToSeconds(timestamps[i], timeOrigin, timestampsPerSecond, highSpeedFactor));
                values.Add(v);
            }

            return new KinematicsTimeline(times.ToArray(), values.ToArray(), timeOrigin, timestampsPerSecond, highSpeedFactor);
        }

        public static KinematicsTimeline Empty()
        {
            return new KinematicsTimeline(new double[0], new double[0], 0, 1, 1);
        }
        #endregion

        /// <summary>
        /// Convert a video timestamp to the time coordinate used by this timeline, in seconds.
        /// </summary>
        public double TimestampToSeconds(long timestamp)
        {
            return ToSeconds(timestamp, timeOrigin, timestampsPerSecond, highSpeedFactor);
        }

        /// <summary>
        /// Convert a time coordinate of this timeline, in seconds, back to a video timestamp.
        /// The result is rounded to the nearest timestamp. It is not limited to the range covered by the samples,
        /// only to [minTimestamp, maxTimestamp] (the working zone).
        /// Returns -1 if the timeline is empty, the time is NaN or minTimestamp is greater than maxTimestamp.
        /// </summary>
        public long SecondsToTimestamp(double seconds, long minTimestamp, long maxTimestamp)
        {
            if (IsEmpty || double.IsNaN(seconds) || minTimestamp > maxTimestamp)
                return -1;

            if (double.IsPositiveInfinity(seconds))
                return maxTimestamp;
            if (double.IsNegativeInfinity(seconds))
                return minTimestamp;

            double offset = Math.Round(seconds * highSpeedFactor * timestampsPerSecond);
            double timestamp = timeOrigin + offset;
            if (timestamp <= minTimestamp)
                return minTimestamp;
            if (timestamp >= maxTimestamp)
                return maxTimestamp;

            return (long)timestamp;
        }

        /// <summary>
        /// Value at the passed time in seconds, linearly interpolated between the two closest samples.
        /// Returns NaN outside the range covered by the samples.
        /// </summary>
        public double ValueAt(double seconds)
        {
            if (IsEmpty || double.IsNaN(seconds) || seconds < Times[0] || seconds > Times[Times.Length - 1])
                return double.NaN;

            int index = Array.BinarySearch(Times, seconds);
            if (index >= 0)
                return Values[index];

            // Not an exact match: ~index is the first sample after the time, there is always one before it.
            int after = ~index;
            int before = after - 1;
            double ratio = (seconds - Times[before]) / (Times[after] - Times[before]);
            return Values[before] + ratio * (Values[after] - Values[before]);
        }

        #region Private helpers
        /// <summary>
        /// Compute mean, min and max values and their times.
        /// </summary>
        private void ComputeStatistics()
        {
            if (IsEmpty)
            {
                Mean = Maximum = MaximumTime = Minimum = MinimumTime = double.NaN;
                return;
            }

            int maxIndex = 0;
            int minIndex = 0;
            double sum = 0;
            for (int i = 0; i < Values.Length; i++)
            {
                sum += Values[i];
                if (Values[i] > Values[maxIndex])
                    maxIndex = i;
                if (Values[i] < Values[minIndex])
                    minIndex = i;
            }

            Mean = sum / Values.Length;
            Maximum = Values[maxIndex];
            MaximumTime = Times[maxIndex];
            Minimum = Values[minIndex];
            MinimumTime = Times[minIndex];
        }

        /// <summary>
        /// Convert a video timestamp to seconds relative to the time origin.
        /// </summary>
        private static double ToSeconds(long timestamp, long timeOrigin, double timestampsPerSecond, double highSpeedFactor)
        {
            return (timestamp - timeOrigin) / timestampsPerSecond / highSpeedFactor;
        }

        /// <summary>
        /// Check if a double value is positive and finite (not NaN or infinity).
        /// </summary>
        private static bool IsPositiveFinite(double value)
        {
            return value > 0 && !double.IsInfinity(value) && !double.IsNaN(value);
        }
        #endregion
    }
}
