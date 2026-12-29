// <copyright file="SpectatorRoomSnapshot.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

/// <summary>Point-in-time state and counters for a shared event spectator room.</summary>
/// <param name="RoomId">The identifier of the event instance or room.</param>
/// <param name="ViewerCount">The current number of attached viewer sinks.</param>
/// <param name="MaxViewers">The maximum number of viewers permitted in the room.</param>
/// <param name="IsUpstreamAttached">Whether the single shared upstream observer is currently attached.</param>
/// <param name="LastSequence">The sequence number of the most recently published frame, or 0 if none.</param>
/// <param name="PublishedFrames">The total number of frames published to the room.</param>
/// <param name="DroppedOrFailedDeliveries">The total number of failed viewer sink deliveries.</param>
/// <param name="IsClosed">Whether the room has been closed.</param>
public sealed record SpectatorRoomSnapshot(
    string RoomId,
    int ViewerCount,
    int MaxViewers,
    bool IsUpstreamAttached,
    long LastSequence,
    long PublishedFrames,
    long DroppedOrFailedDeliveries,
    bool IsClosed);
