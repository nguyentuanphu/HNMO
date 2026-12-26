// <copyright file="ShowVaultLockChangeResponsePlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.Vault;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Views.Vault;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ServerToClient;

/// <summary>Shows what happened when the player used the number of the vault.</summary>
/// <param name="player">The player.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.ShowVaultLockChangeResponsePlugIn_Name), Description = nameof(PlugInResources.ShowVaultLockChangeResponsePlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("3F8A1129-A139-4BD7-9122-EE0D189C5F39")]
public class ShowVaultLockChangeResponsePlugIn(RemotePlayer player) : IShowVaultLockChangeResponse
{
    /// <inheritdoc />
    public ValueTask ShowResponseAsync(VaultLockChangeResult result)
        => player.Connection.SendVaultProtectionInformationAsync(result.ToClient(VaultProtectionInformation.VaultProtectionState.Locked));
}
