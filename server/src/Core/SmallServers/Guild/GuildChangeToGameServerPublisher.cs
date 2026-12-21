// <copyright file="GuildChangeToGameServerPublisher.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GuildServer;

using HNMO.Interfaces;

/// <summary>
/// Forwards <see cref="IGuildChangePublisher"/> notifications to registered in-process <see cref="IGameServer"/> instances.
/// </summary>
public class GuildChangeToGameServerPublisher : IGuildChangePublisher
{
    private readonly IDictionary<byte, IGameServer> _realmGameNodes;

    /// <summary>
    /// Initializes a new instance of the <see cref="GuildChangeToGameServerPublisher"/> class.
    /// </summary>
    /// <param name="gameServers">The dictionary of active game servers keyed by server identifier.</param>
    public GuildChangeToGameServerPublisher(IDictionary<byte, IGameServer> gameServers)
    {
        ArgumentNullException.ThrowIfNull(gameServers);
        this._realmGameNodes = gameServers;
    }

    /// <inheritdoc />
    public async ValueTask GuildPlayerKickedAsync(string playerName)
    {
        foreach (var node in this._realmGameNodes.Values)
        {
            await node.GuildPlayerKickedAsync(playerName).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async ValueTask GuildDeletedAsync(uint guildId)
    {
        foreach (var node in this._realmGameNodes.Values)
        {
            await node.GuildDeletedAsync(guildId).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async ValueTask AssignGuildToPlayerAsync(byte serverId, string characterName, GuildMemberStatus status)
    {
        if (this._realmGameNodes.TryGetValue(serverId, out var node))
        {
            await node.AssignGuildToPlayerAsync(characterName, status).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async ValueTask AllianceCreatedAsync(uint masterGuildId, uint memberGuildId)
    {
        foreach (var node in this._realmGameNodes.Values)
        {
            await node.AllianceCreatedAsync(masterGuildId, memberGuildId).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async ValueTask AllianceDisbandedAsync(uint masterGuildId, uint memberGuildId)
    {
        foreach (var node in this._realmGameNodes.Values)
        {
            await node.AllianceDisbandedAsync(masterGuildId, memberGuildId).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async ValueTask GuildHostilityChangedAsync(
        uint guildIdA,
        IReadOnlyList<uint> allianceGuildIdsA,
        uint guildIdB,
        IReadOnlyList<uint> allianceGuildIdsB,
        bool created)
    {
        foreach (var node in this._realmGameNodes.Values)
        {
            await node.GuildHostilityChangedAsync(guildIdA, allianceGuildIdsA, guildIdB, allianceGuildIdsB, created).ConfigureAwait(false);
        }
    }
}
