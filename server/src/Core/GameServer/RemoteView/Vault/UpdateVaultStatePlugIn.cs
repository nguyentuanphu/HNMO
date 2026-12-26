// <copyright file="UpdateVaultStatePlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.Vault;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Views.Vault;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ServerToClient;

/// <summary>Shows whether the vault needs its number.</summary>
/// <param name="player">The player.</param>
/// <remarks>Unconfirmed: which state is sent when the number was already entered.</remarks>
[PlugIn]
[Display(Name = nameof(PlugInResources.UpdateVaultStatePlugIn_Name), Description = nameof(PlugInResources.UpdateVaultStatePlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("1B0A5F5B-85A0-4228-9392-584E89FB8D88")]
public class UpdateVaultStatePlugIn(RemotePlayer player) : IUpdateVaultStatePlugIn
{
    /// <inheritdoc />
    public ValueTask UpdateStateAsync() => player.Connection.SendVaultProtectionInformationAsync((player.IsVaultLocked, player.Account?.VaultPassword) switch
    {
        (true, _) => VaultProtectionInformation.VaultProtectionState.Locked,
        (_, { Length: > 0 }) => VaultProtectionInformation.VaultProtectionState.Unlocked,
        _ => VaultProtectionInformation.VaultProtectionState.Unprotected,
    });
}
