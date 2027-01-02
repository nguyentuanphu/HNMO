// <copyright file="VaultMoneyHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler.Vault;

using System.Runtime.InteropServices;
using HNMO.GameLogic;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Views.Vault;
using HNMO.Network.Packets.ClientToServer;
using HNMO.PlugIns;
using Microsoft.Extensions.Logging;
using PlugInResources = HNMO.GameServer.Properties.PlugInResources;

/// <summary>
/// Handler for warehouse money packets.
/// </summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.VaultMoneyHandlerPlugIn_Name), Description = nameof(PlugInResources.VaultMoneyHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("e365f3f2-55c8-4890-9f6b-26fd39822b71")]
internal class VaultMoneyHandlerPlugIn : IPacketHandlerPlugIn
{
    /// <inheritdoc/>
    public bool IsEncryptionExpected => false;

    /// <inheritdoc/>
    public byte Key => VaultMoveMoneyRequest.Code;

    /// <inheritdoc/>
    public async ValueTask HandlePacketAsync(Player player, Memory<byte> packet)
    {
        if (packet.Length < VaultMoveMoneyRequest.Length)
        {
            return;
        }

        VaultMoveMoneyRequest request = packet;
        if (!player.IsEveryItemStored)
        {
            await player.InvokeViewPlugInAsync<IUpdateVaultMoneyPlugIn>(p => p.UpdateVaultMoneyAsync(false)).ConfigureAwait(false);
            return;
        }

        bool moved;
        switch (request.Direction)
        {
            case VaultMoveMoneyRequest.VaultMoneyMoveDirection.InventoryToVault:
                moved = player.TryDepositVaultMoney(request.Amount);
                break;
            case VaultMoveMoneyRequest.VaultMoneyMoveDirection.VaultToInventory:
                if (player.IsVaultLocked)
                {
                    await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.TheVaultIsLocked)).ConfigureAwait(false);
                    await player.InvokeViewPlugInAsync<IUpdateVaultMoneyPlugIn>(p => p.UpdateVaultMoneyAsync(false)).ConfigureAwait(false);
                    return;
                }

                moved = player.TryTakeVaultMoney(request.Amount);
                break;
            default:
                return;
        }

        if (moved)
        {
            bool saved;
            try
            {
                saved = await player.SaveProgressAsync().ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                player.Logger.LogError(ex, "Saving vault Zen move failed for {Player}.", player.Name);
                saved = false;
            }

            if (!saved)
            {
                // Reverse the exact delta on both sides instead of restoring a stale absolute snapshot,
                // so any concurrent Zen gain/spend during SaveProgressAsync is preserved.
                var amount = (int)request.Amount;
                if (request.Direction == VaultMoveMoneyRequest.VaultMoneyMoveDirection.InventoryToVault)
                {
                    if (player.Vault is { } vault && vault.TryRemoveMoney(amount))
                    {
                        player.Money += amount;
                    }
                }
                else
                {
                    if (player.TryRemoveMoney(amount) && player.Vault is { } vault)
                    {
                        vault.ItemStorage.Money += amount;
                    }
                }

                moved = false;
            }
        }

        await player.InvokeViewPlugInAsync<IUpdateVaultMoneyPlugIn>(p => p.UpdateVaultMoneyAsync(moved)).ConfigureAwait(false);
    }
}