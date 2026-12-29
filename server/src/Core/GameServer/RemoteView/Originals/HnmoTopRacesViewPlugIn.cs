// <copyright file="HnmoTopRacesViewPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.Originals;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Views;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ServerToClient;

/// <summary>Sends top race leaderboard state snapshots to the client.</summary>
/// <param name="player">The player.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.HnmoTopRacesViewPlugIn_Name), Description = nameof(PlugInResources.HnmoTopRacesViewPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("F5B00001-0000-4000-8000-00000000000D")]
public class HnmoTopRacesViewPlugIn(RemotePlayer player) : IHnmoTopRacesViewPlugIn
{
    /// <inheritdoc />
    public ValueTask ShowTopRacesAsync(string json, bool requested) => player.Connection.SendHnmoTopRacesStateAsync(json);
}