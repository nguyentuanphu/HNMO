// <copyright file="HostedChatChannel.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ChatServer;

using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using HNMO.Interfaces;
using Microsoft.Extensions.Logging;
using Nito.AsyncEx.Synchronous;

/// <summary>
/// Manages one active ephemeral chat room, enforcing constant-time single-use ticket consumption and roster fan-out.
/// </summary>
internal sealed class HostedChatChannel : IDisposable
{
    public const int MaxDecimalTokenBytes = 10;

    private readonly ILogger _logger;
    private readonly Func<DateTime> _localClock;
    private readonly Lock _roomLock = new();
    private readonly List<ChatServerAuthenticationInfo> _pendingTickets = [];
    private readonly List<IChatClient> _connectedPeers = [];

    private Action<ushort>? _onChannelClosed;
    private int _participantIndexCursor = -1;
    private bool _closing;

    public HostedChatChannel(
        ushort roomId,
        ILogger logger,
        Action<ushort>? onChannelClosed = null,
        Func<DateTime>? localClock = null)
    {
        ArgumentNullException.ThrowIfNull(logger);
        this.RoomId = roomId;
        this._logger = logger;
        this._onChannelClosed = onChannelClosed;
        this._localClock = localClock ?? (static () => DateTime.Now);
        this.AuthenticationRequiredUntil = this._localClock().AddSeconds(10);
    }

    public ushort RoomId { get; }

    public DateTime AuthenticationRequiredUntil { get; private set; }

    public int ConnectedCount
    {
        get
        {
            lock (this._roomLock)
            {
                return this._connectedPeers.Count;
            }
        }
    }

    public int PendingTicketCount
    {
        get
        {
            lock (this._roomLock)
            {
                return this._pendingTickets.Count;
            }
        }
    }

    public IReadOnlyList<IChatClient> SnapshotConnectedPeers()
    {
        lock (this._roomLock)
        {
            return [.. this._connectedPeers];
        }
    }

    public byte AllocateNextClientIndex()
    {
        return unchecked((byte)Interlocked.Increment(ref this._participantIndexCursor));
    }

    public void RegisterTicket(ChatServerAuthenticationInfo ticket)
    {
        ArgumentNullException.ThrowIfNull(ticket);
        if (ticket.RoomId != this.RoomId)
        {
            throw new ArgumentException($"Authentication ticket targets room {ticket.RoomId}, expected {this.RoomId}.", nameof(ticket));
        }

        lock (this._roomLock)
        {
            ObjectDisposedException.ThrowIf(this._closing, this);
            this.AuthenticationRequiredUntil = ticket.AuthenticationRequiredUntil;
            this._pendingTickets.Add(ticket);
        }
    }

