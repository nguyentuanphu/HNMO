// <copyright file="HnmoUltimateAutoPlayViewPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.Originals;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Views;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ServerToClient;

/// <summary>Sends ultimate auto-play policy snapshots to the client.</summary>
/// <param name="player">The player.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.HnmoUltimateAutoPlayViewPlugIn_Name), Description = nameof(PlugInResources.HnmoUltimateAutoPlayViewPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("F5B00001-0000-4000-8000-00000000000F")]
public class HnmoUltimateAutoPlayViewPlugIn(RemotePlayer player) : IHnmoUltimateAutoPlayViewPlugIn
{
    /// <inheritdoc />
    public ValueTask ShowUltimateAutoPlayPolicyAsync(string json) => player.Connection.SendHnmoUltimateAutoPlayPolicyAsync(json);
}