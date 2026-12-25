// <copyright file="TestRestrictions.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.Actions;

using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.ItemCrafting;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Views;
using HNMO.Interfaces;

/// <summary>Restrictions which a test can switch on.</summary>
internal sealed class TestRestrictions : IPlayerRestrictions
{
    /// <summary>Gets the bound items.</summary>
    public HashSet<Item> Bound { get; } = [];

    /// <summary>Gets what the realm refuses.</summary>
    public HashSet<RestrictedAction> Refused { get; } = [];

    /// <summary>Gets what the player has locked.</summary>
    public HashSet<RestrictedAction> Locked { get; } = [];

    /// <summary>Gets the players whose accounts are locked.</summary>
    public HashSet<Player> LockedPlayers { get; } = [];

    /// <summary>Gets the accounts which are only there for tests.</summary>
    public HashSet<Account> TestAccounts { get; } = [];

    /// <summary>Gets the slots with a pending sale.</summary>
    public HashSet<byte> Sales { get; } = [];

    /// <summary>Gets the numbers of the recipes which don't exist.</summary>
    public HashSet<byte> MissingCraftings { get; } = [];

    /// <summary>Gets the characters who still wait for the coins of a sale.</summary>
    public HashSet<Character> PendingSales { get; } = [];

    /// <summary>Gets the windows which don't exist.</summary>
    public HashSet<NpcWindow> MissingWindows { get; } = [];

    /// <summary>Gets the players whose sales were settled.</summary>
    public List<Player> Settled { get; } = [];

    /// <inheritdoc />
    public ValueTask<bool> RefuseInRealmAsync(Player player, RestrictedAction action, Action? showFailure = null) => RefuseAsync(player, this.Refused.Contains(action), "realm", showFailure);

    /// <inheritdoc />
    public ValueTask<bool> RefuseLockedAsync(Player player, RestrictedAction action, Item? item, Action? showFailure = null) => RefuseAsync(player, this.Locked.Contains(action), "locked", showFailure);

    /// <inheritdoc />
    public bool IsLocked(Player player, RestrictedAction action) => action == RestrictedAction.Trade && this.LockedPlayers.Contains(player);

    /// <inheritdoc />
    public bool IsTestAccount(Account? account) => account is not null && this.TestAccounts.Contains(account);

    /// <inheritdoc />
    public bool HasPendingSale(Character character) => this.PendingSales.Contains(character);

    /// <inheritdoc />
    public ValueTask SettlePendingSalesAsync(Player player)
    {
        this.Settled.Add(player);
        return default;
    }

    /// <inheritdoc />
    public bool IsBound(Item item) => this.Bound.Contains(item);

    /// <inheritdoc />
    public void Bind(Item item) => this.Bound.Add(item);

    /// <inheritdoc />
    public bool IsCraftingAllowed(RealmKind realm, ItemCrafting crafting) => !this.MissingCraftings.Contains(crafting.Number);

    /// <inheritdoc />
    public bool IsSalePending(Player player, byte slot) => this.Sales.Contains(slot);

    /// <inheritdoc />
    public bool IsWindowAllowed(RealmKind realm, NpcWindow window) => !this.MissingWindows.Contains(window);

    private static async ValueTask<bool> RefuseAsync(Player player, bool isRefused, string reason, Action? showFailure)
    {
        if (isRefused)
        {
            showFailure?.Invoke();
            await player.InvokeViewPlugInAsync<IShowMessagePlugIn>(x => x.ShowMessageAsync(reason, MessageType.BlueNormal)).ConfigureAwait(false);
        }

        return isRefused;
    }
}
