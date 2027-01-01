// <copyright file="ClearInventoryChatCommandPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands;

using System.Collections.Concurrent;
using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.GameLogic.PlayerActions.Items;
using HNMO.GameLogic.PlugIns.AccountSafety;
using HNMO.Interfaces;
using HNMO.PlugIns;

/// <summary>
/// A chat command plugin which clears a character's inventory.
/// </summary>
[Guid("1E895A6F-3056-4A78-BA64-96E24363B8BC")]
[PlugIn]
[Display(Name = nameof(PlugInResources.ClearInventoryChatCommandPlugIn_Name), Description = nameof(PlugInResources.ClearInventoryChatCommandPlugIn_Description), ResourceType = typeof(PlugInResources))]
[ChatCommandHelp(Command, typeof(Arguments), MinimumStatus)]
public class ClearInventoryChatCommandPlugIn : ChatCommandPlugInBase<ClearInventoryChatCommandPlugIn.Arguments>, ISupportCustomConfiguration<ClearInventoryChatCommandPlugIn.ClearInventoryConfiguration>, ISupportDefaultCustomConfiguration, IDisabledByDefault
{
    private const string Command = "/clearinv";
    private const CharacterStatus MinimumStatus = CharacterStatus.Normal;
    private const int ConfirmationTimeoutSeconds = 10;
    private readonly ConcurrentDictionary<Guid, DateTime> _pendingConfirmations = new();

    /// <summary>
    /// Gets or sets the configuration.
    /// </summary>
    public ClearInventoryConfiguration? Configuration { get; set; }

    /// <inheritdoc />
    public override string Key => Command;

    /// <inheritdoc />
    public override CharacterStatus MinCharacterStatusRequirement => MinimumStatus;

    /// <inheritdoc />
    public object CreateDefaultConfig() => new ClearInventoryConfiguration();

