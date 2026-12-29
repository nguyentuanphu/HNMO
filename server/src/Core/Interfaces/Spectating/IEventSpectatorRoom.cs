// <copyright file="IEventSpectatorRoom.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

using System.Threading;

/// <summary>
/// Manages fan-out for one active event instance using a single shared upstream observer
/// attached while at least one viewer is present.
/// </summary>
public interface IEventSpectatorRoom
{
    /// <summary>Gets the identifier of the event instance or room.</summary>
    string RoomId { get; }

    /// <summary>Gets the current number of attached viewer sinks.</summary>
    int ViewerCount { get; }

    /// <summary>Gets the maximum number of viewers permitted in this room.</summary>
    int MaxViewers { get; }

    /// <summary>Gets a value indicating whether the shared upstream observer is attached.</summary>
    bool IsUpstreamAttached { get; }

    /// <summary>Attempts to attach a viewer sink to this room.</summary>
    /// <param name="sink">The viewer sink.</param>
    /// <returns>The outcome of the join attempt.</returns>
    SpectatorJoinResult TryJoin(ISpectatorSink sink);

    /// <summary>Detaches a viewer sink from this room.</summary>
    /// <param name="viewerId">The identifier of the viewer to detach.</param>
    /// <returns><c>true</c> if the viewer was present and removed.</returns>
    bool Leave(string viewerId);

    /// <summary>Publishes one event frame to all currently attached viewers.</summary>
    /// <param name="eventKind">The event discriminator.</param>
    /// <param name="payload">The serialized event payload.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The number of viewer sinks targeted.</returns>
    ValueTask<int> PublishAsync(string eventKind, ReadOnlyMemory<byte> payload, CancellationToken cancellationToken = default);

    /// <summary>Gets a point-in-time snapshot of the room state and counters.</summary>
    /// <returns>The snapshot.</returns>
    SpectatorRoomSnapshot GetSnapshot();
}
