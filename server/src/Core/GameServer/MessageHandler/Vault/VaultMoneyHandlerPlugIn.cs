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
        if (message.Amount > int.MaxValue || player.Account?.Vault is null)
        {
            await player.InvokeViewPlugInAsync<IUpdateVaultMoneyPlugIn>(x => x.UpdateVaultMoneyAsync(false)).ConfigureAwait(false);
            return;
        }

        var amount = (int)message.Amount;
        bool isDeposit;
        switch (message.Direction)
        {
            case VaultMoveMoneyRequest.VaultMoneyMoveDirection.InventoryToVault:
                isDeposit = true;
                break;
            case VaultMoveMoneyRequest.VaultMoneyMoveDirection.VaultToInventory when player.IsVaultLocked:
                await player.ShowBlueMessageAsync(() => PlayerMessage.TheVaultIsLocked).ConfigureAwait(false);
                await player.InvokeViewPlugInAsync<IUpdateVaultMoneyPlugIn>(x => x.UpdateVaultMoneyAsync(false)).ConfigureAwait(false);
                return;
            case VaultMoveMoneyRequest.VaultMoneyMoveDirection.VaultToInventory:
                isDeposit = false;
                break;
            default:
                return;
        }

        var outcome = await player.RunPersistenceExclusiveAsync<bool?>(async () =>
        {
            var moved = isDeposit
                ? player.TryDepositVaultMoney(amount)
                : player.TryTakeVaultMoney(amount);
            if (!moved)
            {
                return false;
            }

            if (amount == 0)
            {
                return true;
            }

            var saved = await player.TrySaveProgressAsync().ConfigureAwait(false);
            if (saved is false)
            {
                player.TryRollbackVaultMoney(amount, isDeposit);
            }

            return saved;
        }).ConfigureAwait(false);

        if (outcome is null)
        {
            await player.DisconnectWithoutSaveAsync().ConfigureAwait(false);
            return;
        }

        await player.InvokeViewPlugInAsync<IUpdateVaultMoneyPlugIn>(x => x.UpdateVaultMoneyAsync(outcome is true)).ConfigureAwait(false);
    }
}
