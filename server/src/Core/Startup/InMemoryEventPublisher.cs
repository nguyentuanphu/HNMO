// <copyright file="InMemoryEventPublisher.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Startup;

using HNMO.GameServer;
using HNMO.Interfaces;
using Microsoft.Extensions.Logging;

/// <summary>Brings events to the other servers of this program.</summary>
/// <param name="gameServers">The game servers by their number.</param>
/// <param name="friendServer">The friend server.</param>
/// <param name="guildServer">The guild server.</param>
/// <param name="listeners">Who wants to know the events of the game.</param>
/// <param name="logger">The logger.</param>
public sealed class InMemoryEventPublisher(
    IDictionary<int, IGameServer> gameServers,
    IFriendServer friendServer,
    IGuildServer guildServer,
    IEnumerable<IGameEventListener> listeners,
    ILogger<InMemoryEventPublisher> logger)
    : IEventPublisher
{
    private readonly IGameEventListener[] _listeners = [.. listeners];

    /// <inheritdoc />
    public async ValueTask PlayerEnteredGameAsync(byte serverId, Guid characterId, string characterName)
    {
        await this.RunLoggedAsync(() => friendServer.PlayerEnteredGameAsync(serverId, characterId, characterName)).ConfigureAwait(false);
        await this.RunLoggedAsync(() => guildServer.PlayerEnteredGameAsync(characterId, characterName, serverId)).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async ValueTask PlayerLeftGameAsync(byte serverId, Guid characterId, string characterName, uint guildId = 0)
    {
        await this.RunLoggedAsync(() => friendServer.PlayerLeftGameAsync(characterId, characterName)).ConfigureAwait(false);
        if (guildId != 0)
        {
            await this.RunLoggedAsync(() => guildServer.GuildMemberLeftGameAsync(guildId, characterId, serverId)).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public ValueTask GuildMessageAsync(uint guildId, string sender, string message) => this.TellServersAsync(x => x.GuildChatMessageAsync(guildId, sender, message));

    /// <inheritdoc />
    public ValueTask AllianceMessageAsync(uint guildId, string sender, string message) => this.TellServersAsync(x => x.AllianceChatMessageAsync(guildId, sender, message));

    /// <inheritdoc />
    public ValueTask WorldChatMessageAsync(string sender, string message) => this.TellServersAsync(x => x.WorldChatMessageAsync(sender, message));

    /// <inheritdoc />
    public ValueTask PlayerAlreadyLoggedInAsync(byte serverId, string loginName) => this.TellServersAsync(x => x.PlayerAlreadyLoggedInAsync(serverId, loginName));

    /// <inheritdoc />
    public async ValueTask GameEventAsync(GameEvent gameEvent)
    {
        foreach (var listener in this._listeners)
        {
            await this.RunLoggedAsync(() => listener.OnGameEventAsync(gameEvent)).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async ValueTask<bool> StopOfflineSessionAsync(byte serverId, string loginName)
    {
        foreach (var server in this.GetServers().OfType<IOfflineSessionHost>())
        {
            var isStopped = false;
            await this.RunLoggedAsync(async () => isStopped = await server.StopOfflineSessionAsync(loginName).ConfigureAwait(false)).ConfigureAwait(false);
            if (isStopped)
            {
                return true;
            }
        }

        return false;
    }

    private IGameServer[] GetServers() => [.. gameServers.ToArray().OrderBy(x => x.Key).Select(x => x.Value)];

    private async ValueTask TellServersAsync(Func<IGameServer, ValueTask> action)
    {
        foreach (var server in this.GetServers())
        {
            await this.RunLoggedAsync(() => action(server)).ConfigureAwait(false);
        }
    }

    private async ValueTask RunLoggedAsync(Func<ValueTask> action)
    {
        try
        {
            await action().ConfigureAwait(false);
        }
#pragma warning disable CA1031 // The others have to know it, too.
        catch (Exception exception)
#pragma warning restore CA1031
        {
            logger.LogError(exception, "An event couldn't be handled.");
        }
    }
}
