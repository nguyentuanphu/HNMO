// <copyright file="IllusionTempleSkillPointUpdateViewPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.MiniGames;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Views.MiniGames;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ServerToClient;

/// <summary>Shows the points for skills in the Illusion Temple.</summary>
/// <param name="player">The player who sees it.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.IllusionTempleSkillPointUpdateViewPlugIn_Name), Description = nameof(PlugInResources.IllusionTempleSkillPointUpdateViewPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("6F6E7B84-8C3B-4B6F-9C0A-3B7C6E5C6D2A")]
public class IllusionTempleSkillPointUpdateViewPlugIn(RemotePlayer player) : IIllusionTempleSkillPointUpdateViewPlugin
{
    /// <inheritdoc />
    public ValueTask UpdateSkillPointsAsync(byte skillPoints)
        => player.Connection.SendIllusionTempleSkillPointUpdateAsync(skillPoints);
}
