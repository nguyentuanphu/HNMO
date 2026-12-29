// <copyright file="HnmoGuildsViewPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.Originals;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Views;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ServerToClient;

/// <summary>Sends guild progression window state (F5:12) to the client.</summary>
/// <param name="player">The player.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.HnmoGuildsViewPlugIn_Name), Description = nameof(PlugInResources.HnmoGuildsViewPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("FE79DE6F-6653-EC43-B943-B161F735A754")]
public class HnmoGuildsViewPlugIn(RemotePlayer player) : IHnmoGuildsViewPlugIn
{
    /// <inheritdoc />
    public ValueTask ShowGuildsAsync(string json, bool requested) => player.Connection.SendHnmoGuildsStateAsync(json);
}
