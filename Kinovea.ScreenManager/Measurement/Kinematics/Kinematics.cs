using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace Kinovea.ScreenManager
{
    public enum Kinematics
    {
        // 1. Relative to the (moving) coordinate system origin.
        XRaw,                           // Calibrated horizontal position before filtering.
        YRaw,                           // Calibrated vertical position before filtering.
        X,                              // Calibrated horizontal position, optionally filtered.
        Y,                              // Calibrated vertical position, optionally filtered.
        DistanceToOrigin,               // Distance between current coordinates and the origin of the coordinate system.

        // 2. Relative to the initial point of the trajectory.
        DisplacementMagnitude,          // Distance between current and initial coordinates.
        DisplacementHorizontal,         // Signed difference between current and initial X coordinates.
        DisplacementVertical,           // Signed difference between current and initial Y coordinates.

        // 3. Cumulative over the entire trajectory so far.
        TravelDistance,                 // Cumulative distance traveled along the trajectory.
        
        // Direction vector
        LinearSpeed,                    // Magnitude of velocity estimated from neighboring trajectory points.
        LinearVelocityHorizontal,       // Signed horizontal component of velocity.
        LinearVelocityVertical,         // Signed vertical component of velocity.

        // Acceleration vector
        LinearAccelerationMagnitude,    // Magnitude of acceleration.
        LinearAccelerationHorizontal,   // Rate of change of horizontal velocity.
        LinearAccelerationVertical,     // Rate of change of vertical velocity.
        LinearTangentialAcceleration,   // Rate of change of speed (signed tangential acceleration).

        // Angular kinematics
        AngularPosition,                // Measured angle according to the angle measurement options.
        TotalAngularDisplacement,       // Signed change in angle from the first sample.

        AngularVelocity,                // Rate of change of angular position.
        TangentialVelocity,             // Tangential velocity at the measured radius (r × angular velocity).

        AngularAcceleration,            // Rate of change of angular velocity.
        TangentialAcceleration,         // Tangential acceleration at the measured radius (r × angular acceleration).
        CentripetalAcceleration,        // Magnitude of centripetal acceleration (r × angular velocity²).
        ResultantLinearAcceleration     // Magnitude of the combined tangential and centripetal accelerations.
    }

}
