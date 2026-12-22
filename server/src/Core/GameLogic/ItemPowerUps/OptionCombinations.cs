// <copyright file="OptionCombinations.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>
/// Finds combinations of item options.
/// </summary>
public static class OptionCombinations
{
    /// <summary>Counts how often a combination bonus applies.</summary>
    /// <typeparam name="TOptionKind">The type which identifies options, usually by type and sub type.</typeparam>
    /// <param name="requirements">The needed options. Each option of an item counts for only one of them.</param>
    /// <param name="appliesMultipleTimes">Whether the bonus applies again while enough options remain.</param>
    /// <param name="options">The options of all worn items with a durability above 0, also inactive ones.</param>
    /// <returns>The number of times.</returns>
    public static int Count<TOptionKind>(IReadOnlyCollection<OptionRequirement<TOptionKind>> requirements, bool appliesMultipleTimes, IEnumerable<TOptionKind> options)
        where TOptionKind : notnull
    {
        var remaining = options.CountBy(kind => kind).ToDictionary();
        var needed = requirements.GroupBy(requirement => requirement.Kind, requirement => requirement.Count)
            .Select(group => (Kind: group.Key, Count: group.Sum()))
            .Where(need => need.Count > 0)
            .ToList();

        // Without this, a bonus which needs nothing would apply without end.
        if (needed.Count == 0)
        {
            return 1;
        }

        var times = needed.Min(need => remaining.GetValueOrDefault(need.Kind) / need.Count);
        return appliesMultipleTimes ? times : Math.Min(times, 1);
    }
}
