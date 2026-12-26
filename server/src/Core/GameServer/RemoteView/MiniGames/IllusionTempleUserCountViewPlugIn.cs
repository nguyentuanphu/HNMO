// <copyright file="IllusionTempleUserCountViewPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.MiniGames;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Views.MiniGames;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ServerToClient;

/// <summary>Shows how many players are in the Illusion Temples.</summary>
/// <param name="player">The player who sees it.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.IllusionTempleUserCountViewPlugIn_Name), Description = nameof(PlugInResources.IllusionTempleUserCountViewPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("E7E73888-8B8E-4D06-8D95-1C1CDEDDA8CC")]
public class IllusionTempleUserCountViewPlugIn(RemotePlayer player) : IShowIllusionTempleUserCountViewPlugIn
{
    /// <inheritdoc />
    public ValueTask ShowUserCountAsync(IReadOnlyList<int> userCounts)
    {
        return player.Connection.SendIllusionTempleUserCountAsync(CountOf(0), CountOf(1), CountOf(2), CountOf(3), CountOf(4), CountOf(5));

        byte CountOf(int temple) => userCounts.ElementAtOrDefault(temple).ToByte();
    }
}
