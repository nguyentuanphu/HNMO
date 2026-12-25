// <copyright file="ArchivedSessionMetadata.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Network.Analyzer.Archive;

/// <summary>What is written about a session in its <c>session.json</c>.</summary>
public class ArchivedSessionMetadata
{
    /// <summary>Gets or sets the identifier, which is the folder in the archive.</summary>
    public string SessionId { get; set; } = string.Empty;

    /// <summary>Gets or sets the name of the account.</summary>
    public string AccountName { get; set; } = string.Empty;

    /// <summary>Gets or sets the names of the characters, in the order in which they entered.</summary>
    public List<string> CharacterNames { get; set; } = [];

    /// <summary>Gets or sets the identifier of the server.</summary>
    public int ServerId { get; set; }

    /// <summary>Gets or sets the identifier of the run of the server; <c>null</c> in sessions which were written before there was one.</summary>
    public Guid? RunId { get; set; }

    /// <summary>Gets or sets the address of the client.</summary>
    public string? RemoteEndPoint { get; set; }

    /// <summary>Gets or sets the version of the client, such as <c>6.3</c>.</summary>
    public string? ClientVersion { get; set; }

    /// <summary>Gets or sets the time at which it started, in UTC.</summary>
    public DateTime StartTimestamp { get; set; }

    /// <summary>Gets or sets the time at which it ended, in UTC; <c>null</c> while it's running.</summary>
    public DateTime? EndTimestamp { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the server stopped before the session ended. Then the end is the time of the last packet,
    /// or the start if there is none.
    /// </summary>
    public bool WasInterrupted { get; set; }

    /// <summary>Gets or sets the number of packets in the files.</summary>
    public long PacketCount { get; set; }

    /// <summary>Gets or sets the number of packets which are missing, because they came faster than they were written.</summary>
    public long DroppedPacketCount { get; set; }

    /// <summary>Gets or sets the size of the packets in the files, in bytes.</summary>
    public long TotalBytes { get; set; }

    /// <summary>Gets or sets the names of the files.</summary>
    public List<string> Parts { get; set; } = [];
}
