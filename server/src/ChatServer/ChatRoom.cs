// <copyright file="ChatRoom.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ChatServer;

using System.Net;
using System.Security.Cryptography;
using System.Threading;
using HNMO.Interfaces;
using Microsoft.Extensions.Logging;

/// <summary>
/// This class represents a Chat Room.
/// </summary>
internal sealed class ChatRoom : IDisposable
{
    private readonly ILogger<ChatRoom> _logger;

    /// <summary>
    /// Pending client registrations bound to this room.
    /// </summary>
    private readonly List<RegisteredClient> _registeredClients;

    /// <summary>
    /// Gets the <see cref="IChatClient"/>s which are currently connected to the ChatRoom.
    /// </summary>
    private readonly List<IChatClient> _connectedClients;

    private readonly Lock _syncRoot = new();

    private int _lastUsedClientIndex = -1;

    private bool _isClosing;

    /// <summary>
    /// Initializes a new instance of the <see cref="ChatRoom" /> class.
    /// </summary>
    /// <param name="roomId">The room identifier.</param>
    /// <param name="logger">The logger.</param>
    public ChatRoom(ushort roomId, ILogger<ChatRoom> logger)
    {
        this._logger = logger;
        this._logger.LogDebug("Creating room {RoomId}", roomId);
        this._connectedClients = new List<IChatClient>(2);
        this._registeredClients = new List<RegisteredClient>(2);
        this.RoomId = roomId;
        this.AuthenticationRequiredUntil = DateTime.Now.AddSeconds(10);
    }

    /// <summary>
    /// Gets the currently connected clients.
    /// </summary>
    public IReadOnlyCollection<IChatClient> ConnectedClients
    {
        get
        {
            lock (this._syncRoot)
            {
                return this._connectedClients.ToArray();
            }
        }
    }

    /// <summary>
    /// Gets the id of the Chat Room.
    /// </summary>
    public ushort RoomId { get; }

    /// <summary>
    /// Gets a datetime indicating until a authentication is required.
    /// </summary>
    public DateTime AuthenticationRequiredUntil { get; private set; }

    /// <summary>
    /// Gets or sets the room closed event handler.
    /// </summary>
    public EventHandler<ChatRoomClosedEventArgs>? RoomClosed { get; set; }

    /// <summary>
    /// Registers a chat client to the chatroom. this is only called
    /// by the game server which will send id to the participants
    /// over the games connection.
    /// </summary>
    /// <param name="authenticationInfo">Authentication information of the participant.</param>
    /// <param name="expectedClientAddress">Optional client IP address to bind the registration to when known.</param>
    public void RegisterClient(ChatServerAuthenticationInfo authenticationInfo, IPAddress? expectedClientAddress = null)
    {
        if (authenticationInfo.RoomId != this.RoomId)
        {
            throw new ArgumentException(
                $"The RoomId of the authentication info ({authenticationInfo.RoomId}) does not match with this RoomId ({this.RoomId}).");
        }

        var normalizedAddress = NormalizeAddress(expectedClientAddress);
        lock (this._syncRoot)
        {
            if (this._isClosing)
            {
                throw new ObjectDisposedException("Chat room is already disposed.");
            }

            var now = DateTime.Now;
            this._registeredClients.RemoveAll(entry => entry.Info.AuthenticationRequiredUntil < now);

            this.AuthenticationRequiredUntil = authenticationInfo.AuthenticationRequiredUntil;
            this._registeredClients.Add(new RegisteredClient(authenticationInfo, normalizedAddress));
        }
    }

    /// <summary>
    /// Checks whether a pending registration in this room currently uses the specified token.
    /// </summary>
    /// <param name="token">The candidate token.</param>
    /// <returns><c>true</c> if already pending; otherwise <c>false</c>.</returns>
    internal bool HasPendingToken(string token)
    {
        lock (this._syncRoot)
        {
            foreach (var entry in this._registeredClients)
            {
                if (TokensEqualConstantTime(entry.Info.AuthenticationToken, token))
                {
                    return true;
                }
            }

            return false;
        }
    }

    /// <summary>
    /// Gets the index of the next client.
    /// </summary>
    /// <returns>The index of the next client.</returns>
    public byte GetNextClientIndex()
    {
        var clientIndex = Interlocked.Increment(ref this._lastUsedClientIndex);
        return (byte)clientIndex;
    }

    /// <summary>
    /// Closes this chat room by disconnecting all clients.
    /// </summary>
    public void Close()
    {
        this.Dispose();
    }

