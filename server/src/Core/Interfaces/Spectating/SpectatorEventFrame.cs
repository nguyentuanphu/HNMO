// <copyright file="SpectatorEventFrame.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

/// <summary>A single immutable event frame broadcast by a shared spectator room.</summary>
/// <param name="RoomId">The identifier of the event instance or room.</param>
/// <param name="Sequence">The monotonically increasing per-room sequence number.</param>
/// <param name="TimestampUtc">The UTC timestamp when the frame was emitted.</param>
/// <param name="EventKind">A logical discriminator describing the event payload.</param>
/// <param name="Payload">The serialized frame payload.</param>
public sealed record SpectatorEventFrame(string RoomId, long Sequence, DateTimeOffset TimestampUtc, string EventKind, ReadOnlyMemory<byte> Payload);
