// <copyright file="AttackSpeedProfile.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

/// <summary>How fast one skill can be used.</summary>
public class AttackSpeedProfile
{
    /// <summary>Gets or sets the number of the skill. It also counts for the skills which replace it.</summary>
    public short SkillId { get; set; }

    /// <summary>Gets or sets which speed counts.</summary>
    public AttackSpeedSource SpeedSource { get; set; }

    /// <summary>Gets or sets the time between two uses without any speed, in milliseconds.</summary>
    public double BaseDelayMs { get; set; } = 450;

    /// <summary>Gets or sets by how many milliseconds each point of speed makes it shorter.</summary>
    public double ScalingFactor { get; set; } = 1.2;

    /// <summary>Gets or sets the shortest time, in milliseconds.</summary>
    public double MinimumIntervalMs { get; set; } = 60;
}
