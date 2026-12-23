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
using HNMO.GameLogic;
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
    /// <param name="nowUtc">Optional clock override for TTL pruning.</param>
    /// <returns>Matching subscriptions (never includes another account's rows).</returns>
    public IReadOnlyList<LiveAlertSubscription> ListForAccount(string loginName, string? characterName = null, DateTimeOffset? nowUtc = null)
    {
        var trimmedLogin = loginName?.Trim() ?? string.Empty;
        var trimmedCharacter = string.IsNullOrWhiteSpace(characterName) ? null : characterName.Trim();
        var now = nowUtc ?? DateTimeOffset.UtcNow;
        lock (this._stateStore?.SyncRoot ?? this._gate)
        {
            if (this.PruneExpiredUnsafe(now) > 0)
            {
                this.Save();
            }

            return this._subscriptions
                .Where(s => string.Equals(s.LoginName, trimmedLogin, StringComparison.OrdinalIgnoreCase)
                    && (trimmedCharacter is null
                        || string.Equals(s.CharacterName, trimmedCharacter, StringComparison.OrdinalIgnoreCase)))
                .ToList();
        }
    }

    /// <summary>
    /// Lists the subscriptions of all accounts for one kind of alert.
    /// </summary>
    /// <param name="type">The kind of the alert.</param>
    /// <returns>The subscriptions.</returns>
    public IReadOnlyList<LiveAlertSubscription> ListForEvent(LiveAlertEventType type)
    {
        lock (this._stateStore?.SyncRoot ?? this._gate)
        {
            return this._subscriptions.Where(s => s.Events.Contains(type.ToString(), StringComparer.OrdinalIgnoreCase)).ToList();
        }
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

    private int PruneExpiredUnsafe(DateTimeOffset nowUtc)
        => this._subscriptions.RemoveAll(s => nowUtc - s.UpdatedUtc > SubscriptionTtl);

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
/// </summary>
public sealed class LiveDailyHistoryStore
{
    /// <summary>Section key inside <see cref="HnmoStateStore"/>.</summary>
    public const string SectionKey = "liveViewHistory";

    /// <summary>Maximum distinct characters retained in one realm history store.</summary>
    public const int MaxCharacters = 10_000;

    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = false };
    private static readonly ConcurrentDictionary<string, LiveDailyHistoryStore> Shared = new(StringComparer.OrdinalIgnoreCase);

    private readonly object _gate = new();
    private readonly HnmoStateStore? _stateStore;
    private readonly Dictionary<(string Login, string Character), List<LiveDailyHistoryEntry>> _byCharacter;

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
    {
        if (!LiveCharacterViewLimits.TryNormalizeCanonicalRealm(realmKey, out var canonical))
        {
            throw new ArgumentException($"Invalid realm key '{realmKey}'.", nameof(realmKey));
        }

        return Shared.GetOrAdd(canonical, key =>
        {
            var basePath = LiveAlertSubscriptionStore.DefaultStateFilePathProviderForTests?.Invoke(key)
                           ?? Path.Combine(AppContext.BaseDirectory, "save", HnmoStateStore.StateFileName);
            return new LiveDailyHistoryStore(filePath: null, stateStore: HnmoStateStore.OpenForRealm(basePath, key, SectionKey));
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
        lock (this._stateStore?.SyncRoot ?? this._gate)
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
            this.Save();
        }
    }

    /// <summary>
    /// Adds new values to the days which are saved already, with one write for all characters.
    /// </summary>
    /// <param name="additions">The new values.</param>
    /// <param name="todaySydney">The current day.</param>
    public void AddMany(IEnumerable<(string LoginName, string CharacterName, LiveDailyHistoryEntry Day)> additions, DateOnly? todaySydney = null)
    {
        ArgumentNullException.ThrowIfNull(additions);
        var cutoff = (todaySydney ?? GetCurrentSydneyDate()).AddDays(-(LiveCharacterSessionTracker.MaxDailyHistoryDays - 1));
        lock (this._stateStore?.SyncRoot ?? this._gate)
        {
            var hasChanged = this.PruneAllByAgeUnsafe(cutoff);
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

                hasChanged = true;
            }

            if (hasChanged)
            {
                this.Save();
            }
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
        lock (this._stateStore?.SyncRoot ?? this._gate)
        {
            if (this.PruneAllByAgeUnsafe(cutoff))
            {
                this.Save();
            }

            return this._byCharacter.TryGetValue(key, out var list)
                ? list.OrderByDescending(e => e.DateSydney, StringComparer.Ordinal).ToList()
                : [];
        }
    }

    private static (string Login, string Character) BuildKey(string loginName, string characterName)
        => (loginName.Trim().ToLowerInvariant(), characterName.Trim().ToLowerInvariant());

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

    private bool PruneAllByAgeUnsafe(DateOnly cutoff)
    {
        var changed = false;
        List<(string Login, string Character)>? emptyKeys = null;
        foreach (var (k, list) in this._byCharacter)
        {
            var before = list.Count;
            PruneListUnsafe(list, cutoff);
            if (list.Count != before)
            {
                changed = true;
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
                changed = true;
            }
        }

        return changed;
    }

    private Dictionary<(string Login, string Character), List<LiveDailyHistoryEntry>> Load()
    {
        var result = new Dictionary<(string Login, string Character), List<LiveDailyHistoryEntry>>();
        if (this._stateStore is null)
        {
            return result;
        }

        try
        {
            var records = this._stateStore.ReadSection<List<LiveCharacterHistoryEntry>>(SectionKey, JsonOptions);
            if (records is null)
            {
                return result;
            }

            var cutoff = GetCurrentSydneyDate().AddDays(-(LiveCharacterSessionTracker.MaxDailyHistoryDays - 1));
            foreach (var record in records)
            {
                if (record is null || string.IsNullOrWhiteSpace(record.LoginName) || string.IsNullOrWhiteSpace(record.CharacterName))
                {
                    continue;
                }

                var entries = record.Entries ?? [];
                PruneListUnsafe(entries, cutoff);
                if (entries.Count > 0)
                {
                    result[BuildKey(record.LoginName, record.CharacterName)] = entries;
                }
            }
        }
        catch (JsonException)
        {
            return [];
        }

        return result;
    }

    private void Save()
    {
        if (this._stateStore is null)
        {
            return;
        }

        var records = this._byCharacter
            .Select(pair => new LiveCharacterHistoryEntry(pair.Key.Login, pair.Key.Character, pair.Value))
            .ToList();
        this._stateStore.WriteSection(SectionKey, records, JsonOptions);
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

    /// <summary>Gets the active <see cref="LiveViewConfig"/>.</summary>
    /// <returns>Current configuration snapshot.</returns>
    public LiveViewConfig Get()
    {
        lock (this._stateStore?.SyncRoot ?? this._gate)
        {
            return this._config;
        }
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
