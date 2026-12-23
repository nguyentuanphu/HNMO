// <copyright file="UpnpPortAllowlist.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

using HNMO.Interfaces;

/// <summary>
/// Context passed to <see cref="UpnpPortAllowlist"/> when evaluating eligible and refused TCP ports.
/// </summary>
/// <param name="Settings">Current host settings.</param>
/// <param name="WebPort">Active web bridge HTTP port.</param>
/// <param name="Snapshots">Live realm endpoint snapshots from <see cref="RealmEndpointCatalog"/>.</param>
/// <param name="IncludeWebPort">Whether to include the web HTTP port.</param>
/// <param name="IncludeGamePorts">Whether to include live enabled realm game ports.</param>
/// <param name="ActorPort">Optional dev actor control port from <c>HNMO_ACTOR_PORT</c> (always refused).</param>
/// <param name="UtcNow">Reference UTC timestamp for snapshot freshness checks.</param>
internal sealed record UpnpAllowlistContext(
    HostSettings Settings,
    int WebPort,
    IReadOnlyList<RealmEndpointSnapshot> Snapshots,
    bool IncludeWebPort,
    bool IncludeGamePorts,
    int? ActorPort = null,
    DateTimeOffset? UtcNow = null);

/// <summary>
/// Fail-closed allowlist governing which TCP ports automatic UPnP / NAT-PMP / PCP forwarding may open.
/// Only the web HTTP port and live <see cref="RealmEndpointCatalog"/> <c>PrimaryPort</c>/<c>AdvertisedPort</c>
/// entries for enabled realms (<c>s6</c>, <c>s9</c>, <c>arena</c>, <c>classic</c>) are eligible; AdminPanel,
/// database, Bridge loopback, and actor control ports are always refused.
/// </summary>
internal static class UpnpPortAllowlist
{
    public const string ActorPortEnvironmentVariable = "HNMO_ACTOR_PORT";
    public const string TcpProtocol = "TCP";

    private static readonly Dictionary<string, string> AllowedGameRoles = new(StringComparer.OrdinalIgnoreCase)
    {
        ["ConnectServer"] = "ConnectServer",
        ["GameServer"] = "GameServer",
        ["ChatServer"] = "ChatServer",
    };

    private static readonly string[] OrderedRealms =
    [
        HnmoSeasonInstance.SeasonSix,
        HnmoSeasonInstance.SeasonNine,
        HnmoSeasonInstance.Arena,
        HnmoSeasonInstance.Classic,
    ];

    /// <summary>Reads <c>HNMO_ACTOR_PORT</c> from the current environment if it names a valid TCP port.</summary>
    public static int? ReadActorPortFromEnvironment()
    {
        var raw = Environment.GetEnvironmentVariable(ActorPortEnvironmentVariable);
        return int.TryParse(raw?.Trim(), out var port) && IsValidPort(port) ? port : null;
    }

    /// <summary>Builds the set of explicitly refused ports (AdminPanel, DB, PostgreSQL default, Bridge ports, actor port).</summary>
    public static HashSet<int> BuildRefusedPorts(UpnpAllowlistContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        var refused = new HashSet<int> { RelayPorts.PostgresDefaultPort };
        if (IsValidPort(context.Settings.DatabasePort))
        {
            refused.Add(context.Settings.DatabasePort);
        }

        var adminBasePort = IsValidPort(context.Settings.AdminPort) ? context.Settings.AdminPort : 8095;
        foreach (var adminPort in RelayPorts.AdminPortsFor(adminBasePort))
        {
            if (IsValidPort(adminPort))
            {
                refused.Add(adminPort);
            }
        }

        var actorPort = context.ActorPort ?? ReadActorPortFromEnvironment();
        if (actorPort is { } ap && IsValidPort(ap))
        {
            refused.Add(ap);
        }

        foreach (var snapshot in context.Snapshots ?? [])
        {
            if (snapshot?.Endpoints is null)
            {
                continue;
            }

            foreach (var ep in snapshot.Endpoints)
            {
                if (ep?.BridgePort is { } bridgePort && IsValidPort(bridgePort))
                {
                    refused.Add(bridgePort);
                }
            }
        }

        return refused;
    }

    /// <summary>Returns whether a realm is enabled in <paramref name="settings"/> including Arena dependencies.</summary>
    public static bool IsRealmEnabled(HostSettings settings, string realmKey)
    {
        if (!HnmoSeasonInstance.TryParse(realmKey, out var canonical))
        {
            return false;
        }

        return canonical switch
        {
            HnmoSeasonInstance.SeasonSix => settings.SeasonSixEnabled,
            HnmoSeasonInstance.SeasonNine => settings.SeasonNineEnabled,
            HnmoSeasonInstance.Classic => settings.ClassicEnabled,
            HnmoSeasonInstance.Arena => settings.ArenaEnabled && HnmoSeasonInstance.HasArenaDependencies(settings),
            _ => false,
        };
    }

