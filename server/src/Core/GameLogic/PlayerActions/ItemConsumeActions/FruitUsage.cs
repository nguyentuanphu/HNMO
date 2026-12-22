// <copyright file="FruitUsage.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.ItemConsumeActions;

/// <summary>What a player wants to do with a stat fruit.</summary>
public enum FruitUsage
{
    /// <summary>Nothing was chosen. All other items are used like this.</summary>
    Undefined,

    /// <summary>The fruit adds points to a stat.</summary>
    AddPoints,

    /// <summary>The fruit takes points away from a stat, and the player can spend them again.</summary>
    RemovePoints,
}
