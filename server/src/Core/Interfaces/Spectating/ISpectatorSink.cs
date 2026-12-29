// <copyright file="ISpectatorSink.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

using System.Threading;

/// <summary>Receives broadcast frames from a shared event spectator room.</summary>
public interface ISpectatorSink
{
    /// <summary>Gets the unique identifier of the spectator viewer.</summary>
    string ViewerId { get; }

    /// <summary>Delivers a spectator event frame to this viewer.</summary>
    /// <param name="frame">The frame to deliver.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The delivery task.</returns>
    ValueTask DeliverAsync(SpectatorEventFrame frame, CancellationToken cancellationToken);
}
