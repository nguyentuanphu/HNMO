// <copyright file="LostConnectionDetectionConfiguration.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

/// <summary>The settings for clients which are gone.</summary>
public class LostConnectionDetectionConfiguration
{
    /// <summary>Gets or sets how long a client may be silent. With 0 or less, nobody is disconnected.</summary>
    public TimeSpan Timeout { get; set; } = TimeSpan.FromMinutes(2);
}
