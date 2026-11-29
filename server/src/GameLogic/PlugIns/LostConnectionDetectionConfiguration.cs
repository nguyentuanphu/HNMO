// <copyright file="LostConnectionDetectionConfiguration.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

/// <summary>
/// Configuration for the <see cref="LostConnectionDetectionPlugIn"/>.
/// </summary>
public class LostConnectionDetectionConfiguration
{
    /// <summary>
    /// Gets or sets the time after which a connection is considered lost, when its client didn't report that it's alive.
    /// </summary>
    /// <remarks>
    /// The game client reports it every 20 seconds, so the default tolerates five missing reports: a weak device
    /// loading a map, or a mobile network that is switched, may stay silent for a while (owner 2026-11-28: lenient).
    /// A dead network is found sooner by the socket's keep-alive. A value of zero disables the detection.
    /// </remarks>
    [Display(ResourceType = typeof(PlugInResources), Name = nameof(PlugInResources.LostConnectionDetectionConfiguration_Timeout_Name), Description = nameof(PlugInResources.LostConnectionDetectionConfiguration_Timeout_Description))]
    public TimeSpan Timeout { get; set; } = TimeSpan.FromMinutes(2);
}
