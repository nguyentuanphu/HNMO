// <copyright file="IItemDropRule.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.DropRules;

/// <summary>
/// A rule of a plug-in which can take back an item a monster is about to drop. The plug-in uses it for real kills,
/// and the drop test for tried ones, so that both follow the same rule.
/// </summary>
public interface IItemDropRule
{
    /// <summary>
    /// Determines whether the item doesn't drop. It must not change anything.
    /// </summary>
    /// <param name="gameContext">The game context of the kill.</param>
    /// <param name="item">The item.</param>
    /// <param name="randomizer">The randomizer.</param>
    /// <returns><see langword="true"/>, when the item doesn't drop.</returns>
    bool IsDropCancelled(IGameContext gameContext, Item item, IRandomizer randomizer);
}
