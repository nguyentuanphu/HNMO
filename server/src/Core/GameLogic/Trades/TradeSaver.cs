// <copyright file="TradeSaver.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using HNMO.DataModel.Entities;

/// <summary>Saves the two players one after the other.</summary>
/// <remarks>It's not one step for a database. The database part has to bring a saver which does both or nothing.</remarks>
public sealed class TradeSaver : ITradeSaver
{
    /// <inheritdoc />
    public async ValueTask<TradeSaveResult> SaveAsync(Player first, Player second, IReadOnlyCollection<Item> toFirst, IReadOnlyCollection<Item> toSecond)
    {
        Move(toFirst, second, first);
        Move(toSecond, first, second);
        var isFirstSaved = await first.TrySaveProgressAsync().ConfigureAwait(false);
        if (isFirstSaved is not false)
        {
            return isFirstSaved is true && await second.SaveProgressAsync().ConfigureAwait(false) ? TradeSaveResult.Saved : TradeSaveResult.Unknown;
        }

        Move(toFirst, first, second);
        Move(toSecond, second, first);
        return TradeSaveResult.NotSaved;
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
