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

    /// <summary>The default distance of a bridge listener's port from its game port.</summary>
    public const int DefaultBridgePortOffset = 10_000;

    /// <summary>The environment variable which sets <see cref="BridgePortOffset"/> (0 turns the bridge listeners off).</summary>
    public const string BridgePortOffsetVariable = "HNMO_BRIDGE_PORT_OFFSET";

    private const string Prefix = "PROXY ";

    /// <summary>
    /// Gets or sets how far a bridge listener's port is from its game port; 0 or less: no bridge listeners.
    /// </summary>
    public static int BridgePortOffset { get; set; } = ReadOffset(Environment.GetEnvironmentVariable(BridgePortOffsetVariable));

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
        if (distance <= 0 || port <= 0)
        {
            return null;
        }

        var bridgePort = port + distance;
        return bridgePort <= IPEndPoint.MaxPort ? bridgePort : null;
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
                var count = await socket.ReceiveAsync(buffer.AsMemory(length, 1), SocketFlags.None, timeout.Token).ConfigureAwait(false);
                if (count <= 0)
                {
                    return (null, Failure.Closed);
                }

                length++;
                if (length <= Prefix.Length && buffer[length - 1] != Prefix[length - 1])
                {
                    return (null, Failure.Malformed);
                }

                if (length >= 2 && buffer[length - 2] == '\r' && buffer[length - 1] == '\n')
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
    /// <param name="line">The line without its end.</param>
    /// <returns>The source; <c>null</c> for "UNKNOWN" or a wrong line.</returns>
    public static IPEndPoint? Parse(string line)
    {
        var parts = line.Split(' ');
        if (parts.Length != 6 || parts[0] != "PROXY" || parts[1] is not ("TCP4" or "TCP6")
            || !IPAddress.TryParse(parts[2], out var address) || !IPAddress.TryParse(parts[3], out var destination)
            || !TryParsePort(parts[4], out var port) || !TryParsePort(parts[5], out _))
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
    public static byte[] Line(IPEndPoint source, IPEndPoint destination)
    {
        var from = source.Address.IsIPv4MappedToIPv6 ? source.Address.MapToIPv4() : source.Address;
        var to = destination.Address.IsIPv4MappedToIPv6 ? destination.Address.MapToIPv4() : destination.Address;
        if (from.AddressFamily != to.AddressFamily)
        {
            to = from.AddressFamily == AddressFamily.InterNetwork ? IPAddress.Loopback : IPAddress.IPv6Loopback;
        }

        var family = from.AddressFamily == AddressFamily.InterNetworkV6 ? "TCP6" : "TCP4";
        return Encoding.ASCII.GetBytes(string.Create(CultureInfo.InvariantCulture, $"PROXY {family} {from} {to} {source.Port} {destination.Port}\r\n"));
    }
    private static bool TryParsePort(string text, out int port)
    {
        return int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out port) && port is > 0 and <= IPEndPoint.MaxPort;
    }

    private static int ReadOffset(string? text)
    {
        return int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var offset) ? offset : DefaultBridgePortOffset;
    }
}
