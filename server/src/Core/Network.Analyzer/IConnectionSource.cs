// <copyright file="IConnectionSource.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Network.Analyzer;

/// <summary>A server which has connections.</summary>
public interface IConnectionSource
{
    /// <summary>Gets the connections.</summary>
    /// <returns>The connections.</returns>
    IEnumerable<ICapturedConnectionInfo> GetConnections();

    /// <summary>Starts to give the packets of a connection.</summary>
    /// <param name="connectionId">The identifier of the connection.</param>
    /// <param name="sink">Gets the packets.</param>
    /// <returns><c>false</c> if the server doesn't have the connection.</returns>
    bool AttachCaptureSink(Guid connectionId, IPacketCaptureSink sink);

    /// <summary>Stops to give the packets of a connection.</summary>
    /// <param name="connectionId">The identifier of the connection.</param>
    /// <param name="sink">Got the packets.</param>
    void DetachCaptureSink(Guid connectionId, IPacketCaptureSink sink);
}
