// The endpoint snapshots of the Realms' server programs (bridge readiness audit, finding 3): each program answers
// /api/internal/endpoints on its admin panel (this computer only) with its endpoints as they are bound: role, server
// id, client variant, players' port, advertised host and port, bridge port, the state of each bind and the reason of
// a failure. The relay maps an advertised port to the bound bridge port of the right Realm with it (RelayRouting), and
// the readiness (RealmReadiness) and the control page show it.
using System.Collections.Concurrent;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;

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

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { NumberHandling = JsonNumberHandling.AllowReadingFromString };

    private readonly ConcurrentDictionary<string, RealmEndpointSnapshot> _snapshots = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, string> _errors = new(StringComparer.Ordinal);
    private readonly Func<IReadOnlyList<RealmSource>> _sources;
    private readonly HttpClient? _http;
    private readonly Func<string?> _token;

    public RealmEndpointCatalog(Func<IReadOnlyList<RealmSource>> sources, HttpClient? http, Func<string?> token)
    {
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

    /// <summary>All fresh snapshots currently held in the catalog.</summary>
    public IReadOnlyList<RealmEndpointSnapshot> CurrentSnapshots() => [.. this.Current()];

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
                    return new RelayEndpoint(snapshot.Realm, endpoint.Role, endpoint.AdvertisedPort, endpoint.PrimaryPort, endpoint.BridgePort);
                }
            }
        }

        return null;
    }

    /// <summary>Reads the snapshots of the enabled Realms again (a disabled one is forgotten).</summary>
    public async Task RefreshAsync(CancellationToken cancellationToken)
    {
        if (this._http is null)
        {
            return;
        }

        foreach (var source in this._sources())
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
