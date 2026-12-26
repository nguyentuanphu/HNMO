// <copyright file="AssignPlayersToGuildPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.Guild;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameLogic.Views;
using HNMO.GameLogic.Views.Guild;
using HNMO.GameServer.Properties;
using HNMO.Interfaces;
using HNMO.Network.Packets.ServerToClient;

/// <summary>
/// Shows to which guild players belong.
/// </summary>
/// <remarks>Unconfirmed: the guilds are described first, each time; the relation is the one to the own guild. Missing: the kind of the guild, so it stays 0.</remarks>
/// <param name="player">The player who sees it.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.AssignPlayersToGuildPlugIn_Name), Description = nameof(PlugInResources.AssignPlayersToGuildPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("F42F571E-0CD1-4C22-BA53-8344848BA998")]
[MinimumClient(0, 90, ClientLanguage.Invariant)]
public class AssignPlayersToGuildPlugIn(RemotePlayer player) : IAssignPlayersToGuildPlugIn
{
    /// <inheritdoc />
    public ValueTask AssignPlayerToGuildAsync(Player guildPlayer, bool appearsNew) => this.AssignPlayersToGuildAsync([guildPlayer], appearsNew);

    /// <inheritdoc />
    public async ValueTask AssignPlayersToGuildAsync(ICollection<Player> guildPlayers, bool appearsNew)
    {
        var members = guildPlayers
            .Select(x => (Id: x.GetId(player), Status: x.GuildStatus))
            .Where(x => x.Status is not null)
            .Select(x => (x.Id, x.Status!.GuildId, x.Status.Position))
            .ToArray();
        if (members.Length == 0)
        {
            return;
        }

        var relations = new Dictionary<uint, GuildRelationship>();
        foreach (var guildId in members.Select(x => x.GuildId).Distinct())
        {
            await player.SendGuildInformationAsync(guildId).ConfigureAwait(false);
            relations[guildId] = player.GuildStatus is { } own && own.GuildId != guildId
                ? await player.GameServerContext.GuildServer.GetGuildRelationshipAsync(own.GuildId, guildId).ConfigureAwait(false)
                : GuildRelationship.None;
        }

        await player.Connection.SendPacketAsync(AssignCharacterToGuildRef.GetRequiredSize(members.Length), data =>
        {
            var packet = new AssignCharacterToGuildRef(data) { PlayerCount = (byte)members.Length };
            for (var i = 0; i < members.Length; i++)
            {
                var entry = packet[i];
                entry.GuildId = members[i].GuildId;
                entry.Role = members[i].Position.ToMemberRole();
                entry.GuildRelationship = (byte)relations[members[i].GuildId];
                entry.PlayerId = members[i].Id;
                entry.IsPlayerAppearingNew = appearsNew;
            }
        }).ConfigureAwait(false);
    }
}
