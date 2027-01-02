// <copyright file="FriendServer.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.FriendServer;

using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Threading;
using HNMO.Interfaces;
using HNMO.Persistence;
using Microsoft.Extensions.Logging;

/// <summary>
/// Coordinates persistent friend relationships, presence subscriptions, letter notifications, and messenger chat invitations for one realm.
/// </summary>
public class FriendServer : IFriendServer
{
    private readonly IFriendNotifier _notifier;
    private readonly IChatServer _chatCoordinator;
    private readonly IPersistenceContextProvider _persistenceProvider;
    private readonly ILogger<FriendServer> _logger;
    private readonly SemaphoreSlim _mutationGate = new(1, 1);
    private readonly ConcurrentDictionary<string, OnlineFriend> _onlineRoster = new(StringComparer.Ordinal);

    /// <summary>
    /// Initializes a new instance of the <see cref="FriendServer"/> class.
    /// </summary>
    /// <param name="friendNotifier">The game-server notification sink.</param>
    /// <param name="chatServer">The realm chat server.</param>
    /// <param name="persistenceContextProvider">The persistence context factory.</param>
    /// <param name="logger">The logger instance.</param>
    public FriendServer(
        IFriendNotifier friendNotifier,
        IChatServer chatServer,
        IPersistenceContextProvider persistenceContextProvider,
        ILogger<FriendServer> logger)
    {
        ArgumentNullException.ThrowIfNull(friendNotifier);
        ArgumentNullException.ThrowIfNull(chatServer);
        ArgumentNullException.ThrowIfNull(persistenceContextProvider);
        ArgumentNullException.ThrowIfNull(logger);

        this._notifier = friendNotifier;
        this._chatCoordinator = chatServer;
        this._persistenceProvider = persistenceContextProvider;
        this._logger = logger;
    }

    /// <summary>
    /// Gets the special server identifier representing an offline player.
    /// </summary>
    public static int OfflineServerId => (int)SpecialServerId.Offline;

    /// <summary>
    /// Gets the special server identifier representing an invisible player.
    /// </summary>
    public static int InvisibleServerId => (int)SpecialServerId.Invisible;

    /// <summary>
    /// Gets the case-sensitive directory of currently online characters (exposed internally for deterministic presence tests).
    /// </summary>
    internal ConcurrentDictionary<string, OnlineFriend> OnlineFriends => this._onlineRoster;

    /// <inheritdoc />
    public ValueTask ForwardLetterAsync(LetterHeader letter)
    {
        ArgumentNullException.ThrowIfNull(letter);
        return this._notifier.ForwardLetterAsync(letter);
    }

