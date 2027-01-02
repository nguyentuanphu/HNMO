// <copyright file="CloseNpcDialogAction.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions;

using HNMO.GameLogic.Views.NPC;

/// <summary>
/// Action to close a npc dialog.
/// </summary>
public class CloseNpcDialogAction
{
    private const short ChaosGoblinNumber = 238;

    /// <summary>
    /// Closes the currently opened npc dialog.
    /// </summary>
    /// <param name="player">The player who wants to close the dialog.</param>
    /// <param name="saveAfterCrafting">If set to <c>true</c>, the items in the crafting dialog are returned at once and the progress is saved a moment after closing the dialog of the chaos goblin. A death does both later.</param>
    public async ValueTask CloseNpcDialogAsync(Player player, bool saveAfterCrafting = true)
    {
        using var loggerScope = player.Logger.BeginScope(this.GetType());
        var npc = player.OpenedNpc;
        if (npc != null
            && player.PlayerState.CurrentState != PlayerState.Dead
            && await player.PlayerState.TryAdvanceToAsync(PlayerState.EnteredWorld).ConfigureAwait(false))
        {
            player.Logger.LogDebug($"Player {player.SelectedCharacter?.Name} closes NPC {player.OpenedNpc}");
            if (npc.Definition.NpcWindow is NpcWindow.VaultStorage or NpcWindow.ChaosMachine)
            {
                var playerKey = FunMode.FunLuckyModeService.ResolveAccountCapKey(player);
                FunMode.FunLuckyModeService.Default.CloseOrCancelVaultChaosRitual(playerKey);
            }

            player.OpenedNpc = null;
            player.Vault = null;
            if (saveAfterCrafting)
            {
                // Not only for an NPC which has craftings now: the host may have removed them while the dialog was open.
                await TemporaryStorageReturner.EndDialogAsync(player).ConfigureAwait(false);
                if (player.IsEveryItemStored)
                {
                    await PlugIns.EventRewards.EventExtraPrizeService.DeliverWaitingAsync(player, announce: true).ConfigureAwait(false);
                }

                while (player.PendingLuckyMixBonusItems.TryDequeue(out var pendingBonusItem))
                {
                    await FunMode.FunLuckyModeService.TryAddFunCloneToInventoryAndSaveAsync(player, pendingBonusItem).ConfigureAwait(false);
                }
            }
            else if (npc.Definition.ItemCraftings.Any() && player.TradingPartner is null)
            {
                // The backup only guards a disconnect while the dialog is open; a death clears it now and returns items on respawn.
                player.BackupInventory = null;
                player.ClearPendingLuckyMixBonusItems();
            }
            else
            {
                player.ClearPendingLuckyMixBonusItems();
            }

            await player.InvokeViewPlugInAsync<INpcDialogClosedPlugIn>(p => p.DialogClosedAsync(npc.Definition)).ConfigureAwait(false);
            if (saveAfterCrafting && npc.Definition.Number == ChaosGoblinNumber)
            {
                try
                {
                    await Task.Delay(1000).ConfigureAwait(false);
                    player.Logger.LogInformation("Saving changes after closing the chaos goblin ...");
                    await player.SaveProgressAsync().ConfigureAwait(false);
                    player.Logger.LogInformation("Saved changes after closing the chaos goblin ...");
                }
                catch (Exception ex)
                {
                    player.Logger.LogError(ex, "Couldn't save changes after closing the chaos goblin for player {player}", player);
                }
            }
        }
        else
        {
            player.Logger.LogDebug($"Dialog of NPC {player.OpenedNpc} could not be closed by player {player.SelectedCharacter?.Name} because the player has the wrong state {player.PlayerState}");
        }
    }
}