// <copyright file="ProxyProtocolV1.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Network;

using System.Buffers;
using System.Globalization;
using System.IO.Pipelines;
using System.Net;
using System.Net.Sockets;
using System.Threading;

/// <summary>
/// Parses, formats, and reads <c>PROXY</c> protocol version 1 headers for loopback-only bridge listeners (spec Q9).
/// </summary>
public static class ProxyHeader
{
    /// <summary>Maximum allowed <c>PROXY</c> v1 line length including trailing CRLF.</summary>
    public const int MaximumLength = 107;

    /// <summary>Default offset added to primary ports for bridge listeners.</summary>
    public const int DefaultBridgePortOffset = 10000;

    /// <summary>Maximum valid bridge port offset.</summary>
    public const int MaximumBridgePortOffset = 65534;

    /// <summary>Environment variable controlling the bridge port offset.</summary>
    public const string BridgePortOffsetVariable = "HNMO_BRIDGE_PORT_OFFSET";

    /// <summary>Default deadline enforced while waiting for a bridge <c>PROXY</c> line.</summary>
    public static readonly TimeSpan RequiredDeadline = TimeSpan.FromSeconds(5);

    private static readonly byte[] PrefixBytes = "PROXY "u8.ToArray();
    private static readonly OffsetSetting ProcessOffsetSetting = ParseOffset(Environment.GetEnvironmentVariable(BridgePortOffsetVariable));

    /// <summary>Failure classification returned by <see cref="ReadRequiredAsync(PipeReader, EndPoint?, TimeSpan, CancellationToken)"/>.</summary>
    public enum Failure
    {
        /// <summary>Header read and parsed successfully.</summary>
        None = 0,

        /// <summary>Remote socket peer is not loopback.</summary>
        NotLoopback = 1,

        /// <summary>Deadline elapsed with 0 bytes received.</summary>
        Missing = 2,

        /// <summary>Deadline elapsed with 1+ bytes received but no CRLF terminator.</summary>
        Incomplete = 3,

        /// <summary>Prefix mismatch or invalid v1 header syntax/values.</summary>
        Malformed = 4,

        /// <summary>107 bytes arrived without a CRLF terminator.</summary>
        TooLong = 5,

        /// <summary>Peer closed or reset before CRLF arrived.</summary>
        Closed = 6,

        /// <summary>Caller cancellation token fired.</summary>
        Cancelled = 7,
    }

    /// <summary>Gets the process-level bridge port offset read once from <see cref="BridgePortOffsetVariable"/>.</summary>
    public static int BridgePortOffset => ProcessOffsetSetting.Offset;

    /// <summary>Gets the validation error for <see cref="BridgePortOffsetVariable"/>, or <see langword="null"/> if valid.</summary>
    public static string? BridgePortOffsetError => ProcessOffsetSetting.Error;

    /// <summary>Computes <c>port + offset</c> using 64-bit arithmetic to avoid integer wraparound.</summary>
    /// <param name="port">Primary listening port (<c>1..65535</c>).</param>
    /// <param name="offset">Bridge port offset (<c>&gt; 0</c>).</param>
    /// <returns>Bridge port in <c>1..65535</c>, or <see langword="null"/> if disabled or out of range.</returns>
    public static int? BridgePortFor(int port, int offset)
    {
        if (offset <= 0 || port <= 0 || port > 65535)
        {
            return null;
        }

        var sum = (long)port + offset;
        return sum <= 65535 ? (int)sum : null;
    }

    /// <summary>Parses a bridge port offset environment string without silently falling back on invalid values.</summary>
    /// <param name="text">Raw env value.</param>
    /// <returns>Parsed offset, error message if invalid, and enabled flag.</returns>
    public static OffsetSetting ParseOffset(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return new OffsetSetting(DefaultBridgePortOffset, null, true);
        }

        var trimmed = text.Trim();
        if (!long.TryParse(trimmed, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var parsed)
            || parsed < 0
            || parsed > MaximumBridgePortOffset)
        {
            return new OffsetSetting(
                0,
                $"Invalid {BridgePortOffsetVariable} value '{trimmed}'; expected an integer in 0..{MaximumBridgePortOffset}.",
                false);
        }

