// <copyright file="LiveAlertSubscriptionStore.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Offline;

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.EventAlerts;
using HNMO.Interfaces;

/// <summary>
/// Account-bound Web Push subscription for live character view alerts.
/// </summary>
/// <param name="LoginName">Owning account login name.</param>
/// <param name="Realm">Owning realm key (<c>s6</c>, <c>s9</c>, <c>arena</c>, or <c>classic</c>).</param>
/// <param name="CharacterName">Target character name.</param>
/// <param name="Endpoint">Browser push service HTTPS endpoint (SSRF-allowlisted).</param>
/// <param name="P256dh">Browser P-256 ECDH public key (Base64URL).</param>
/// <param name="Auth">Browser auth secret (Base64URL).</param>
/// <param name="Language">Preferred alert language (<c>en</c> or <c>vi</c>).</param>
/// <param name="Events">Subscribed alert event names (subset of the 8 <see cref="LiveAlertEventType"/> values).</param>
/// <param name="UpdatedUtc">Last update timestamp in UTC.</param>
public sealed record LiveAlertSubscription(
    string LoginName,
    string Realm,
    string CharacterName,
    string Endpoint,
    string P256dh,
    string Auth,
    string Language,
    IReadOnlyList<string> Events,
    DateTimeOffset UpdatedUtc);

/// <summary>
/// Thread-safe, account-bound store for live character view Web Push subscriptions.
/// Reuses <see cref="EventAlertStore.IsPushService"/> SSRF allowlist and persists through <see cref="HnmoStateStore"/>.
/// </summary>
public sealed class LiveAlertSubscriptionStore
{
    /// <summary>Section key inside <see cref="HnmoStateStore"/>.</summary>
    public const string SectionKey = "liveViewAlerts";

    /// <summary>Maximum subscriptions retained across a realm.</summary>
    public const int MaxSubscriptions = 10_000;

