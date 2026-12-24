// <copyright file="ItemCostPieces.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Items;

/// <summary>
/// The pieces of an item which a cost takes, see <see cref="ItemCosts"/>.
/// </summary>
/// <param name="Item">The item.</param>
/// <param name="Pieces">The pieces; less than the size of a stack when a part of it stays in the bag.</param>
public readonly record struct ItemCostPieces(Item Item, int Pieces);
