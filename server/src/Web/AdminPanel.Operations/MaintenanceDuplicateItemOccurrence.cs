// <copyright file="MaintenanceDuplicateItemOccurrence.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Operations;

/// <summary>
/// An item which shares its serial with another item of the season.
/// </summary>
/// <param name="Serial">The serial which the copies share.</param>
/// <param name="ItemId">The id of this copy.</param>
/// <param name="AccountLogin">The account which holds it; empty when it is held elsewhere.</param>
/// <param name="CharacterName">The character whose bag holds it, if any.</param>
/// <param name="Place">Where it is: "inventory", "vault" or "held" (market, escrow or a vault page not in use).</param>
/// <param name="ItemName">The name of the item.</param>
/// <param name="Level">The level of the item.</param>
/// <param name="IsSuspicious">Whether the button for all copies removes it; one copy of each serial always stays.</param>
public sealed record MaintenanceDuplicateItemOccurrence(
    Guid Serial,
    Guid ItemId,
    string AccountLogin,
    string CharacterName,
    string Place,
    string ItemName,
    int Level,
    bool IsSuspicious)
{
    /// <summary>Gets a value indicating whether the tool can remove it: it lies in a bag or in a vault.</summary>
    public bool IsRemovable => IsInAccount(this.Place, this.AccountLogin);

    /// <summary>Tells whether an item lies in the bag or the vault of a known account.</summary>
    /// <param name="place">The place.</param>
    /// <param name="accountLogin">The account.</param>
    /// <returns><c>true</c>, if so.</returns>
    internal static bool IsInAccount(string place, string? accountLogin) => place is "inventory" or "vault" && !string.IsNullOrEmpty(accountLogin);
}