        var offset = (int)parsed;
        return new OffsetSetting(offset, null, offset > 0);
    }

    /// <summary>Returns <see langword="true"/> iff <paramref name="peer"/> is an <see cref="IPEndPoint"/> whose unmapped address is loopback.</summary>
    /// <param name="peer">Remote peer endpoint.</param>
    /// <returns>Whether the peer is trusted for <c>PROXY</c> headers.</returns>
    public static bool IsTrustedPeer(EndPoint? peer)
    {
        if (peer is not IPEndPoint ipEndPoint)
        {
            return false;
        }

        var ip = UnmapIPv4(ipEndPoint.Address);
        return IPAddress.IsLoopback(ip);
    }

    /// <summary>Parses a single <c>PROXY</c> v1 line (with or without trailing CRLF).</summary>
    /// <param name="line">ASCII header line.</param>
    /// <returns>Source <see cref="IPEndPoint"/> when valid; otherwise <see langword="null"/>.</returns>
    public static IPEndPoint? Parse(string? line)
    {
        if (string.IsNullOrEmpty(line))
        {
            return null;
        }

        if (line.EndsWith("\r\n", StringComparison.Ordinal))
        {
            line = line[..^2];
        }

        if (!line.StartsWith("PROXY ", StringComparison.Ordinal))
        {
            return null;
        }

        var tokens = line.Split(' ');
        if (tokens.Length != 6)
        {
            return null;
        }

        AddressFamily expectedFamily;
        if (string.Equals(tokens[1], "TCP4", StringComparison.Ordinal))
        {
            expectedFamily = AddressFamily.InterNetwork;
        }
        else if (string.Equals(tokens[1], "TCP6", StringComparison.Ordinal))
        {
            expectedFamily = AddressFamily.InterNetworkV6;
        }
        else
        {
            return null;
        }

        if (!IPAddress.TryParse(tokens[2], out var sourceIp) || sourceIp.AddressFamily != expectedFamily)
        {
            return null;
        }

        if (!IPAddress.TryParse(tokens[3], out var destinationIp) || destinationIp.AddressFamily != expectedFamily)
        {
            return null;
        }

        if (!TryParsePort(tokens[4], out var sourcePort) || !TryParsePort(tokens[5], out _))
        {
            return null;
        }

        return new IPEndPoint(UnmapIPv4(sourceIp), sourcePort);
    }

    /// <summary>Formats a CRLF-terminated <c>PROXY</c> v1 line, unmapping IPv4-mapped IPv6 and rewriting cross-family destinations to matching loopback.</summary>
    /// <param name="source">Originating client endpoint.</param>
    /// <param name="destination">Destination endpoint.</param>
    /// <returns>Formatted ASCII line ending in <c>\r\n</c>.</returns>
    public static string Line(IPEndPoint source, IPEndPoint destination)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(destination);

        var srcIp = UnmapIPv4(source.Address);
        var dstIp = UnmapIPv4(destination.Address);
        var protocol = srcIp.AddressFamily == AddressFamily.InterNetworkV6 ? "TCP6" : "TCP4";
        if (dstIp.AddressFamily != srcIp.AddressFamily)
        {
            dstIp = srcIp.AddressFamily == AddressFamily.InterNetworkV6 ? IPAddress.IPv6Loopback : IPAddress.Loopback;
        }

        return $"PROXY {protocol} {srcIp} {dstIp} {source.Port} {destination.Port}\r\n";
    }

    /// <summary>
    /// Reads and validates a mandatory <c>PROXY</c> v1 line from a <see cref="PipeReader"/> without over-reading subsequent bytes.
    /// </summary>
    /// <param name="reader">Input pipe reader.</param>
    /// <param name="peer">Immediate socket peer endpoint.</param>
    /// <param name="deadline">Maximum time to wait for a complete CRLF-terminated line.</param>
    /// <param name="cancellationToken">Listener stop token.</param>
    /// <returns>Parsed endpoint on success or classified failure reason.</returns>
    public static async ValueTask<(IPEndPoint? EndPoint, Failure Failure)> ReadRequiredAsync(
        PipeReader reader,
        EndPoint? peer,
        TimeSpan deadline,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(reader);

        if (!IsTrustedPeer(peer))
        {
            return (null, Failure.NotLoopback);
        }

        using var deadlineCts = new CancellationTokenSource(deadline);
        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, deadlineCts.Token);
        var observedBytes = 0;

        try
        {
            while (true)
            {
                var result = await reader.ReadAsync(linkedCts.Token).ConfigureAwait(false);
                var buffer = result.Buffer;
                observedBytes = (int)Math.Min(buffer.Length, MaximumLength);

                var inspectLength = (int)Math.Min(buffer.Length, MaximumLength);
                Span<byte> window = stackalloc byte[MaximumLength];
                buffer.Slice(0, inspectLength).CopyTo(window);
                var slice = window[..inspectLength];

                var prefixCheckLength = Math.Min(slice.Length, PrefixBytes.Length);
                for (var i = 0; i < prefixCheckLength; i++)
                {
                    if (slice[i] != PrefixBytes[i])
                    {
                        reader.AdvanceTo(buffer.GetPosition(i + 1));
                        return (null, Failure.Malformed);
                    }
                }

                var crlfIndex = FindCrlf(slice);
                if (crlfIndex >= 0)
                {
                    var lineBytes = slice[..crlfIndex];
                    var consumed = buffer.GetPosition(crlfIndex + 2);
                    reader.AdvanceTo(consumed);

                    var parsed = Parse(Encoding.ASCII.GetString(lineBytes));
                    return parsed is not null ? (parsed, Failure.None) : (null, Failure.Malformed);
                }

                if (slice.Length >= MaximumLength)
                {
                    reader.AdvanceTo(buffer.GetPosition(MaximumLength));
                    return (null, Failure.TooLong);
                }

                reader.AdvanceTo(buffer.Start, buffer.End);
                if (result.IsCompleted || result.IsCanceled)
                {
                    return (null, Failure.Closed);
                }
            }
        }
        catch (OperationCanceledException)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                return (null, Failure.Cancelled);
            }

            return (null, observedBytes == 0 ? Failure.Missing : Failure.Incomplete);
        }
    }

    /// <summary>
    /// Reads and validates a mandatory <c>PROXY</c> v1 line directly from a <see cref="Socket"/> using peek-then-exact-consume
    /// so zero following game bytes are over-read.
    /// </summary>
    /// <param name="socket">Accepted TCP socket.</param>
    /// <param name="peer">Immediate socket peer endpoint.</param>
    /// <param name="deadline">Maximum time to wait for the header.</param>
    /// <param name="cancellationToken">Listener stop token.</param>
    /// <returns>Parsed endpoint on success or classified failure reason.</returns>
    public static async ValueTask<(IPEndPoint? EndPoint, Failure Failure)> ReadRequiredAsync(
        Socket socket,
        EndPoint? peer,
        TimeSpan deadline,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(socket);

        if (!IsTrustedPeer(peer))
        {
            return (null, Failure.NotLoopback);
        }

        using var deadlineCts = new CancellationTokenSource(deadline);
        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, deadlineCts.Token);
        var buffer = new byte[MaximumLength];
        var total = 0;

        try
        {
            while (total < MaximumLength)
            {
                var received = await socket.ReceiveAsync(buffer.AsMemory(total, 1), SocketFlags.None, linkedCts.Token).ConfigureAwait(false);
                if (received == 0)
                {
                    return (null, Failure.Closed);
                }

                var index = total;
                total++;

                if (index < PrefixBytes.Length && buffer[index] != PrefixBytes[index])
                {
                    return (null, Failure.Malformed);
                }

                if (index >= 1 && buffer[index - 1] == (byte)'\r' && buffer[index] == (byte)'\n')
                {
                    var line = Encoding.ASCII.GetString(buffer, 0, index - 1);
                    var parsed = Parse(line);
                    return parsed is not null ? (parsed, Failure.None) : (null, Failure.Malformed);
                }
            }

            return (null, Failure.TooLong);
        }
        catch (OperationCanceledException)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                return (null, Failure.Cancelled);
            }

            return (null, total == 0 ? Failure.Missing : Failure.Incomplete);
        }
        catch (SocketException)
        {
            return (null, Failure.Closed);
        }
        catch (ObjectDisposedException)
        {
            return (null, Failure.Closed);
        }
    }

    private static int FindCrlf(ReadOnlySpan<byte> bytes)
    {
        for (var i = 0; i < bytes.Length - 1; i++)
        {
            if (bytes[i] == (byte)'\r' && bytes[i + 1] == (byte)'\n')
            {
                return i;
            }
        }

        return -1;
    }

    private static bool TryParsePort(string text, out int port)
    {
        if (int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out port)
            && port is >= 1 and <= 65535)
        {
            return true;
        }

        port = 0;
        return false;
    }

    private static IPAddress UnmapIPv4(IPAddress address)
        => address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address;

    /// <summary>Result of parsing <see cref="BridgePortOffsetVariable"/>.</summary>
    /// <param name="Offset">Validated offset or <c>0</c> if disabled/invalid.</param>
    /// <param name="Error">Error text when invalid; otherwise <see langword="null"/>.</param>
    /// <param name="Enabled"><see langword="true"/> when bridge listeners should be bound.</param>
    public readonly record struct OffsetSetting(int Offset, string? Error, bool Enabled);
}
