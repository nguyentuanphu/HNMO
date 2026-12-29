// <copyright file="HnmoVipViewPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.Originals;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Views;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ServerToClient;

/// <summary>Sends VIP status responses to the client.</summary>
/// <param name="player">The player.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.HnmoVipViewPlugIn_Name), Description = nameof(PlugInResources.HnmoVipViewPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("F5B00001-0000-4000-8000-000000000011")]
public class HnmoVipViewPlugIn(RemotePlayer player) : IHnmoVipViewPlugIn
{
    /// <inheritdoc />
    public ValueTask ShowVipAsync(uint requestId, string json) => player.Connection.SendHnmoVipStateAsync(requestId, json);
}