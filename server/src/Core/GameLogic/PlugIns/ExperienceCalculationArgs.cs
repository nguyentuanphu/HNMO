// <copyright file="ExperienceCalculationArgs.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

/// <summary>The experience of a kill, which a <see cref="IExperienceCalculationPlugIn"/> can change.</summary>
/// <param name="player">The player who gets it.</param>
/// <param name="killedObject">What was killed.</param>
/// <param name="experience">The experience.</param>
public class ExperienceCalculationArgs(Player player, IAttackable killedObject, double experience)
{
    /// <summary>Gets the player who gets it.</summary>
    public Player Player { get; } = player;

    /// <summary>Gets what was killed.</summary>
    public IAttackable KilledObject { get; } = killedObject;

    /// <summary>Gets or sets the experience.</summary>
    public double Experience { get; set; } = experience;
}