    public async ValueTask<bool> TryJoinAsync(IChatClient participant, string candidateToken)
    {
        ArgumentNullException.ThrowIfNull(participant);

        if (string.IsNullOrEmpty(candidateToken)
            || !uint.TryParse(candidateToken, NumberStyles.None, CultureInfo.InvariantCulture, out _))
        {
            this._logger.LogDebug("Rejected chat room {RoomId} join attempt due to invalid token format.", this.RoomId);
            return false;
        }

        var candidateByteCount = Encoding.UTF8.GetByteCount(candidateToken);
        if (candidateByteCount is <= 0 or > MaxDecimalTokenBytes)
        {
            this._logger.LogDebug("Rejected chat room {RoomId} join attempt due to out-of-bounds token length.", this.RoomId);
            return false;
        }

        IChatClient[] priorParticipants;
        IChatClient[] updatedRoster;
        byte assignedIndex;
        string assignedNickname;

        lock (this._roomLock)
        {
            ObjectDisposedException.ThrowIf(this._closing, this);

            if (this._connectedPeers.Contains(participant))
            {
                this._logger.LogWarning("Rejected duplicate join on already-joined participant in room {RoomId}.", this.RoomId);
                return false;
            }

            Span<byte> candidateBytes = stackalloc byte[MaxDecimalTokenBytes];
            candidateBytes.Clear();
            Encoding.UTF8.GetBytes(candidateToken, candidateBytes);

            Span<byte> ticketBytes = stackalloc byte[MaxDecimalTokenBytes];
            var matchedPosition = -1;

            // Scan every pending registration without early exit on byte mismatch.
            for (var i = 0; i < this._pendingTickets.Count; i++)
            {
                ticketBytes.Clear();
                var registeredToken = this._pendingTickets[i].AuthenticationToken;
                var registeredByteCount = -1;
                if (!string.IsNullOrEmpty(registeredToken))
                {
                    var byteLen = Encoding.UTF8.GetByteCount(registeredToken);
                    if (byteLen <= MaxDecimalTokenBytes)
                    {
                        registeredByteCount = Encoding.UTF8.GetBytes(registeredToken, ticketBytes);
                    }
                }

                var fixedEqual = CryptographicOperations.FixedTimeEquals(candidateBytes, ticketBytes);
                var sameLength = registeredByteCount == candidateByteCount;
                if (fixedEqual & sameLength & (matchedPosition < 0))
                {
                    matchedPosition = i;
                }
            }

            if (matchedPosition < 0)
            {
                this._logger.LogDebug("Rejected chat room {RoomId} join attempt: no matching pending registration.", this.RoomId);
                return false;
            }

            var matchedTicket = this._pendingTickets[matchedPosition];
            if (matchedTicket.AuthenticationRequiredUntil < this._localClock())
            {
                this._pendingTickets.RemoveAt(matchedPosition);
                this._logger.LogDebug(
                    "Rejected expired registration for participant index {ClientIndex} in room {RoomId}.",
                    matchedTicket.Index,
                    this.RoomId);
                return false;
            }

            if (participant.Index != 0 && participant.Index != matchedTicket.Index)
            {
                this._logger.LogWarning(
                    "Rejected join in room {RoomId} because pre-assigned index {ProvidedIndex} did not match registered index {RegisteredIndex}.",
                    this.RoomId,
                    participant.Index,
                    matchedTicket.Index);
                return false;
            }

            // Atomically consume single-use registration inside the room lock.
            this._pendingTickets.RemoveAt(matchedPosition);

            assignedIndex = matchedTicket.Index;
            assignedNickname = matchedTicket.ClientName;
            participant.Index = assignedIndex;
            participant.Nickname = assignedNickname;

            priorParticipants = [.. this._connectedPeers];
            this._connectedPeers.Add(participant);
            updatedRoster = [.. this._connectedPeers];
        }

        foreach (var existing in priorParticipants)
        {
            await existing.SendChatRoomClientUpdateAsync(
                assignedIndex,
                assignedNickname,
                ChatRoomClientUpdateType.Joined).ConfigureAwait(false);
        }

        await participant.SendChatRoomClientListAsync(updatedRoster).ConfigureAwait(false);
        return true;
    }

    public async ValueTask BroadcastMessageAsync(byte senderIndex, string message)
    {
        IChatClient[] recipients;
        lock (this._roomLock)
        {
            if (this._closing || this._connectedPeers.Count == 0)
            {
                return;
            }

            recipients = [.. this._connectedPeers];
        }

        foreach (var peer in recipients)
        {
            await peer.SendMessageAsync(senderIndex, message).ConfigureAwait(false);
        }
    }

    public async ValueTask RemoveParticipantAsync(IChatClient participant)
    {
        ArgumentNullException.ThrowIfNull(participant);

        IChatClient[]? remainingPeers = null;
        var shouldCloseRoom = false;

        lock (this._roomLock)
        {
            if (this._closing || !this._connectedPeers.Remove(participant))
            {
                return;
            }

            if (this._connectedPeers.Count == 0)
            {
                shouldCloseRoom = true;
            }
            else
            {
                remainingPeers = [.. this._connectedPeers];
            }
        }

        if (shouldCloseRoom)
        {
            await this.CloseAsync().ConfigureAwait(false);
            return;
        }

        if (remainingPeers is not null)
        {
            var departedName = participant.Nickname ?? string.Empty;
            foreach (var peer in remainingPeers)
            {
                await peer.SendChatRoomClientUpdateAsync(
                    participant.Index,
                    departedName,
                    ChatRoomClientUpdateType.Left).ConfigureAwait(false);
            }
        }
    }

    public bool ShouldSweepAsUnderpopulated(DateTime currentLocalTime)
    {
        lock (this._roomLock)
        {
            return !this._closing
                   && this.AuthenticationRequiredUntil < currentLocalTime
                   && this._connectedPeers.Count < 2;
        }
    }

    public async ValueTask CloseAsync()
    {
        IChatClient[] evictedPeers;
        Action<ushort>? closeCallback;

        lock (this._roomLock)
        {
            if (this._closing)
            {
                return;
            }

            this._closing = true;
            this._pendingTickets.Clear();
            evictedPeers = [.. this._connectedPeers];
            this._connectedPeers.Clear();
            closeCallback = this._onChannelClosed;
            this._onChannelClosed = null;
        }

        closeCallback?.Invoke(this.RoomId);

        foreach (var peer in evictedPeers)
        {
            try
            {
                await peer.LogOffAsync().ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                this._logger.LogDebug(ex, "Ignored participant logoff failure while closing room {RoomId}.", this.RoomId);
            }
        }
    }

    public void Dispose()
    {
        this.CloseAsync().AsTask().WaitAndUnwrapException();
    }
}
