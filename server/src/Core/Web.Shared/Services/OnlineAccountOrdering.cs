// <copyright file="OnlineAccountOrdering.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Shared.Services;

/// <summary>Deterministic ordering helpers for online account lists (§2.1.4).</summary>
public static class OnlineAccountOrdering
{
    /// <summary>Orders <paramref name="accounts"/> by party master (grouping parties together), then character/login name.</summary>
    /// <typeparam name="T">The account item type.</typeparam>
    /// <param name="accounts">The accounts to order.</param>
    /// <returns>The ordered list.</returns>
    public static IReadOnlyList<T> OrderByParty<T>(IEnumerable<T> accounts)
        where T : IPartyGroupedAccount
    {
        ArgumentNullException.ThrowIfNull(accounts);
        return accounts
            .OrderByDescending(a => !string.IsNullOrWhiteSpace(a.PartyMaster) && a.PartySize > 1)
            .ThenBy(a => a.PartyMaster ?? string.Empty, StringComparer.OrdinalIgnoreCase)
            .ThenByDescending(a => string.Equals(a.CharacterName, a.PartyMaster, StringComparison.OrdinalIgnoreCase))
            .ThenBy(a => a.CharacterName ?? a.LoginName, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }
}
