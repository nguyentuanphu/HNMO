// <copyright file="TradeSaver.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using HNMO.DataModel.Entities;

/// <summary>Saves the two players together inside a single atomic transaction.</summary>
public sealed class TradeSaver : ITradeSaver
{
    /// <inheritdoc />
    public async ValueTask<TradeSaveResult> SaveAsync(Player first, Player second, IReadOnlyCollection<Item> toFirst, IReadOnlyCollection<Item> toSecond)
    {
        Move(toFirst, second, first);
        Move(toSecond, first, second);
        var result = await first.TrySavePairAsync(second).ConfigureAwait(false);
        if (result == TradeSaveResult.NotSaved)
        {
            Move(toFirst, first, second);
            Move(toSecond, second, first);
        }

        return result;
    }

    private static void Move(IEnumerable<Item> items, Player from, Player to)
    {
        foreach (var item in items)
        {
            from.PersistenceContext.Detach(item);
            to.PersistenceContext.AttachWithoutParent(item);
        }
    }
}
