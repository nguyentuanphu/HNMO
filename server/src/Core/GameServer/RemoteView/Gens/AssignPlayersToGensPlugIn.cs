// <copyright file="AssignPlayersToGensPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.Gens;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameLogic.Views;
using HNMO.GameLogic.Views.Gens;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ServerToClient;
using GensType = HNMO.DataModel.Entities.GensType;

/// <summary>Shows to which gens players belong.</summary>
/// <remarks>Who belongs to none is shown with zeros, so that the client removes the mark.</remarks>
/// <param name="player">The player who sees it.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.AssignPlayersToGensPlugIn_Name), Description = nameof(PlugInResources.AssignPlayersToGensPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("E1A74C28-5B9D-4F36-8C02-D6F3B9A1E785")]
[MinimumClient(6, 0, ClientLanguage.Invariant)]
public class AssignPlayersToGensPlugIn(RemotePlayer player) : IAssignPlayersToGensPlugIn
{
    /// <inheritdoc />
    public ValueTask AssignPlayersToGensAsync(ICollection<Player> players)
    {
        // A player can leave meanwhile, so everything is read once.
        var members = players.Select(x => (Id: x.GetId(player), Member: x.GensMember)).ToArray();
        if (members.Length == 0)
        {
            return default;
        }

        return player.Connection.SendPacketAsync(AssignCharactersToGensRef.GetRequiredSize(members.Length), data =>
        {
            var packet = new AssignCharactersToGensRef(data) { PlayerCount = (byte)members.Length };
            for (var i = 0; i < members.Length; i++)
            {
                var entry = packet[i];
                var (id, member) = members[i];
                entry.PlayerId = id;
                if (member is not { Gens: not GensType.None })
                {
                    continue;
                }

                entry.GensType = member.Gens.ToClient();
                entry.RankingPosition = member.RankingPosition.ToInteger();
                entry.Rank = member.Rank;
                entry.ContributionPoints = Math.Min(member.Contribution.ToInteger(), byte.MaxValue);
            }
        });
    }
}
