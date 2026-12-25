// <copyright file="IExtraKillDrop.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.DropRules;

/// <summary>
/// A plug-in which lets killed monsters drop something besides the drop generator. The plug-in uses it for real
/// kills, and the drop test for tried ones, so that both follow the same rule.
/// </summary>
public interface IExtraKillDrop
{
    /// <summary>
    /// Selects the extra drop of one kill. It only creates a temporary item and must not change anything.
    /// </summary>
    /// <param name="gameContext">The game context of the kill.</param>
    /// <param name="monster">The killed monster.</param>
    /// <param name="randomizer">The randomizer.</param>
    /// <returns>The item, or <see langword="null"/>.</returns>
    Item? RollExtraDrop(IGameContext gameContext, MonsterDefinition monster, IRandomizer randomizer);

    /// <summary>
    /// Selects all extra drops of one kill, for a plug-in which can drop more than one item.
    /// </summary>
    /// <param name="gameContext">The game context of the kill.</param>
    /// <param name="monster">The killed monster.</param>
    /// <param name="randomizer">The randomizer.</param>
    /// <returns>The items.</returns>
    IEnumerable<Item> RollExtraDrops(IGameContext gameContext, MonsterDefinition monster, IRandomizer randomizer)
        => this.RollExtraDrop(gameContext, monster, randomizer) is { } item ? [item] : [];
}