    /// <summary>
    /// Performs application-defined tasks associated with freeing, releasing, or resetting unmanaged resources.
    /// </summary>
    public void Dispose()
    {
        IChatClient[] clientsToDisconnect;
        EventHandler<ChatRoomClosedEventArgs>? closedHandler;
        lock (this._syncRoot)
        {
            if (this._isClosing)
            {
                return;
            }

            this._isClosing = true;
            this._logger.LogDebug("Disposing room {RoomId}...", this.RoomId);
            this._registeredClients.Clear();
            clientsToDisconnect = this._connectedClients.ToArray();
            this._connectedClients.Clear();
            closedHandler = this.RoomClosed;
            this.RoomClosed = null;
        }

        closedHandler?.Invoke(this, new ChatRoomClosedEventArgs(this));
        if (clientsToDisconnect.Length > 0)
        {
            _ = Task.Run(async () =>
            {
                foreach (var connectedClient in clientsToDisconnect)
                {
                    try
                    {
                        await connectedClient.LogOffAsync().ConfigureAwait(false);
                    }
                    catch (Exception ex)
                    {
                        this._logger.LogDebug(ex, "Error disconnecting client during room {RoomId} disposal.", this.RoomId);
                    }
                }
            });
        }

        this._logger.LogDebug("Room {RoomId} disposed.", this.RoomId);
    }

    /// <summary>
    /// The specified client will join the chatroom, if its registered. The Nickname is set to the clients object.
    /// </summary>
    /// <param name="chatClient">The chat client.</param>
    /// <param name="expectedClientIndex">Optional expected client index bound to the token.</param>
    /// <param name="expectedClientAddress">Optional connecting client IP address checked when the registration binds an address.</param>
    /// <returns>True, if the <paramref name="chatClient"/> provides the correct registered id with it's token.</returns>
    internal async ValueTask<bool> TryJoinAsync(IChatClient chatClient, byte? expectedClientIndex = null, IPAddress? expectedClientAddress = null)
    {
        if (chatClient is null)
        {
            throw new ArgumentNullException(nameof(chatClient));
        }

        var providedToken = chatClient.AuthenticationToken;
        if (string.IsNullOrEmpty(providedToken))
        {
            this._logger.LogInformation("Client {ChatClientIndex} tried to join room {RoomId} without an authentication token.", chatClient.Index, this.RoomId);
            return false;
        }

        this._logger.LogDebug("Client {ChatClientIndex} is trying to join room {RoomId}.", chatClient.Index, this.RoomId);

        var normalizedClientAddress = NormalizeAddress(expectedClientAddress);
        IChatClient[]? existingClients = null;
        IChatClient[]? roomClientSnapshot = null;
        ChatServerAuthenticationInfo? expiredInfo = null;
        var notRegistered = false;
        var bindingMismatch = false;
        var alreadyJoined = false;

        lock (this._syncRoot)
        {
            if (this._isClosing)
            {
                throw new ObjectDisposedException("Chat room is already disposed.");
            }

            if (this._connectedClients.Contains(chatClient))
            {
                alreadyJoined = true;
            }
            else
            {
                RegisteredClient? matched = null;
                foreach (var entry in this._registeredClients)
                {
                    if (TokensEqualConstantTime(entry.Info.AuthenticationToken, providedToken))
                    {
                        matched = entry;
                    }
                }

                if (matched is not null)
                {
                    var authenticationInformation = matched.Info;
                    if (authenticationInformation.RoomId != this.RoomId)
                    {
                        bindingMismatch = true;
                    }
                    else if (authenticationInformation.AuthenticationRequiredUntil < DateTime.Now)
                    {
                        this._registeredClients.Remove(matched);
                        expiredInfo = authenticationInformation;
                    }
                    else if ((expectedClientIndex is { } requiredIndex && authenticationInformation.Index != requiredIndex)
                             || (chatClient.Nickname is not null && !string.Equals(chatClient.Nickname, authenticationInformation.ClientName, StringComparison.Ordinal))
                             || (matched.BoundAddress is not null && !Equals(matched.BoundAddress, normalizedClientAddress)))
                    {
                        bindingMismatch = true;
                    }
                    else
                    {
                        this._registeredClients.Remove(matched);
                        chatClient.Nickname = authenticationInformation.ClientName;
                        chatClient.Index = authenticationInformation.Index;
                        existingClients = this._connectedClients.ToArray();
                        this._connectedClients.Add(chatClient);
                        roomClientSnapshot = this._connectedClients.ToArray();
                    }
                }
                else
                {
                    notRegistered = true;
                }
            }
        }

        if (alreadyJoined)
        {
            this._logger.LogInformation("Client {ChatClientIndex} tried to authenticate more than once in room {RoomId}.", chatClient.Index, this.RoomId);
            return false;
        }

        if (expiredInfo is not null)
        {
            this._logger.LogInformation(
                "Client {ChatClientIndex} tried to join room {RoomId}, but the authentication token had expired (valid until {AuthenticationRequiredUntil}).",
                chatClient.Index,
                this.RoomId,
                expiredInfo.AuthenticationRequiredUntil);
            return false;
        }

        if (bindingMismatch)
        {
            this._logger.LogInformation("Client {ChatClientIndex} failed authentication binding check for room {RoomId}.", chatClient.Index, this.RoomId);
            return false;
        }

        if (notRegistered)
        {
            this._logger.LogInformation("Client {ChatClientIndex} tried to join room {RoomId}, but was not registered.", chatClient.Index, this.RoomId);
            return false;
        }

        await this.SendChatRoomClientUpdateAsync(existingClients!, chatClient, ChatRoomClientUpdateType.Joined).ConfigureAwait(false);
        await chatClient.SendChatRoomClientListAsync(roomClientSnapshot!).ConfigureAwait(false);
        return true;
    }

