// <copyright file="HnmoVaultPageViewPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.Originals;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Views;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ServerToClient;

/// <summary>Sends vault page state snapshots to the client.</summary>
/// <param name="player">The player.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.HnmoVaultPageViewPlugIn_Name), Description = nameof(PlugInResources.HnmoVaultPageViewPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("F5B00001-0000-4000-8000-000000000010")]
public class HnmoVaultPageViewPlugIn(RemotePlayer player) : IHnmoVaultPageViewPlugIn
{
    /// <inheritdoc />
    public ValueTask ShowVaultPagesAsync(string json) => player.Connection.SendHnmoVaultPageStateAsync(json);
}