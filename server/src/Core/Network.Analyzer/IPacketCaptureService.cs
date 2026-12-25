// <copyright file="IPacketCaptureService.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Network.Analyzer;

/// <summary>Captures the packets of the connections of all servers.</summary>
public interface IPacketCaptureService
{
    /// <summary>Gets the connections of all servers.</summary>
    /// <returns>The connections, by server, account and character.</returns>
    IReadOnlyList<ICapturedConnectionInfo> GetConnections();

    /// <summary>Starts to capture a connection. Everyone who captures the same one shares the packets.</summary>
    /// <param name="connectionId">The identifier of the connection.</param>
    /// <returns>The packets; <c>null</c> if there is no such connection.</returns>
    ILiveCapturedConnection? StartCapture(Guid connectionId);

    /// <summary>Stops to capture a connection. It goes on until everyone who started has stopped.</summary>
    /// <param name="connectionId">The identifier of the connection.</param>
    void StopCapture(Guid connectionId);

    /// <summary>Gets a value indicating whether a connection is captured.</summary>
    /// <param name="connectionId">The identifier of the connection.</param>
    /// <returns><c>true</c> if it is.</returns>
    bool IsCapturing(Guid connectionId);
}
