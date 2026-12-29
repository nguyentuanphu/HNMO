// <copyright file="HnmoMountChainViewPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.Originals;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Views;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ServerToClient;

/// <summary>Sends mount chain window state (F5:43) to the client.</summary>
/// <param name="player">The player.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.HnmoMountChainViewPlugIn_Name), Description = nameof(PlugInResources.HnmoMountChainViewPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("45EDEAE4-D998-9C4E-8DAA-F52C6C722A4B")]
public class HnmoMountChainViewPlugIn(RemotePlayer player) : IHnmoMountChainViewPlugIn
{
    /// <inheritdoc />
    public ValueTask ShowMountChainAsync(string json, bool requested) => player.Connection.SendHnmoMountChainStateAsync(json);
}
