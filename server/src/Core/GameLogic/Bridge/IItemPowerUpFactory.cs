// <copyright file="IItemPowerUpFactory.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using HNMO.AttributeSystem;
using HNMO.DataModel.Entities;

/// <summary>
/// Finds out what worn items add to the attributes of a character.
/// </summary>
/// <remarks>Unconfirmed: the parameters and results. The spec only gives the names of the methods.</remarks>
public interface IItemPowerUpFactory
{
    /// <summary>Gets what a single item adds.</summary>
    /// <param name="item">The item.</param>
    /// <param name="attributes">The attributes of the character.</param>
    /// <returns>The values, in a fixed order.</returns>
    IReadOnlyList<ItemPowerUp> GetPowerUps(Item item, IAttributeSystem attributes);

    /// <summary>Gets what the sets and option combinations of the worn items add.</summary>
    /// <param name="wornItems">All worn items.</param>
    /// <param name="attributes">The attributes of the character.</param>
    /// <returns>The values, in a fixed order.</returns>
    IReadOnlyList<ItemPowerUp> GetSetPowerUps(IEnumerable<Item> wornItems, IAttributeSystem attributes);
}
