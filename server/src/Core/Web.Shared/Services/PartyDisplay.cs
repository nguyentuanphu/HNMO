// <copyright file="PartyDisplay.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Shared.Services;

/// <summary>Formats party display labels for online account tables (§2.1.4).</summary>
public static class PartyDisplay
{
    /// <summary>Formats a party summary label for <paramref name="account"/>.</summary>
    /// <param name="account">The grouped account.</param>
    /// <returns>The formatted party label, or empty string if not in a party.</returns>
    public static string Format(IPartyGroupedAccount account)
    {
        ArgumentNullException.ThrowIfNull(account);
        if (string.IsNullOrWhiteSpace(account.PartyMaster) || account.PartySize <= 1)
        {
            return string.Empty;
        }

        return $"{account.PartyMaster} ({account.PartySize})";
    }
}
