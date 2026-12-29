// <copyright file="HnmoGiftCodesViewPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.Originals;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Views;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ServerToClient;

/// <summary>Sends gift codes window state (F5:1B) to the client.</summary>
/// <param name="player">The player.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.HnmoGiftCodesViewPlugIn_Name), Description = nameof(PlugInResources.HnmoGiftCodesViewPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("B543BA10-4BE9-024D-A9F8-A14CF906B95C")]
public class HnmoGiftCodesViewPlugIn(RemotePlayer player) : IHnmoGiftCodesViewPlugIn
{
    /// <inheritdoc />
    public ValueTask ShowGiftCodesAsync(string json, bool requested) => player.Connection.SendHnmoGiftCodesStateAsync(json);
}
