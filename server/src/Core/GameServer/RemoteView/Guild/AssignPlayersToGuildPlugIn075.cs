// <copyright file="AssignPlayersToGuildPlugIn075.cs" company="HNMO">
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
using HNMO.Network.Packets.ServerToClient;

/// <summary>
/// Shows old clients to which guild players belong. Each guild is described once.
/// </summary>
/// <param name="player">The player who sees it.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.AssignPlayersToGuildPlugIn075_Name), Description = nameof(PlugInResources.AssignPlayersToGuildPlugIn075_Description), ResourceType = typeof(PlugInResources))]
[Guid("ABFA2CBD-1AB0-4F56-97A7-FCF458865ACF")]
[MaximumClient(0, 89, ClientLanguage.Invariant)]
public class AssignPlayersToGuildPlugIn075(RemotePlayer player) : IAssignPlayersToGuildPlugIn
{
    private readonly HashSet<uint> _transmittedGuilds = [];

    /// <inheritdoc />
    public ValueTask AssignPlayerToGuildAsync(Player guildPlayer, bool appearsNew) => this.AssignPlayersToGuildAsync([guildPlayer], appearsNew);

    /// <inheritdoc />
    public async ValueTask AssignPlayersToGuildAsync(ICollection<Player> guildPlayers, bool appearsNew)
    {
        var members = guildPlayers
            .Select(x => (Id: x.GetId(player), Status: x.GuildStatus))
            .Where(x => x.Status is not null)
            .Select(x => (x.Id, x.Status!.GuildId))
            .ToArray();
        if (members.Length == 0)
        {
            return;
        }

        await this.SendNewGuildsAsync(members.Select(x => x.GuildId).Distinct()).ConfigureAwait(false);
        await player.Connection.SendPacketAsync(AssignCharacterToGuild075Ref.GetRequiredSize(members.Length), data =>
        {
            var packet = new AssignCharacterToGuild075Ref(data) { PlayerCount = (byte)members.Length };
            for (var i = 0; i < members.Length; i++)
            {
                var entry = packet[i];
                entry.PlayerId = members[i].Id;
                entry.GuildId = (ushort)members[i].GuildId;
            }
        }).ConfigureAwait(false);
    }

    private async ValueTask SendNewGuildsAsync(IEnumerable<uint> guildIds)
    {
        var guilds = new List<(uint Id, Interfaces.Guild Guild)>();
        foreach (var guildId in guildIds.Where(x => !this._transmittedGuilds.Contains(x)))
        {
            if (await player.GameServerContext.GuildServer.GetGuildAsync(guildId).ConfigureAwait(false) is { } guild)
            {
                guilds.Add((guildId, guild));
                this._transmittedGuilds.Add(guildId);
            }
        }

        if (guilds.Count == 0)
        {
            return;
        }

        await player.Connection.SendPacketAsync(GuildInformations075Ref.GetRequiredSize(guilds.Count), data =>
        {
            var packet = new GuildInformations075Ref(data) { GuildCount = (byte)guilds.Count };
            for (var i = 0; i < guilds.Count; i++)
            {
                var entry = packet[i];
                entry.GuildId = (ushort)guilds[i].Id;
                entry.GuildName = guilds[i].Guild.Name ?? string.Empty;
                guilds[i].Guild.Logo.CopyLogoTo(entry.Logo);
            }
        }).ConfigureAwait(false);
    }
}
