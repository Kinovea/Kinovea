using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace Kinovea.ScreenManager
{
    public enum Kinematics
    {
        X,                              // Calibrated horizontal position, optionally filtered.
        Y,                              // Calibrated vertical position, optionally filtered.
        XRaw,                           // Calibrated horizontal position before filtering.
        YRaw,                           // Calibrated vertical position before filtering.

        LinearDistance,                 // Cumulative distance traveled along the trajectory.
        LinearHorizontalDisplacement,   // Signed horizontal displacement from the first trajectory point.
        LinearVerticalDisplacement,     // Signed vertical displacement from the first trajectory point.

        LinearSpeed,                    // Magnitude of velocity estimated from neighboring trajectory points.
        LinearHorizontalVelocity,       // Signed horizontal component of velocity.
        LinearVerticalVelocity,         // Signed vertical component of velocity.

        LinearAcceleration,             // Rate of change of speed (signed tangential acceleration).
        LinearHorizontalAcceleration,   // Rate of change of horizontal velocity.
        LinearVerticalAcceleration,     // Rate of change of vertical velocity.

        AngularPosition,                // Measured angle according to the angle measurement options.
        AngularDisplacement,            // Signed change in angle from the previous sample.
        TotalAngularDisplacement,       // Signed change in angle from the first sample.

        AngularVelocity,                // Rate of change of angular position.
        TangentialVelocity,             // Tangential velocity at the measured radius (r × angular velocity).

        AngularAcceleration,            // Rate of change of angular velocity.
        TangentialAcceleration,         // Tangential acceleration at the measured radius (r × angular acceleration).
        CentripetalAcceleration,        // Magnitude of centripetal acceleration (r × angular velocity²).
        ResultantLinearAcceleration     // Magnitude of the combined tangential and centripetal accelerations.
    }

}
