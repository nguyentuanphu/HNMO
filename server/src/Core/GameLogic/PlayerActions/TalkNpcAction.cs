// <copyright file="TalkNpcAction.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions;

using HNMO.DataModel.Configuration;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Views.Guild;
using HNMO.GameLogic.Views.NPC;
using HNMO.GameLogic.Views.Quest;
using HNMO.GameLogic.Views.Vault;

/// <summary>Begins to talk to an NPC.</summary>
public class TalkNpcAction
{
    /// <summary>Opens the window of an NPC.</summary>
    /// <param name="player">The player.</param>
    /// <param name="npc">The NPC.</param>
    /// <returns>The task.</returns>
    /// <remarks>
    /// Outlaws are refused by everybody who sells, stores or works on items. Unconfirmed: the NPC has to be in view, and nothing is
    /// shown if the player is too far away or busy.
    /// </remarks>
    public ValueTask TalkToNpcAsync(Player player, NonPlayerCharacter npc) => player.RunPersistenceExclusiveAsync(async () =>
    {
        var window = npc.Definition.NpcWindow;
        var restrictions = player.GameContext.Restrictions;
        if (!player.IsAlive
            || player.CurrentMap != npc.CurrentMap
            || !NpcAttack.IsInRange(player.Position, npc.Position, player.InfoRange)
            || !restrictions.IsWindowAllowed(player.GameContext.Realm, window))
        {
            return;
        }

        if (player.IsOutlaw && (window == NpcWindow.VaultStorage || NpcWindows.IsStore(window) || NpcWindows.IsCrafting(window)))
        {
            player.ShowMessage(() => PlayerMessage.PlayerKillersCantUseNpcShops);
            return;
        }

        if (player.OpenedNpc is not null)
        {
            if (player.PlayerState.CurrentState == PlayerState.NpcDialogOpened)
            {
                await CloseNpcDialogAction.CloseAsync(player).ConfigureAwait(false);
            }
            else if (player.PlayerState.CurrentState == PlayerState.EnteredWorld)
            {
                var staleBackup = player.BackupInventory;
                var staleNpc = player.CloseDialog();
                if (staleNpc is not null && NpcWindows.IsCrafting(staleNpc.Definition.NpcWindow))
                {
                    var returned = await TemporaryStorageReturner.ReturnAsync(player, player.TemporaryStorage, staleBackup).ConfigureAwait(false);
                    if (returned > 0)
                    {
                        await player.SaveProgressOnceNothingIsOfferedAsync().ConfigureAwait(false);
                    }
                    else
                    {
                        await player.FlushDeferredSaveIfReadyAsync().ConfigureAwait(false);
                    }
                }
            }
        }

        if (!await player.PlayerState.TryAdvanceFromAsync([PlayerState.EnteredWorld], PlayerState.NpcDialogOpened).ConfigureAwait(false))
        {
            return;
        }

        var isOpen = false;
        try
        {
            isOpen = player.TryOpenDialog(npc) && await this.AnswerAsync(player, npc).ConfigureAwait(false);
        }
        finally
        {
            if (!isOpen && (player.OpenedNpc is null || player.OpenedNpc == npc))
            {
                player.CloseDialog();
                await player.PlayerState.TryAdvanceFromAsync([PlayerState.NpcDialogOpened], PlayerState.EnteredWorld).ConfigureAwait(false);
            }
        }
    });

    private static async ValueTask<bool> OpenWindowAsync(Player player, NonPlayerCharacter npc)
    {
        var window = npc.Definition.NpcWindow;
        switch (window)
        {
            // Unconfirmed: how an NPC without any window answers.
            case NpcWindow.Undefined:
                player.ShowMessage(() => string.Format(PlayerMessage.Culture, PlayerMessage.TalkingNotImplementedFormat, npc.Definition.Number, npc.Definition.Designation));
                return false;
            case var _ when NpcWindows.IsStore(window):
                if (npc.Definition.MerchantStore is not { } store)
                {
                    player.ShowMessage(() => PlayerMessage.NpcIsNotMerchant);
                    return false;
                }

                player.Show<IOpenNpcWindowPlugIn>(x => x.OpenNpcWindowAsync(window));
                player.Show<IShowMerchantStoreItemListPlugIn>(x => x.ShowMerchantStoreItemListAsync(store.Items, StoreKind.Normal));
                return true;
            case NpcWindow.VaultStorage:
                if (await player.GameContext.Restrictions.RefuseInRealmAsync(player, RestrictedAction.Vault).ConfigureAwait(false)
                    || player.OpenVault() is null)
                {
                    return false;
                }

                player.Show<IShowVaultPlugIn>(x => x.ShowVaultAsync());
                return true;
            case NpcWindow.LegacyQuest:
                player.Show<ILegacyQuestStateDialogPlugIn>(x => x.ShowAsync());
                return true;
            case NpcWindow.GuildMaster:
                player.Show<IShowGuildMasterDialogPlugIn>(x => x.ShowGuildMasterDialogAsync());
                return true;
            default:
                if (NpcWindows.IsCrafting(window) && !player.TryBackUp(npc))
                {
                    return false;
                }

                player.Show<IOpenNpcWindowPlugIn>(x => x.OpenNpcWindowAsync(window));
                return true;
        }
    }

    /// <summary>Lets the plug-ins answer, or opens the usual window.</summary>
    /// <returns><c>true</c> if the dialog stays open.</returns>
    private async ValueTask<bool> AnswerAsync(Player player, NonPlayerCharacter npc)
    {
        if (player.GameContext.PlugInManager.GetPlugInPoint<INpcTalkStartedPlugIn>() is { } started)
        {
            await started.NpcTalkStartedAsync(player, npc).ConfigureAwait(false);
        }

        var args = new NpcTalkEventArgs();
        if (player.GameContext.PlugInManager.GetPlugInPoint<IPlayerTalkToNpcPlugIn>() is { } talk)
        {
            await talk.PlayerTalksToNpcAsync(player, npc, args).ConfigureAwait(false);
        }

        if (!args.HasBeenHandled)
        {
            var boardNpcNumber = new FeaturePlugInContainer(player.GameContext.PlugInManager).GetPlugIn<PlugIns.ItemMarket.MarketPlugIn>()?.Configuration?.MarketNpcNumber
                ?? StoreSearch.PersonalStoreSearchService.DefaultBulletinNpcNumber;
            if (npc.Definition.Number == boardNpcNumber)
            {
                await StoreSearch.PersonalStoreSearchService.OpenBulletinBoardAsync(player).ConfigureAwait(false);
                args.HasBeenHandled = true;
                args.LeavesDialogOpen = true;
            }
        }

        // A plug-in can have brought the player away, or closed the dialog.
        return player.OpenedNpc == npc && (args.HasBeenHandled ? args.LeavesDialogOpen : await OpenWindowAsync(player, npc).ConfigureAwait(false));
    }
}
