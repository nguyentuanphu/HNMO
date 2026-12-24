// <copyright file="SpeedHackCheckEventArgs.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

/// <summary>What a check for cheats has noticed.</summary>
public class SpeedHackCheckEventArgs : EventArgs
{
    /// <summary>Gets or sets how bad it is. Everything but <see cref="SpeedHackViolationSeverity.None"/> means that something was noticed.</summary>
    public SpeedHackViolationSeverity Severity { get; set; }
}
