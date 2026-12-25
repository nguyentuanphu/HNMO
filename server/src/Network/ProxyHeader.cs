// <copyright file="ProxyHeader.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Network;

using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;

/// <summary>
/// The "PROXY" line (version 1 of the proxy protocol) which HNMO's web bridge sends first when it relays a browser's
/// game connection, so that the server knows the player's real address (else every web player would come from the
/// bridge's address).
/// </summary>
/// <remarks>
/// The bridge connects to a listener of its own (<see cref="BridgePortFor"/>: the game port plus
/// <see cref="BridgePortOffset"/>, bound to this computer only). There the line is required and read once, before any
/// decryptor, connection or player exists (<see cref="ReadRequiredAsync"/>); a connection without a valid line is
/// closed. The players' listeners never read such a line: a desktop client gets its hello at once.
/// </remarks>
public static class ProxyHeader
{
    /// <summary>The longest line of version 1 of the proxy protocol, with its CR LF.</summary>
    public const int MaximumLength = 107;

    /// <summary>
    /// The default distance of a bridge listener's port from its game port: below it, so that the bridge ports of HNMO's
    /// game ports (44405 to 46299) are 30405 to 32299. Windows takes the ports of outgoing connections from 49152 on and
    /// Linux from 32768 on; a bridge port in there can be taken by any other program, and web players can't enter then.
    /// </summary>
    public const int DefaultBridgePortOffset = -14_000;

    /// <summary>The distance used instead of the default one for a game port which is too low for it.</summary>
    public const int LowPortBridgePortOffset = 10_000;

    /// <summary>The environment variable which sets <see cref="BridgePortOffset"/> (0 turns the bridge listeners off).</summary>
    public const string BridgePortOffsetVariable = "HNMO_BRIDGE_PORT_OFFSET";

    /// <summary>The largest offset: a bridge port is at most <see cref="IPEndPoint.MaxPort"/>, a game port at least 1.</summary>
    public const int MaximumBridgePortOffset = IPEndPoint.MaxPort - 1;

    private const string Prefix = "PROXY ";

    /// <summary>The offset of this process, read once from <see cref="BridgePortOffsetVariable"/>.</summary>
    private static readonly OffsetSetting InitialSetting = ParseOffset(Environment.GetEnvironmentVariable(BridgePortOffsetVariable));

    /// <summary>
    /// Gets or sets how far a bridge listener's port is from its game port (negative: below it); 0: no bridge listeners.
    /// </summary>
    /// <remarks>
    /// An invalid <see cref="BridgePortOffsetVariable"/> (not a number, too large) gives 0 here and its reason
    /// in <see cref="BridgePortOffsetError"/>: the bridge listeners stay off and every readiness check says why, instead
    /// of a silent fall back to the default (which a relay with another value would miss).
    /// </remarks>
    public static int BridgePortOffset { get; set; } = InitialSetting.Offset;

    /// <summary>
    /// Gets or sets why <see cref="BridgePortOffsetVariable"/> was refused; <c>null</c> when it is valid (or not set).
    /// </summary>
    public static string? BridgePortOffsetError { get; set; } = InitialSetting.Error;

    /// <summary>
    /// Gets or sets how long a bridge connection may take to send its whole line.
    /// </summary>
    public static TimeSpan RequiredDeadline { get; set; } = TimeSpan.FromSeconds(5);

    /// <summary>Why a bridge connection's line was refused.</summary>
    public enum Failure
    {
        /// <summary>The line was read.</summary>
        None,

        /// <summary>The connection doesn't come from this computer.</summary>
        NotLoopback,

        /// <summary>Nothing arrived in time.</summary>
        Missing,

        /// <summary>A part arrived, the end not in time.</summary>
        Incomplete,

        /// <summary>The bytes are no valid line.</summary>
        Malformed,

        /// <summary>No line end within <see cref="MaximumLength"/> bytes.</summary>
        TooLong,

        /// <summary>The connection closed before the line ended.</summary>
        Closed,

        /// <summary>The listener stopped meanwhile.</summary>
        Cancelled,
    }

    /// <summary>
    /// The port of the bridge listener of a game port, or <c>null</c> when there is none.
    /// </summary>
    /// <param name="port">The game port.</param>
    /// <param name="offset">The offset; <see cref="BridgePortOffset"/> when omitted.</param>
    /// <returns>The bridge port.</returns>
    public static int? BridgePortFor(int port, int? offset = null)
    {
        var distance = offset ?? BridgePortOffset;
        if (distance == 0 || port <= 0 || port > IPEndPoint.MaxPort)
        {
            return null;
        }

        // The bridge ports stay above the ports other services commonly use.
        if (distance == DefaultBridgePortOffset && port + distance <= LowPortBridgePortOffset)
        {
            distance = LowPortBridgePortOffset;
        }

        // In 64 bits: an offset near int.MaxValue can't wrap around to a small (wrong) port.
        var bridgePort = (long)port + distance;
        return bridgePort is > 0 and <= IPEndPoint.MaxPort ? (int)bridgePort : null;
    }

