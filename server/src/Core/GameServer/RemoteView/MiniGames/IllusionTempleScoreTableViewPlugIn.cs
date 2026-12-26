// <copyright file="IllusionTempleScoreTableViewPlugIn.cs" company="HNMO">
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

/// <summary>Shows the result of a game in the Illusion Temple.</summary>
/// <param name="player">The player who sees it.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.IllusionTempleScoreTableViewPlugIn_Name), Description = nameof(PlugInResources.IllusionTempleScoreTableViewPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("F47F9EC1-0030-49AB-BCF2-986AA6AFA8C6")]
public class IllusionTempleScoreTableViewPlugIn(RemotePlayer player) : IIllusionTempleScoreTableViewPlugIn
{
    /// <summary>More don't fit into the length of the packet, which has only one byte.</summary>
    private const int MaximumPlayers = 12;

    /// <inheritdoc />
    public ValueTask ShowScoreTableAsync(byte alliedForcesPoints, byte illusionForcesPoints, IReadOnlyCollection<(string Name, byte MapNumber, IllusionTempleTeam Team, byte CharacterClass, int AddedExperience)> players)
    {
        var shown = players.Take(MaximumPlayers).ToArray();
        return player.Connection.SendPacketAsync(IllusionTempleResultRef.GetRequiredSize(shown.Length), data =>
        {
            var packet = new IllusionTempleResultRef(data) { Team1Points = alliedForcesPoints, Team2Points = illusionForcesPoints, PlayerCount = (byte)shown.Length };
            for (var i = 0; i < shown.Length; i++)
            {
                var entry = packet[i];
                entry.Name = shown[i].Name;
                entry.MapNumber = shown[i].MapNumber;
                entry.Team = (byte)shown[i].Team;
                entry.Class = shown[i].CharacterClass.ToIllusionTempleCharacterClass();
                entry.AddedExperience = shown[i].AddedExperience.ToInteger();
            }
        });
    }
}
