// Where /relay dials for a browser's game connection (bridge readiness audit, finding 4):
//  - a loopback host (127.0.0.1, ::1, "localhost" which can resolve to ::1 first) is dialled as 127.0.0.1: every
//    game, connect and chat listener of this topology (and every web bridge listener) is IPv4;
//  - the bridge port is the one the Realm's server really bound (its endpoint snapshot, RealmEndpointCatalog), mapped
//    from the port the connect server advertised (AlternativePublishedPort may differ from the bound port); without a
//    snapshot, the shared computation ProxyHeader.BridgePortFor with this process's offset;
//  - the effective port (after that mapping) is checked again against the ports the relay never reaches (RelayPorts),
//    and, when the Realms' snapshots are known, the requested port must be an advertised game endpoint of one of them;
//  - an invalid HNMO_BRIDGE_PORT_OFFSET refuses the connection with its reason, instead of a silent fall back which
//    would lose the browser's address or dial a wrong port. 0 (bridge off on purpose) dials the players' port as before.
using System.Net;
using System.Net.Sockets;
using HNMO.Network;

/// <summary>The relay's decision for one browser connection.</summary>
/// <param name="Target">Where to dial; <c>null</c> when refused.</param>
/// <param name="Advertised">The endpoint the browser asked for (as advertised by the connect server).</param>
/// <param name="SendsAddress">Whether a "PROXY" line with the browser's address goes first.</param>
/// <param name="Realm">The Realm the endpoint belongs to, when known.</param>
/// <param name="Refusal">Why the connection is refused; <c>null</c> when it isn't.</param>
internal sealed record RelayDecision(IPEndPoint? Target, IPEndPoint? Advertised, bool SendsAddress, string? Realm, string? Refusal);

/// <summary>A game endpoint of a Realm, as its server bound it (see <see cref="RealmEndpointCatalog"/>).</summary>
/// <param name="Realm">The Realm ("s6", "s9", "arena").</param>
/// <param name="Role">ConnectServer, GameServer or ChatServer.</param>
/// <param name="AdvertisedPort">The port told to the clients.</param>
/// <param name="PrimaryPort">The players' port the server bound.</param>
/// <param name="BridgePort">The bridge port the server bound or tries to bind; <c>null</c>: no bridge listener.</param>
internal sealed record RelayEndpoint(string Realm, string Role, int AdvertisedPort, int PrimaryPort, int? BridgePort);

/// <summary>Looks up the game endpoints the Realms' servers registered.</summary>
internal interface IRelayEndpointLookup
{
    /// <summary>Gets a value indicating whether at least one Realm's snapshot is known (then only its endpoints are relayed).</summary>
    bool HasSnapshot { get; }

    /// <summary>Finds the endpoint advertised on a port of this computer.</summary>
    /// <param name="advertisedPort">The port.</param>
    /// <returns>The endpoint, or <c>null</c>.</returns>
    RelayEndpoint? FindAdvertised(int advertisedPort);
}

