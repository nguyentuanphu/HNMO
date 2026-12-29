// <copyright file="HnmoArenaTravelViewPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.Originals;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Views;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ServerToClient;

/// <summary>Sends Arena travel window state (F5:53) to the client.</summary>
/// <param name="player">The player.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.HnmoArenaTravelViewPlugIn_Name), Description = nameof(PlugInResources.HnmoArenaTravelViewPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("87326ACA-1EB6-1642-B5A3-929DC2C8A7D2")]
public class HnmoArenaTravelViewPlugIn(RemotePlayer player) : IHnmoArenaTravelViewPlugIn
{
    /// <inheritdoc />
    public ValueTask ShowArenaTravelAsync(string json) => player.Connection.SendHnmoArenaTravelStateAsync(json);
}
