
namespace Kinovea.Services
{
    /// <summary>
    /// The various type of measurement that "mesurable" drawings can display in their attached label.
    /// </summary>
    public enum MeasureLabelType
    {
        /// <summary>
        /// The label should be hidden.
        /// </summary>
        None,

        /// <summary>
        /// The label should be the name of the object.
        /// </summary>
        Name,

        //----------------------------
        // Time measures
        //----------------------------

        /// <summary>
        /// Time relative to the time origin.
        /// </summary>
        Clock,

        /// <summary>
        /// Time relative to a reference point in the drawing.
        /// </summary>
        RelativeTime,

        /// <summary>
        /// Frame number within a sequence (Kinogram mode).
        /// </summary>
        Frame,


        //----------------------------
        // Position based measures
        //----------------------------

        /// <summary>
        /// 2D position in the coordinate system.
        /// </summary>
        Position,

        /// <summary>
        /// 2D position to the first point in the drawing.
        /// </summary>
        RelativePosition,

        /// <summary>
        /// Distance to the coordinate system origin.
        /// </summary>
        DistanceToOrigin,

        /// <summary>
        /// Travel distance between the reference point of the drawing and the current point.
        /// For a line that's just the lengeth, for a trajectory, the sum of the lengths of the segments.
        /// </summary>
        TravelDistance,

        /// <summary>
        /// Cumulative horizontal travel.
        /// Sum of the absolute value of the horizontal component of each segment.
        /// </summary>
        TravelDistanceX,

        /// <summary>
        /// Cumulative vertical travel.
        /// Sum of the absolute value of the vertical component of each segment).
        /// </summary>
        TravelDistanceY,

        /// <summary>
        /// Angle between a line and the horizontal axis of the coordinate system.
        /// </summary>
        AngleToHorizontal,

        /// <summary>
        /// Angle between a line and the vertical axis of the coordinate system.
        /// </summary>
        AngleToVertical,


        //-------------------------------
        // Speed and acceleration measures
        //-------------------------------

        /// <summary>
        /// Instantaneous speed at the point, based on the position at the previous and next points.
        /// </summary>
        Speed,

        /// <summary>
        /// The horizontal component of the velocity vector.
        /// </summary>
        HorizontalVelocity,

        /// <summary>
        /// The vertical component of the velocity vector.
        /// </summary>
        VerticalVelocity,

        /// <summary>
        /// Magnitude of the acceleration vector.
        /// </summary>
        AccelerationMagnitude,

        /// <summary>
        /// The horizontal component of the acceleration vector.
        /// </summary>
        AccelerationHorizontal,

        /// <summary>
        /// The vertical component of the acceleration vector.
        /// </summary>
        AccelerationVertical,

        /// <summary>
        /// Acceleration in the direction of motion.
        /// </summary>
        LinearTangentialAcceleration,

        //-------------------------------
        // Circle based measures
        //-------------------------------

        /// <summary>
        /// Circle center.
        /// </summary>
        Center,

        /// <summary>
        /// Circle radius.
        /// </summary>
        Radius,

        /// <summary>
        /// Circle diameter.
        /// </summary>
        Diameter,

        /// <summary>
        /// Circle circumference.
        /// </summary>
        Circumference,

        //-------------------------------------------------
        // Counter/Cadence
        //-------------------------------------------------

        /// <summary>
        /// Number of beats or cycles.
        /// </summary>
        Count,

        /// <summary>
        /// Number of beats or cycles to the last beat.
        /// </summary>
        CountReverse,
        
        /// <summary>
        /// Beats per second in this inter-beat section.
        /// If we are exactly on a beat this is based on the previous inter-beat section.
        /// </summary>
        CadenceInstant,

        /// <summary>
        /// Beats per second over a time section.
        /// </summary>
        CadenceAverage,

        /// <summary>
        /// Variation in beats per second squared.
        /// aka: is the tempo accelerating or descelerating.
        /// </summary>
        CadenceVariation,

        /// <summary>
        /// Duration of this inter-beat section.
        /// If we are exactly on a beat this is based on the previous inter-beat section.
        /// </summary>
        PeriodInstant,

        /// <summary>
        /// Average duration of inter-beat section over a time section.
        /// </summary>
        PeriodAverage,


        //-------------------------------------------------
        // Deviation from a model
        //-------------------------------------------------

        /// <summary>
        /// Distance between the current point and the average of the data points.
        /// </summary>
        PointDeviation,

        /// <summary>
        /// Distance between the current point and its projection on the best-fit line of the data.
        /// </summary>
        LineDeviation,

        /// <summary>
        /// Distance between the horizontal component of the point and the average horizontal component of the data.
        /// This is how much the point deviates from a vertical line fitted to the data.
        /// </summary>
        HorizontalDeviation,

        /// <summary>
        /// Distance between the vertical component of the point and the average vertical component of the data.
        /// This is how much the point deviates from a horizontal line fitted to the data.
        /// </summary>
        VerticalDeviation,

        /// <summary>
        /// Distance between the point and the closest point on a circle fitted to the data.
        /// </summary>
        CircularDeviation,

        /// <summary>
        /// Straight-line distance between current and initial coordinates.
        /// </summary>
        DisplacementMagnitude,

        /// <summary>
        /// Signed difference between current and initial X coordinates.
        /// </summary>
        DisplacementX,

        /// <summary>
        /// Signed difference between current and initial Y coordinates.
        /// </summary>
        DisplacementY,
    }
}
