// <copyright file="HnmoLeftoversViewPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.Originals;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Views;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ServerToClient;

/// <summary>Sends leftovers window state (F5:41) to the client.</summary>
/// <param name="player">The player.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.HnmoLeftoversViewPlugIn_Name), Description = nameof(PlugInResources.HnmoLeftoversViewPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("4BA0D43F-5FCB-3143-B976-CEA01BD60B55")]
public class HnmoLeftoversViewPlugIn(RemotePlayer player) : IHnmoLeftoversViewPlugIn
{
    /// <inheritdoc />
    public ValueTask ShowLeftoversAsync(string json, bool requested) => player.Connection.SendHnmoLeftoversStateAsync(json);
}
