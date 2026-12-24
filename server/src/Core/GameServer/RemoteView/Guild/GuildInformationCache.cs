// <copyright file="GuildInformationCache.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.Guild;

using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using HNMO.Interfaces;
using HNMO.Network.Packets.ServerToClient;

/// <summary>
/// Keeps the packets which describe guilds, because many players need the same ones.
/// </summary>
internal static class GuildInformationCache
{
    private static readonly ConditionalWeakTable<IGuildServer, ConcurrentDictionary<uint, byte[]>> Packets = [];

    /// <summary>Sends the description of a guild. If the guild isn't known, nothing happens.</summary>
    /// <param name="player">The player who gets it.</param>
    /// <param name="guildId">The number of the guild.</param>
    /// <returns>The task.</returns>
    public static async ValueTask SendGuildInformationAsync(this RemotePlayer player, uint guildId)
    {
        var server = player.GameServerContext.GuildServer;
        var packets = Packets.GetOrCreateValue(server);
        if (!packets.TryGetValue(guildId, out var packet))
        {
            if (await server.GetGuildAsync(guildId).ConfigureAwait(false) is not { } guild)
            {
                return;
            }

            packet = packets.GetOrAdd(guildId, Write(guildId, guild));
        }

        await player.Connection.SendPacketAsync(packet.Length, packet.CopyTo).ConfigureAwait(false);
    }

    /// <summary>Forgets the packet of a guild, because something in it has changed.</summary>
    /// <param name="server">What knows the guilds.</param>
    /// <param name="guildId">The number of the guild.</param>
    public static void Forget(IGuildServer server, uint guildId)
    {
        if (Packets.TryGetValue(server, out var packets))
        {
            packets.TryRemove(guildId, out _);
        }
    }

    private static byte[] Write(uint guildId, Interfaces.Guild guild)
    {
        var result = new byte[GuildInformationRef.Length];
        var packet = new GuildInformationRef(result)
        {
            GuildId = guildId,
            AllianceGuildName = guild.AllianceGuild?.Name ?? string.Empty,
            GuildName = guild.Name ?? string.Empty,
        };
        guild.Logo.CopyLogoTo(packet.Logo);
        return result;
    }
}
