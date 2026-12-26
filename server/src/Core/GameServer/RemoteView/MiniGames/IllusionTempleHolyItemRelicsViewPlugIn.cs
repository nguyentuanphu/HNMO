// <copyright file="IllusionTempleHolyItemRelicsViewPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.MiniGames;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Views.MiniGames;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ServerToClient;

/// <summary>Shows who has got the relic in the Illusion Temple.</summary>
/// <param name="player">The player who sees it.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.IllusionTempleHolyItemRelicsViewPlugIn_Name), Description = nameof(PlugInResources.IllusionTempleHolyItemRelicsViewPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("9C6C0B0B-6E6B-4B6E-9C3A-6A7EDAF07B1E")]
public class IllusionTempleHolyItemRelicsViewPlugIn(RemotePlayer player) : IIllusionTempleHolyItemRelicsViewPlugIn
{
    /// <inheritdoc />
    public ValueTask ShowHolyItemRelicsAsync(ushort playerId, string playerName)
        => player.Connection.SendIllusionTempleHolyItemRelicsAsync(playerId, playerName);
}
