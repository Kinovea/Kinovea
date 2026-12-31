using System;
using System.Collections.Generic;
using System.Drawing;

namespace Kinovea.ScreenManager
{
    // Keep partial input out of the drawing, tracking and undo systems.
    internal sealed class PlanePlacement
    {
        private readonly List<PointF> corners = new List<PointF>(4);
        private long timestamp;

        public IReadOnlyList<PointF> Corners => corners;
        public bool InProgress => corners.Count > 0;

        public void Clear()
        {
            corners.Clear();
        }

        public void ChangeFrame(long frame)
        {
            if (frame != timestamp)
                Clear();
        }

        public bool CanAdd(PointF point)
        {
            if (corners.Contains(point))
                return false;

            if (corners.Count < 2)
                return true;

            PointF a = corners[0];
            PointF b = corners[1];
            if (corners.Count == 2)
                return Turn(a, b, point) != 0;

            // A perspective mapping needs a strictly convex perimeter.
            PointF c = corners[2];
            double direction = Turn(a, b, c);
            return direction * Turn(b, c, point) > 0 &&
                   direction * Turn(c, point, a) > 0 &&
                   direction * Turn(point, a, b) > 0;
        }

        public PointF[] Add(PointF point, long frame)
        {
            ChangeFrame(frame);
            if (!CanAdd(point))
                return null;

            timestamp = frame;
            corners.Add(point);
            if (corners.Count < 4)
                return null;

            // QuadrilateralF runs clockwise in image coordinates. Keep the
            // first corner as A whichever way the user traced the perimeter.
            if (Turn(corners[0], corners[1], corners[2]) < 0)
                corners.Reverse(1, 3);

            PointF[] result = corners.ToArray();
            Clear();
            return result;
        }

        private static double Turn(PointF a, PointF b, PointF c)
        {
            // Untransform rounds image coordinates to float at fractional zoom.
            double left = ((double)b.X - a.X) * ((double)c.Y - a.Y);
            double right = ((double)b.Y - a.Y) * ((double)c.X - a.X);
            double tolerance = 1e-6 * (Math.Abs(left) + Math.Abs(right));
            return Math.Abs(left - right) <= tolerance ? 0 : left - right;
        }
    }
}