internal static class RelayRouting
{
    /// <summary>
    /// Picks the address to dial among a host's addresses: a loopback address of either family becomes 127.0.0.1,
    /// otherwise the first allowed IPv4 address, then the first allowed IPv6 address.
    /// </summary>
    /// <param name="host">The requested host.</param>
    /// <param name="addresses">Its addresses (one for a literal).</param>
    /// <param name="allowedHosts">The allowed host names and addresses.</param>
    /// <param name="allowLoopback">Whether loopback addresses are allowed.</param>
    /// <returns>The address, or <c>null</c> when none is allowed.</returns>
    public static IPAddress? PickAddress(string host, IReadOnlyList<IPAddress> addresses, IReadOnlyCollection<string> allowedHosts, bool allowLoopback)
    {
        if (string.IsNullOrWhiteSpace(host))
        {
            return null;
        }

        var allowedByConfig = allowedHosts.Contains(host, StringComparer.OrdinalIgnoreCase);
        var isTailscaleHost = HNMO.Web.TailscaleHelper.IsTailscaleHost(host);
        var isLoopbackName = host.Equals("localhost", StringComparison.OrdinalIgnoreCase)
            || (IPAddress.TryParse(host.Trim('[', ']'), out var literalHost) && IPAddress.IsLoopback(literalHost));
        var allowed = addresses
            .Select(a => a.IsIPv4MappedToIPv6 ? a.MapToIPv4() : a)
            .Where(a =>
                (allowedByConfig && (!IPAddress.IsLoopback(a) || allowLoopback))
                || (allowLoopback && IPAddress.IsLoopback(a) && isLoopbackName)
                || (isTailscaleHost && HNMO.Web.TailscaleHelper.IsTailscaleIpv4(a))
                || allowedHosts.Contains(a.ToString()))
            .ToList();
        if (allowed.Count == 0)
        {
            return null;
        }

        if (allowed.Any(IPAddress.IsLoopback))
        {
            // The listeners of this topology are IPv4 (players' 0.0.0.0, bridge 127.0.0.1): ::1 would be refused.
            return IPAddress.Loopback;
        }

        return allowed.FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork) ?? allowed[0];
    }

    /// <summary>Decides where to dial.</summary>
    /// <param name="address">The address picked by <see cref="PickAddress"/>.</param>
    /// <param name="port">The requested (advertised) port.</param>
    /// <param name="browserKnown">Whether the browser's address is known.</param>
    /// <param name="sendClientAddress">Whether the relay sends the browser's address (Relay:SendClientAddress).</param>
    /// <param name="offset">This process's bridge port offset.</param>
    /// <param name="endpoints">The Realms' endpoints, if known.</param>
    /// <param name="isRefusedPort">The ports the relay never reaches (RelayPorts).</param>
    /// <returns>The decision.</returns>
    public static RelayDecision Decide(
        IPAddress address,
        int port,
        bool browserKnown,
        bool sendClientAddress,
        ProxyHeader.OffsetSetting offset,
        IRelayEndpointLookup? endpoints,
        Func<int, bool> isRefusedPort)
    {
        if (port is <= 0 or > IPEndPoint.MaxPort)
        {
            return Refused(null, null, $"port {port} is out of range");
        }

        var advertised = new IPEndPoint(address, port);
        if (isRefusedPort(port))
        {
            return Refused(advertised, null, $"port {port} isn't a game server");
        }

        if (!IPAddress.IsLoopback(address))
        {
            if (port < 1024)
            {
                return Refused(advertised, null, $"port {port} isn't a game server");
            }

            if (endpoints is { HasSnapshot: true } && endpoints.FindAdvertised(port) is null)
            {
                return Refused(advertised, null, $"port {port} is no game endpoint of a running Realm");
            }

            // A game server on another computer: dialled as it is, without a line (it has no bridge listener for us).
            return new RelayDecision(advertised, advertised, false, null, null);
        }

        var loopback = new IPEndPoint(IPAddress.Loopback, port);
        RelayEndpoint? known = null;
        if (endpoints is { HasSnapshot: true })
        {
            known = endpoints.FindAdvertised(port);
            if (known is null)
            {
                return Refused(loopback, null, $"port {port} is no game endpoint of a running Realm");
            }
        }

        if (!sendClientAddress || !browserKnown)
        {
            return new RelayDecision(loopback, loopback, false, known?.Realm, null);
        }

        if (offset.Error is { } offsetError)
        {
            return Refused(loopback, known?.Realm, offsetError);
        }

        if (!offset.Enabled)
        {
            // Bridge listeners off on purpose (0): the players' port, without the browser's address.
            return new RelayDecision(new IPEndPoint(IPAddress.Loopback, known?.PrimaryPort ?? port), loopback, false, known?.Realm, null);
        }

        int? bridgePort;
        if (known is not null)
        {
            if (known.BridgePort is null)
            {
                return Refused(loopback, known.Realm, $"the {known.Realm} {known.Role} on port {port} has no web bridge listener (its {ProxyHeader.BridgePortOffsetVariable} differs from the relay's {offset.Offset}?)");
            }

            bridgePort = known.BridgePort;
        }
        else
        {
            bridgePort = ProxyHeader.BridgePortFor(port, offset.Offset);
            if (bridgePort is null)
            {
                return Refused(loopback, null, $"port {port} plus {ProxyHeader.BridgePortOffsetVariable}={offset.Offset} is above 65535");
            }
        }

        // The route after the mapping is checked again: a port plus the offset must never be the database, an admin panel or this web server.
        if (isRefusedPort(bridgePort.Value))
        {
            return Refused(loopback, known?.Realm, $"the bridge port {bridgePort} of port {port} isn't a game server");
        }

        return new RelayDecision(new IPEndPoint(IPAddress.Loopback, bridgePort.Value), loopback, true, known?.Realm, null);
    }

    private static RelayDecision Refused(IPEndPoint? advertised, string? realm, string reason) => new(null, advertised, false, realm, reason);
}
