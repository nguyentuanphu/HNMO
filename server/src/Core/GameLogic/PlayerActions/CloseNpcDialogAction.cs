// <copyright file="CloseNpcDialogAction.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions;

using HNMO.GameLogic.Bridge;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.Views.NPC;

/// <summary>Ends the talk with an NPC.</summary>
public class CloseNpcDialogAction
{
    private static readonly TimeSpan SaveDelay = TimeSpan.FromSeconds(1);

    /// <summary>Closes the dialog.</summary>
    /// <param name="player">The player.</param>
    /// <returns>A task which ends after the save, if there is one.</returns>
    public async ValueTask CloseNpcDialogAsync(Player player)
    {
        var npc = await player.RunPersistenceExclusiveAsync(() => CloseAsync(player)).ConfigureAwait(false);
        if (npc is null)
        {
            return;
        }

        player.Show<INpcDialogClosedPlugIn>(x => x.DialogClosedAsync(npc.Definition));
        if (!NpcWindows.IsCrafting(npc.Definition.NpcWindow))
        {
            return;
        }

        var character = player.SelectedCharacter;
        await player.GameContext.Clock.Delay(SaveDelay).ConfigureAwait(false);
        if (character is not null && player.SelectedCharacter == character)
        {
            // It logs its own errors.
            await player.SaveProgressAsync().ConfigureAwait(false);
        }
    }

    /// <summary>Closes the dialog without telling the client.</summary>
    /// <param name="player">The player.</param>
    /// <returns>The NPC; <c>null</c> if no dialog was open.</returns>
    internal static async ValueTask<NonPlayerCharacter?> CloseAsync(Player player)
    {
        if (player.OpenedNpc is null
            || !await player.PlayerState.TryAdvanceFromAsync([PlayerState.NpcDialogOpened], PlayerState.EnteredWorld).ConfigureAwait(false))
        {
            return null;
        }

        var backup = player.BackupInventory;
        var npc = player.CloseDialog();
        if (npc is not null && NpcWindows.IsCrafting(npc.Definition.NpcWindow))
        {
            var returned = await TemporaryStorageReturner.ReturnAsync(player, player.TemporaryStorage, backup).ConfigureAwait(false);
            if (returned > 0)
            {
                await player.SaveProgressOnceNothingIsOfferedAsync().ConfigureAwait(false);
            }
            else
            {
                await player.FlushDeferredSaveIfReadyAsync().ConfigureAwait(false);
            }
        }

        return npc;
    }
}
