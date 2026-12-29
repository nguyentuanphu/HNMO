// <copyright file="HnmoTopUpMilestonesViewPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.Originals;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Views;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ServerToClient;

/// <summary>Sends top-up milestone progress snapshots to the client.</summary>
/// <param name="player">The player.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.HnmoTopUpMilestonesViewPlugIn_Name), Description = nameof(PlugInResources.HnmoTopUpMilestonesViewPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("F5B00001-0000-4000-8000-00000000000E")]
public class HnmoTopUpMilestonesViewPlugIn(RemotePlayer player) : IHnmoTopUpMilestonesViewPlugIn
{
    /// <inheritdoc />
    public ValueTask ShowTopUpMilestonesAsync(string json, bool requested) => player.Connection.SendHnmoTopUpMilestonesStateAsync(json);
}