    /// <summary>
    /// The specified client will leave the chatroom.
    /// If the chatroom is empty then, it will be removed from the manager.
    /// </summary>
    /// <param name="chatClient">The chat client.</param>
    internal async ValueTask LeaveAsync(IChatClient chatClient)
    {
        IChatClient[] recipients;
        bool roomIsEmpty;
        lock (this._syncRoot)
        {
            if (this._isClosing)
            {
                return;
            }

            this._logger.LogDebug($"Chat client ({chatClient}) is leaving.");
            this._connectedClients.Remove(chatClient);
            recipients = this._connectedClients.ToArray();
            roomIsEmpty = recipients.Length < 1;
        }

        if (!roomIsEmpty)
        {
            await this.SendChatRoomClientUpdateAsync(recipients, chatClient, ChatRoomClientUpdateType.Left).ConfigureAwait(false);
        }
        else
        {
            this.Close();
        }
    }

    /// <summary>
    /// Sends a Message to all chat clients.
    /// </summary>
    /// <param name="senderId">The sender identifier.</param>
    /// <param name="message">The message.</param>
    internal async ValueTask SendMessageAsync(byte senderId, string message)
    {
        IChatClient[] recipients;
        lock (this._syncRoot)
        {
            if (this._isClosing)
            {
                return;
            }

            recipients = this._connectedClients.ToArray();
        }

        foreach (var connectedClient in recipients)
        {
            try
            {
                await connectedClient.SendMessageAsync(senderId, message).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                this._logger.LogDebug(ex, "Error sending chat message to client {Client}.", connectedClient);
            }
        }
    }

    private async ValueTask SendChatRoomClientUpdateAsync(IChatClient[] recipients, IChatClient updatedClient, ChatRoomClientUpdateType updateType)
    {
        foreach (var client in recipients)
        {
            try
            {
                await client.SendChatRoomClientUpdateAsync(updatedClient.Index, updatedClient.Nickname ?? string.Empty, updateType).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                this._logger.LogDebug(ex, "Error sending chat room update to client {Client}.", client);
            }
        }
    }

    private static IPAddress? NormalizeAddress(IPAddress? address)
        => address is { IsIPv4MappedToIPv6: true } ? address.MapToIPv4() : address;

    private static bool TokensEqualConstantTime(string expected, string provided)
    {
        const int FixedBufferSize = 64;
        var expectedByteCount = Encoding.UTF8.GetByteCount(expected);
        var providedByteCount = Encoding.UTF8.GetByteCount(provided);
        if (expectedByteCount == 0 || providedByteCount == 0)
        {
            return false;
        }

        if (expectedByteCount > FixedBufferSize || providedByteCount > FixedBufferSize)
        {
            var maxLength = Math.Max(expectedByteCount, providedByteCount);
            var expectedFallback = new byte[maxLength];
            var providedFallback = new byte[maxLength];
            Encoding.UTF8.GetBytes(expected, expectedFallback);
            Encoding.UTF8.GetBytes(provided, providedFallback);
            return CryptographicOperations.FixedTimeEquals(expectedFallback, providedFallback) & (expectedByteCount == providedByteCount);
        }

        Span<byte> expectedBuf = stackalloc byte[FixedBufferSize];
        Span<byte> providedBuf = stackalloc byte[FixedBufferSize];
        expectedBuf.Clear();
        providedBuf.Clear();
        Encoding.UTF8.GetBytes(expected, expectedBuf);
        Encoding.UTF8.GetBytes(provided, providedBuf);
        return CryptographicOperations.FixedTimeEquals(expectedBuf, providedBuf) & (expectedByteCount == providedByteCount);
    }

    private sealed record RegisteredClient(ChatServerAuthenticationInfo Info, IPAddress? BoundAddress);
}