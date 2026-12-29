// <copyright file="HnmoTeleportNpcViewPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.Originals;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Views;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ServerToClient;

/// <summary>Sends teleport NPC destination state to the client.</summary>
/// <param name="player">The player.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.HnmoTeleportNpcViewPlugIn_Name), Description = nameof(PlugInResources.HnmoTeleportNpcViewPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("F5B00001-0000-4000-8000-00000000000B")]
public class HnmoTeleportNpcViewPlugIn(RemotePlayer player) : IHnmoTeleportNpcViewPlugIn
{
    /// <inheritdoc />
    public ValueTask ShowTeleportNpcStateAsync(string json, bool requested = true) => player.Connection.SendHnmoTeleportNpcStateAsync(json);
}