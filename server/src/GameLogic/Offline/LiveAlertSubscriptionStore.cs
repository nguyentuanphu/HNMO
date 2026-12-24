// <copyright file="LiveAlertSubscriptionStore.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Offline;

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.EventAlerts;
using HNMO.Interfaces;
using HNMO.Persistence;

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
    DateTimeOffset UpdatedUtc,
    DateTime? ReportedVipEndUtc = null);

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

    /// <summary>Maximum subscriptions retained per account on a realm.</summary>
    public const int MaxSubscriptionsPerAccount = 20;

    /// <summary>Maximum allowed push endpoint URL length.</summary>
    public const int MaxEndpointLength = 1024;

    /// <summary>Maximum allowed encoded push key length.</summary>
    public const int MaxKeyLength = 256;

    /// <summary>Maximum allowed event entries per subscription.</summary>
    public const int MaxEventsPerSubscription = 10;

    /// <summary>Time-to-live after which stale subscriptions are pruned.</summary>
    public static readonly TimeSpan SubscriptionTtl = TimeSpan.FromDays(90);

    /// <summary>All 8 canonical alert event names accepted by live character view push alerts.</summary>
    public static readonly IReadOnlySet<string> AllowedEventNames = new HashSet<string>(
        Enum.GetNames<LiveAlertEventType>(),
        StringComparer.OrdinalIgnoreCase);

    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = false };
    private static readonly ConcurrentDictionary<string, LiveAlertSubscriptionStore> Shared = new(StringComparer.OrdinalIgnoreCase);

    private readonly object _gate = new();
    private readonly HnmoStateStore? _stateStore;
    private readonly Func<bool> _isFeatureAllowed;
    private readonly List<LiveAlertSubscription> _subscriptions;

    /// <summary>What <see cref="_subscriptions"/> holds, for the readers in the game: they must not wait while the state file is written.</summary>
    private volatile IReadOnlyList<LiveAlertSubscription> _snapshot;

    /// <summary>Optional test hook overriding the base state file path used by <see cref="ForRealm"/>.</summary>
    internal static Func<string, string?>? DefaultStateFilePathProviderForTests { get; set; }

    /// <summary>Returns the shared store for the given realm key.</summary>
    /// <param name="realmKey">Realm key (<c>s6</c>, <c>s9</c>, <c>arena</c>, or <c>classic</c>).</param>
    /// <returns>The store instance.</returns>
    public static LiveAlertSubscriptionStore ForRealm(string realmKey)
    {
        if (!LiveCharacterViewLimits.TryNormalizeCanonicalRealm(realmKey, out var canonical))
        {
            throw new ArgumentException($"Invalid realm key '{realmKey}'.", nameof(realmKey));
        }

        return Shared.GetOrAdd(canonical, key =>
        {
            var basePath = DefaultStateFilePathProviderForTests?.Invoke(key)
                           ?? Path.Combine(AppContext.BaseDirectory, "save", HnmoStateStore.StateFileName);
            return new LiveAlertSubscriptionStore(filePath: null, stateStore: HnmoStateStore.OpenForRealm(basePath, key, SectionKey));
        });
    }

    /// <summary>Initializes a new instance of the <see cref="LiveAlertSubscriptionStore"/> class.</summary>
    /// <param name="filePath">Optional state file path/key (null for in-memory test instance).</param>
    /// <param name="stateStore">Optional pre-opened <see cref="HnmoStateStore"/>.</param>
    /// <param name="isFeatureAllowed">Optional Layer-2 Hub feature gate predicate (defaults to <c>ultimate-autoplay:live-view</c>).</param>
    public LiveAlertSubscriptionStore(
        string? filePath = null,
        HnmoStateStore? stateStore = null,
        Func<bool>? isFeatureAllowed = null)
    {
        this._stateStore = stateStore ?? (filePath is null ? null : HnmoStateStore.Open(filePath, SectionKey));
        this._isFeatureAllowed = isFeatureAllowed ?? (static () => HubFeatureGate.Default.IsFeatureAllowed("ultimate-autoplay:live-view"));
        this._subscriptions = this.Load();
        this._snapshot = [.. this._subscriptions];
    }

    /// <summary>Validates and upserts an account-bound push subscription.</summary>
    /// <param name="subscription">The subscription to store.</param>
    /// <param name="error">Error code when rejected.</param>
    /// <param name="nowUtc">Optional clock override for deterministic tests.</param>
    /// <returns><see langword="true"/> when accepted and persisted.</returns>
    public bool TrySubscribe(LiveAlertSubscription subscription, out string? error, DateTimeOffset? nowUtc = null)
    {
        ArgumentNullException.ThrowIfNull(subscription);
        if (!this._isFeatureAllowed())
        {
            error = LiveErrorCodes.FeatureNotLicensed;
            return false;
        }

        var loginName = subscription.LoginName?.Trim() ?? string.Empty;
        var characterName = subscription.CharacterName?.Trim() ?? string.Empty;
        if (loginName.Length is 0 or > LiveCharacterViewLimits.MaxLoginNameLength
            || characterName.Length is 0 or > LiveCharacterViewLimits.MaxCharacterNameLength
            || !LiveCharacterViewLimits.TryNormalizeCanonicalRealm(subscription.Realm, out var canonicalRealm))
        {
            error = LiveErrorCodes.InvalidRequest;
            return false;
        }

        var rawEndpoint = subscription.Endpoint?.Trim() ?? string.Empty;
        if (rawEndpoint.Length is 0 or > MaxEndpointLength
            || !Uri.TryCreate(rawEndpoint, UriKind.Absolute, out var uri)
            || uri.Scheme != Uri.UriSchemeHttps
            || !string.IsNullOrEmpty(uri.UserInfo)
            || !EventAlertStore.IsPushService(uri))
        {
            error = LiveErrorCodes.InvalidPushEndpoint;
            return false;
        }

        var normalizedEndpoint = uri.AbsoluteUri;
        if (normalizedEndpoint.Length > MaxEndpointLength)
        {
            error = LiveErrorCodes.InvalidPushEndpoint;
            return false;
        }

        var p256dh = subscription.P256dh?.Trim() ?? string.Empty;
        var auth = subscription.Auth?.Trim() ?? string.Empty;
        if (p256dh.Length is 0 or > MaxKeyLength
            || auth.Length is 0 or > MaxKeyLength
            || !TryDecodeBase64Url(p256dh, out var p256Bytes)
            || p256Bytes.Length != 65
            || p256Bytes[0] != 0x04
            || !TryDecodeBase64Url(auth, out var authBytes)
            || authBytes.Length != 16)
        {
            error = LiveErrorCodes.InvalidRequest;
            return false;
        }

        List<string> normalizedEvents;
        if (subscription.Events is null || subscription.Events.Count == 0)
        {
            normalizedEvents = [.. AllowedEventNames];
        }
        else
        {
            if (subscription.Events.Count > MaxEventsPerSubscription)
            {
                error = LiveErrorCodes.InvalidRequest;
                return false;
            }

            normalizedEvents = [];
            foreach (var rawEvent in subscription.Events)
            {
                var trimmedEvent = rawEvent?.Trim();
                if (string.IsNullOrEmpty(trimmedEvent) || !AllowedEventNames.Contains(trimmedEvent))
                {
                    error = LiveErrorCodes.InvalidRequest;
                    return false;
                }

                if (!normalizedEvents.Contains(trimmedEvent, StringComparer.OrdinalIgnoreCase))
                {
                    normalizedEvents.Add(trimmedEvent);
                }
            }

            if (normalizedEvents.Count == 0)
            {
                error = LiveErrorCodes.InvalidRequest;
                return false;
            }
        }

        var lang = string.Equals(subscription.Language?.Trim(), "vi", StringComparison.OrdinalIgnoreCase) ? "vi" : "en";
        var now = nowUtc ?? DateTimeOffset.UtcNow;
        var normalized = new LiveAlertSubscription(
            loginName,
            canonicalRealm,
            characterName,
            normalizedEndpoint,
            p256dh,
            auth,
            lang,
            normalizedEvents,
            now);

        lock (this._stateStore?.SyncRoot ?? this._gate)
        {
            var pruned = this.PruneExpiredUnsafe(now);
            var existingIndex = this._subscriptions.FindIndex(s =>
                string.Equals(s.Endpoint, normalized.Endpoint, StringComparison.OrdinalIgnoreCase)
                && string.Equals(s.LoginName, normalized.LoginName, StringComparison.OrdinalIgnoreCase)
                && string.Equals(s.CharacterName, normalized.CharacterName, StringComparison.OrdinalIgnoreCase));

            if (existingIndex >= 0)
            {
                this._subscriptions[existingIndex] = normalized with { ReportedVipEndUtc = this._subscriptions[existingIndex].ReportedVipEndUtc };
            }
            else
            {
                var accountCount = this._subscriptions.Count(s => string.Equals(s.LoginName, normalized.LoginName, StringComparison.OrdinalIgnoreCase));
                if (accountCount >= MaxSubscriptionsPerAccount || this._subscriptions.Count >= MaxSubscriptions)
                {
                    if (pruned > 0)
                    {
                        this.Save();
                    }

                    error = LiveErrorCodes.SubscriptionLimitReached;
                    return false;
                }

                this._subscriptions.Add(normalized);
            }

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
        var trimmedLogin = loginName?.Trim() ?? string.Empty;
        var trimmedEndpoint = endpoint?.Trim() ?? string.Empty;
        if (Uri.TryCreate(trimmedEndpoint, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps)
        {
            trimmedEndpoint = uri.AbsoluteUri;
        }

        var trimmedCharacter = string.IsNullOrWhiteSpace(characterName) ? null : characterName.Trim();
        lock (this._stateStore?.SyncRoot ?? this._gate)
        {
            var removed = this._subscriptions.RemoveAll(s =>
                string.Equals(s.LoginName, trimmedLogin, StringComparison.OrdinalIgnoreCase)
                && string.Equals(s.Endpoint, trimmedEndpoint, StringComparison.OrdinalIgnoreCase)
                && (trimmedCharacter is null
                    || string.Equals(s.CharacterName, trimmedCharacter, StringComparison.OrdinalIgnoreCase)));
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
    /// <param name="nowUtc">Optional clock override for the TTL.</param>
    /// <returns>Matching subscriptions (never includes another account's rows).</returns>
    public IReadOnlyList<LiveAlertSubscription> ListForAccount(string loginName, string? characterName = null, DateTimeOffset? nowUtc = null)
    {
        var trimmedLogin = loginName?.Trim() ?? string.Empty;
        var trimmedCharacter = string.IsNullOrWhiteSpace(characterName) ? null : characterName.Trim();
        var now = nowUtc ?? DateTimeOffset.UtcNow;
        return this._snapshot
            .Where(s => string.Equals(s.LoginName, trimmedLogin, StringComparison.OrdinalIgnoreCase)
                && (trimmedCharacter is null
                    || string.Equals(s.CharacterName, trimmedCharacter, StringComparison.OrdinalIgnoreCase))
                && !IsExpired(s, now))
            .ToList();
    }

    /// <summary>
    /// Lists the subscriptions of all accounts for one kind of alert.
    /// </summary>
    /// <param name="type">The kind of the alert.</param>
    /// <returns>The subscriptions.</returns>
    public IReadOnlyList<LiveAlertSubscription> ListForEvent(LiveAlertEventType type)
    {
        return this._snapshot.Where(s => s.Events.Contains(type.ToString(), StringComparer.OrdinalIgnoreCase)).ToList();
    }

    /// <summary>
    /// Removes a browser which doesn't take messages anymore.
    /// </summary>
    /// <param name="endpoint">The address of the browser.</param>
    public void RemoveEndpoint(string endpoint)
    {
        lock (this._stateStore?.SyncRoot ?? this._gate)
        {
            if (this._subscriptions.RemoveAll(s => string.Equals(s.Endpoint, endpoint, StringComparison.Ordinal)) > 0)
            {
                this.Save();
            }
        }
    }

    /// <summary>
    /// Remembers that the end of the VIP is reported, for all characters of the account on the same browser.
    /// </summary>
    /// <param name="subscription">The subscription.</param>
    /// <param name="untilUtc">The end of the VIP.</param>
    /// <returns><c>true</c>, if it wasn't reported before.</returns>
    public bool TryMarkEndOfVip(LiveAlertSubscription subscription, DateTime untilUtc)
    {
        ArgumentNullException.ThrowIfNull(subscription);
        lock (this._stateStore?.SyncRoot ?? this._gate)
        {
            var isNew = false;
            var isReported = false;
            for (var i = 0; i < this._subscriptions.Count; i++)
            {
                var current = this._subscriptions[i];
                if (!string.Equals(current.Endpoint, subscription.Endpoint, StringComparison.Ordinal)
                    || !string.Equals(current.LoginName, subscription.LoginName, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (current.ReportedVipEndUtc == untilUtc)
                {
                    isReported = true;
                    continue;
                }

                this._subscriptions[i] = current with { ReportedVipEndUtc = untilUtc };
                isNew = true;
            }

            if (isNew)
            {
                this.Save();
            }

            return isNew && !isReported;
        }
    }

    private static bool TryDecodeBase64Url(string input, out byte[] bytes)
    {
        bytes = [];
        if (string.IsNullOrEmpty(input))
        {
            return false;
        }

        foreach (var ch in input)
        {
            var ok = ch is (>= 'A' and <= 'Z') or (>= 'a' and <= 'z') or (>= '0' and <= '9') or '-' or '_';
            if (!ok)
            {
                return false;
            }
        }

        var rem = input.Length % 4;
        if (rem == 1)
        {
            return false;
        }

        var padded = input.Replace('-', '+').Replace('_', '/');
        if (rem > 0)
        {
            padded = padded.PadRight(padded.Length + (4 - rem), '=');
        }

        try
        {
            bytes = Convert.FromBase64String(padded);
            return true;
        }
        catch (FormatException)
        {
            return false;
        }
    }

    private static bool IsExpired(LiveAlertSubscription subscription, DateTimeOffset nowUtc) => nowUtc - subscription.UpdatedUtc > SubscriptionTtl;

    private int PruneExpiredUnsafe(DateTimeOffset nowUtc)
        => this._subscriptions.RemoveAll(s => IsExpired(s, nowUtc));

    private List<LiveAlertSubscription> Load()
    {
        if (this._stateStore is null)
        {
            return [];
        }

        try
        {
            var loaded = this._stateStore.ReadSection<List<LiveAlertSubscription>>(SectionKey, JsonOptions) ?? [];
            var now = DateTimeOffset.UtcNow;
            loaded.RemoveAll(s => s is null || now - s.UpdatedUtc > SubscriptionTtl);
            return loaded;
        }
        catch (JsonException)
        {
            return [];
        }
    }

    private void Save()
    {
        this._snapshot = [.. this._subscriptions];
        this._stateStore?.WriteSection(SectionKey, this._subscriptions, JsonOptions);
    }
}

/// <summary>
/// The saved history of one character. It is public, because the names of its properties are the names in the saved file.
/// </summary>
/// <param name="LoginName">The login name of the account.</param>
/// <param name="CharacterName">The name of the character.</param>
/// <param name="Entries">The days.</param>
public sealed record LiveCharacterHistoryEntry(string LoginName, string CharacterName, List<LiveDailyHistoryEntry> Entries);

/// <summary>
/// Per-realm store retaining up to 30 Sydney-calendar days of offline farming history per character.
/// It works in memory; <see cref="SaveChanges"/> writes one database row per changed character. So it's part of the
/// database of the season and of its backups, and it never shares a lock with the state file.
/// </summary>
public sealed class LiveDailyHistoryStore
{
    /// <summary>The feature of the rows, see <see cref="HnmoFeatureRow"/>.</summary>
    public const string FeatureKey = "liveViewHistory";

    /// <summary>Maximum distinct characters retained in one realm history store.</summary>
    public const int MaxCharacters = 10_000;

    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = false };
    private static readonly ConcurrentDictionary<string, LiveDailyHistoryStore> Shared = new(StringComparer.OrdinalIgnoreCase);

    private readonly object _gate = new();
    private readonly object _saveGate = new();
    private readonly IHnmoPlayerStateRowBackend _rows;
    private readonly HashSet<(string Login, string Character)> _changed = [];
    private readonly Dictionary<(string Login, string Character), List<LiveDailyHistoryEntry>> _byCharacter;

    /// <summary>Initializes a new instance of the <see cref="LiveDailyHistoryStore"/> class.</summary>
    /// <param name="rows">The rows of the season's database (null for in-memory tests).</param>
    public LiveDailyHistoryStore(IHnmoPlayerStateRowBackend? rows = null)
    {
        this._rows = rows ?? HnmoPlayerStateRowStoreRegistry.GetBackend(null);
        this._byCharacter = this.Load();
    }

    /// <summary>Returns the shared history store for <paramref name="realmKey"/>.</summary>
    /// <param name="realmKey">Realm key.</param>
    /// <returns>The store instance.</returns>
    public static LiveDailyHistoryStore ForRealm(string realmKey)
    {
        if (!LiveCharacterViewLimits.TryNormalizeCanonicalRealm(realmKey, out var canonical))
        {
            throw new ArgumentException($"Invalid realm key '{realmKey}'.", nameof(realmKey));
        }

        return Shared.GetOrAdd(canonical, key =>
        {
            var basePath = LiveAlertSubscriptionStore.DefaultStateFilePathProviderForTests?.Invoke(key)
                           ?? Path.Combine(AppContext.BaseDirectory, "save", HnmoStateStore.StateFileName);
            return new LiveDailyHistoryStore(HnmoPlayerStateRowStoreRegistry.GetBackend(HnmoStateStore.ResolveRealmStateFilePath(basePath, key)));
        });
    }

    /// <summary>Upserts a daily history entry and prunes entries beyond <see cref="LiveCharacterSessionTracker.MaxDailyHistoryDays"/> days.</summary>
    /// <param name="loginName">Owning account login name.</param>
    /// <param name="characterName">Character name.</param>
    /// <param name="entry">Daily entry keyed by <c>DateSydney</c> (<c>yyyy-MM-dd</c>).</param>
    /// <param name="todaySydney">Optional Sydney date override for deterministic tests.</param>
    public void Upsert(string loginName, string characterName, LiveDailyHistoryEntry entry, DateOnly? todaySydney = null)
    {
        ArgumentNullException.ThrowIfNull(entry);
        var trimmedLogin = loginName?.Trim() ?? string.Empty;
        var trimmedCharacter = characterName?.Trim() ?? string.Empty;
        if (trimmedLogin.Length is 0 or > LiveCharacterViewLimits.MaxLoginNameLength
            || trimmedCharacter.Length is 0 or > LiveCharacterViewLimits.MaxCharacterNameLength)
        {
            throw new ArgumentException("Login name and character name must be 1–10 characters.");
        }

        if (!TryParseSydneyDate(entry.DateSydney, out var entryDate))
        {
            throw new ArgumentException($"Invalid DateSydney value '{entry.DateSydney}'. Expected yyyy-MM-dd.", nameof(entry));
        }

        var today = todaySydney ?? GetCurrentSydneyDate();
        var cutoff = today.AddDays(-(LiveCharacterSessionTracker.MaxDailyHistoryDays - 1));
        if (entryDate < cutoff)
        {
            return;
        }

        var key = BuildKey(trimmedLogin, trimmedCharacter);
        lock (this._gate)
        {
            this.PruneAllByAgeUnsafe(cutoff);

            if (!this._byCharacter.TryGetValue(key, out var list))
            {
                if (this._byCharacter.Count >= MaxCharacters)
                {
                    return;
                }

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

            PruneListUnsafe(list, cutoff);
            this._changed.Add(key);
        }
    }

    /// <summary>
    /// Adds new values to the days which are known already.
    /// </summary>
    /// <param name="additions">The new values.</param>
    /// <param name="todaySydney">The current day.</param>
    public void AddMany(IEnumerable<(string LoginName, string CharacterName, LiveDailyHistoryEntry Day)> additions, DateOnly? todaySydney = null)
    {
        ArgumentNullException.ThrowIfNull(additions);
        var cutoff = (todaySydney ?? GetCurrentSydneyDate()).AddDays(-(LiveCharacterSessionTracker.MaxDailyHistoryDays - 1));
        lock (this._gate)
        {
            this.PruneAllByAgeUnsafe(cutoff);
            foreach (var (loginName, characterName, day) in additions)
            {
                if (!TryParseSydneyDate(day.DateSydney, out var date) || date < cutoff)
                {
                    continue;
                }

                var key = BuildKey(loginName, characterName);
                if (!this._byCharacter.TryGetValue(key, out var list))
                {
                    if (this._byCharacter.Count >= MaxCharacters)
                    {
                        continue;
                    }

                    this._byCharacter[key] = list = [];
                }

                var index = list.FindIndex(e => string.Equals(e.DateSydney, day.DateSydney, StringComparison.Ordinal));
                if (index < 0)
                {
                    list.Add(day);
                }
                else
                {
                    var saved = list[index];
                    list[index] = new LiveDailyHistoryEntry(
                        saved.DateSydney,
                        saved.ExpGained + day.ExpGained,
                        saved.ZenGained + day.ZenGained,
                        saved.ZenSpent + day.ZenSpent,
                        saved.Kills + day.Kills,
                        saved.Deaths + day.Deaths,
                        saved.RareDrops + day.RareDrops,
                        saved.ActiveSeconds + day.ActiveSeconds);
                }

                this._changed.Add(key);
            }
        }
    }

    /// <summary>
    /// Writes the characters which changed since the last call. It waits for the database, so it's never called by
    /// something which the game waits for. When it fails, the next call writes the same characters again.
    /// </summary>
    /// <returns>The number of written characters.</returns>
    public int SaveChanges()
    {
        lock (this._saveGate)
        {
            List<(string Login, string Character)> keys;
            List<HnmoFeatureRow> upserts = [];
            List<(string Feature, string ScopeId)> deletes = [];
            lock (this._gate)
            {
                keys = [.. this._changed];
                this._changed.Clear();
                foreach (var key in keys)
                {
                    if (this._byCharacter.TryGetValue(key, out var days))
                    {
                        var payload = JsonSerializer.Serialize(new LiveCharacterHistoryEntry(key.Login, key.Character, days), JsonOptions);
                        upserts.Add(new HnmoFeatureRow(FeatureKey, BuildScopeId(key), payload, DateTime.UtcNow));
                    }
                    else
                    {
                        deletes.Add((FeatureKey, BuildScopeId(key)));
                    }
                }
            }

            if (keys.Count == 0)
            {
                return 0;
            }

            try
            {
                this._rows.UpsertBatch(upserts, deletes);
            }
            catch
            {
                lock (this._gate)
                {
                    this._changed.UnionWith(keys);
                }

                throw;
            }

            return keys.Count;
        }
    }

    /// <summary>Returns up to 30 days of newest-first history for the owned character.</summary>
    /// <param name="loginName">Owning account login name.</param>
    /// <param name="characterName">Character name.</param>
    /// <param name="todaySydney">Optional Sydney date override for deterministic tests.</param>
    /// <returns>Daily entries newest first.</returns>
    public IReadOnlyList<LiveDailyHistoryEntry> Get(string loginName, string characterName, DateOnly? todaySydney = null)
    {
        var key = BuildKey(loginName ?? string.Empty, characterName ?? string.Empty);
        var cutoff = (todaySydney ?? GetCurrentSydneyDate()).AddDays(-(LiveCharacterSessionTracker.MaxDailyHistoryDays - 1));
        lock (this._gate)
        {
            this.PruneAllByAgeUnsafe(cutoff);
            return this._byCharacter.TryGetValue(key, out var list)
                ? list.OrderByDescending(e => e.DateSydney, StringComparer.Ordinal).ToList()
                : [];
        }
    }

    private static (string Login, string Character) BuildKey(string loginName, string characterName)
        => (loginName.Trim().ToLowerInvariant(), characterName.Trim().ToLowerInvariant());

    // With the length in front, "a:b" with "c" is something else than "a" with "b:c".
    private static string BuildScopeId((string Login, string Character) key)
        => string.Create(CultureInfo.InvariantCulture, $"{key.Login.Length}:{key.Login}:{key.Character}");

    private static bool TryParseSydneyDate(string? dateText, out DateOnly parsed)
        => DateOnly.TryParseExact(dateText, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out parsed);

    private static DateOnly GetCurrentSydneyDate()
        => DateOnly.ParseExact(LiveCharacterSessionTracker.ToSydneyDateKey(DateTimeOffset.UtcNow), "yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static void PruneListUnsafe(List<LiveDailyHistoryEntry> list, DateOnly cutoff)
    {
        list.RemoveAll(e => !TryParseSydneyDate(e.DateSydney, out var d) || d < cutoff);
        if (list.Count > LiveCharacterSessionTracker.MaxDailyHistoryDays)
        {
            list.Sort((a, b) => string.Compare(a.DateSydney, b.DateSydney, StringComparison.Ordinal));
            list.RemoveRange(0, list.Count - LiveCharacterSessionTracker.MaxDailyHistoryDays);
        }
    }

    private void PruneAllByAgeUnsafe(DateOnly cutoff)
    {
        List<(string Login, string Character)>? emptyKeys = null;
        foreach (var (k, list) in this._byCharacter)
        {
            var before = list.Count;
            PruneListUnsafe(list, cutoff);
            if (list.Count != before)
            {
                this._changed.Add(k);
            }

            if (list.Count == 0)
            {
                emptyKeys ??= [];
                emptyKeys.Add(k);
            }
        }

        if (emptyKeys is not null)
        {
            foreach (var k in emptyKeys)
            {
                this._byCharacter.Remove(k);
                this._changed.Add(k);
            }
        }
    }

    private Dictionary<(string Login, string Character), List<LiveDailyHistoryEntry>> Load()
    {
        var result = new Dictionary<(string Login, string Character), List<LiveDailyHistoryEntry>>();
        var cutoff = GetCurrentSydneyDate().AddDays(-(LiveCharacterSessionTracker.MaxDailyHistoryDays - 1));
        foreach (var row in this._rows.LoadAll(FeatureKey))
        {
            LiveCharacterHistoryEntry? record;
            try
            {
                record = JsonSerializer.Deserialize<LiveCharacterHistoryEntry>(row.PayloadJson, JsonOptions);
            }
            catch (JsonException)
            {
                // One damaged row doesn't cost the history of the others.
                continue;
            }

            if (record is null || string.IsNullOrWhiteSpace(record.LoginName) || string.IsNullOrWhiteSpace(record.CharacterName))
            {
                continue;
            }

            var key = BuildKey(record.LoginName, record.CharacterName);
            var entries = record.Entries ?? [];
            var savedDays = entries.Count;
            PruneListUnsafe(entries, cutoff);
            if (entries.Count != savedDays)
            {
                this._changed.Add(key);
            }

            if (entries.Count > 0)
            {
                result[key] = entries;
            }
        }

        return result;
    }
}

/// <summary>
/// Per-realm host configuration store for <see cref="LiveViewConfig"/> (default VIP tier <c>1</c> per part; <c>0</c> = free).
/// </summary>
public sealed class LiveViewConfigStore
{
    /// <summary>Section key inside <see cref="HnmoStateStore"/>.</summary>
    public const string SectionKey = "liveViewConfig";

    /// <summary>How often the file is looked at for a change from outside.</summary>
    internal static readonly TimeSpan FileCheckInterval = TimeSpan.FromSeconds(5);

    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = false };
    private static readonly ConcurrentDictionary<string, LiveViewConfigStore> Shared = new(StringComparer.OrdinalIgnoreCase);

    private readonly object _gate = new();
    private readonly HnmoStateStore? _stateStore;
    private volatile LiveViewConfig _config;
    private DateTime _fileTimeUtc;
    private long _nextFileCheck;

    /// <summary>Initializes a new instance of the <see cref="LiveViewConfigStore"/> class.</summary>
    /// <param name="filePath">Optional state file path (null for in-memory tests).</param>
    /// <param name="stateStore">Optional pre-opened <see cref="HnmoStateStore"/>.</param>
    public LiveViewConfigStore(string? filePath = null, HnmoStateStore? stateStore = null)
    {
        this._stateStore = stateStore ?? (filePath is null ? null : HnmoStateStore.Open(filePath, SectionKey));
        this._fileTimeUtc = this.ReadFileTime();
        this._config = this.Load();
        this._nextFileCheck = Environment.TickCount64 + (long)FileCheckInterval.TotalMilliseconds;
    }

    /// <summary>Returns the shared config store for <paramref name="realmKey"/>.</summary>
    /// <param name="realmKey">Realm key.</param>
    /// <returns>The store instance.</returns>
    public static LiveViewConfigStore ForRealm(string realmKey)
    {
        if (!LiveCharacterViewLimits.TryNormalizeCanonicalRealm(realmKey, out var canonical))
        {
            throw new ArgumentException($"Invalid realm key '{realmKey}'.", nameof(realmKey));
        }

        return Shared.GetOrAdd(canonical, key =>
        {
            var basePath = LiveAlertSubscriptionStore.DefaultStateFilePathProviderForTests?.Invoke(key)
                           ?? Path.Combine(AppContext.BaseDirectory, "save", HnmoStateStore.StateFileName);
            return new LiveViewConfigStore(filePath: null, stateStore: HnmoStateStore.OpenForRealm(basePath, key, SectionKey));
        });
    }

    /// <summary>
    /// Gets the active <see cref="LiveViewConfig"/>. The game asks for it all the time, so it never waits for the file:
    /// a change of the file is looked for in the background and is there with one of the next calls.
    /// </summary>
    /// <returns>Current configuration snapshot.</returns>
    public LiveViewConfig Get()
    {
        var next = Volatile.Read(ref this._nextFileCheck);
        var now = Environment.TickCount64;
        if (this._stateStore is not null
            && now >= next
            && Interlocked.CompareExchange(ref this._nextFileCheck, now + (long)FileCheckInterval.TotalMilliseconds, next) == next)
        {
            _ = Task.Run(this.RefreshIfFileChanged);
        }

        return this._config;
    }

    /// <summary>Saves an updated <see cref="LiveViewConfig"/> (clamped to safe bounds).</summary>
    /// <param name="config">New configuration.</param>
    public void Save(LiveViewConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);
        var normalized = config.Normalized();
        lock (this._stateStore?.SyncRoot ?? this._gate)
        {
            this._stateStore?.WriteSection(SectionKey, normalized, JsonOptions);
            this._config = normalized;
        }
    }

    /// <summary>
    /// Reads the settings again when the file changed since they were read.
    /// </summary>
    internal void RefreshIfFileChanged()
    {
        try
        {
            var fileTimeUtc = this.ReadFileTime();
            if (fileTimeUtc == this._fileTimeUtc)
            {
                return;
            }

            lock (this._stateStore?.SyncRoot ?? this._gate)
            {
                this._config = this.Load();
                this._fileTimeUtc = fileTimeUtc;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The file is in use; it's looked at again in a few seconds.
        }
    }

    private DateTime ReadFileTime() => this._stateStore is { } store ? File.GetLastWriteTimeUtc(store.FilePath) : default;

    private LiveViewConfig Load()
    {
        if (this._stateStore is null)
        {
            return new LiveViewConfig();
        }

        try
        {
            return (this._stateStore.ReadSection<LiveViewConfig>(SectionKey, JsonOptions) ?? new LiveViewConfig()).Normalized();
        }
        catch (JsonException)
        {
            return new LiveViewConfig();
        }
    }
}
