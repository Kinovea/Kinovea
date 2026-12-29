#region License
/*
Copyright © Joan Charmant 2013.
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
using System.Linq;
using System.Text;
using System.Drawing;
using Kinovea.Services;

namespace Kinovea.ScreenManager
{
    /// <summary>
    /// Build time series data for various linear kinematics values.
    /// Input: one list of timed XY positions.
    /// </summary>
    public class LinearKinematics
    {
        private static readonly log4net.ILog log = log4net.LogManager.GetLogger(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        public TimeSeriesCollection BuildKinematics(FilteredTrajectory traj, CalibrationHelper calibrationHelper)
        {
            TimeSeriesCollection tsc = new TimeSeriesCollection(traj.Length);

            if (traj.Length == 0)
                return tsc;

            tsc.AddTimes(traj.Times);
            tsc.AddComponent(Kinematics.XRaw, traj.RawXs);
            tsc.AddComponent(Kinematics.YRaw, traj.RawYs);
            tsc.AddComponent(Kinematics.X, traj.Xs);
            tsc.AddComponent(Kinematics.Y, traj.Ys);

            Func<int, PointF> getCoord;
            if (traj.CanFilter)
                getCoord = traj.Coordinates;
            else 
                getCoord = traj.RawCoordinates;

            tsc.InitializeKinematicComponents(new List<Kinematics>(){

                Kinematics.DistanceToOrigin,

                Kinematics.DisplacementMagnitude,
                Kinematics.DisplacementHorizontal,
                Kinematics.DisplacementVertical,

                Kinematics.TravelDistance,

                Kinematics.LinearSpeed,
                Kinematics.LinearVelocityHorizontal,
                Kinematics.LinearVelocityVertical,

                Kinematics.LinearAccelerationMagnitude,
                Kinematics.LinearAccelerationHorizontal,
                Kinematics.LinearAccelerationVertical,
                Kinematics.LinearTangentialAcceleration,
            });

            ComputeDistances(tsc, getCoord);
            ComputeVelocities(tsc, calibrationHelper, getCoord);
            ComputeAccelerations(tsc, calibrationHelper);
            InvalidateDerivativeEdges(tsc, calibrationHelper);
            return tsc;
        }

        private void ComputeDistances(TimeSeriesCollection tsc, Func<int, PointF> getCoord)
        {
            // Note: the coordinates are already calibrated and relative to the moving coordinate system.
            PointF origin = PointF.Empty;
            PointF start = getCoord(0);

            tsc[Kinematics.DistanceToOrigin][0] = GetDistance(origin, start, Component.Magnitude);
            tsc[Kinematics.DisplacementMagnitude][0] = 0;
            tsc[Kinematics.DisplacementHorizontal][0] = 0;
            tsc[Kinematics.DisplacementVertical][0] = 0;
            tsc[Kinematics.TravelDistance][0] = 0;

            for (int i = 1; i < tsc.Length; i++)
            {
                PointF a = getCoord(i - 1);
                PointF b = getCoord(i);
                
                tsc[Kinematics.DistanceToOrigin][i] = GetDistance(origin, b, Component.Magnitude);

                tsc[Kinematics.DisplacementMagnitude][i] = GetDistance(start, b, Component.Magnitude);
                tsc[Kinematics.DisplacementHorizontal][i] = GetDistance(start, b, Component.Horizontal);
                tsc[Kinematics.DisplacementVertical][i] = GetDistance(start, b, Component.Vertical);

                tsc[Kinematics.TravelDistance][i] = tsc[Kinematics.TravelDistance][i-1] + GetDistance(a, b, Component.Magnitude);
            }
        }

        private void ComputeVelocities(TimeSeriesCollection tsc, CalibrationHelper calibrationHelper, Func<int, PointF> getCoord)
        {
            if (tsc.Length <= 2)
            {
                PadVelocities(tsc);
                ComputeSpeed(tsc);
                return;
            }

            for (int i = 1; i < tsc.Length - 1; i++)
            {
                PointF a = getCoord(i-1);
                PointF b = getCoord(i+1);
                float t = calibrationHelper.GetTime(2);

                tsc[Kinematics.LinearVelocityHorizontal][i] = (double)calibrationHelper.ConvertSpeed(GetSpeed(a, b, t, Component.Horizontal));
                tsc[Kinematics.LinearVelocityVertical][i] = (double)calibrationHelper.ConvertSpeed(GetSpeed(a, b, t, Component.Vertical));
            }

            PadVelocities(tsc);

            if (PreferencesManager.PlayerPreferences.EnableHighSpeedDerivativesSmoothing)
            {
                // Second pass: apply extra smoothing to the derivatives.
                // This is only applied for high speed videos where the digitization is very noisy 
                // due to the combination of increased time resolution and decreased spatial resolution.
                double constantVelocitySpan = 40;
                MovingAverage filter = new MovingAverage();
                double[] averagedHorizontalVelocity = filter.FilterSamples(tsc[Kinematics.LinearVelocityHorizontal], calibrationHelper.CaptureFramesPerSecond, constantVelocitySpan, 1);
                double[] averagedVerticalVelocity = filter.FilterSamples(tsc[Kinematics.LinearVelocityVertical], calibrationHelper.CaptureFramesPerSecond, constantVelocitySpan, 1);

                for (int i = 0; i < tsc.Length; i++)
                {
                    tsc[Kinematics.LinearVelocityHorizontal][i] = averagedHorizontalVelocity[i];
                    tsc[Kinematics.LinearVelocityVertical][i] = averagedVerticalVelocity[i];
                }
            }

            ComputeSpeed(tsc);
        }

        private void ComputeSpeed(TimeSeriesCollection tsc)
        {
            double[] vx = tsc[Kinematics.LinearVelocityHorizontal];
            double[] vy = tsc[Kinematics.LinearVelocityVertical];
            double[] speed = tsc[Kinematics.LinearSpeed];

            for (int i = 0; i < tsc.Length; i++)
            {
                speed[i] = Math.Sqrt(vx[i] * vx[i] + vy[i] * vy[i]);
            }
        }

        private void ComputeAccelerations(TimeSeriesCollection tsc, CalibrationHelper calibrationHelper)
        {
            if (tsc.Length <= 4)
            {
                PadAccelerations(tsc);
                ComputeAccelerationMagnitude(tsc);
                ComputeTangentialAcceleration(tsc);
                return;
            }

            // First pass: velocity vector.
            for (int i = 2; i < tsc.Length - 2; i++)
            {
                float t = calibrationHelper.GetTime(2);

                double horizontalAcceleration = (tsc[Kinematics.LinearVelocityHorizontal][i + 1] - tsc[Kinematics.LinearVelocityHorizontal][i - 1]) / t;
                tsc[Kinematics.LinearAccelerationHorizontal][i] = calibrationHelper.ConvertAccelerationFromVelocity((float)horizontalAcceleration);

                double verticalAcceleration = (tsc[Kinematics.LinearVelocityVertical][i + 1] - tsc[Kinematics.LinearVelocityVertical][i - 1]) / t;
                tsc[Kinematics.LinearAccelerationVertical][i] = calibrationHelper.ConvertAccelerationFromVelocity((float)verticalAcceleration);
            }

            PadAccelerations(tsc);

            if (PreferencesManager.PlayerPreferences.EnableHighSpeedDerivativesSmoothing)
            {
                // Second pass: extra smoothing.
                // This is only applied for high speed videos where the digitization is very noisy 
                // due to the combination of increased time resolution and decreased spatial resolution.
                double constantAccelerationSpan = 50;
                MovingAverage filter = new MovingAverage();
            
                double[] averagedHorizontalAcceleration = filter.FilterSamples(tsc[Kinematics.LinearAccelerationHorizontal], calibrationHelper.CaptureFramesPerSecond, constantAccelerationSpan, 2);
                double[] averagedVerticalAcceleration = filter.FilterSamples(tsc[Kinematics.LinearAccelerationVertical], calibrationHelper.CaptureFramesPerSecond, constantAccelerationSpan, 2);

                for (int i = 0; i < tsc.Length; i++)
                {
                    tsc[Kinematics.LinearAccelerationHorizontal][i] = averagedHorizontalAcceleration[i];
                    tsc[Kinematics.LinearAccelerationVertical][i] = averagedVerticalAcceleration[i];
                }
            }

            ComputeAccelerationMagnitude(tsc);
            ComputeTangentialAcceleration(tsc);
        }

        private void ComputeAccelerationMagnitude(TimeSeriesCollection tsc)
        {
            double[] ax = tsc[Kinematics.LinearAccelerationHorizontal];
            double[] ay = tsc[Kinematics.LinearAccelerationVertical];
            double[] magnitude = tsc[Kinematics.LinearAccelerationMagnitude];

            for (int i = 0; i < tsc.Length; i++)
            {
                if (double.IsNaN(ax[i]) || double.IsInfinity(ax[i]) ||
                    double.IsNaN(ay[i]) || double.IsInfinity(ay[i]))
                {
                    magnitude[i] = double.NaN;
                    continue;
                }

                magnitude[i] = Math.Sqrt(ax[i] * ax[i] + ay[i] * ay[i]);
            }
        }

        private void ComputeTangentialAcceleration(TimeSeriesCollection tsc)
        {
            double[] vx = tsc[Kinematics.LinearVelocityHorizontal];
            double[] vy = tsc[Kinematics.LinearVelocityVertical];

            double[] ax = tsc[Kinematics.LinearAccelerationHorizontal];
            double[] ay = tsc[Kinematics.LinearAccelerationVertical];

            double[] speed = tsc[Kinematics.LinearSpeed];
            double[] tangential = tsc[Kinematics.LinearTangentialAcceleration];

            for (int i = 0; i < tsc.Length; i++)
            {
                if (speed[i] > 0 && !double.IsInfinity(speed[i]))
                {
                    tangential[i] = (vx[i] * ax[i] + vy[i] * ay[i]) / speed[i];
                }
                else
                {
                    tangential[i] = double.NaN;
                }
            }
        }

        /// <summary>
        /// Invalidate the edges of the derivative time series to avoid boundary artifacts.
        /// These samples are unreliable and they pollute the statistics.
        /// </summary>
        private void InvalidateDerivativeEdges(TimeSeriesCollection tsc, CalibrationHelper calibrationHelper)
        {
            // Experimental margins for filtering boundary artifacts.
            const double velocityMarginSeconds = 0.1;
            const double accelerationMarginSeconds = 0.2;

            double fps = calibrationHelper.CaptureFramesPerSecond;

            int velocityMargin = Math.Max(1, (int)Math.Ceiling(velocityMarginSeconds * fps));
            int accelerationMargin = Math.Max(velocityMargin + 1, (int)Math.Ceiling(accelerationMarginSeconds * fps));

            // Velocity
            TimeSeriesPadder.Pad(tsc[Kinematics.LinearVelocityHorizontal], velocityMargin);
            TimeSeriesPadder.Pad(tsc[Kinematics.LinearVelocityVertical], velocityMargin);
            TimeSeriesPadder.Pad(tsc[Kinematics.LinearSpeed], velocityMargin);

            // Acceleration
            TimeSeriesPadder.Pad(tsc[Kinematics.LinearAccelerationHorizontal], accelerationMargin);
            TimeSeriesPadder.Pad(tsc[Kinematics.LinearAccelerationVertical], accelerationMargin);
            TimeSeriesPadder.Pad(tsc[Kinematics.LinearAccelerationMagnitude], accelerationMargin);
            TimeSeriesPadder.Pad(tsc[Kinematics.LinearTangentialAcceleration], accelerationMargin);
        }
        #region Low level

        private float GetDistance(PointF a, PointF b, Component component)
        {
            float d = 0;
            switch (component)
            {
                case Component.Magnitude:
                    d = GeometryHelper.GetDistance(a, b);
                    break;
                case Component.Horizontal:
                    d = b.X - a.X;
                    break;
                case Component.Vertical:
                    d = b.Y - a.Y;
                    break;
            }

            return d;
        }
        
        /// <summary>
        /// Computes velocity between points a and b.
        /// t : time span between a and b.
        /// </summary>
        private float GetSpeed(PointF a, PointF b, float t, Component component)
        {
            float d = GetDistance(a, b, component);
            return d / t;
        }

        private void PadVelocities(TimeSeriesCollection tsc)
        {
            TimeSeriesPadder.Pad(tsc[Kinematics.LinearVelocityHorizontal], 1);
            TimeSeriesPadder.Pad(tsc[Kinematics.LinearVelocityVertical], 1);
            return;
        }

        private void PadAccelerations(TimeSeriesCollection tsc)
        {
            TimeSeriesPadder.Pad(tsc[Kinematics.LinearAccelerationHorizontal], 2);
            TimeSeriesPadder.Pad(tsc[Kinematics.LinearAccelerationVertical], 2);
            return;
        }

        #endregion
    }
}
