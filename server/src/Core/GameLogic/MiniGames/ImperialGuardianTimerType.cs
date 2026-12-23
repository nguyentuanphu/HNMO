// <copyright file="ImperialGuardianTimerType.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.MiniGames;

/// <summary>What the time in the fortress of the Imperial Guardian stands for. Unconfirmed: the names, which are those of the packet.</summary>
public enum ImperialGuardianTimerType
{
    /// <summary>The time to pick items up.</summary>
    LootTime,

    /// <summary>The time until the zone begins.</summary>
    Standby,

    /// <summary>The time to defeat the monsters.</summary>
    TimeAttack,
}
