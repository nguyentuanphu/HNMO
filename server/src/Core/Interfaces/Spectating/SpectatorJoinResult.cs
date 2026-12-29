// <copyright file="SpectatorJoinResult.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

/// <summary>Outcome of attempting to attach a viewer sink to an event spectator room.</summary>
public enum SpectatorJoinResult
{
    /// <summary>The viewer joined the room.</summary>
    Joined = 0,

    /// <summary>A viewer with the same identifier is already present in the room.</summary>
    AlreadyJoined = 1,

    /// <summary>The room has reached its maximum viewer limit.</summary>
    RoomFull = 2,

    /// <summary>The room has been closed and no longer accepts viewers.</summary>
    RoomClosed = 3,

    /// <summary>The room or relay has already been disposed.</summary>
    Disposed = 4,
}
