// <copyright file="ArchivedSession.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Network.Analyzer.Archive;

using System.ComponentModel;
using System.Globalization;
using System.Threading;

/// <summary>The packets of a session in the archive.</summary>
public sealed class ArchivedSession : ICapturedConnection
{
    private ArchivedSession(ArchivedSessionInfo info, IEnumerable<Packet> packets)
    {
        this.Info = info;
        this.PacketList = new([.. packets]);
    }

    /// <summary>Gets the session.</summary>
    public ArchivedSessionInfo Info { get; }

    /// <inheritdoc />
    public string Name => this.Info.Metadata.SessionId;

    /// <inheritdoc />
    public BindingList<Packet> PacketList { get; }

    /// <inheritdoc />
    public DateTime StartTimestamp => this.Info.Metadata.StartTimestamp;

    /// <summary>Reads a session, also while it's running. Broken lines are left out.</summary>
    /// <param name="info">The session.</param>
    /// <param name="analyzer">Knows the packets.</param>
    /// <param name="maximumPacketCount">The number of packets which are kept, the newest ones; 0 for all.</param>
    /// <param name="cancellationToken">The token to cancel.</param>
    /// <returns>The session with its packets.</returns>
    public static async Task<ArchivedSession> LoadAsync(ArchivedSessionInfo info, PacketAnalyzer? analyzer = null, int maximumPacketCount = 0, CancellationToken cancellationToken = default)
    {
        var version = ReadVersion(info.Metadata.ClientVersion);
        var packets = new Queue<Packet>();
        foreach (var part in info.Metadata.Parts)
        {
            using var reader = SessionFiles.OpenPart(info, part);
            if (reader is null)
            {
                continue;
            }

            await reader.ReadLineAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadLineAsync(cancellationToken).ConfigureAwait(false) is { } line)
            {
                if (ReadPacket(line, analyzer, version) is not { } packet)
                {
                    continue;
                }

                packets.Enqueue(packet);
                if (maximumPacketCount > 0 && packets.Count > maximumPacketCount)
                {
                    packets.Dequeue();
                }
            }
        }

        return new(info, packets);
    }

    private static Packet? ReadPacket(string line, PacketAnalyzer? analyzer, int? version)
        => line.Split(';') is { Length: >= 4 } fields
            && long.TryParse(fields[0], CultureInfo.InvariantCulture, out var ticks)
            && bool.TryParse(fields[1], out var toServer)
            && int.TryParse(fields[2], CultureInfo.InvariantCulture, out var size)
            && size >= SessionFiles.MinimumPacketSize
            && fields[3].TryParseArray() is { } data
            && data.Length == size
            ? new Packet(TimeSpan.FromTicks(ticks), data, toServer, analyzer, version)
            : null;

    private static int? ReadVersion(string? text)
        => text?.Split('.') is [var season, var episode]
            && byte.TryParse(season, CultureInfo.InvariantCulture, out var first)
            && byte.TryParse(episode, CultureInfo.InvariantCulture, out var second)
            ? PacketAnalyzer.GetVersionValue(first, second)
            : null;
}
