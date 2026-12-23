// <copyright file="SeasonAccountContents.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence;

using System.Threading;

/// <summary>What an account owns; the characters and vault items are those of the seasons with a database of their own.</summary>
/// <param name="Characters">The number of characters.</param>
/// <param name="VaultItems">The number of items in the vaults.</param>
/// <param name="HasOtherValuables">Whether it owns something else of value: Zen, VIP time, bought articles, stored jewels or an additional storage.</param>
public readonly record struct SeasonAccountContent(int Characters, int VaultItems, bool HasOtherValuables = false);

/// <summary>
/// Reads what the shared accounts own in the seasons which have a database of their own (Season 9, Arena, Classic
/// 0.97d, and Season 6.3 after the split), also while these seasons are switched off.
/// </summary>
public interface ISeasonAccountContents
{
    /// <summary>
    /// Reads the accounts which own at least one character, vault item or other valuable in one of these seasons. Of
    /// the shared database only the other valuables are read, its characters and items come with the account. A season
    /// which was never set up has none; any other season which can't be read is an error, never "nothing found".
    /// </summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The contents by login name, independent of upper and lower case, summed up over the seasons.</returns>
    ValueTask<IReadOnlyDictionary<string, SeasonAccountContent>> ReadOtherSeasonsAsync(CancellationToken cancellationToken = default);
}

/// <summary>The reader of the running server program; <see langword="null"/> without a PostgreSQL database.</summary>
public static class SeasonAccountContents
{
    /// <summary>Gets or sets the reader.</summary>
    public static ISeasonAccountContents? Current { get; set; }
}
