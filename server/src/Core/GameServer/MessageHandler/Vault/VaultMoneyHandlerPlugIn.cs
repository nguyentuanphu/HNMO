// <copyright file="VaultMoneyHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler.Vault;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Views.Vault;
using HNMO.Network.Packets.ClientToServer;
using PlugInResources = HNMO.GameServer.Properties.PlugInResources;

/// <summary>Moves money into the vault, or out of it. The client gets both amounts in any case.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.VaultMoneyHandlerPlugIn_Name), Description = nameof(PlugInResources.VaultMoneyHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("E365F3F2-55C8-4890-9F6B-26FD39822B71")]
public class VaultMoneyHandlerPlugIn : PlayerPacketHandler, IPacketHandlerPlugIn
{
    /// <inheritdoc />
    public override byte Key => VaultMoveMoneyRequest.Code;

    /// <inheritdoc />
    protected override int MinimumLength => VaultMoveMoneyRequest.Length;

    /// <inheritdoc />
    protected override async ValueTask HandleAsync(Player player, Memory<byte> packet)
    {
        VaultMoveMoneyRequest message = packet;
        if (message.Amount > int.MaxValue)
        {
            await player.InvokeViewPlugInAsync<IUpdateVaultMoneyPlugIn>(x => x.UpdateVaultMoneyAsync(true)).ConfigureAwait(false);
            return;
        }

        var amount = (int)message.Amount;
        switch (message.Direction)
        {
            case VaultMoveMoneyRequest.VaultMoneyMoveDirection.InventoryToVault:
                await player.RunPersistenceExclusiveAsync(() => ValueTask.FromResult(player.TryDepositVaultMoney(amount))).ConfigureAwait(false);
                break;
            case VaultMoveMoneyRequest.VaultMoneyMoveDirection.VaultToInventory when player.IsVaultLocked:
                await player.ShowBlueMessageAsync(() => PlayerMessage.TheVaultIsLocked).ConfigureAwait(false);
                break;
            case VaultMoveMoneyRequest.VaultMoneyMoveDirection.VaultToInventory:
                await player.RunPersistenceExclusiveAsync(() => ValueTask.FromResult(player.TryTakeVaultMoney(amount))).ConfigureAwait(false);
                break;
            default:
                return;
        }

        await player.InvokeViewPlugInAsync<IUpdateVaultMoneyPlugIn>(x => x.UpdateVaultMoneyAsync(true)).ConfigureAwait(false);
    }
}
