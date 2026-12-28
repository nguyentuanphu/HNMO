// The endpoint snapshots of the Realms' server programs (bridge readiness audit, finding 3): each program answers
// /api/internal/endpoints on its admin panel (this computer only) with its endpoints as they are bound: role, server
// id, client variant, players' port, advertised host and port, bridge port, the state of each bind and the reason of
// a failure. The relay maps an advertised port to the bound bridge port of the right Realm with it (RelayRouting), and
// the readiness (RealmReadiness) and the control page show it.
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using HNMO.Interfaces;

/// <summary>One endpoint of a Realm's snapshot.</summary>
internal sealed record RealmEndpointInfo(
    string Role,
    int? ServerId,
    string? ClientVariant,
    string? PrimaryBindAddress,
    int PrimaryPort,
    string? PrimaryState,
    string? AdvertisedHost,
    int AdvertisedPort,
    string? BridgeBindAddress,
    int? BridgePort,
    string? BridgeState,
    string? BridgeError,
    int BridgeAttempts,
    DateTime? BridgeBoundUtc,
    string? PrimaryError = null);

/// <summary>The snapshot of one Realm's server program.</summary>
internal sealed record RealmEndpointSnapshot(
    string Realm,
    int? ProcessId,
    DateTime? ProcessStartedUtc,
    int BridgePortOffset,
    string? BridgePortOffsetError,
    IReadOnlyList<RealmEndpointInfo> Endpoints)
{
    /// <summary>Gets when the snapshot was read.</summary>
    public DateTime FetchedUtc { get; init; } = DateTime.UtcNow;
}

/// <summary>A Realm the catalog asks: its key and admin panel.</summary>
internal sealed record RealmSource(string Realm, string AdminUrl, bool Enabled, int ConnectServerPort);

internal sealed class RealmEndpointCatalog : IRelayEndpointLookup
{
    /// <summary>How old a snapshot may be for the relay's allowlist; an older one (the program stopped) isn't used.</summary>
    public static readonly TimeSpan MaximumAge = TimeSpan.FromMinutes(2);

    /// <summary>The key of the Shared Host's snapshot (the standalone layout), which is not a Realm.</summary>
    public const string SharedHostKey = "shared";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { NumberHandling = JsonNumberHandling.AllowReadingFromString };

    private readonly ConcurrentDictionary<string, RealmEndpointSnapshot> _snapshots = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, string> _errors = new(StringComparer.Ordinal);
    private readonly Func<IReadOnlyList<RealmSource>> _sources;
    private readonly HttpClient? _http;
    private readonly Func<string?> _token;
    private readonly Func<RealmSource?>? _sharedHost;

    public RealmEndpointCatalog(Func<IReadOnlyList<RealmSource>> sources, HttpClient? http, Func<string?> token, Func<RealmSource?>? sharedHost = null)
    {
        this._sharedHost = sharedHost;
        this._sources = sources;
        this._http = http;
        this._token = token;
    }

    public IReadOnlyList<RealmSource> Sources => this._sources();

    /// <summary>Gets what is told about each snapshot which was read.</summary>
    public Action<RealmEndpointSnapshot>? SnapshotRead { get; init; }

    /// <inheritdoc/>
    public bool HasSnapshot => this.Current().Any();

    /// <summary>The snapshot of a Realm, if one was read.</summary>
    public RealmEndpointSnapshot? Get(string realm) => this._snapshots.TryGetValue(realm, out var snapshot) ? snapshot : null;

    /// <summary>All fresh snapshots currently held in the catalog; each Realm's with its connect servers on the Shared Host.</summary>
    public IReadOnlyList<RealmEndpointSnapshot> CurrentSnapshots()
    {
        var current = this.Current().ToList();
        var shared = current.FirstOrDefault(s => s.Realm == SharedHostKey);
        return [.. current.Select(s => s == shared ? s : s with { Endpoints = this.WithSharedHost(s, shared) })];
    }

    /// <summary>The endpoints of a Realm: those of its own program and, in the standalone layout, its connect servers on the Shared Host.</summary>
    /// <param name="realm">The Realm.</param>
    /// <returns>The endpoints; empty as long as the Realm's own program didn't answer.</returns>
    public IReadOnlyList<RealmEndpointInfo> EndpointsOf(string realm)
        => this.Get(realm) is { } snapshot ? this.WithSharedHost(snapshot, this.Get(SharedHostKey)) : [];

    /// <summary>Why the last read of a Realm's snapshot failed, if it did.</summary>
    public string? ErrorOf(string realm) => this._errors.TryGetValue(realm, out var error) ? error : null;

    /// <summary>Sets a Realm's snapshot (as read, or in tests).</summary>
    public void Set(RealmEndpointSnapshot snapshot)
    {
        this._snapshots[snapshot.Realm] = snapshot;
        this._errors.TryRemove(snapshot.Realm, out _);
        this.SnapshotRead?.Invoke(snapshot);
    }

