// <copyright file="HnmoSeasonNineClientViewPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.Originals;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Views;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ServerToClient;

/// <summary>Sends Season 9 client state snapshots to the client.</summary>
/// <param name="player">The player.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.HnmoSeasonNineClientViewPlugIn_Name), Description = nameof(PlugInResources.HnmoSeasonNineClientViewPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("F5B00001-0000-4000-8000-000000000009")]
public class HnmoSeasonNineClientViewPlugIn(RemotePlayer player) : IHnmoSeasonNineClientViewPlugIn
{
    /// <inheritdoc />
    public ValueTask ShowSeasonNineClientStateAsync(string json) => player.Connection.SendHnmoSeasonNineClientStateAsync(json);
}