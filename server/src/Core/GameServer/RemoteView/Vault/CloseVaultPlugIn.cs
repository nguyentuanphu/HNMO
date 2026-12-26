// <copyright file="CloseVaultPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.Vault;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Views.Vault;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ServerToClient;

/// <summary>Closes the vault.</summary>
/// <param name="player">The player.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.CloseVaultPlugIn_Name), Description = nameof(PlugInResources.CloseVaultPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("3030E5AA-01A2-4523-B42E-2EEF16F4B58F")]
public class CloseVaultPlugIn(RemotePlayer player) : ICloseVaultPlugIn
{
    /// <inheritdoc />
    public ValueTask CloseVaultAsync() => player.Connection.SendVaultClosedAsync();
}