    /// <summary>
    /// Reads a value of <see cref="BridgePortOffsetVariable"/>: not set or empty gives <see cref="DefaultBridgePortOffset"/>,
    /// "0" turns the bridge listeners off on purpose, up to <see cref="MaximumBridgePortOffset"/> in both directions is used
    /// as it is. Anything else (not a whole number, too large) gives offset 0 with the reason in <see cref="OffsetSetting.Error"/>.
    /// </summary>
    /// <param name="text">The value of the environment variable.</param>
    /// <returns>The offset and, for an invalid value, why it was refused.</returns>
    public static OffsetSetting ParseOffset(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return new OffsetSetting(DefaultBridgePortOffset, null);
        }

        var trimmed = text.Trim();
        if (!long.TryParse(trimmed, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var value))
        {
            return new OffsetSetting(0, $"{BridgePortOffsetVariable}='{Shorten(trimmed)}' is not a whole number; the web bridge listeners are off.");
        }

        if (value is > MaximumBridgePortOffset or < -MaximumBridgePortOffset)
        {
            return new OffsetSetting(0, $"{BridgePortOffsetVariable}={value} is not between -{MaximumBridgePortOffset} and {MaximumBridgePortOffset}; the web bridge listeners are off.");
        }

        return new OffsetSetting((int)value, null);
    }

    /// <summary>
    /// Whether a peer may send the line: only one on this computer (IPv4, IPv6 or IPv4-mapped IPv6 loopback).
    /// </summary>
    /// <param name="peer">The peer.</param>
    /// <returns><c>true</c> for a loopback peer.</returns>
    public static bool IsTrustedPeer(EndPoint? peer)
    {
        return peer is IPEndPoint ip && IPAddress.IsLoopback(ip.Address.IsIPv4MappedToIPv6 ? ip.Address.MapToIPv4() : ip.Address);
    }

    /// <summary>
    /// Reads the required line of a bridge connection: byte by byte up to its CR LF, so that not one byte after it is
    /// taken from the game (the client sends nothing before the server's hello anyway), within one deadline in all.
    /// </summary>
    /// <param name="socket">The accepted socket.</param>
    /// <param name="deadline">The time the whole line may take.</param>
    /// <param name="cancellationToken">Cancels the read (the listener stops).</param>
    /// <returns>The player's address, or why there is none.</returns>
    public static async Task<(IPEndPoint? Source, Failure Failure)> ReadRequiredAsync(Socket socket, TimeSpan deadline, CancellationToken cancellationToken = default)
    {
        if (!IsTrustedPeer(socket.RemoteEndPoint))
        {
            return (null, Failure.NotLoopback);
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(deadline);
        var buffer = new byte[MaximumLength];
        var length = 0;
        try
        {
            while (length < MaximumLength)
            {
                var remaining = MaximumLength - length;
                var peeked = await socket.ReceiveAsync(buffer.AsMemory(length, remaining), SocketFlags.Peek, timeout.Token).ConfigureAwait(false);
                if (peeked <= 0)
                {
                    return (null, Failure.Closed);
                }

                var totalPeeked = length + peeked;
                var prefixCheckCount = System.Math.Min(totalPeeked, Prefix.Length);
                for (var i = length; i < prefixCheckCount; i++)
                {
                    if (buffer[i] != Prefix[i])
                    {
                        var mismatchConsume = i + 1 - length;
                        var mismatchConsumed = 0;
                        while (mismatchConsumed < mismatchConsume)
                        {
                            var drained = await socket.ReceiveAsync(buffer.AsMemory(length + mismatchConsumed, mismatchConsume - mismatchConsumed), SocketFlags.None, timeout.Token).ConfigureAwait(false);
                            if (drained <= 0)
                            {
                                break;
                            }

                            mismatchConsumed += drained;
                        }

                        return (null, Failure.Malformed);
                    }
                }

                var consumeCount = peeked;
                var foundEnd = false;
                for (var i = System.Math.Max(1, length); i < totalPeeked; i++)
                {
                    if (buffer[i - 1] == '\r' && buffer[i] == '\n')
                    {
                        consumeCount = i + 1 - length;
                        foundEnd = true;
                        break;
                    }
                }

                var consumed = 0;
                while (consumed < consumeCount)
                {
                    var read = await socket.ReceiveAsync(buffer.AsMemory(length + consumed, consumeCount - consumed), SocketFlags.None, timeout.Token).ConfigureAwait(false);
                    if (read <= 0)
                    {
                        return (null, Failure.Closed);
                    }

                    consumed += read;
                }

                length += consumed;
                if (foundEnd)
                {
                    var source = Parse(Encoding.ASCII.GetString(buffer, 0, length - 2));
                    return source is null ? (null, Failure.Malformed) : (source, Failure.None);
                }
            }

            return (null, Failure.TooLong);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return (null, Failure.Cancelled);
        }
        catch (OperationCanceledException)
        {
            return (null, length == 0 ? Failure.Missing : Failure.Incomplete);
        }
        catch (Exception ex) when (ex is SocketException or ObjectDisposedException)
        {
            return (null, Failure.Closed);
        }
    }

    /// <summary>
    /// Reads the source of a line, e.g. "PROXY TCP4 203.0.113.7 127.0.0.1 51234 44405".
    /// </summary>
    /// <remarks>
    /// The source port may be 0 (the protocol allows it): a player who comes through a reverse proxy or tunnel on the
    /// host's computer has only an address (X-Forwarded-For carries no port). The destination port is 1 to 65535.
    /// </remarks>
    /// <param name="line">The line without its end.</param>
    /// <returns>The source; <c>null</c> for "UNKNOWN" or a wrong line.</returns>
    public static IPEndPoint? Parse(string line)
    {
        var parts = line.Split(' ');
        if (parts.Length != 6 || parts[0] != "PROXY" || parts[1] is not ("TCP4" or "TCP6")
            || !IPAddress.TryParse(parts[2], out var address) || !IPAddress.TryParse(parts[3], out var destination)
            || !TryParsePort(parts[4], 0, out var port) || !TryParsePort(parts[5], 1, out _))
        {
            return null;
        }

        var family = parts[1] == "TCP4" ? AddressFamily.InterNetwork : AddressFamily.InterNetworkV6;
        if (address.AddressFamily != family || destination.AddressFamily != family)
        {
            return null;
        }

        return new IPEndPoint(address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address, port);
    }

    /// <summary>
    /// Writes the line for a relayed connection.
    /// </summary>
    /// <param name="source">The player's address.</param>
    /// <param name="destination">The server's address.</param>
    /// <returns>The line with its end.</returns>
    /// <remarks>
    /// The line is always one <see cref="Parse"/> reads back: source port 0 (a player behind a reverse proxy or tunnel)
    /// is written as it is, IPv4-mapped IPv6 as IPv4, an IPv6 scope id ("%12") is dropped (the protocol has no place for
    /// it), and a destination of the other family becomes that family's loopback.
    /// </remarks>
    /// <exception cref="ArgumentOutOfRangeException">The destination port is 0.</exception>
    public static byte[] Line(IPEndPoint source, IPEndPoint destination)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(destination.Port, 1, nameof(destination));
        var from = WithoutScope(source.Address.IsIPv4MappedToIPv6 ? source.Address.MapToIPv4() : source.Address);
        var to = WithoutScope(destination.Address.IsIPv4MappedToIPv6 ? destination.Address.MapToIPv4() : destination.Address);
        if (from.AddressFamily != to.AddressFamily)
        {
            to = from.AddressFamily == AddressFamily.InterNetwork ? IPAddress.Loopback : IPAddress.IPv6Loopback;
        }

        var family = from.AddressFamily == AddressFamily.InterNetworkV6 ? "TCP6" : "TCP4";
        return Encoding.ASCII.GetBytes(string.Create(CultureInfo.InvariantCulture, $"PROXY {family} {from} {to} {source.Port} {destination.Port}\r\n"));
    }

    private static IPAddress WithoutScope(IPAddress address)
    {
        return address.AddressFamily == AddressFamily.InterNetworkV6 && address.ScopeId != 0 ? new IPAddress(address.GetAddressBytes()) : address;
    }

    private static bool TryParsePort(string text, int minimum, out int port)
    {
        return int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out port) && port >= minimum && port <= IPEndPoint.MaxPort;
    }

    private static string Shorten(string text) => text.Length <= 20 ? text : text[..20] + "...";

    /// <summary>
    /// A value of <see cref="BridgePortOffsetVariable"/> as read by <see cref="ParseOffset"/>.
    /// </summary>
    /// <param name="Offset">The offset; 0: no bridge listeners (on purpose, or because the value is invalid).</param>
    /// <param name="Error">Why the value was refused; <c>null</c> for a valid value.</param>
    public readonly record struct OffsetSetting(int Offset, string? Error)
    {
        /// <summary>Gets a value indicating whether bridge listeners are used.</summary>
        public bool Enabled => this.Offset != 0;
    }
}