    /// <summary>Forgets a Realm (it was disabled).</summary>
    public void Remove(string realm)
    {
        this._snapshots.TryRemove(realm, out _);
        this._errors.TryRemove(realm, out _);
    }

    /// <inheritdoc/>
    public RelayEndpoint? FindAdvertised(int advertisedPort)
    {
        foreach (var snapshot in this.Current())
        {
            foreach (var endpoint in snapshot.Endpoints)
            {
                if (endpoint.AdvertisedPort == advertisedPort)
                {
                    return new RelayEndpoint(this.RealmOf(snapshot, advertisedPort), endpoint.Role, endpoint.AdvertisedPort, endpoint.PrimaryPort, endpoint.BridgePort);
                }
            }
        }

        return null;
    }

    /// <summary>The endpoint the Shared Host holds on a port (a Realm's connect server in the standalone layout).</summary>
    public RealmEndpointInfo? FindOnSharedHost(int advertisedPort) =>
        this.Get(SharedHostKey)?.Endpoints.FirstOrDefault(e => e.AdvertisedPort == advertisedPort);

    /// <summary>Reads the snapshots of the enabled Realms again (a disabled one is forgotten).</summary>
    public async Task RefreshAsync(CancellationToken cancellationToken)
    {
        if (this._http is null)
        {
            return;
        }

        var sources = this._sources().ToList();
        if (this._sharedHost?.Invoke() is { } sharedHost)
        {
            sources.Add(sharedHost);
        }
        else
        {
            this.Remove(SharedHostKey);
        }

        foreach (var source in sources)
        {
            if (!source.Enabled)
            {
                this.Remove(source.Realm);
                continue;
            }

            try
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                timeout.CancelAfter(TimeSpan.FromSeconds(3));
                using var request = new HttpRequestMessage(HttpMethod.Get, source.AdminUrl.TrimEnd('/') + "/api/internal/endpoints");
                if (this._token() is { Length: > 0 } token)
                {
                    request.Headers.TryAddWithoutValidation("X-HNMO-Host-Token", token);
                }

                using var response = await this._http.SendAsync(request, timeout.Token).ConfigureAwait(false);
                if (!response.IsSuccessStatusCode)
                {
                    this._errors[source.Realm] = $"admin panel answered {(int)response.StatusCode}";
                    continue;
                }

                var body = await response.Content.ReadFromJsonAsync<SnapshotBody>(Json, timeout.Token).ConfigureAwait(false);
                if (body is null)
                {
                    this._errors[source.Realm] = "empty snapshot";
                    continue;
                }

                this.Set(new RealmEndpointSnapshot(
                    source.Realm,
                    body.ProcessId,
                    body.ProcessStartedUtc,
                    body.BridgePortOffset,
                    body.BridgePortOffsetError,
                    body.Endpoints ?? []));
            }
            catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or JsonException or NotSupportedException)
            {
                if (cancellationToken.IsCancellationRequested)
                {
                    return;
                }

                this._errors[source.Realm] = ex is OperationCanceledException ? "admin panel didn't answer in 3 s" : ex.Message;
            }
        }
    }

    private IReadOnlyList<RealmEndpointInfo> WithSharedHost(RealmEndpointSnapshot own, RealmEndpointSnapshot? shared)
        => shared is null ? own.Endpoints : [.. own.Endpoints, .. shared.Endpoints.Where(e => this.OwnerOf(e.PrimaryPort) == own.Realm)];

    // Each season has its connect port, the one before it and the port of the classic client. A connect server which the
    // host added on another port is in the database of Season 6.3.
    private string OwnerOf(int port)
        => this._sources().FirstOrDefault(s =>
               port == s.ConnectServerPort
               || port == s.ConnectServerPort - 1
               || port == PortReservation.ClassicClientPort + HnmoSeasonInstance.PortOffsetFor(s.Realm))?.Realm
           ?? HnmoSeasonInstance.SeasonSix;

    // A connect server on the Shared Host belongs to the Realm whose connect port it listens on.
    private string RealmOf(RealmEndpointSnapshot snapshot, int advertisedPort) =>
        snapshot.Realm == SharedHostKey
            ? this._sources().FirstOrDefault(s => s.ConnectServerPort == advertisedPort)?.Realm ?? snapshot.Realm
            : snapshot.Realm;

    private IEnumerable<RealmEndpointSnapshot> Current()
    {
        var now = DateTime.UtcNow;
        return this._snapshots.Values.Where(s => now - s.FetchedUtc <= MaximumAge);
    }

    private sealed class SnapshotBody
    {
        public string? Realm { get; set; }

        public int? ProcessId { get; set; }

        public DateTime? ProcessStartedUtc { get; set; }

        public int BridgePortOffset { get; set; }

        public string? BridgePortOffsetError { get; set; }

        public List<RealmEndpointInfo>? Endpoints { get; set; }
    }
}