    /// <summary>Enumerates all eligible TCP port-forwarding requests under the fail-closed allowlist.</summary>
    public static IReadOnlyList<UpnpPortMappingRequest> ResolveEligible(UpnpAllowlistContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        var refused = BuildRefusedPorts(context);
        var nowUtc = (context.UtcNow ?? DateTimeOffset.UtcNow).UtcDateTime;
        var results = new List<UpnpPortMappingRequest>();
        var seen = new HashSet<(int ExternalPort, string Protocol)>();

        void TryAdd(UpnpPortMappingRequest candidate)
        {
            if (!IsValidPort(candidate.InternalPort) || !IsValidPort(candidate.ExternalPort))
            {
                return;
            }

            if (refused.Contains(candidate.InternalPort) || refused.Contains(candidate.ExternalPort))
            {
                return;
            }

            if (!string.Equals(candidate.Protocol, TcpProtocol, StringComparison.Ordinal))
            {
                return;
            }

            if (seen.Add((candidate.ExternalPort, candidate.Protocol)))
            {
                results.Add(candidate);
            }
        }

        if (context.IncludeWebPort && IsValidPort(context.WebPort) && !refused.Contains(context.WebPort))
        {
            TryAdd(new UpnpPortMappingRequest(
                InternalPort: context.WebPort,
                ExternalPort: context.WebPort,
                Protocol: TcpProtocol,
                Role: "Web",
                RealmKey: null,
                Description: "HNMO Web"));
        }

        if (context.IncludeGamePorts)
        {
            var freshByRealm = (context.Snapshots ?? [])
                .Where(s => s is not null && !string.IsNullOrWhiteSpace(s.Realm) && nowUtc - s.FetchedUtc <= RealmEndpointCatalog.MaximumAge)
                .GroupBy(s => s.Realm, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.OrderByDescending(s => s.FetchedUtc).First(), StringComparer.OrdinalIgnoreCase);

            foreach (var realm in OrderedRealms)
            {
                if (!IsRealmEnabled(context.Settings, realm))
                {
                    continue;
                }

                if (!freshByRealm.TryGetValue(realm, out var snapshot) || snapshot.Endpoints is null)
                {
                    continue;
                }

                foreach (var endpoint in snapshot.Endpoints)
                {
                    if (endpoint is null
                        || !string.Equals(endpoint.PrimaryState, "Listening", StringComparison.Ordinal)
                        || endpoint.AdvertisedPort < 0
                        || string.IsNullOrWhiteSpace(endpoint.Role)
                        || !AllowedGameRoles.TryGetValue(endpoint.Role.Trim(), out var canonicalRole))
                    {
                        continue;
                    }

                    var internalPort = endpoint.PrimaryPort;
                    var externalPort = endpoint.AdvertisedPort > 0 ? endpoint.AdvertisedPort : endpoint.PrimaryPort;
                    if (!IsValidPort(internalPort) || !IsValidPort(externalPort))
                    {
                        continue;
                    }

                    if (refused.Contains(internalPort) || refused.Contains(externalPort))
                    {
                        continue;
                    }

                    var description = endpoint.ServerId is { } serverId
                        ? $"HNMO {realm} {canonicalRole} {serverId}"
                        : $"HNMO {realm} {canonicalRole}";
                    if (description.Length > 60)
                    {
                        description = description[..60];
                    }

                    TryAdd(new UpnpPortMappingRequest(
                        InternalPort: internalPort,
                        ExternalPort: externalPort,
                        Protocol: TcpProtocol,
                        Role: canonicalRole,
                        RealmKey: realm,
                        Description: description));
                }
            }
        }

        return results;
    }

    /// <summary>
    /// Validates a single mapping request against both the refused port set and the live eligible allowlist.
    /// Fails closed with <see cref="UpnpErrorCodes.InvalidPortRefused"/> on any mismatch.
    /// </summary>
    public static bool TryValidate(
        UpnpPortMappingRequest request,
        UpnpAllowlistContext context,
        out string? errorCode,
        out string? errorDetail)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(context);

        if (!string.Equals(request.Protocol, TcpProtocol, StringComparison.Ordinal))
        {
            errorCode = UpnpErrorCodes.InvalidPortRefused;
            errorDetail = $"Protocol '{request.Protocol}' is refused; only TCP is allowed.";
            return false;
        }

        if (!IsValidPort(request.InternalPort) || !IsValidPort(request.ExternalPort))
        {
            errorCode = UpnpErrorCodes.InvalidPortRefused;
            errorDetail = $"Port {request.InternalPort}->{request.ExternalPort} is outside valid TCP range 1..65535.";
            return false;
        }

        var refused = BuildRefusedPorts(context);
        if (refused.Contains(request.InternalPort) || refused.Contains(request.ExternalPort))
        {
            errorCode = UpnpErrorCodes.InvalidPortRefused;
            errorDetail = $"Port {request.InternalPort}->{request.ExternalPort} is explicitly refused by the security allowlist.";
            return false;
        }

        var eligible = ResolveEligible(context);
        var matched = eligible.Any(e =>
            e.InternalPort == request.InternalPort
            && e.ExternalPort == request.ExternalPort
            && string.Equals(e.Protocol, TcpProtocol, StringComparison.Ordinal)
            && string.Equals(e.Role, request.Role, StringComparison.OrdinalIgnoreCase)
            && string.Equals(e.RealmKey, request.RealmKey, StringComparison.OrdinalIgnoreCase));
        if (!matched)
        {
            errorCode = UpnpErrorCodes.InvalidPortRefused;
            errorDetail = $"Port {request.InternalPort}->{request.ExternalPort} ({request.Role}/{request.RealmKey ?? "web"}) is not in the live allowlist.";
            return false;
        }

        errorCode = null;
        errorDetail = null;
        return true;
    }

    /// <summary>Returns whether <paramref name="port"/> is within valid TCP port bounds (1..65535).</summary>
    public static bool IsValidPort(int port) => port is >= 1 and <= 65535;
}
