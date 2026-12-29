// <copyright file="HnmoLuckyNumberViewPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.Originals;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Views;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ServerToClient;

/// <summary>Sends lucky number window state (F5:35) to the client.</summary>
/// <param name="player">The player.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.HnmoLuckyNumberViewPlugIn_Name), Description = nameof(PlugInResources.HnmoLuckyNumberViewPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("3C49CDF8-B793-D84F-99F6-7E81A5FC2927")]
public class HnmoLuckyNumberViewPlugIn(RemotePlayer player) : IHnmoLuckyNumberViewPlugIn
{
    /// <inheritdoc />
    public ValueTask ShowLuckyNumberAsync(string json, bool requested) => player.Connection.SendHnmoLuckyNumberStateAsync(json);
}
