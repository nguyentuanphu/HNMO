// <copyright file="CrywolfArmyStage.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Crywolf;

/// <summary>What the army of Balgass does.</summary>
public enum CrywolfArmyStage
{
    /// <summary>It waits at its places.</summary>
    Wait,

    /// <summary>It moves towards the statue of the wolf.</summary>
    Advance,

    /// <summary>It attacks the statue.</summary>
    AttackGoal,
}
