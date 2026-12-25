// <copyright file="CrywolfMonsterGroup.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Crywolf;

using HNMO.Pathfinding;

/// <summary>A group of the army with a leader and its followers.</summary>
public class CrywolfMonsterGroup
{
    /// <summary>Gets or sets the number of the wave with which the group comes.</summary>
    public byte WaveNumber { get; set; }

    /// <summary>Gets or sets the column to which the leader goes at first.</summary>
    public byte AdvanceGoalX { get; set; }

    /// <summary>Gets or sets the row to which the leader goes at first.</summary>
    public byte AdvanceGoalY { get; set; }

    /// <summary>Gets or sets the column to which the leader goes for the attack on the statue.</summary>
    public byte AttackGoalX { get; set; }

    /// <summary>Gets or sets the row to which the leader goes for the attack on the statue.</summary>
    public byte AttackGoalY { get; set; }

    /// <summary>Gets the place to which the leader goes.</summary>
    /// <param name="stage">What the army does.</param>
    /// <returns>The place; <c>null</c> as long as the army waits.</returns>
    public Point? GetGoal(CrywolfArmyStage stage) => stage switch
    {
        CrywolfArmyStage.Advance => new(this.AdvanceGoalX, this.AdvanceGoalY),
        CrywolfArmyStage.AttackGoal => new(this.AttackGoalX, this.AttackGoalY),
        _ => null,
    };
}
