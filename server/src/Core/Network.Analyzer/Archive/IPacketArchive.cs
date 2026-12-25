// <copyright file="IPacketArchive.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Network.Analyzer.Archive;

using System.Net;

/// <summary>Keeps the packets of players in files.</summary>
public interface IPacketArchive
{
    /// <summary>Gets a value indicating whether new sessions are written.</summary>
    bool IsEnabled { get; }

    /// <summary>Starts to write the packets of a player.</summary>
    /// <param name="accountName">The name of the account.</param>
    /// <param name="serverId">The identifier of the server.</param>
    /// <param name="remoteEndPoint">The address of the client.</param>
    /// <returns>Writes the packets; <c>null</c> if the archive is off, or if the files can't be made.</returns>
    ArchivedSessionWriter? BeginSession(string accountName, int serverId, EndPoint? remoteEndPoint);

    /// <summary>
    /// Ends the sessions which an earlier run of a server left open, because it crashed. A server calls it when it starts.
    /// Sessions of other servers aren't touched.
    /// </summary>
    /// <param name="serverId">The identifier of the server.</param>
    void EndInterruptedSessions(int serverId);

    /// <summary>Gets the sessions.</summary>
    /// <param name="accountFilter">Only those of accounts with this in their name.</param>
    /// <returns>The sessions, the newest first.</returns>
    IReadOnlyList<ArchivedSessionInfo> GetSessions(string? accountFilter = null);

    /// <summary>Gets a session.</summary>
    /// <param name="sessionId">The identifier.</param>
    /// <returns>The session; <c>null</c> if there is none in the archive.</returns>
    ArchivedSessionInfo? GetSession(string sessionId);

    /// <summary>Deletes sessions which are too old, and then the oldest until the rest isn't too big.</summary>
    void RunHousekeeping();
}
