// <copyright file="FriendNotifierToGameServer.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.FriendServer;

using HNMO.Interfaces;

/// <summary>
/// Routes <see cref="IFriendNotifier"/> events directly to registered in-process <see cref="IGameServer"/> instances.
/// </summary>
public class FriendNotifierToGameServer : IFriendNotifier
{
    private readonly IDictionary<byte, IGameServer> _realmGameNodes;

    /// <summary>
    /// Initializes a new instance of the <see cref="FriendNotifierToGameServer"/> class.
    /// </summary>
    /// <param name="gameServers">The dictionary of active game servers keyed by server identifier.</param>
    public FriendNotifierToGameServer(IDictionary<byte, IGameServer> gameServers)
    {
        ArgumentNullException.ThrowIfNull(gameServers);
        this._realmGameNodes = gameServers;
    }

    /// <inheritdoc />
    public async ValueTask ForwardLetterAsync(LetterHeader letter)
    {
        foreach (var node in this._realmGameNodes.Values)
        {
            await node.LetterReceivedAsync(letter).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async ValueTask FriendRequestAsync(string requester, string receiver, int serverId)
    {
        if (this.TryResolveTargetNode(serverId, out var node))
        {
            await node.FriendRequestAsync(requester, receiver).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async ValueTask InitializeMessengerAsync(int serverId, MessengerInitializationData initializationData)
    {
        if (this.TryResolveTargetNode(serverId, out var node))
        {
            await node.InitializeMessengerAsync(initializationData).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async ValueTask FriendOnlineStateChangedAsync(int serverId, string player, string friend, int friendServerId)
    {
        if (this.TryResolveTargetNode(serverId, out var node))
        {
            await node.FriendOnlineStateChangedAsync(player, friend, friendServerId).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async ValueTask ChatRoomCreatedAsync(int serverId, ChatServerAuthenticationInfo playerAuthenticationInfo, string friendName)
    {
        if (this.TryResolveTargetNode(serverId, out var node))
        {
            await node.ChatRoomCreatedAsync(playerAuthenticationInfo, friendName).ConfigureAwait(false);
        }
    }

    private bool TryResolveTargetNode(int serverId, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out IGameServer? gameServer)
    {
        if (serverId is >= byte.MinValue and <= byte.MaxValue && this._realmGameNodes.TryGetValue((byte)serverId, out var resolved))
        {
            gameServer = resolved;
            return true;
        }

        gameServer = null;
        return false;
    }
}
