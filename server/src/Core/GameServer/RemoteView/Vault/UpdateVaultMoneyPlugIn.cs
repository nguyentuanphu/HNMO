// <copyright file="UpdateVaultMoneyPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.Vault;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Views.Vault;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ServerToClient;

/// <summary>Shows the money of the vault and of the inventory.</summary>
/// <param name="player">The player.</param>
/// <remarks>Unconfirmed: the numbers are the real ones also if it was refused.</remarks>
[PlugIn]
[Display(Name = nameof(PlugInResources.UpdateVaultMoneyPlugIn_Name), Description = nameof(PlugInResources.UpdateVaultMoneyPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("78B0567D-4976-4861-BEA2-9561EA166199")]
public class UpdateVaultMoneyPlugIn(RemotePlayer player) : IUpdateVaultMoneyPlugIn
{
    /// <inheritdoc />
    public ValueTask UpdateVaultMoneyAsync(bool success)
        => player.Connection.SendVaultMoneyUpdateAsync(success, (uint)(player.Vault?.ItemStorage.Money ?? 0), (uint)player.Money);
}
