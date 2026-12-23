// <copyright file="PortReservation.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

using System.Net;
using System.Net.Sockets;
using HNMO.Interfaces;

/// <summary>
/// Keeps Linux from giving HNMO's own ports to outgoing connections. Linux takes the local port of a connection from a
/// range (usually 32768 to 60999) in which HNMO's ports lie as well, so that a connection of HNMO itself (to its
/// database, its panel or a season) could take the port of a season which was about to open: that season stayed closed.
/// </summary>
/// <remarks>
/// A socket which is bound to a port, but doesn't listen, is enough: no connection gets the port, and a server which
/// allows to reuse the address (.NET and PostgreSQL do) can still open it. Nobody can connect to the port meanwhile.
/// Windows chooses from 49152 upwards, where no port for players lies.
/// </remarks>
internal sealed class PortReservation : IDisposable
{
    private const string RangeFile = "/proc/sys/net/ipv4/ip_local_port_range";

    private static readonly TimeSpan RetryInterval = TimeSpan.FromSeconds(1);

    private readonly object _lock = new();
    private readonly Dictionary<int, Socket> _held = [];
    private readonly HashSet<int> _missing;
    private Timer? _retry;
    private bool _isDisposed;

    private PortReservation(IEnumerable<int> ports)
    {
        this._missing = [.. ports];
    }

    /// <summary>Gets the ports which are held now.</summary>
    internal IReadOnlyCollection<int> Held
    {
        get
        {
            lock (this._lock)
            {
                return [.. this._held.Keys];
            }
        }
    }

    /// <summary>Holds the ports of this HNMO which lie in the range of this computer; does nothing on other systems than Linux.</summary>
    /// <param name="connectPort">The connect port of Season 6.3.</param>
    /// <param name="databasePort">The port of the database.</param>
    /// <returns>The held ports; dispose it to give them back.</returns>
    public static PortReservation Start(int connectPort, int databasePort)
        => Start(OperatingSystem.IsLinux() ? InRange(PortsOf(connectPort, databasePort), ReadRange()) : []);

    /// <inheritdoc/>
    public void Dispose()
    {
        lock (this._lock)
        {
            this._isDisposed = true;
            this._retry?.Dispose();
            foreach (var socket in this._held.Values)
            {
                socket.Dispose();
            }

            this._held.Clear();
        }
    }

    /// <summary>Holds these ports.</summary>
    /// <param name="ports">The ports.</param>
    /// <returns>The held ports.</returns>
    internal static PortReservation Start(IEnumerable<int> ports)
    {
        var reservation = new PortReservation(ports);
        reservation.HoldMissing();
        return reservation;
    }

    /// <summary>Gets the ports for players of all four seasons, and the one of the database.</summary>
    /// <param name="connectPort">The connect port of Season 6.3.</param>
    /// <param name="databasePort">The port of the database.</param>
    /// <returns>The ports.</returns>
    internal static IReadOnlyList<int> PortsOf(int connectPort, int databasePort)
    {
        // Another connect port than the normal one moves only itself: the game ports stand in the database.
        int[] perSeason = [connectPort - 1, connectPort, .. Enumerable.Range(45901, 6), 45980];
        string[] seasons = [HnmoSeasonInstance.SeasonSix, HnmoSeasonInstance.SeasonNine, HnmoSeasonInstance.Arena, HnmoSeasonInstance.Classic];
        return [.. seasons.SelectMany(s => perSeason.Select(p => p + HnmoSeasonInstance.PortOffsetFor(s))).Append(databasePort).Where(p => p is > 0 and <= IPEndPoint.MaxPort).Distinct()];
    }

    /// <summary>Gets the ports which an outgoing connection could get.</summary>
    /// <param name="ports">The ports.</param>
    /// <param name="range">The range of the system.</param>
    /// <returns>The ports in the range.</returns>
    internal static IReadOnlyList<int> InRange(IEnumerable<int> ports, (int First, int Last) range)
        => [.. ports.Where(p => p >= range.First && p <= range.Last)];

    private static (int First, int Last) ReadRange()
    {
        try
        {
            var parts = File.ReadAllText(RangeFile).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 2 && int.TryParse(parts[0], out var first) && int.TryParse(parts[1], out var last))
            {
                return (first, last);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The usual range follows.
        }

        return (32768, 60999);
    }

    // A port which a connection has just now, or on which a server listens already, can't be held yet: it's tried again.
    private void HoldMissing()
    {
        lock (this._lock)
        {
            if (this._isDisposed)
            {
                return;
            }

            foreach (var port in this._missing.ToList())
            {
                var socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
                try
                {
                    socket.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
                    socket.Bind(new IPEndPoint(IPAddress.Any, port));
                    this._held.Add(port, socket);
                    this._missing.Remove(port);
                }
                catch (SocketException)
                {
                    socket.Dispose();
                }
            }

            if (this._missing.Count > 0)
            {
                this._retry ??= new Timer(_ => this.HoldMissing());
                this._retry.Change(RetryInterval, Timeout.InfiniteTimeSpan);
            }
        }
    }
}
