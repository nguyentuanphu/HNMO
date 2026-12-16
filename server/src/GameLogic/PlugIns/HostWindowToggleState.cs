// <copyright file="HostWindowToggleState.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

/// <summary>
/// Persisted state of host-window runtime toggles (maintenance mode and weekend EXP boost).
/// </summary>
public sealed class HostWindowToggleState
{
    /// <summary>Gets or sets a value indicating whether maintenance mode blocks player logins.</summary>
    public bool MaintenanceMode { get; set; }

    /// <summary>Gets or sets a value indicating whether the weekend 2x EXP boost is active.</summary>
    public bool WeekendBoost { get; set; }

    /// <summary>Gets or sets the UTC timestamp of the last toggle update.</summary>
    public DateTimeOffset? UpdatedAtUtc { get; set; }
}
