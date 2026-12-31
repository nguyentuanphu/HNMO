// <copyright file="CastleSiegeRegisterMarkAction.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.CastleSiege.Actions;

using HNMO.DataModel.Configuration;
using HNMO.GameLogic.PlayerActions.Items;
using HNMO.GameLogic.Views.CastleSiege;

/// <summary>
/// Validates and processes Sign of Lord submissions.
/// </summary>
public class CastleSiegeRegisterMarkAction
{
    /// <summary>
    /// Tries to submit the Sign of Lord from an inventory slot.
    /// </summary>
    /// <param name="player">The requesting player.</param>
    /// <param name="context">The Castle Siege context, if initialized.</param>
    /// <param name="inventorySlot">The inventory slot.</param>
    /// <returns>A task which represents the asynchronous operation.</returns>
    public async ValueTask RegisterMarkAsync(Player player, CastleSiegeContext? context, byte inventorySlot)
    {
        // The lock of the player comes first, like when a tax is paid.
        var (result, guildName, marks) = await player.RunPersistenceExclusiveAsync(() => RegisterMarkCoreAsync(player, context, inventorySlot)).ConfigureAwait(false);
        if (player.IsDroppingPackets)
        {
            return;
        }

        await player.InvokeViewPlugInAsync<ICastleSiegeMarkRegistrationResultPlugIn>(
            view => view.ShowMarkRegistrationResultAsync(result, guildName, marks)).ConfigureAwait(false);
    }

    private static async ValueTask<(CastleSiegeMarkRegistrationResult Result, string GuildName, int Marks)> RegisterMarkCoreAsync(
        Player player,
        CastleSiegeContext? context,
        byte inventorySlot)
    {
        if (context is not { Configuration.Enabled: true })
        {
            return (CastleSiegeMarkRegistrationResult.Failed, string.Empty, 0);
        }

        if (player.BackupInventory is not null
            || (player.PlayerState.CurrentState != PlayerState.EnteredWorld && player.PlayerState.CurrentState != PlayerState.NpcDialogOpened)
            || player.OpenedNpc is { Definition.NpcWindow: not (NpcWindow.CastleSiegeGuardsman or NpcWindow.CastleSeniorNPC) })
        {
            // An open trade or window gives the items back when it is cancelled.
            return (CastleSiegeMarkRegistrationResult.Failed, string.Empty, 0);
        }

        await context.ExecutionLock.WaitAsync().ConfigureAwait(false);
        try
        {
            if (context.CurrentState != CastleSiegeState.RegisterMark)
            {
                return (CastleSiegeMarkRegistrationResult.Failed, string.Empty, 0);
            }

            var (guild, _) = await CastleSiegeGuildResolver.ResolveAuthorizedGuildAsync(player).ConfigureAwait(false);
            if (guild is null
                || !context.RegisteredGuilds.TryGetValue(guild.PersistentId, out var registration))
            {
                return (CastleSiegeMarkRegistrationResult.GuildNotRegistered, guild?.Name ?? string.Empty, 0);
            }

            var signOfLord = player.Inventory?.GetItem(inventorySlot);
            if (signOfLord is null
                || signOfLord.Definition != context.Configuration.SignOfLordItemDefinition
                || signOfLord.Level != context.Configuration.SignOfLordItemLevel)
            {
                return (CastleSiegeMarkRegistrationResult.IncorrectItem, guild.Name, registration.Marks);
            }

            if (ItemCosts.IsLocked(player, signOfLord))
            {
                await ItemCosts.TellLockedAsync(player, item => ReferenceEquals(item, signOfLord)).ConfigureAwait(false);
                return (CastleSiegeMarkRegistrationResult.IncorrectItem, guild.Name, registration.Marks);
            }

            // The mark and the item are saved together. One mark costs one piece, also of a stack.
            var (isRegistered, marks) = await context.IncrementMarksAsync(
                registration,
                player,
                () => ItemCosts.TakeAsync(player, [new ItemCostPieces(signOfLord, 1)])).ConfigureAwait(false);
            if (!isRegistered)
            {
                return (CastleSiegeMarkRegistrationResult.GuildNotRegistered, guild.Name, registration.Marks);
            }

            return marks is { } count
                ? (CastleSiegeMarkRegistrationResult.Success, guild.Name, count)
                : (CastleSiegeMarkRegistrationResult.Failed, guild.Name, registration.Marks);
        }
        finally
        {
            context.ExecutionLock.Release();
        }
    }
}
