// <copyright file="HnmoGiftBoxViewPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.Originals;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Views;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ServerToClient;

/// <summary>Sends gift box response state (F5:28) to the client.</summary>
/// <param name="player">The player.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.HnmoGiftBoxViewPlugIn_Name), Description = nameof(PlugInResources.HnmoGiftBoxViewPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("D10CA475-DAAB-9E42-B524-CC8358466625")]
public class HnmoGiftBoxViewPlugIn(RemotePlayer player) : IHnmoGiftBoxViewPlugIn
{
    /// <inheritdoc />
    public ValueTask ShowGiftBoxAsync(uint requestId, string json) => player.Connection.SendHnmoGiftBoxStateAsync(requestId, json);
}
