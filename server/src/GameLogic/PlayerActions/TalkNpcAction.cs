// <copyright file="TalkNpcAction.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions;

using HNMO.GameLogic.Crywolf;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlayerActions.Quests;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Views;
using HNMO.GameLogic.Views.Guild;
using HNMO.GameLogic.Views.NPC;
using HNMO.GameLogic.Views.Quest;
using HNMO.GameLogic.Views.Vault;
using HNMO.Interfaces;
using Microsoft.Extensions.Logging;

/// <summary>
/// Action to talk to a npc.
/// </summary>
public class TalkNpcAction
{
    /// <summary>
    /// Talks to the specified Monster.
    /// </summary>
    /// <param name="player">The player.</param>
    /// <param name="npc">The Monster.</param>
    public async ValueTask TalkToNpcAsync(Player player, NonPlayerCharacter npc)
    {
        var npcStats = npc.Definition;
        if (CrywolfPlugIn.GetContext(player.GameContext) is { } crywolf && crywolf.IsNpcHidden(npc))
        {
            // The NPCs of the crywolf fortress are hidden while it isn't in peace, so they can't be used.
            return;
        }

        if (npc.IsNpcOf<KanturuGatewayPlugIn>(player.GameContext) && !KanturuGatewayPlugIn.IsWithinTalkRange(player, npc))
        {
            // Unlike other NPCs, the gateway machine of Kanturu is talked to from a distance (5.5 cells at most).
            return;
        }

        if (npcStats.MerchantStore is { Items.Count: > 0 }
            && await PlayerActions.Items.OutlawNpcShopRule.RefuseAsync(player).ConfigureAwait(false))
        {
            // Outlaws from PK level 2 up can't open a merchant.
            return;
        }

        if (this.AdvancePlayerState(npc))
        {
            if (!await player.PlayerState.TryAdvanceToAsync(PlayerState.NpcDialogOpened).ConfigureAwait(false))
            {
                if (npcStats.NpcWindow == NpcWindow.VaultStorage)
                {
                    player.Logger.LogWarning("[vault] TalkToNpcAsync dropped for {Player} (state={State}, map={Map}).", player.Name, player.PlayerState.CurrentState, player.CurrentMap?.Definition?.Number);
                }

                return;
            }
        }
        else
        {
            if (player.PlayerState.CurrentState != PlayerState.EnteredWorld)
            {
                return;
            }
        }

        if (npcStats.NpcWindow == NpcWindow.VaultStorage)
        {
            player.Logger.LogInformation("[vault] Server handled TalkToNpcRequest for {Player} at {TimeUtc:O}.", player.Name, DateTime.UtcNow);
        }

        player.OpenedNpc = npc;
        if (player.GameContext.PlugInManager.GetPlugInPoint<INpcTalkStartedPlugIn>() is { } talkStarted)
        {
            await talkStarted.NpcTalkStartedAsync(player, npc).ConfigureAwait(false);
        }

        if (npcStats.MerchantStore != null && npcStats.MerchantStore.Items.Count > 0)
        {
            await Task.Delay(500).ConfigureAwait(false);
            await player.InvokeViewPlugInAsync<IOpenNpcWindowPlugIn>(p => p.OpenNpcWindowAsync(npcStats.NpcWindow != NpcWindow.Undefined ? npcStats.NpcWindow : NpcWindow.Merchant)).ConfigureAwait(false);
            await player.InvokeViewPlugInAsync<IShowMerchantStoreItemListPlugIn>(p => p.ShowMerchantStoreItemListAsync(npcStats.MerchantStore.GetOfferedItems(), StoreKind.Normal)).ConfigureAwait(false);
        }
        else
        {
            await this.ShowDialogOfOpenedNpcAsync(player).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Gets a value indicating whether this action advances the player state to <see cref="PlayerState.NpcDialogOpened" />.
    /// </summary>
    /// <param name="npc">The NPC whose dialog is about to be opened.</param>
    /// <returns>A value indicating whether this action advances the player state to <see cref="PlayerState.NpcDialogOpened" />.</returns>
    protected virtual bool AdvancePlayerState(NonPlayerCharacter npc) => true;

    private async ValueTask ShowDialogOfOpenedNpcAsync(Player player)
    {
        var npcStats = player.OpenedNpc!.Definition;
        switch (npcStats.NpcWindow)
        {
            case NpcWindow.Undefined:
                var eventArgs = new NpcTalkEventArgs();
                if (player.GameContext.PlugInManager.GetPlugInPoint<IPlayerTalkToNpcPlugIn>() is { } talkToNpcPlugIn)
                {
                    await talkToNpcPlugIn.PlayerTalksToNpcAsync(player, player.OpenedNpc, eventArgs).ConfigureAwait(false);
                }

                if (!eventArgs.HasBeenHandled)
                {
                    await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.TalkingNotImplementedFormat), npcStats.Number, npcStats.Designation).ConfigureAwait(false);

                    await player.PlayerState.TryAdvanceToAsync(PlayerState.EnteredWorld).ConfigureAwait(false);
                }
                else if (!eventArgs.LeavesDialogOpen)
                {
                    player.OpenedNpc = null;
                    if (player.PlayerState.CurrentState == PlayerState.NpcDialogOpened)
                    {
                        // Otherwise, the NPC warped the player, which enters the world when its client loaded the map.
                        await player.PlayerState.TryAdvanceToAsync(PlayerState.EnteredWorld).ConfigureAwait(false);
                    }
                }
                else
                {
                    // Leaves dialog opened, so leave the state as it is.
                }

                break;
            case NpcWindow.VaultStorage:
                player.Account!.Vault ??= player.PersistenceContext.CreateNew<ItemStorage>();
                var warehouseSize = player.Account.IsVaultExtended ? InventoryConstants.WarehouseSize * 2 : InventoryConstants.WarehouseSize;
                var vaultStorage = new Storage(warehouseSize, player.Account.Vault, throwOnOverflow: false);
                await StorageOverflowHandler.HandleVaultOverflowAsync(player, vaultStorage).ConfigureAwait(false);
                player.Vault = vaultStorage;
                player.Logger.LogInformation("[vault] Server sending ShowVaultAsync for {Player} ({Count} items) at {TimeUtc:O}.", player.Name, player.Vault.ItemStorage.Items.Count, DateTime.UtcNow);
                await player.InvokeViewPlugInAsync<IShowVaultPlugIn>(p => p.ShowVaultAsync()).ConfigureAwait(false);
                break;
            case NpcWindow.GuildMaster:
                if (await this.IsPlayedAllowedToCreateGuildAsync(player).ConfigureAwait(false))
                {
                    await player.InvokeViewPlugInAsync<IShowGuildMasterDialogPlugIn>(p => p.ShowGuildMasterDialogAsync()).ConfigureAwait(false);
                }
                else
                {
                    player.OpenedNpc = null;
                    await player.PlayerState.TryAdvanceToAsync(PlayerState.EnteredWorld).ConfigureAwait(false);
                }

                break;
            case NpcWindow.LegacyQuest:
                await this.ShowLegacyQuestDialogAsync(player).ConfigureAwait(false);
                break;
            case NpcWindow.DoorkeeperTitusDuelWatch:
                await player.InvokeViewPlugInAsync<IOpenNpcWindowPlugIn>(p => p.OpenNpcWindowAsync(npcStats.NpcWindow)).ConfigureAwait(false);
                _ = DetachedTask.Run(async () =>
                {
                    while (player.IsActive() && player.OpenedNpc?.Definition.NpcWindow == NpcWindow.DoorkeeperTitusDuelWatch)
                    {
                        await player.GameContext.DuelRoomManager.ShowRoomsAsync(player).ConfigureAwait(false);
                        await Task.Delay(5000).ConfigureAwait(false);
                    }
                });

                break;
            case NpcWindow.ChaosMachine:
            case NpcWindow.RemoveJohOption:
                await player.InvokeViewPlugInAsync<IOpenNpcWindowPlugIn>(p => p.OpenNpcWindowAsync(npcStats.NpcWindow)).ConfigureAwait(false);
                break;
            default:
                await player.InvokeViewPlugInAsync<IOpenNpcWindowPlugIn>(p => p.OpenNpcWindowAsync(npcStats.NpcWindow)).ConfigureAwait(false);
                break;
        }

        if (npcStats.ItemCraftings.Any())
        {
            player.BackupInventory = new BackupItemStorage(player.Inventory!.ItemStorage);
        }
    }

