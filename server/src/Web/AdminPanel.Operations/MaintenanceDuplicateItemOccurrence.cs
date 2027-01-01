// <copyright file="MaintenanceDuplicateItemOccurrence.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Operations;

using HNMO.Persistence;

/// <summary>
/// An item which shares its serial with another item of the season.
/// </summary>
/// <param name="Serial">The serial which the copies share.</param>
/// <param name="ItemId">The id of this copy.</param>
/// <param name="AccountLogin">The account which holds it; empty when it is held elsewhere.</param>
/// <param name="CharacterName">The character whose bag holds it, if any.</param>
/// <param name="Place">
/// Where it is: "inventory", "vault", "held" (market, escrow or a vault page not in use) or "loose" (in no storage:
/// it lies on the ground or was left over there, so it may vanish).
/// </param>
/// <param name="ItemName">The name of the item.</param>
/// <param name="Level">The level of the item.</param>
/// <param name="IsInAccount">Whether it lies in the bag or the vault of a player; only then the tool can remove it.</param>
/// <param name="IsOwnerBanned">Whether its account is banned or deleted. Such a copy is never the one which stays.</param>
/// <param name="IsSuspicious">Whether the button for all copies removes it. The oldest copy which a player can use never is.</param>
/// <param name="IsRemovable">Whether the host can choose it: another copy would stay.</param>
public sealed record MaintenanceDuplicateItemOccurrence(
    Guid Serial,
    Guid ItemId,
    string AccountLogin,
    string CharacterName,
    string Place,
    string ItemName,
    int Level,
    bool IsInAccount,
    bool IsOwnerBanned,
    bool IsSuspicious,
    bool IsRemovable)
{
    /// <summary>
    /// Gets a value indicating whether it can be the copy which stays: a player has it. What lies elsewhere may belong to
    /// nobody any more, for example a vault page of a deleted account.
    /// </summary>
    public bool CanStay => this.IsInAccount && !this.IsOwnerBanned;

    /// <summary>Gets a value indicating whether the account is one of a bot or a template, or can't be read. It is never touched.</summary>
    public bool IsOwnerProtected { get; init; }

    /// <summary>Gets a value indicating whether the player is online right now. Then nothing of the account is removed.</summary>
    public bool IsOwnerOnline { get; init; }

    /// <summary>Judges the copies with one serial. Those which can stay come first, the oldest of them at the top.</summary>
    /// <param name="copies">The copies, ordered by their ids, which rise with the time.</param>
    /// <param name="untouched">The accounts whose items must stay as they are, such as those of bots.</param>
    /// <param name="banned">The accounts which are banned or deleted.</param>
    /// <returns>The judged copies.</returns>
    internal static IReadOnlyList<MaintenanceDuplicateItemOccurrence> Judge(IEnumerable<DuplicateItemRow> copies, IReadOnlySet<string> untouched, IReadOnlySet<string> banned)
    {
        var judged = copies
            .Select(row => new MaintenanceDuplicateItemOccurrence(
                row.Serial,
                row.ItemId,
                row.AccountLogin ?? string.Empty,
                row.CharacterName ?? string.Empty,
                row is { Place: "held", StorageId: null } ? "loose" : row.Place,
                row.ItemName,
                row.Level,
                row.Place is "inventory" or "vault" && !string.IsNullOrEmpty(row.AccountLogin) && !untouched.Contains(row.AccountLogin),
                banned.Contains(row.AccountLogin ?? string.Empty),
                false,
                false)
            {
                IsOwnerProtected = !string.IsNullOrEmpty(row.AccountLogin) && untouched.Contains(row.AccountLogin),
            })
            .OrderByDescending(copy => copy.CanStay)
            .ThenByDescending(copy => copy.IsInAccount)
            .ToList();
        return judged
            .Select((copy, index) => copy with
            {
                IsSuspicious = copy.IsInAccount && index > 0 && judged[0].CanStay,
                IsRemovable = copy.IsInAccount && judged.Any(other => other != copy && other.CanStay),
            })
            .ToList();
    }
}
