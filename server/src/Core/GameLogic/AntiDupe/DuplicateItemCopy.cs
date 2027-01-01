// <copyright file="DuplicateItemCopy.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.AntiDupe;

/// <summary>Describes one observed copy of an item sharing a permanent origin ID.</summary>
public sealed class DuplicateItemCopy
{
    /// <summary>Gets or sets where the copy was found (for example, <c>Bag</c>, <c>Vault</c>, <c>ClosedVaultPage:2</c>, <c>MarketListing:...</c>, or <c>EscrowContract:...</c>).</summary>
    public string Location { get; set; } = string.Empty;

    /// <summary>Gets or sets the owning account login or character name.</summary>
    public string Owner { get; set; } = string.Empty;

    /// <summary>Gets or sets the item display name.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>Gets or sets the item upgrade level.</summary>
    public byte Level { get; set; }

    /// <summary>Gets or sets the slot within the storage, when applicable.</summary>
    public byte? Slot { get; set; }
}
