// <copyright file="ClearInventoryChatCommandPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands;

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Items;
using HNMO.GameLogic.PlugIns.ChatCommands.Arguments;
using HNMO.GameLogic.Views.Inventory;

/// <summary>Destroys all items in the bag of a player.</summary>
/// <remarks>Unconfirmed: the texts and the time to confirm. Everything from slot 12 on is destroyed, also what is in the personal store.</remarks>
[Guid("1E895A6F-3056-4A78-BA64-96E24363B8BC")]
[PlugIn]
[ChatCommandHelp(Command, typeof(ClearInventoryChatCommandArgs))]
public class ClearInventoryChatCommandPlugIn : ChatCommandPlugInBase<ClearInventoryChatCommandArgs>, ISupportCustomConfiguration<ClearInventoryConfiguration>, ISupportDefaultCustomConfiguration, IDisabledByDefault
{
    private const string Command = "/clearinv";
    private static readonly TimeSpan TimeToConfirm = TimeSpan.FromSeconds(30);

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
        if (player.SelectedCharacter?.CharacterStatus >= CharacterStatus.GameMaster)
        {
            if (await this.IsGameMasterAllowedAsync(player).ConfigureAwait(false) && await FindTargetAsync(player, arguments.CharacterName).ConfigureAwait(false) is { } target)
            {
                // The target may just wait for this game master.
                player.RunInBackground(() => this.ClearAsync(player, target, 0));
            }

            return;
        }

        var settings = this.Configuration ??= new();
        if (arguments.CharacterName is { } name && !name.Equals(player.Name, StringComparison.OrdinalIgnoreCase))
        {
            player.ShowMessage(() => player.GetText("You can only clear your own bag.", "Bạn chỉ có thể dọn túi của chính mình."));
        }
        else if (CommandConditions.HasLevel(player, settings.MinimumLevel) && (!settings.RequireConfirmation || this.IsConfirmed(player)))
        {
            await this.ClearAsync(player, player, Math.Max(0, settings.MoneyCost)).ConfigureAwait(false);
        }
    }

    /// <summary>Destroys items. Each one is gone for good before the next one follows.</summary>
    /// <returns><c>false</c> if none could be destroyed.</returns>
    private static async ValueTask<bool> DestroyAsync(Player player, IInventoryStorage inventory, IReadOnlyCollection<byte> slots)
    {
        var isDone = slots.Count == 0;
        foreach (var slot in slots)
        {
            if (inventory.GetItem(slot) is { } item && await player.TryUseUpAsync(item).ConfigureAwait(false))
            {
                isDone = true;
                player.Show<IItemRemovedPlugIn>(x => x.RemoveItemAsync(slot));
            }
        }

        return isDone;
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
        player.ShowMessage(() => player.GetText(() => this.Configuration?.ConfirmationMessage.ToString()) ?? string.Empty);
        return false;
    }

    private ValueTask ClearAsync(Player player, Player target, int price) => target.RunPersistenceExclusiveAsync(async () =>
    {
        var settings = this.Configuration ??= new();
        if (target.PlayerState.CurrentState != PlayerState.EnteredWorld || target.BackupInventory is not null || target.Inventory is not { } inventory)
        {
            Show(player, () => player.GetText("The bag of {0} can't be cleared now.", "Không thể dọn túi của {0} lúc này."), target.Name);
        }
        else if (price > 0 && !target.TryRemoveMoney(price))
        {
            target.ShowMessage(() => target.GetText(() => settings.NotEnoughMoneyMessage.ToString()) ?? string.Empty);
        }
        else
        {
            var slots = inventory.Items.Select(x => x.ItemSlot).Where(x => x >= StorageLayout.Inventory.SingleSlotCount).ToList();
            if (!await DestroyAsync(target, inventory, slots).ConfigureAwait(false))
            {
                if (price > 0)
                {
                    target.TryAddMoney(price);
                }

                Show(player, () => player.GetText("The bag of {0} can't be cleared now.", "Không thể dọn túi của {0} lúc này."), target.Name);
                return;
            }

            target.ShowMessage(() => target.GetText(() => settings.InventoryClearedMessage.ToString()) ?? string.Empty);
            if (target != player)
            {
                Show(player, () => player.GetText("The bag of {0} has been cleared.", "Đã dọn túi của {0}."), target.Name);
            }
        }
    });
}
