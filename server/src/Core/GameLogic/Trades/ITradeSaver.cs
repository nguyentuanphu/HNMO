// <copyright file="ITradeSaver.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using HNMO.DataModel.Entities;

/// <summary>Saves what two players have exchanged.</summary>
public interface ITradeSaver
{
    /// <summary>Saves both players. The items and the money have changed hands already, and nobody else changes their data meanwhile.</summary>
    /// <param name="first">The one player.</param>
    /// <param name="second">The other player.</param>
    /// <param name="toFirst">The items which the first one has got.</param>
    /// <param name="toSecond">The items which the second one has got.</param>
    /// <returns>What became of it. If nothing was saved, the items belong to the data of their former owners again.</returns>
    ValueTask<TradeSaveResult> SaveAsync(Player first, Player second, IReadOnlyCollection<Item> toFirst, IReadOnlyCollection<Item> toSecond);
}
