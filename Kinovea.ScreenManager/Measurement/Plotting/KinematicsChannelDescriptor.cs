using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace Kinovea.ScreenManager
{
    /// <summary>
    /// Description of the data used for one time series.
    /// This is used in comboboxes listing the possible kinematic channels.
    /// </summary>
    public class KinematicsChannelDescriptor
    {
        #region Properties
        /// <summary>
        /// User facing name of the channel (e.g. "Horizontal position", "Speed", "Acceleration").
        /// </summary>
        public string Label { get; private set; }

        /// <summary>
        /// The kinematics channel.
        /// </summary>
        public Kinematics Channel { get; private set; }
        #endregion 

        public KinematicsChannelDescriptor(string label, Kinematics channel)
        {
            this.Label = label;
            this.Channel = channel;
        }

        public override string ToString()
        {
            return Label;
        }
    }
}
