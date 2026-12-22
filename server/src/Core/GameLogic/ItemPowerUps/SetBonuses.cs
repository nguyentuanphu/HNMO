// <copyright file="SetBonuses.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>
/// What the sets of the worn items give.
/// </summary>
/// <typeparam name="TOption">The type of the options.</typeparam>
/// <param name="Options">The options in their order.</param>
/// <param name="HasCompleteArmorSet">Whether a set which always applies is complete. Several of them count once.</param>
public sealed record SetBonuses<TOption>(IReadOnlyList<TOption> Options, bool HasCompleteArmorSet)
{
    /// <summary>Finds the sets of the worn items.</summary>
    /// <param name="pieces">The worn items with a durability above 0.</param>
    /// <returns>What the sets give.</returns>
    public static SetBonuses<TOption> Find(IReadOnlyList<SetPiece<TOption>> pieces)
    {
        var alwaysApplying = pieces.SelectMany(piece => piece.PossibleSets).Where(set => set.AlwaysApplies);
        var sets = alwaysApplying.Concat(pieces.SelectMany(piece => piece.AssignedSets)).Distinct();

        var options = new List<TOption>();
        var hasCompleteArmorSet = false;
        foreach (var set in sets)
        {
            var count = Count(set, pieces);
            if (count == set.Size)
            {
                options.AddRange(set.Options.Select(option => option.Option));
                hasCompleteArmorSet |= set.AlwaysApplies;
            }
            else if (count > 0 && count >= set.MinimumItemCount)
            {
                options.AddRange(set.Options.OrderBy(option => option.Number).Take(count - 1).Select(option => option.Option));
            }
        }

        return new(options, hasCompleteArmorSet);
    }

    private static int Count(ItemSet<TOption> set, IReadOnlyList<SetPiece<TOption>> pieces)
    {
        var counting = pieces
            .Where(piece => piece.AssignedSets.Contains(set) || (set.AlwaysApplies && piece.PossibleSets.Contains(set)))
            .Where(piece => set.SetLevel <= 0 || piece.Level >= set.SetLevel)
            .ToList();

        // When all items are higher, the set of the next level applies instead.
        var isReplacedByHigherSet = set.SetLevel > 0 && set.MinimumItemCount == set.Size && counting.All(piece => piece.Level > set.SetLevel);
        return isReplacedByHigherSet ? 0
            : set.CountDistinct ? counting.DistinctBy(piece => piece.Kind).Count()
            : counting.Count;
    }
}