    private async ValueTask ShowLegacyQuestDialogAsync(Player player)
    {
        var quests = player.OpenedNpc!.Definition.Quests
            .Where(q => q.IsAvailableInRealm())
            .Where(q => q.QualifiedCharacter is null || Equals(q.QualifiedCharacter, player.SelectedCharacter!.CharacterClass))
            .Where(q => !q.LeadsToEvolutionOfLastClass(player));

        if (!quests.Any())
        {
            await player.InvokeViewPlugInAsync<IShowMessageOfObjectPlugIn>(p => p.ShowMessageOfObjectAsync(player.GetLocalizedMessage(nameof(PlayerMessage.NpcHasNoQuests)), player.OpenedNpc)).ConfigureAwait(false);
            player.OpenedNpc = null;
            await player.PlayerState.TryAdvanceToAsync(PlayerState.EnteredWorld).ConfigureAwait(false);
            return;
        }

        if (quests.All(quest => quest.MinimumCharacterLevel > player.Level))
        {
            await player.InvokeViewPlugInAsync<IShowMessageOfObjectPlugIn>(p => p.ShowMessageOfObjectAsync(
                player.GetLocalizedMessage(nameof(PlayerMessage.NpcQuestsNeedHigherLevel)),
                player.OpenedNpc)).ConfigureAwait(false);
            player.OpenedNpc = null;
            await player.PlayerState.TryAdvanceToAsync(PlayerState.EnteredWorld).ConfigureAwait(false);
            return;
        }

        var maxQuestNumber = quests.Max(q => q.Number);
        var questGroup = quests.FirstOrDefault(q => q.Number == maxQuestNumber)?.Group;
        var questState = player.GetQuestState(questGroup ?? 0);
        if (questState?.LastFinishedQuest?.Number >= maxQuestNumber)
        {
            await player.InvokeViewPlugInAsync<IShowMessageOfObjectPlugIn>(p => p.ShowMessageOfObjectAsync(
                player.GetLocalizedMessage(nameof(PlayerMessage.NpcQuestsAllDone)),
                player.OpenedNpc)).ConfigureAwait(false);
            player.OpenedNpc = null;
            await player.PlayerState.TryAdvanceToAsync(PlayerState.EnteredWorld).ConfigureAwait(false);
            return;
        }

        await player.InvokeViewPlugInAsync<ILegacyQuestStateDialogPlugIn>(p => p.ShowAsync()).ConfigureAwait(false);
    }

    private async ValueTask<bool> IsPlayedAllowedToCreateGuildAsync(Player player)
    {
        var minimumLevel = PlugIns.GameplayRules.GuildLimitsPlugIn.GetMinimumCreateLevel(player.GameContext);
        if (player.Level < minimumLevel)
        {
            await player.InvokeViewPlugInAsync<IShowMessageOfObjectPlugIn>(p => p.ShowMessageOfObjectAsync(player.GetLocalizedMessage(nameof(PlayerMessage.NpcGuildMinimumLevel), minimumLevel), player.OpenedNpc!)).ConfigureAwait(false);
            return false;
        }

        if (player.GuildStatus != null)
        {
            await player.InvokeViewPlugInAsync<IShowMessageOfObjectPlugIn>(p => p.ShowMessageOfObjectAsync(player.GetLocalizedMessage(nameof(PlayerMessage.NpcAlreadyInGuild)), player.OpenedNpc!)).ConfigureAwait(false);
            return false;
        }

        return true;
    }
}