    /// <summary>All 8 canonical alert event names accepted by live character view push alerts.</summary>
    public static readonly IReadOnlySet<string> AllowedEventNames = new HashSet<string>(
        Enum.GetNames<LiveAlertEventType>(),
        StringComparer.OrdinalIgnoreCase);

    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = false };
    private static readonly ConcurrentDictionary<string, LiveAlertSubscriptionStore> Shared = new(StringComparer.OrdinalIgnoreCase);

    private readonly object _gate = new();
    private readonly HnmoStateStore? _stateStore;
    private readonly List<LiveAlertSubscription> _subscriptions;

    /// <summary>Returns the shared store for the given realm key.</summary>
    /// <param name="realmKey">Realm key (<c>s6</c>, <c>s9</c>, <c>arena</c>, or <c>classic</c>).</param>
    /// <returns>The store instance.</returns>
    public static LiveAlertSubscriptionStore ForRealm(string realmKey)
        => Shared.GetOrAdd(realmKey, key => new LiveAlertSubscriptionStore(filePath: null, stateStore: HnmoStateStore.OpenForRealm(null, key, SectionKey)));

    /// <summary>Initializes a new instance of the <see cref="LiveAlertSubscriptionStore"/> class.</summary>
    /// <param name="filePath">Optional state file path/key (null for in-memory test instance).</param>
    /// <param name="stateStore">Optional pre-opened <see cref="HnmoStateStore"/>.</param>
    public LiveAlertSubscriptionStore(string? filePath = null, HnmoStateStore? stateStore = null)
    {
        this._stateStore = stateStore ?? (filePath is null ? null : HnmoStateStore.Open(filePath, SectionKey));
        this._subscriptions = this.Load();
    }

    /// <summary>Validates and upserts an account-bound push subscription.</summary>
    /// <param name="subscription">The subscription to store.</param>
    /// <param name="error">Error code when rejected.</param>
    /// <returns><see langword="true"/> when accepted and persisted.</returns>
    public bool TrySubscribe(LiveAlertSubscription subscription, out string? error)
    {
        ArgumentNullException.ThrowIfNull(subscription);
        if (string.IsNullOrWhiteSpace(subscription.LoginName) || string.IsNullOrWhiteSpace(subscription.CharacterName))
        {
            error = LiveErrorCodes.InvalidRequest;
            return false;
        }

        if (!Uri.TryCreate(subscription.Endpoint, UriKind.Absolute, out var uri)
            || uri.Scheme != Uri.UriSchemeHttps
            || !EventAlertStore.IsPushService(uri))
        {
            error = "invalid_push_endpoint";
            return false;
        }

        if (string.IsNullOrWhiteSpace(subscription.P256dh) || string.IsNullOrWhiteSpace(subscription.Auth))
        {
            error = LiveErrorCodes.InvalidRequest;
            return false;
        }

        var normalizedEvents = (subscription.Events ?? [])
            .Where(e => !string.IsNullOrWhiteSpace(e) && AllowedEventNames.Contains(e.Trim()))
            .Select(e => e.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (normalizedEvents.Count == 0)
        {
            normalizedEvents = [.. AllowedEventNames];
        }

        var lang = string.Equals(subscription.Language, "vi", StringComparison.OrdinalIgnoreCase) ? "vi" : "en";
        var normalized = subscription with
        {
            Language = lang,
            Events = normalizedEvents,
            UpdatedUtc = DateTimeOffset.UtcNow,
        };

        lock (this._stateStore?.SyncRoot ?? this._gate)
        {
            this._subscriptions.RemoveAll(s =>
                string.Equals(s.Endpoint, normalized.Endpoint, StringComparison.OrdinalIgnoreCase)
                && string.Equals(s.LoginName, normalized.LoginName, StringComparison.OrdinalIgnoreCase)
                && string.Equals(s.CharacterName, normalized.CharacterName, StringComparison.OrdinalIgnoreCase));
            if (this._subscriptions.Count >= MaxSubscriptions)
            {
                this._subscriptions.RemoveAt(0);
            }

            this._subscriptions.Add(normalized);
            this.Save();
        }

        error = null;
        return true;
    }

    /// <summary>Removes subscriptions owned by <paramref name="loginName"/> matching <paramref name="endpoint"/> (and optional character).</summary>
    /// <param name="loginName">Owning account login name.</param>
    /// <param name="endpoint">Endpoint URL.</param>
    /// <param name="characterName">Optional character filter.</param>
    /// <returns>Number of removed subscriptions.</returns>
    public int Unsubscribe(string loginName, string endpoint, string? characterName = null)
    {
        lock (this._stateStore?.SyncRoot ?? this._gate)
        {
            var removed = this._subscriptions.RemoveAll(s =>
                string.Equals(s.LoginName, loginName, StringComparison.OrdinalIgnoreCase)
                && string.Equals(s.Endpoint, endpoint, StringComparison.OrdinalIgnoreCase)
                && (string.IsNullOrWhiteSpace(characterName)
                    || string.Equals(s.CharacterName, characterName, StringComparison.OrdinalIgnoreCase)));
            if (removed > 0)
            {
                this.Save();
            }

            return removed;
        }
    }

    /// <summary>Lists subscriptions owned by <paramref name="loginName"/> (optionally filtered by character).</summary>
    /// <param name="loginName">Owning account login name.</param>
    /// <param name="characterName">Optional character filter.</param>
    /// <returns>Matching subscriptions (never includes another account's rows).</returns>
    public IReadOnlyList<LiveAlertSubscription> ListForAccount(string loginName, string? characterName = null)
    {
        lock (this._stateStore?.SyncRoot ?? this._gate)
        {
            return this._subscriptions
                .Where(s => string.Equals(s.LoginName, loginName, StringComparison.OrdinalIgnoreCase)
                    && (string.IsNullOrWhiteSpace(characterName)
                        || string.Equals(s.CharacterName, characterName, StringComparison.OrdinalIgnoreCase)))
                .ToList();
        }
    }

    private List<LiveAlertSubscription> Load()
    {
        if (this._stateStore is null)
        {
            return [];
        }

        try
        {
            return this._stateStore.ReadSection<List<LiveAlertSubscription>>(SectionKey, JsonOptions) ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    private void Save()
    {
        this._stateStore?.WriteSection(SectionKey, this._subscriptions, JsonOptions);
    }
}

/// <summary>
/// Per-realm store retaining up to 30 Sydney-calendar days of offline farming history per character.
/// </summary>
public sealed class LiveDailyHistoryStore
{
    /// <summary>Section key inside <see cref="HnmoStateStore"/>.</summary>
    public const string SectionKey = "liveViewHistory";

    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = false };
    private static readonly ConcurrentDictionary<string, LiveDailyHistoryStore> Shared = new(StringComparer.OrdinalIgnoreCase);

    private readonly object _gate = new();
    private readonly HnmoStateStore? _stateStore;
    private readonly Dictionary<string, List<LiveDailyHistoryEntry>> _byCharacter;

    /// <summary>Initializes a new instance of the <see cref="LiveDailyHistoryStore"/> class.</summary>
    /// <param name="filePath">Optional state file path (null for in-memory tests).</param>
    /// <param name="stateStore">Optional pre-opened <see cref="HnmoStateStore"/>.</param>
    public LiveDailyHistoryStore(string? filePath = null, HnmoStateStore? stateStore = null)
    {
        this._stateStore = stateStore ?? (filePath is null ? null : HnmoStateStore.Open(filePath, SectionKey));
        this._byCharacter = this.Load();
    }

    /// <summary>Returns the shared history store for <paramref name="realmKey"/>.</summary>
    /// <param name="realmKey">Realm key.</param>
    /// <returns>The store instance.</returns>
    public static LiveDailyHistoryStore ForRealm(string realmKey)
        => Shared.GetOrAdd(realmKey, key => new LiveDailyHistoryStore(filePath: null, stateStore: HnmoStateStore.OpenForRealm(null, key, SectionKey)));

    /// <summary>Upserts a daily history entry and prunes entries beyond <see cref="LiveCharacterSessionTracker.MaxDailyHistoryDays"/>.</summary>
    /// <param name="loginName">Owning account login name.</param>
    /// <param name="characterName">Character name.</param>
    /// <param name="entry">Daily entry keyed by <c>DateSydney</c>.</param>
    public void Upsert(string loginName, string characterName, LiveDailyHistoryEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        var key = BuildKey(loginName, characterName);
        lock (this._stateStore?.SyncRoot ?? this._gate)
        {
            if (!this._byCharacter.TryGetValue(key, out var list))
            {
                list = [];
                this._byCharacter[key] = list;
            }

            var idx = list.FindIndex(e => string.Equals(e.DateSydney, entry.DateSydney, StringComparison.Ordinal));
            if (idx >= 0)
            {
                list[idx] = entry;
            }
            else
            {
                list.Add(entry);
            }

            if (list.Count > LiveCharacterSessionTracker.MaxDailyHistoryDays)
            {
                list.Sort((a, b) => string.Compare(a.DateSydney, b.DateSydney, StringComparison.Ordinal));
                list.RemoveRange(0, list.Count - LiveCharacterSessionTracker.MaxDailyHistoryDays);
            }

            this.Save();
        }
    }

    /// <summary>Returns up to 30 days of newest-first history for the owned character.</summary>
    /// <param name="loginName">Owning account login name.</param>
    /// <param name="characterName">Character name.</param>
    /// <returns>Daily entries newest first.</returns>
    public IReadOnlyList<LiveDailyHistoryEntry> Get(string loginName, string characterName)
    {
        var key = BuildKey(loginName, characterName);
        lock (this._stateStore?.SyncRoot ?? this._gate)
        {
            return this._byCharacter.TryGetValue(key, out var list)
                ? list.OrderByDescending(e => e.DateSydney, StringComparer.Ordinal).ToList()
                : [];
        }
    }

    private static string BuildKey(string loginName, string characterName)
        => $"{loginName.Trim().ToLowerInvariant()}:{characterName.Trim().ToLowerInvariant()}";

    private Dictionary<string, List<LiveDailyHistoryEntry>> Load()
    {
        if (this._stateStore is null)
        {
            return new(StringComparer.OrdinalIgnoreCase);
        }

        try
        {
            return this._stateStore.ReadSection<Dictionary<string, List<LiveDailyHistoryEntry>>>(SectionKey, JsonOptions)
                   ?? new(StringComparer.OrdinalIgnoreCase);
        }
        catch (JsonException)
        {
            return new(StringComparer.OrdinalIgnoreCase);
        }
    }

    private void Save()
    {
        this._stateStore?.WriteSection(SectionKey, this._byCharacter, JsonOptions);
    }
}

/// <summary>
/// Per-realm host configuration store for <see cref="LiveViewConfig"/> (default VIP tier <c>1</c> per part; <c>0</c> = free).
/// </summary>
public sealed class LiveViewConfigStore
{
    /// <summary>Section key inside <see cref="HnmoStateStore"/>.</summary>
    public const string SectionKey = "liveViewConfig";

    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = false };
    private static readonly ConcurrentDictionary<string, LiveViewConfigStore> Shared = new(StringComparer.OrdinalIgnoreCase);

    private readonly object _gate = new();
    private readonly HnmoStateStore? _stateStore;
    private LiveViewConfig _config;

    /// <summary>Initializes a new instance of the <see cref="LiveViewConfigStore"/> class.</summary>
    /// <param name="filePath">Optional state file path (null for in-memory tests).</param>
    /// <param name="stateStore">Optional pre-opened <see cref="HnmoStateStore"/>.</param>
    public LiveViewConfigStore(string? filePath = null, HnmoStateStore? stateStore = null)
    {
        this._stateStore = stateStore ?? (filePath is null ? null : HnmoStateStore.Open(filePath, SectionKey));
        this._config = this.Load();
    }

    /// <summary>Returns the shared config store for <paramref name="realmKey"/>.</summary>
    /// <param name="realmKey">Realm key.</param>
    /// <returns>The store instance.</returns>
    public static LiveViewConfigStore ForRealm(string realmKey)
        => Shared.GetOrAdd(realmKey, key => new LiveViewConfigStore(filePath: null, stateStore: HnmoStateStore.OpenForRealm(null, key, SectionKey)));

    /// <summary>Gets the active <see cref="LiveViewConfig"/>.</summary>
    /// <returns>Current configuration snapshot.</returns>
    public LiveViewConfig Get()
    {
        lock (this._stateStore?.SyncRoot ?? this._gate)
        {
            return this._config;
        }
    }

    /// <summary>Saves an updated <see cref="LiveViewConfig"/>.</summary>
    /// <param name="config">New configuration.</param>
    public void Save(LiveViewConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);
        lock (this._stateStore?.SyncRoot ?? this._gate)
        {
            this._config = config;
            this._stateStore?.WriteSection(SectionKey, config, JsonOptions);
        }
    }

    private LiveViewConfig Load()
    {
        if (this._stateStore is null)
        {
            return new LiveViewConfig();
        }

        try
        {
            return this._stateStore.ReadSection<LiveViewConfig>(SectionKey, JsonOptions) ?? new LiveViewConfig();
        }
        catch (JsonException)
        {
            return new LiveViewConfig();
        }
    }
}
