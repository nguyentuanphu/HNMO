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
    private readonly CloseNpcDialogAction _closeDialogAction = new();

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

        if (player.PlayerState.CurrentState == PlayerState.NpcDialogOpened)
        {
            // The game can close or replace a window without telling it. Refusing here would leave the player without
            // any NPC until the next login or map change.
            await this._closeDialogAction.CloseNpcDialogAsync(player).ConfigureAwait(false);
        }

        if (await player.TryOpenDialogAsync(npc, this.AdvancePlayerState(npc)).ConfigureAwait(false) is not { } dialog)
        {
            if (npcStats.NpcWindow == NpcWindow.VaultStorage)
            {
                player.Logger.LogWarning("[vault] TalkToNpcAsync dropped for {Player} (state={State}, map={Map}).", player.Name, player.PlayerState.CurrentState, player.CurrentMap?.Definition?.Number);
            }

            return;
        }

        if (npcStats.NpcWindow == NpcWindow.VaultStorage)
        {
            player.Logger.LogInformation("[vault] Server handled TalkToNpcRequest for {Player} at {TimeUtc:O}.", player.Name, DateTime.UtcNow);
        }

        if (player.GameContext.PlugInManager.GetPlugInPoint<INpcTalkStartedPlugIn>() is { } talkStarted)
        {
            await talkStarted.NpcTalkStartedAsync(player, npc).ConfigureAwait(false);
        }

        if (npcStats.MerchantStore != null && npcStats.MerchantStore.Items.Count > 0)
        {
            await Task.Delay(500).ConfigureAwait(false);
            if (!player.IsDialogOpen(dialog))
            {
                // The dialog has been closed in the meantime, and maybe opened again.
                return;
            }

            await player.InvokeViewPlugInAsync<IOpenNpcWindowPlugIn>(p => p.OpenNpcWindowAsync(npcStats.NpcWindow != NpcWindow.Undefined ? npcStats.NpcWindow : NpcWindow.Merchant)).ConfigureAwait(false);
            await player.InvokeViewPlugInAsync<IShowMerchantStoreItemListPlugIn>(p => p.ShowMerchantStoreItemListAsync(npcStats.MerchantStore.GetOfferedItems(), StoreKind.Normal)).ConfigureAwait(false);
        }
        else
        {
            if (npcStats.ItemCraftings.Any())
            {
                await player.PrepareCraftingAsync(dialog).ConfigureAwait(false);
            }

            if (player.IsDialogOpen(dialog))
            {
                await this.ShowDialogOfOpenedNpcAsync(player, npc, dialog).ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    /// Gets a value indicating whether this action advances the player state to <see cref="PlayerState.NpcDialogOpened" />.
    /// </summary>
    /// <param name="npc">The NPC whose dialog is about to be opened.</param>
    /// <returns>A value indicating whether this action advances the player state to <see cref="PlayerState.NpcDialogOpened" />.</returns>
    protected virtual bool AdvancePlayerState(NonPlayerCharacter npc) => true;

    private async ValueTask ShowDialogOfOpenedNpcAsync(Player player, NonPlayerCharacter npc, object dialog)
    {
        var npcStats = npc.Definition;
        switch (npcStats.NpcWindow)
        {
            case NpcWindow.Undefined:
                var eventArgs = new NpcTalkEventArgs();
                if (player.GameContext.PlugInManager.GetPlugInPoint<IPlayerTalkToNpcPlugIn>() is { } talkToNpcPlugIn)
                {
                    await talkToNpcPlugIn.PlayerTalksToNpcAsync(player, npc, eventArgs).ConfigureAwait(false);
                }

                if (!eventArgs.HasBeenHandled)
                {
                    player.Logger.LogDebug("Talking to NPC {NpcNumber} ({NpcName}) is not implemented yet.", npcStats.Number, npcStats.Designation);
                    await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.TalkingNotImplementedFormat)).ConfigureAwait(false);

                    await player.EndDialogAsync(dialog, keepNpc: true).ConfigureAwait(false);
                }
                else if (!eventArgs.LeavesDialogOpen)
                {
                    await player.EndDialogAsync(dialog).ConfigureAwait(false);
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
                await TryCompleteVaultChaosRitualAsync(player, FunMode.VaultOrChaosRitualSource.Vault).ConfigureAwait(false);
                break;
            case NpcWindow.GuildMaster:
                if (await this.IsPlayedAllowedToCreateGuildAsync(player, npc).ConfigureAwait(false))
                {
                    await player.InvokeViewPlugInAsync<IShowGuildMasterDialogPlugIn>(p => p.ShowGuildMasterDialogAsync()).ConfigureAwait(false);
                }
                else
                {
                    await player.EndDialogAsync(dialog).ConfigureAwait(false);
                }

                break;
            case NpcWindow.LegacyQuest:
                await this.ShowLegacyQuestDialogAsync(player, npc, dialog).ConfigureAwait(false);
                break;
            case NpcWindow.DoorkeeperTitusDuelWatch:
                await player.InvokeViewPlugInAsync<IOpenNpcWindowPlugIn>(p => p.OpenNpcWindowAsync(npcStats.NpcWindow)).ConfigureAwait(false);
                _ = DetachedTask.Run(async () =>
                {
                    while (player.IsActive() && player.IsDialogOpen(dialog))
                    {
                        await player.GameContext.DuelRoomManager.ShowRoomsAsync(player).ConfigureAwait(false);
                        await Task.Delay(5000).ConfigureAwait(false);
                    }
                });

                break;
            case NpcWindow.ChaosMachine:
            case NpcWindow.RemoveJohOption:
                await player.InvokeViewPlugInAsync<IOpenNpcWindowPlugIn>(p => p.OpenNpcWindowAsync(npcStats.NpcWindow)).ConfigureAwait(false);
                if (npcStats.NpcWindow == NpcWindow.ChaosMachine)
                {
                    await TryCompleteVaultChaosRitualAsync(player, FunMode.VaultOrChaosRitualSource.ChaosMachine).ConfigureAwait(false);
                }

                break;
            default:
                await player.InvokeViewPlugInAsync<IOpenNpcWindowPlugIn>(p => p.OpenNpcWindowAsync(npcStats.NpcWindow)).ConfigureAwait(false);
                break;
        }
    }

    internal static async ValueTask TryCompleteVaultChaosRitualAsync(
        Player player,
        FunMode.VaultOrChaosRitualSource source,
        FunMode.FunLuckyModeService? service = null,
        FunMode.FunLuckyModeConfig? funCfgOverride = null,
        HNMO.Integrity.EffectiveFeaturePolicyState? policyOverride = null,
        Func<ValueTask<bool>>? saveOverride = null)
    {
        service ??= FunMode.FunLuckyModeService.Default;
        var seasonKey = HNMO.Interfaces.HnmoSeasonInstance.Current;
        var funCfg = funCfgOverride ?? LiveReload.QuirksAndFunSettingsStore.Load().FunLucky;
        var policy = policyOverride ?? DeveloperHub.EvaluateFeaturePolicy();
        if (!FunMode.FunLuckyModeService.IsEnabled(seasonKey, policy, funCfg)
            || !funCfg.NostalgicVaultChaosRitualEnabled)
        {
            return;
        }

        var playerKey = FunMode.FunLuckyModeService.ResolveAccountCapKey(player);
        var result = service.CompleteVaultChaosRitual(seasonKey, policy, funCfg, playerKey, source, reserveCap: true, timeZone: player.GameContext.ServerTimeZone);
        if (!result.Triggered || result.ClonedItem is not { } clone)
        {
            return;
        }

        var outcome = await FunMode.FunLuckyModeService.TryAddFunCloneToInventoryAndSaveOutcomeAsync(player, clone, saveOverride).ConfigureAwait(false);
        if (outcome == FunMode.FunCloneSaveOutcome.CertainNotSaved)
        {
            service.ReleaseRitualCount(playerKey, 1, result.ReservedDate);
        }
    }

    private async ValueTask ShowLegacyQuestDialogAsync(Player player, NonPlayerCharacter npc, object dialog)
    {
        var quests = npc.Definition.Quests
            .Where(q => q.IsAvailableInRealm())
            .Where(q => q.QualifiedCharacter is null || Equals(q.QualifiedCharacter, player.SelectedCharacter!.CharacterClass))
            .Where(q => !q.LeadsToEvolutionOfLastClass(player));

        if (!quests.Any())
        {
            await player.InvokeViewPlugInAsync<IShowMessageOfObjectPlugIn>(p => p.ShowMessageOfObjectAsync(player.GetLocalizedMessage(nameof(PlayerMessage.NpcHasNoQuests)), npc)).ConfigureAwait(false);
            await player.EndDialogAsync(dialog).ConfigureAwait(false);
            return;
        }

        if (quests.All(quest => quest.MinimumCharacterLevel > player.Level || !QuestStartAction.HasCompletedGroupZeroPrerequisites(player, quest)))
        {
            await player.InvokeViewPlugInAsync<IShowMessageOfObjectPlugIn>(p => p.ShowMessageOfObjectAsync(
                player.GetLocalizedMessage(nameof(PlayerMessage.NpcQuestsNeedHigherLevel)),
                npc)).ConfigureAwait(false);
            await player.EndDialogAsync(dialog).ConfigureAwait(false);
            return;
        }

        var maxQuestNumber = quests.Max(q => q.Number);
        var questGroup = quests.FirstOrDefault(q => q.Number == maxQuestNumber)?.Group;
        var questState = player.GetQuestState(questGroup ?? 0);
        if (questState?.LastFinishedQuest?.Number >= maxQuestNumber)
        {
            await player.InvokeViewPlugInAsync<IShowMessageOfObjectPlugIn>(p => p.ShowMessageOfObjectAsync(
                player.GetLocalizedMessage(nameof(PlayerMessage.NpcQuestsAllDone)),
                npc)).ConfigureAwait(false);
            await player.EndDialogAsync(dialog).ConfigureAwait(false);
            return;
        }

        await player.InvokeViewPlugInAsync<ILegacyQuestStateDialogPlugIn>(p => p.ShowAsync()).ConfigureAwait(false);
    }

    private async ValueTask<bool> IsPlayedAllowedToCreateGuildAsync(Player player, NonPlayerCharacter npc)
    {
        var minimumLevel = PlugIns.GameplayRules.GuildLimitsPlugIn.GetMinimumCreateLevel(player.GameContext);
        if (player.Level < minimumLevel)
        {
            await player.InvokeViewPlugInAsync<IShowMessageOfObjectPlugIn>(p => p.ShowMessageOfObjectAsync(player.GetLocalizedMessage(nameof(PlayerMessage.NpcGuildMinimumLevel), minimumLevel), npc)).ConfigureAwait(false);
            return false;
        }

        if (player.GuildStatus != null)
        {
            await player.InvokeViewPlugInAsync<IShowMessageOfObjectPlugIn>(p => p.ShowMessageOfObjectAsync(player.GetLocalizedMessage(nameof(PlayerMessage.NpcAlreadyInGuild)), npc)).ConfigureAwait(false);
            return false;
        }

        return true;
    }
}