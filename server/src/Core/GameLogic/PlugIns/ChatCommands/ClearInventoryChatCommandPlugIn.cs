// <copyright file="ClearInventoryChatCommandPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands;

using System.ComponentModel.DataAnnotations;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.CashShop;
using HNMO.GameLogic.Items;
using HNMO.GameLogic.PlugIns.ChatCommands.Arguments;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Views.Inventory;

/// <summary>Destroys all items in the bag of a player.</summary>
/// <remarks>Everything which isn't worn is destroyed, also what is in the extensions and in the personal store.</remarks>
[Guid("1E895A6F-3056-4A78-BA64-96E24363B8BC")]
[PlugIn]
[Display(Name = nameof(PlugInResources.ClearInventoryChatCommandPlugIn_Name), Description = nameof(PlugInResources.ClearInventoryChatCommandPlugIn_Description), ResourceType = typeof(PlugInResources))]
[ChatCommandHelp(Command, typeof(ClearInventoryChatCommandArgs))]
public class ClearInventoryChatCommandPlugIn : ChatCommandPlugInBase<ClearInventoryChatCommandArgs>, ISupportCustomConfiguration<ClearInventoryConfiguration>, ISupportDefaultCustomConfiguration, IDisabledByDefault
{
    private const string Command = "/clearinv";
    private static readonly TimeSpan TimeToConfirm = TimeSpan.FromSeconds(10);

    private readonly ConditionalWeakTable<Player, StrongBox<DateTime>> _questions = [];

    /// <inheritdoc />
    public override string Key => Command;

    /// <inheritdoc />
    public override CharacterStatus MinCharacterStatusRequirement => CharacterStatus.Normal;

    /// <inheritdoc />
    public ClearInventoryConfiguration? Configuration { get; set; }

    /// <inheritdoc />
    public object CreateDefaultConfig() => new ClearInventoryConfiguration();

    /// <inheritdoc />
    protected override async ValueTask DoHandleCommandAsync(Player player, ClearInventoryChatCommandArgs arguments)
    {
        if (CommandConditions.IsGameMaster(player))
        {
            if (await this.IsGameMasterAllowedAsync(player).ConfigureAwait(false) && await FindTargetAsync(player, arguments.CharacterName).ConfigureAwait(false) is { } target)
            {
                // The target may just wait for this game master.
                player.RunInBackground(() => this.ClearAsync(player, target, 0));
            }

            return;
        }

        var settings = this.Configuration ??= new();
        if (!settings.RequireConfirmation || this.IsConfirmed(player))
        {
            await this.ClearAsync(player, player, Math.Max(0, settings.MoneyCost)).ConfigureAwait(false);
        }
    }

    private bool IsConfirmed(Player player)
    {
        var now = player.GameContext.Clock.UtcNow;
        if (this._questions.TryGetValue(player, out var asked) && now - asked.Value <= TimeToConfirm)
        {
            this._questions.Remove(player);
            return true;
        }

        this._questions.AddOrUpdate(player, new(now));
        CommandConditions.ShowSetting(player, this.Configuration!.ConfirmationMessage);
        return false;
    }

    /// <remarks>Unconfirmed: a player with an open window or store is told that it isn't possible now.</remarks>
    private ValueTask ClearAsync(Player player, Player target, int price) => target.RunPersistenceExclusiveAsync(async () =>
    {
        var settings = this.Configuration ??= new();
        if (target.PlayerState.CurrentState != PlayerState.EnteredWorld || target.SavesDisabled || target.BackupInventory is not null || target.ShopStorage is { StoreOpen: true } || target.Inventory is not { } inventory)
        {
            Refuse();
            return;
        }

        var itemsToRemove = inventory.Items
            .Concat(inventory.Extensions.Where(e => !e.ContainsSlot(EquipmentSlots.PentagramSlot)).SelectMany(e => e.Items))
            .Where(x => x.ItemSlot >= StorageLayout.Inventory.SingleSlotCount)
            .Distinct()
            .ToList();
        if (itemsToRemove.Count == 0)
        {
            return;
        }

        if (price > 0 && !target.TryRemoveMoney(price))
        {
            CommandConditions.ShowSetting(target, settings.NotEnoughMoneyMessage);
            return;
        }

        var removedSnapshots = new List<(byte Slot, TemporaryItem Copy)>(itemsToRemove.Count);
        foreach (var item in itemsToRemove)
        {
            var slot = item.ItemSlot;
            var copy = new TemporaryItem();
            copy.AssignValues(item);
            if (!await inventory.RemoveItemAsync(item).ConfigureAwait(false))
            {
                await RestoreSnapshotsAsync().ConfigureAwait(false);
                if (price > 0)
                {
                    target.TryAddMoney(price);
                }

                Refuse();
                return;
            }

            await target.PersistenceContext.DeleteAsync(item).ConfigureAwait(false);
            removedSnapshots.Add((slot, copy));
        }

        var saved = await target.LeaveIfUnknownAsync(await target.TrySaveProgressAsync().ConfigureAwait(false)).ConfigureAwait(false);
        if (saved is true)
        {
            foreach (var (slot, _) in removedSnapshots)
            {
                target.Show<IItemRemovedPlugIn>(x => x.RemoveItemAsync(slot));
            }

            CommandConditions.ShowSetting(target, settings.InventoryClearedMessage);
            if (target != player)
            {
                Show(player, () => player.GetText("The bag of {0} has been cleared.", "Đã dọn túi của {0}."), target.Name);
            }

            return;
        }

        if (saved is false)
        {
            await RestoreSnapshotsAsync().ConfigureAwait(false);
            if (price > 0)
            {
                target.TryAddMoney(price);
            }

            Refuse();
        }

        async ValueTask RestoreSnapshotsAsync()
        {
            foreach (var (slot, copy) in removedSnapshots)
            {
                await inventory.AddItemAsync(slot, target.CreateStoredItem(copy)).ConfigureAwait(false);
            }
        }

        void Refuse() => Show(player, () => player.GetText("The bag of {0} can't be cleared now.", "Không thể dọn túi của {0} lúc này."), target.Name);
    });
}