    /// <inheritdoc />
    public async ValueTask<bool> FriendRequestAsync(string playerName, string friendName)
    {
        if (string.IsNullOrWhiteSpace(playerName)
            || string.IsNullOrWhiteSpace(friendName)
            || string.Equals(playerName, friendName, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var savedOk = true;
        bool createdFreshRow;
        await this._mutationGate.WaitAsync().ConfigureAwait(false);
        try
        {
            using var store = this._persistenceProvider.CreateNewFriendServerContext();
            var relation = await store.GetFriendByNamesAsync(playerName, friendName).ConfigureAwait(false);
            createdFreshRow = relation is null;
            if (createdFreshRow)
            {
                relation = await store.CreateNewFriendAsync(playerName, friendName).ConfigureAwait(false);
                relation.Accepted = false;
                relation.RequestOpen = true;
                savedOk = await store.SaveChangesAsync().ConfigureAwait(false);
            }
        }
        finally
        {
            this._mutationGate.Release();
        }

        if (savedOk && this._onlineRoster.TryGetValue(friendName, out var onlineTarget))
        {
            await this._notifier.FriendRequestAsync(playerName, friendName, onlineTarget.ServerId).ConfigureAwait(false);
        }

        return createdFreshRow && savedOk;
    }

    /// <inheritdoc />
    public async ValueTask FriendResponseAsync(string characterName, string friendName, bool accepted)
    {
        bool saved;
        await this._mutationGate.WaitAsync().ConfigureAwait(false);
        try
        {
            using var store = this._persistenceProvider.CreateNewFriendServerContext();
            var requesterRecord = await store.GetFriendByNamesAsync(friendName, characterName).ConfigureAwait(false);
            if (requesterRecord is null)
            {
                return;
            }

            requesterRecord.RequestOpen = false;
            requesterRecord.Accepted = accepted;

            if (accepted)
            {
                var responderRecord = await store.GetFriendByNamesAsync(characterName, friendName).ConfigureAwait(false)
                    ?? await store.CreateNewFriendAsync(characterName, friendName).ConfigureAwait(false);
                responderRecord.RequestOpen = false;
                responderRecord.Accepted = true;
            }

            saved = await store.SaveChangesAsync().ConfigureAwait(false);
        }
        finally
        {
            this._mutationGate.Release();
        }

        if (saved
            && accepted
            && this._onlineRoster.TryGetValue(characterName, out var responderPresence)
            && this._onlineRoster.TryGetValue(friendName, out var requesterPresence))
        {
            BindSymmetricalSubscriptions(responderPresence, requesterPresence);
            responderPresence.OnNext(requesterPresence);
            requesterPresence.OnNext(responderPresence);
        }
    }

    /// <inheritdoc />
    public async ValueTask<bool> DeleteFriendAsync(string name, string friendName)
    {
        await this._mutationGate.WaitAsync().ConfigureAwait(false);
        try
        {
            using var store = this._persistenceProvider.CreateNewFriendServerContext();
            await store.DeleteAsync(name, friendName).ConfigureAwait(false);
            await store.DeleteAsync(friendName, name).ConfigureAwait(false);
            if (!await store.SaveChangesAsync().ConfigureAwait(false))
            {
                return false;
            }

            if (this._onlineRoster.TryGetValue(name, out var firstOnline)
                && this._onlineRoster.TryGetValue(friendName, out var secondOnline))
            {
                firstOnline.RemoveSubscriber(secondOnline);
                secondOnline.RemoveSubscriber(firstOnline);
            }

            return true;
        }
        catch (Exception ex)
        {
            this._logger.LogError(ex, "Failed to delete friendship between {CharacterName} and {FriendName}.", name, friendName);
            return false;
        }
        finally
        {
            this._mutationGate.Release();
        }
    }

    /// <inheritdoc />
    public async ValueTask<bool> IsFriendAsync(string characterName, string friendName)
    {
        if (this._onlineRoster.TryGetValue(characterName, out var firstOnline)
            && this._onlineRoster.TryGetValue(friendName, out var secondOnline))
        {
            return firstOnline.HasSubscriber(secondOnline);
        }

        using var store = this._persistenceProvider.CreateNewFriendServerContext();
        var record = await store.GetFriendByNamesAsync(characterName, friendName).ConfigureAwait(false);
        return record?.Accepted == true;
    }

    /// <inheritdoc />
    public ValueTask<byte?> GetOnlineServerIdAsync(string characterName)
    {
        if (this._onlineRoster.TryGetValue(characterName, out var onlineEntry) && !onlineEntry.IsInvisibleOrOffline)
        {
            return ValueTask.FromResult<byte?>((byte)onlineEntry.ServerId);
        }

        return ValueTask.FromResult<byte?>(null);
    }

    /// <inheritdoc />
    public async ValueTask PlayerEnteredGameAsync(byte serverId, Guid characterId, string characterName)
    {
        await this.SendMessengerBootstrapSafeAsync(serverId, characterId, characterName).ConfigureAwait(false);
        await this.BringCharacterOnlineSafeAsync(serverId, characterId, characterName).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public ValueTask PlayerLeftGameAsync(Guid characterId, string characterName)
    {
        _ = characterId;
        if (this._onlineRoster.TryRemove(characterName, out var departing))
        {
            departing.ChangeServer(OfflineServerId);
            departing.OnCompleted();
        }

        return ValueTask.CompletedTask;
    }

    /// <inheritdoc />
    public ValueTask SetPlayerVisibilityStateAsync(byte serverId, Guid characterId, string characterName, bool isVisible)
    {
        _ = characterId;
        if (this._onlineRoster.TryGetValue(characterName, out var tracked))
        {
            tracked.ChangeServer(isVisible ? serverId : OfflineServerId);
        }

        return ValueTask.CompletedTask;
    }

    /// <inheritdoc />
    public async ValueTask CreateChatRoomAsync(string playerName, string friendName)
    {
        if (!this._onlineRoster.TryGetValue(playerName, out var creator)
            || !this._onlineRoster.TryGetValue(friendName, out var peer)
            || !peer.HasSubscriber(creator))
        {
            return;
        }

        var roomId = await this._chatCoordinator.CreateChatRoomAsync().ConfigureAwait(false);
        var creatorTicket = await this._chatCoordinator.RegisterClientAsync(roomId, playerName).ConfigureAwait(false);
        if (creatorTicket is not null)
        {
            await this._notifier.ChatRoomCreatedAsync(creator.ServerId, creatorTicket, friendName).ConfigureAwait(false);
        }

        var peerTicket = await this._chatCoordinator.RegisterClientAsync(roomId, friendName).ConfigureAwait(false);
        if (peerTicket is not null)
        {
            await this._notifier.ChatRoomCreatedAsync(peer.ServerId, peerTicket, playerName).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async ValueTask<bool> InviteFriendToChatRoomAsync(string selectedCharacterName, string friendName, ushort roomNumber)
    {
        if (!this._onlineRoster.TryGetValue(selectedCharacterName, out var hostPlayer)
            || !this._onlineRoster.TryGetValue(friendName, out var invitedFriend)
            || !invitedFriend.HasSubscriber(hostPlayer)
            || invitedFriend.IsInvisibleOrOffline)
        {
            return false;
        }

        var ticket = await this._chatCoordinator.RegisterClientAsync(roomNumber, friendName).ConfigureAwait(false);
        if (ticket is null)
        {
            return false;
        }

        await this._notifier.ChatRoomCreatedAsync(invitedFriend.ServerId, ticket, selectedCharacterName).ConfigureAwait(false);
        return true;
    }

    internal static void BindSymmetricalSubscriptions(OnlineFriend alpha, OnlineFriend beta)
    {
        alpha.AddSubscription(beta.Subscribe(alpha));
        beta.AddSubscription(alpha.Subscribe(beta));
    }

    private async ValueTask SendMessengerBootstrapSafeAsync(byte serverId, Guid characterId, string characterName)
    {
        try
        {
            IImmutableList<string> friendNames;
            IImmutableList<string> openRequesters;
            using (var store = this._persistenceProvider.CreateNewFriendServerContext())
            {
                friendNames = (await store.GetFriendNamesAsync(characterId).ConfigureAwait(false)).ToImmutableList();
                openRequesters = (await store.GetOpenFriendRequesterNamesAsync(characterId).ConfigureAwait(false)).ToImmutableList();
            }

            var initPayload = new MessengerInitializationData(characterName, friendNames, openRequesters);
            await this._notifier.InitializeMessengerAsync(serverId, initPayload).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            this._logger.LogError(ex, "Failed to initialize messenger state for character {CharacterName}.", characterName);
        }
    }

    private async ValueTask BringCharacterOnlineSafeAsync(byte serverId, Guid characterId, string characterName)
    {
        try
        {
            var candidate = new OnlineFriend(this._notifier, characterName, serverId);
            if (!this._onlineRoster.TryAdd(characterName, candidate))
            {
                candidate.Dispose();
                if (this._onlineRoster.TryGetValue(characterName, out var existing))
                {
                    existing.ChangeServer(serverId);
                }

                return;
            }

            IEnumerable<FriendViewItem> persistedFriends;
            using (var store = this._persistenceProvider.CreateNewFriendServerContext())
            {
                persistedFriends = await store.GetFriendsAsync(characterId).ConfigureAwait(false);
            }

            foreach (var relation in persistedFriends)
            {
                if (!relation.Accepted || relation.RequestOpen)
                {
                    continue;
                }

                if (this._onlineRoster.TryGetValue(relation.FriendName, out var activePeer))
                {
                    BindSymmetricalSubscriptions(candidate, activePeer);
                    activePeer.OnNext(candidate);
                    candidate.OnNext(activePeer);
                }
            }

            candidate.ChangeServer(serverId);
        }
        catch (Exception ex)
        {
            this._logger.LogError(ex, "Failed to update online presence for character {CharacterName}.", characterName);
        }
    }
}
