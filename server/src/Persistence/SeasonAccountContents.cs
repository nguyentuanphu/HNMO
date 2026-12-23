// <copyright file="SeasonAccountContents.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence;

using System.Threading;

/// <summary>What an account owns in the seasons other than Season 6.3.</summary>
/// <param name="Characters">The number of characters.</param>
/// <param name="VaultItems">The number of items in the vaults.</param>
public readonly record struct SeasonAccountContent(int Characters, int VaultItems);

/// <summary>
/// Reads what the shared accounts own in the seasons which have a database of their own (Season 9, Arena, Classic
/// 0.97d), also while these seasons are switched off.
/// </summary>
public interface ISeasonAccountContents
{
    /// <summary>
    /// Reads the accounts which own at least one character or vault item in one of these seasons. A season which was
    /// never set up has none; any other season which can't be read is an error, never "nothing found".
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
