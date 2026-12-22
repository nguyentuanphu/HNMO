// <copyright file="GensRewardResult.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.Gens;

/// <summary>
/// The results of asking for the reward of a gens.
/// </summary>
public enum GensRewardResult
{
    /// <summary>The player got the reward.</summary>
    Success,

    /// <summary>It isn't the time for it.</summary>
    OutsideRewardPeriod,

    /// <summary>The player gets no reward.</summary>
    NotEligible,

    /// <summary>The inventory is full.</summary>
    InventoryFull,

    /// <summary>The player already has it.</summary>
    AlreadyClaimed,

    /// <summary>The NPC belongs to the other gens.</summary>
    DifferentGensNpc,

    /// <summary>The player belongs to none.</summary>
    NotJoined,
}
