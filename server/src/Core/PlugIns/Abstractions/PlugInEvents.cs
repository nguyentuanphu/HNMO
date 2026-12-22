// <copyright file="PlugInEvents.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Core.PlugIns
{
    using System;

    /// <summary>
    /// Event arguments carrying the affected plug-in type.
    /// </summary>
    public class PlugInEventArgs : EventArgs
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="PlugInEventArgs"/> class.
        /// </summary>
        /// <param name="plugInType">The affected plug-in type.</param>
        public PlugInEventArgs(Type plugInType)
        {
            this.PlugInType = plugInType ?? throw new ArgumentNullException(nameof(plugInType));
        }

        /// <summary>
        /// Gets the affected plug-in type.
        /// </summary>
        public Type PlugInType { get; }
    }

    /// <summary>
    /// Event arguments carrying an updated <see cref="PlugInConfiguration"/> for a plug-in type.
    /// </summary>
    public class PlugInConfigurationChangedEventArgs : PlugInEventArgs
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="PlugInConfigurationChangedEventArgs"/> class.
        /// </summary>
        /// <param name="plugInType">The affected plug-in type.</param>
        /// <param name="configuration">The updated configuration model.</param>
        public PlugInConfigurationChangedEventArgs(Type plugInType, PlugInConfiguration configuration)
            : base(plugInType)
        {
            this.Configuration = configuration ?? throw new ArgumentNullException(nameof(configuration));
        }

        /// <summary>
        /// Gets the updated configuration model.
        /// </summary>
        public PlugInConfiguration Configuration { get; }
    }
}
