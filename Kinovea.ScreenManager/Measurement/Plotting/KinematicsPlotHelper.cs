using System.Windows.Forms;
using Kinovea.ScreenManager.Languages;

namespace Kinovea.ScreenManager
{
    public static class KinematicsPlotHelper
    {
        /// <summary>
        /// Populate a ComboBox with the channels for linear kinematics.
        /// </summary>
        public static void PopulateLinearKinematicsChannels(ComboBox cmb)
        {
            // To origin
            AddKinematicsChannel(cmb, Kinematics.X, ScreenManagerLang.dlgConfigureTrajectory_ExtraData_HorizontalPosition);
            AddKinematicsChannel(cmb, Kinematics.Y, ScreenManagerLang.dlgConfigureTrajectory_ExtraData_VerticalPosition);
            AddKinematicsChannel(cmb, Kinematics.DistanceToOrigin, ScreenManagerLang.dlgConfigureTrajectory_ExtraData_DistanceToOrigin);

            // To initial point
            AddKinematicsChannel(cmb, Kinematics.DisplacementMagnitude, "Displacement (magnitude)");
            AddKinematicsChannel(cmb, Kinematics.DisplacementHorizontal, "Displacement (horizontal)");
            AddKinematicsChannel(cmb, Kinematics.DisplacementVertical, "Displacement (vertical)");
            
            // Cumulative travel
            AddKinematicsChannel(cmb, Kinematics.TravelDistance, "Travel distance");

            // Speed
            AddKinematicsChannel(cmb, Kinematics.LinearSpeed, ScreenManagerLang.dlgConfigureTrajectory_ExtraData_Speed);
            AddKinematicsChannel(cmb, Kinematics.LinearHorizontalVelocity, ScreenManagerLang.dlgConfigureTrajectory_ExtraData_HorizontalVelocity);
            AddKinematicsChannel(cmb, Kinematics.LinearVerticalVelocity, ScreenManagerLang.dlgConfigureTrajectory_ExtraData_VerticalVelocity);

            // Acceleration
            AddKinematicsChannel(cmb, Kinematics.LinearAcceleration, ScreenManagerLang.dlgConfigureTrajectory_ExtraData_Acceleration);
            AddKinematicsChannel(cmb, Kinematics.LinearHorizontalAcceleration, ScreenManagerLang.dlgConfigureTrajectory_ExtraData_HorizontalAcceleration);
            AddKinematicsChannel(cmb, Kinematics.LinearVerticalAcceleration, ScreenManagerLang.dlgConfigureTrajectory_ExtraData_VerticalAcceleration);
        }

        /// <summary>
        /// Populate a ComboBox with the channels for angular kinematics.
        /// </summary>
        public static void PopulateAngleKinematicsChannels(ComboBox cmb)
        {
            // We don't show the relative displacement from frame to frame 
            // as it is dependent on framerate and thus doesn't make a lot of sense here.
            AddKinematicsChannel(cmb, Kinematics.AngularPosition, ScreenManagerLang.DataAnalysis_AngularPosition);
            AddKinematicsChannel(cmb, Kinematics.TotalAngularDisplacement, ScreenManagerLang.DataAnalysis_TotalAngularDisplacement);
            AddKinematicsChannel(cmb, Kinematics.AngularVelocity, ScreenManagerLang.dlgConfigureTrajectory_ExtraData_AngularVelocity);
            AddKinematicsChannel(cmb, Kinematics.TangentialVelocity, ScreenManagerLang.DataAnalysis_TangentialVelocity);
            AddKinematicsChannel(cmb, Kinematics.AngularAcceleration, ScreenManagerLang.dlgConfigureTrajectory_ExtraData_AngularAcceleration);
            AddKinematicsChannel(cmb, Kinematics.TangentialAcceleration, ScreenManagerLang.DataAnalysis_TangentialAcceleration);
            AddKinematicsChannel(cmb, Kinematics.CentripetalAcceleration, ScreenManagerLang.dlgConfigureTrajectory_ExtraData_CentripetalAcceleration);
            AddKinematicsChannel(cmb, Kinematics.ResultantLinearAcceleration, ScreenManagerLang.DataAnalysis_ResultantLinearAcceleration);
        }

        /// <summary>
        /// Populate a ComboBox with the channels for angle-angle kinematics.
        /// </summary>
        public static void PopulateAngleAngleChannels(ComboBox cmb)
        {
            AddKinematicsChannel(cmb, Kinematics.AngularPosition, ScreenManagerLang.DataAnalysis_AngularPosition);
            AddKinematicsChannel(cmb, Kinematics.AngularVelocity, ScreenManagerLang.dlgConfigureTrajectory_ExtraData_AngularVelocity);
            AddKinematicsChannel(cmb, Kinematics.TangentialVelocity, ScreenManagerLang.DataAnalysis_TangentialVelocity);
        }

        /// <summary>
        /// Add one channel to the combo box.
        /// </summary>
        private static void AddKinematicsChannel(ComboBox cmb, Kinematics channel, string label)
        {
            cmb.Items.Add(new KinematicsChannelDescriptor(label, channel));
        }

        /// <summary>
        /// Returns the abbreviation of the unit used for the given channel.
        /// </summary>
        public static string GetUnitAbbreviation(Kinematics channel, Metadata metadata)
        {
            switch (channel)
            {
                case Kinematics.X:
                case Kinematics.Y:
                case Kinematics.DistanceToOrigin:
                case Kinematics.DisplacementMagnitude:
                case Kinematics.DisplacementHorizontal:
                case Kinematics.DisplacementVertical:
                case Kinematics.TravelDistance:
                    // d
                    return metadata.CalibrationHelper.GetLengthAbbreviation();

                case Kinematics.LinearSpeed:
                case Kinematics.LinearHorizontalVelocity:
                case Kinematics.LinearVerticalVelocity:
                case Kinematics.TangentialVelocity:
                    // v
                    return metadata.CalibrationHelper.GetSpeedAbbreviation();
                
                case Kinematics.LinearAcceleration:
                case Kinematics.LinearHorizontalAcceleration:
                case Kinematics.LinearVerticalAcceleration:
                case Kinematics.TangentialAcceleration:
                case Kinematics.CentripetalAcceleration:
                case Kinematics.ResultantLinearAcceleration:
                    // a
                    return metadata.CalibrationHelper.GetAccelerationAbbreviation();

                case Kinematics.AngularPosition:
                case Kinematics.TotalAngularDisplacement:
                    // theta
                    return metadata.CalibrationHelper.GetAngleAbbreviation();

                case Kinematics.AngularVelocity:
                    // omega
                    return metadata.CalibrationHelper.GetAngularVelocityAbbreviation();

                case Kinematics.AngularAcceleration:
                    // alpha
                    return metadata.CalibrationHelper.GetAngularAccelerationAbbreviation();

                default:
                    return string.Empty;
            }
        }
    }
}
