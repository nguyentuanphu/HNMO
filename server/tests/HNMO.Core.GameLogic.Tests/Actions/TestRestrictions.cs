// <copyright file="TestRestrictions.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.Actions;

using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;

/// <summary>Restrictions which a test can switch on.</summary>
internal sealed class TestRestrictions : IPlayerRestrictions
{
    /// <summary>Gets the bound items.</summary>
    public HashSet<Item> Bound { get; } = [];

    /// <summary>Gets what the realm refuses.</summary>
    public HashSet<RestrictedAction> Refused { get; } = [];

    /// <summary>Gets what the player has locked.</summary>
    public HashSet<RestrictedAction> Locked { get; } = [];

    /// <summary>Gets the slots with a pending sale.</summary>
    public HashSet<byte> Sales { get; } = [];

    /// <summary>Gets the windows which don't exist.</summary>
    public HashSet<NpcWindow> MissingWindows { get; } = [];

    /// <inheritdoc />
    public ValueTask<bool> RefuseInRealmAsync(Player player, RestrictedAction action) => new(this.Refused.Contains(action));

    /// <inheritdoc />
    public ValueTask<bool> RefuseLockedAsync(Player player, RestrictedAction action, Item? item) => new(this.Locked.Contains(action));

    /// <inheritdoc />
    public bool IsBound(Item item) => this.Bound.Contains(item);

    /// <inheritdoc />
    public bool IsSalePending(Player player, byte slot) => this.Sales.Contains(slot);

    /// <inheritdoc />
    public bool IsWindowAllowed(RealmKind realm, NpcWindow window) => !this.MissingWindows.Contains(window);
}
