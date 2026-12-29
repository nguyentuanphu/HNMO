// <copyright file="IEventSpectatorRelay.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

using System.Threading;

/// <summary>Coordinates shared per-room event spectator rooms across active event instances.</summary>
public interface IEventSpectatorRelay
{
    /// <summary>Gets the number of active rooms.</summary>
    int ActiveRoomCount { get; }

    /// <summary>Gets the total number of viewers across all active rooms.</summary>
    int TotalViewerCount { get; }

    /// <summary>Joins a viewer sink to the room for the specified event instance.</summary>
    /// <param name="roomId">The event instance or room identifier.</param>
    /// <param name="sink">The viewer sink.</param>
    /// <returns>The outcome of the join attempt.</returns>
    SpectatorJoinResult JoinRoom(string roomId, ISpectatorSink sink);

    /// <summary>Removes a viewer sink from the specified room, closing empty rooms.</summary>
    /// <param name="roomId">The event instance or room identifier.</param>
    /// <param name="viewerId">The viewer identifier.</param>
    /// <returns><c>true</c> if the viewer was present and removed.</returns>
    bool LeaveRoom(string roomId, string viewerId);

    /// <summary>Removes a viewer sink from every active room.</summary>
    /// <param name="viewerId">The viewer identifier.</param>
    /// <returns>The number of rooms from which the viewer was removed.</returns>
    int RemoveViewerFromAllRooms(string viewerId);

    /// <summary>Publishes one event frame to the specified room, if active.</summary>
    /// <param name="roomId">The event instance or room identifier.</param>
    /// <param name="eventKind">The event discriminator.</param>
    /// <param name="payload">The serialized event payload.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The number of viewer sinks targeted, or 0 if the room is not active.</returns>
    ValueTask<int> PublishAsync(string roomId, string eventKind, ReadOnlyMemory<byte> payload, CancellationToken cancellationToken = default);

    /// <summary>Closes and removes the specified room, detaching its upstream observer once.</summary>
    /// <param name="roomId">The event instance or room identifier.</param>
    /// <returns><c>true</c> if the room existed and was closed.</returns>
    bool CloseRoom(string roomId);

    /// <summary>Gets a snapshot of the specified room, or <c>null</c> if not active.</summary>
    /// <param name="roomId">The event instance or room identifier.</param>
    /// <returns>The snapshot, or <c>null</c>.</returns>
    SpectatorRoomSnapshot? GetRoomSnapshot(string roomId);

    /// <summary>Gets snapshots of all currently active rooms.</summary>
    /// <returns>The room snapshots.</returns>
    IReadOnlyList<SpectatorRoomSnapshot> GetSnapshots();
}