    /// <inheritdoc />
    protected override async ValueTask DoHandleCommandAsync(Player player, Arguments arguments)
    {
        if (player.SelectedCharacter is not { } selectedCharacter)
        {
            return;
        }

        var configuration = this.Configuration ??= (ClearInventoryConfiguration)this.CreateDefaultConfig();
        bool removeMoney = configuration.MoneyCost > 0;
        var targetPlayer = player;
        bool isGameMaster = selectedCharacter?.CharacterStatus >= CharacterStatus.GameMaster;
        if (isGameMaster)
        {
            if (!await this.AuthorizeGmCommandBranchAsync(player).ConfigureAwait(false))
            {
                return;
            }

            removeMoney = false;
            if (arguments?.CharacterName is { } characterName)
            {
                targetPlayer = player.GameContext.GetPlayerByCharacterName(characterName);
                if (targetPlayer?.SelectedCharacter is null ||
                    !targetPlayer.SelectedCharacter.Name.Equals(characterName, StringComparison.OrdinalIgnoreCase))
                {
                    await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.CharacterNotFound), characterName).ConfigureAwait(false);
                    return;
                }
            }
        }

        if (targetPlayer.Inventory is null)
        {
            return;
        }

        if (!isGameMaster && configuration.RequireConfirmation)
        {
            var playerId = selectedCharacter!.Id;
            if (!this._pendingConfirmations.TryRemove(playerId, out var confirmationTime) || (DateTime.UtcNow - confirmationTime).TotalSeconds > ConfirmationTimeoutSeconds)
            {
                this._pendingConfirmations[playerId] = DateTime.UtcNow;
                if (configuration.ConfirmationMessage.GetTranslation(player.Culture) is { Length: > 0 } message)
                {
                    await player.ShowBlueMessageAsync(message).ConfigureAwait(false);
                }

                return;
            }
        }

        await targetPlayer.RunPersistenceExclusiveAsync(async () =>
        {
            if (IsTradingOrMixing(targetPlayer))
            {
                var isVi = string.Equals(player.Culture.TwoLetterISOLanguageName, "vi", StringComparison.OrdinalIgnoreCase);
                await player.ShowBlueMessageAsync(isVi
                    ? "Không thể xóa túi đồ khi người chơi đang giao dịch hoặc ép đồ."
                    : "Cannot clear inventory while the player is trading or crafting.").ConfigureAwait(false);
                return;
            }

            var itemsToRemove = targetPlayer.Inventory.Items
                .Where(item => item is not null && ItemCosts.IsInBag(item))
                .ToList();
            var keptItems = itemsToRemove.RemoveAll(item => IsKept(targetPlayer, item, isGameMaster));
            if (keptItems > 0)
            {
                await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.ProtectedItemsKept), keptItems).ConfigureAwait(false);
            }

            if (itemsToRemove.Count == 0)
            {
                return;
            }

            if (removeMoney && !player.TryRemoveMoney(configuration.MoneyCost))
            {
                if (configuration.NotEnoughMoneyMessage.GetTranslation(player.Culture) is { Length: > 0 } notEnoughMoneyMessage)
                {
                    await player.ShowBlueMessageAsync(notEnoughMoneyMessage).ConfigureAwait(false);
                }

                return;
            }

            foreach (var item in itemsToRemove)
            {
                await targetPlayer.DestroyInventoryItemAsync(item).ConfigureAwait(false);
            }

            if (configuration.InventoryClearedMessage.GetTranslation(player.Culture) is { Length: > 0 } clearedMessage)
            {
                await player.ShowBlueMessageAsync(clearedMessage).ConfigureAwait(false);
            }
        }).ConfigureAwait(false);
    }

    private static bool IsTradingOrMixing(Player targetPlayer)
    {
        var state = targetPlayer.PlayerState.CurrentState;
        return state == PlayerState.TradeRequested
            || state == PlayerState.TradeOpened
            || state == PlayerState.TradeButtonPressed
            || state == PlayerState.NpcDialogOpened
            || targetPlayer.TradeSession is not null
            || targetPlayer.BackupInventory is not null
            || targetPlayer.TemporaryStorage?.Items.Any() is true;
    }

    /// <summary>
    /// Determines whether an item stays in the inventory, because its owner is protected from losing it: locked, bound and time-limited items,
    /// and valuable ones as long as the player didn't enter the second password which protects them.
    /// </summary>
    private static bool IsKept(Player owner, Item item, bool isGameMaster)
    {
        if (ItemCosts.IsLocked(owner, item)
            || item.IsBoundToOwner()
            || item.Definition?.IsBoundToCharacter is true)
        {
            return true;
        }

        return !isGameMaster
               && AccountSafetyPlugIn.Get(owner.GameContext) is { } safety
               && safety.IsValuable(item)
               && safety.GetEngine().IsRequired(SafetyAction.ValuableItem)
               && !safety.IsEntered(owner);
    }

    /// <summary>
    /// Arguments for the Clear Inventory chat command.
    /// </summary>
    public class Arguments : ArgumentsBase
    {
        /// <summary>
        /// Gets or sets the character name to clear inventory for (GM only).
        /// </summary>
        [ValueReference(ChatCommandValueReference.CharacterName)]
        public string? CharacterName { get; set; }
    }

    /// <summary>
    /// The configuration of a <see cref="ClearInventoryChatCommandPlugIn"/>.
    /// </summary>
    public class ClearInventoryConfiguration
    {
        /// <summary>
        /// Gets or sets the character name to clear inventory for (GM only).
        /// </summary>
        [Display(ResourceType = typeof(PlugInResources), Name = nameof(PlugInResources.ClearInventoryConfiguration_MoneyCost_Name), Description = nameof(PlugInResources.ClearInventoryConfiguration_MoneyCost_Description))]
        public int MoneyCost { get; set; }

        /// <summary>
        /// Gets or sets a value indicating whether the player needs to run the command again within 10 seconds to confirm the inventory clearing (excluding GM).
        /// </summary>
        [Display(ResourceType = typeof(PlugInResources), Name = nameof(PlugInResources.ClearInventoryConfiguration_RequireConfirmation_Name), Description = nameof(PlugInResources.ClearInventoryConfiguration_RequireConfirmation_Description))]
        public bool RequireConfirmation { get; set; } = true;

        /// <summary>
        /// Gets or sets the message to show the confirmation message.
        /// </summary>
        [Display(ResourceType = typeof(PlugInResources), Name = nameof(PlugInResources.ClearInventoryConfiguration_ConfirmationMessage_Name), Description = nameof(PlugInResources.ClearInventoryConfiguration_ConfirmationMessage_Description))]
        public LocalizedString ConfirmationMessage { get; set; } = LocalizedString.WithVietnamese(
            "Confirmation: run again within 10 seconds to confirm inventory clearing",
            "Xác nhận: hãy nhập lại lệnh trong vòng 10 giây để xóa hành trang");

        /// <summary>
        /// Gets or sets the message to show when the player does not have enough money to run the command.
        /// </summary>
        [Display(ResourceType = typeof(PlugInResources), Name = nameof(PlugInResources.ClearInventoryConfiguration_NotEnoughMoneyMessage_Name), Description = nameof(PlugInResources.ClearInventoryConfiguration_NotEnoughMoneyMessage_Description))]
        public LocalizedString NotEnoughMoneyMessage { get; set; } = LocalizedString.WithVietnamese(
            "Not enough money to run command",
            "Không đủ zen để dùng lệnh này");

        /// <summary>
        /// Gets or sets the message to show when the inventory is cleared.
        /// </summary>
        [Display(ResourceType = typeof(PlugInResources), Name = nameof(PlugInResources.ClearInventoryConfiguration_InventoryClearedMessage_Name), Description = nameof(PlugInResources.ClearInventoryConfiguration_InventoryClearedMessage_Description))]
        public LocalizedString InventoryClearedMessage { get; set; } = LocalizedString.WithVietnamese(
            "Inventory cleared",
            "Đã xóa sạch hành trang");
    }
}