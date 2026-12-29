// <copyright file="HnmoCustomRanksViewPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.Originals;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Views;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ServerToClient;

/// <summary>Sends custom ranks window state (F5:49) to the client.</summary>
/// <param name="player">The player.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.HnmoCustomRanksViewPlugIn_Name), Description = nameof(PlugInResources.HnmoCustomRanksViewPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("32F01607-5B0B-AD48-81D8-D55CA54A2E7D")]
public class HnmoCustomRanksViewPlugIn(RemotePlayer player) : IHnmoCustomRanksViewPlugIn
{
    /// <inheritdoc />
    public ValueTask ShowCustomRanksStateAsync(string json, bool requested = true) => player.Connection.SendHnmoCustomRanksStateAsync(json);
}
