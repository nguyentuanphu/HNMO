// <copyright file="IllusionTempleEventStateViewPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.MiniGames;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.MiniGames;
using HNMO.GameLogic.Views.MiniGames;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ServerToClient;

/// <summary>Shows how far a game in the Illusion Temple is.</summary>
/// <param name="player">The player who sees it.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.IllusionTempleEventStateViewPlugIn_Name), Description = nameof(PlugInResources.IllusionTempleEventStateViewPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("0A68AF5F-2982-4748-BB82-AB493D80E8D2")]
public class IllusionTempleEventStateViewPlugIn(RemotePlayer player) : IIllusionTempleEventStateViewPlugIn
{
    /// <inheritdoc />
    public ValueTask ChangeEventStateAsync(byte templeNumber, IllusionTempleEventStatus state)
        => player.Connection.SendIllusionTempleEventStateAsync(templeNumber, state.ToPacketValue<IllusionTempleEventState.EventState>());
}
