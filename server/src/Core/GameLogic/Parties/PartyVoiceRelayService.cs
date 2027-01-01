// <copyright file="PartyVoiceRelayService.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Parties;

using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using HNMO.GameLogic.PlugIns;

/// <summary>
/// Peer-to-peer party voice signaling relay with strict JSON validation (rejecting duplicate keys),
/// sender identity overwriting, same-server party-only delivery, per-sender rate limits,
/// atomic settings persistence with at-most-1/s live reload, and zero payload logging.
/// </summary>
public sealed class PartyVoiceRelayService
{
    /// <summary>State store section key for persisted party voice settings.</summary>
    public const string SectionKey = "partyVoice";

    /// <summary>Maximum allowed signaling payload size in UTF-8 bytes.</summary>
    public const int MaxPayloadBytes = 8192;

    /// <summary>Config lookup token-bucket burst size.</summary>
    public const int ConfigBurst = 5;

    /// <summary>Config lookup sustained rate (requests per second).</summary>
    public const double ConfigRatePerSecond = 1.0;

    /// <summary>Signaling token-bucket burst size.</summary>
    public const int SignalBurst = 60;

    /// <summary>Signaling sustained rate (messages per second).</summary>
    public const double SignalRatePerSecond = 20.0;

    private static readonly TimeSpan ReloadInterval = TimeSpan.FromSeconds(1);

    private static readonly HashSet<string> AllowedKinds = new(StringComparer.OrdinalIgnoreCase)
    {
        "join",
        "offer-request",
        "offerRequest",
        "leave",
        "offer",
        "answer",
        "candidate",
        "ice-candidate",
    };

    private static readonly ConditionalWeakTable<IGameContext, PartyVoiceRelayService> ContextServices = new();

    private readonly IHnmoStateStore _stateStore;
    private readonly string? _fileName;
    private readonly Lock _reloadLock = new();
    private readonly ConcurrentDictionary<Guid, TokenBucket> _configBuckets = new();
    private readonly ConcurrentDictionary<Guid, TokenBucket> _signalBuckets = new();
    private DateTime _lastReloadUtc = DateTime.MinValue;
    private PartyVoiceSettings _settings = new();

    /// <summary>Initializes a new instance of the <see cref="PartyVoiceRelayService"/> class.</summary>
    /// <param name="stateStore">The persistent state store.</param>
    /// <param name="fileName">Optional state file name.</param>
    public PartyVoiceRelayService(IHnmoStateStore? stateStore = null, string? fileName = null)
    {
        this._stateStore = stateStore ?? FileHnmoStateStore.Instance;
        this._fileName = fileName;
    }

    /// <summary>Attaches <paramref name="service"/> to <paramref name="context"/>.</summary>
    /// <param name="context">The game context.</param>
    /// <param name="service">The relay service.</param>
    public static void ConfigureForContext(IGameContext context, PartyVoiceRelayService service)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(service);
        ContextServices.AddOrUpdate(context, service);
    }

    /// <summary>Gets the relay service attached to <paramref name="context"/>, if any.</summary>
    /// <param name="context">The game context.</param>
    /// <returns>The relay service, or <c>null</c>.</returns>
    public static PartyVoiceRelayService? ForContext(IGameContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        return ContextServices.TryGetValue(context, out var service) ? service : null;
    }

    /// <summary>Clears per-member rate-limit state on the player's game context when leaving a party or disconnecting.</summary>
    /// <param name="member">The departing party member.</param>
    public static void ClearMemberForContext(IPartyMember member)
    {
        if (member is Player player && ContextServices.TryGetValue(player.GameContext, out var service))
        {
            service.ClearMember(player);
        }
    }

    /// <summary>Atomically saves sanitized party voice settings and refreshes the local cache.</summary>
    /// <param name="settings">The host settings to persist.</param>
    /// <param name="utcNow">The current UTC timestamp.</param>
    public void SaveSettings(PartyVoiceSettings settings, DateTime utcNow)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var sanitized = new PartyVoiceSettings
        {
            Enabled = settings.Enabled,
            StunUrls = [.. PartyVoiceSettings.SanitizeStunUrls(settings.StunUrls)],
        };

        this._stateStore.Update<PartyVoiceSettings>(this._fileName, SectionKey, _ => sanitized);
        lock (this._reloadLock)
        {
            this._settings = sanitized;
            this._lastReloadUtc = utcNow.Kind == DateTimeKind.Utc ? utcNow : DateTime.SpecifyKind(utcNow, DateTimeKind.Utc);
        }
    }

    /// <summary>Handles a configuration lookup request (works even when disabled or solo; rate-limited to burst 5, 1/s).</summary>
    /// <param name="player">The requesting player.</param>
    /// <param name="utcNow">The current UTC timestamp.</param>
    /// <returns>The sanitized config response, or <c>null</c> when rate-limited.</returns>
    public PartyVoiceConfigResponse? TryHandleConfigRequest(Player player, DateTime utcNow)
    {
        ArgumentNullException.ThrowIfNull(player);
        var nowUtc = utcNow.Kind == DateTimeKind.Utc ? utcNow : DateTime.SpecifyKind(utcNow, DateTimeKind.Utc);
        var id = GetPlayerKey(player);
        var bucket = this._configBuckets.GetOrAdd(id, _ => new TokenBucket(ConfigBurst, ConfigRatePerSecond, nowUtc));
        if (!bucket.TryTake(nowUtc))
        {
            return null;
        }

        var settings = this.GetSettings(nowUtc);
        return new PartyVoiceConfigResponse(settings.Enabled, PartyVoiceSettings.SanitizeStunUrls(settings.StunUrls));
    }

    /// <summary>
    /// Validates and relays one P2P signaling message to current same-server party members.
    /// Silently drops invalid, duplicate-key, oversized, unknown-kind, solo, cross-server, non-party, self, or rate-limited payloads.
    /// Never writes signaling payloads to logs.
    /// </summary>
    /// <param name="sender">The authenticated sender.</param>
    /// <param name="rawJson">The raw UTF-8 JSON signaling payload.</param>
    /// <param name="utcNow">The current UTC timestamp.</param>
    /// <param name="deliver">Callback invoked for each eligible recipient player with the rewritten JSON payload.</param>
    /// <returns>Count of recipients that received the relayed message (0 when dropped).</returns>
    public int TryRelaySignal(Player sender, string? rawJson, DateTime utcNow, Action<Player, string> deliver)
    {
        ArgumentNullException.ThrowIfNull(sender);
        ArgumentNullException.ThrowIfNull(deliver);

        if (string.IsNullOrWhiteSpace(rawJson))
        {
            return 0;
        }

        var utf8Bytes = Encoding.UTF8.GetByteCount(rawJson);
        if (utf8Bytes > MaxPayloadBytes)
        {
            return 0;
        }

        var nowUtc = utcNow.Kind == DateTimeKind.Utc ? utcNow : DateTime.SpecifyKind(utcNow, DateTimeKind.Utc);
        var settings = this.GetSettings(nowUtc);
        if (!settings.Enabled)
        {
            return 0;
        }

        var party = sender.Party;
        if (party is null || party.PartyList.Count < 2)
        {
            return 0;
        }

        var senderKey = GetPlayerKey(sender);
        var bucket = this._signalBuckets.GetOrAdd(senderKey, _ => new TokenBucket(SignalBurst, SignalRatePerSecond, nowUtc));
        if (!bucket.TryTake(nowUtc))
        {
            return 0;
        }

        if (!TryParseStrictObjectWithoutDuplicates(rawJson, out var obj) || obj is null)
        {
            return 0;
        }

        var kind = ReadStringProperty(obj, "type") ?? ReadStringProperty(obj, "kind");
        if (string.IsNullOrWhiteSpace(kind) || !AllowedKinds.Contains(kind))
        {
            return 0;
        }

        var senderName = sender.SelectedCharacter?.Name ?? sender.Name;
        var recipientName = ReadStringProperty(obj, "to") ?? ReadStringProperty(obj, "recipient");

        var targets = new List<Player>();
        foreach (var member in party.PartyList)
        {
            if (member is not Player target
                || ReferenceEquals(target, sender)
                || !ReferenceEquals(target.GameContext, sender.GameContext))
            {
                continue;
            }

            var targetName = target.SelectedCharacter?.Name ?? target.Name;
            if (string.Equals(targetName, senderName, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (string.IsNullOrWhiteSpace(recipientName)
                || string.Equals(targetName, recipientName, StringComparison.OrdinalIgnoreCase))
            {
                targets.Add(target);
            }
        }

        if (targets.Count == 0)
        {
            return 0;
        }

        // Always overwrite sender identity with authenticated live character name.
        obj["from"] = senderName;
        if (obj.ContainsKey("sender"))
        {
            obj["sender"] = senderName;
        }

        var rewritten = obj.ToJsonString();
        if (Encoding.UTF8.GetByteCount(rewritten) > MaxPayloadBytes)
        {
            return 0;
        }

        foreach (var target in targets)
        {
            deliver(target, rewritten);
        }

        return targets.Count;
    }

    /// <summary>Clears all rate-limit state for <paramref name="player"/> when leaving a party or disconnecting.</summary>
    /// <param name="player">The departing player.</param>
    public void ClearMember(Player player)
    {
        ArgumentNullException.ThrowIfNull(player);
        this.ClearMember(GetPlayerKey(player));
    }

    /// <summary>Clears all rate-limit state for <paramref name="characterId"/>.</summary>
    /// <param name="characterId">The departing character identifier.</param>
    public void ClearMember(Guid characterId)
    {
        this._configBuckets.TryRemove(characterId, out _);
        this._signalBuckets.TryRemove(characterId, out _);
    }

    /// <summary>Gets the current sanitized settings, live-reloading from storage at most once per second.</summary>
    /// <param name="utcNow">The current UTC timestamp.</param>
    /// <returns>The current settings.</returns>
    public PartyVoiceSettings GetSettings(DateTime utcNow)
    {
        var nowUtc = utcNow.Kind == DateTimeKind.Utc ? utcNow : DateTime.SpecifyKind(utcNow, DateTimeKind.Utc);
        lock (this._reloadLock)
        {
            if (nowUtc - this._lastReloadUtc >= ReloadInterval)
            {
                this._lastReloadUtc = nowUtc;
                var loaded = this._stateStore.Read<PartyVoiceSettings>(this._fileName, SectionKey);
                this._settings = loaded is null
                    ? new PartyVoiceSettings()
                    : new PartyVoiceSettings
                    {
                        Enabled = loaded.Enabled,
                        StunUrls = [.. PartyVoiceSettings.SanitizeStunUrls(loaded.StunUrls)],
                    };
            }

            return this._settings;
        }
    }

    private static Guid GetPlayerKey(Player player)
        => player.SelectedCharacter?.Id is { } id && id != Guid.Empty ? id : player.Id == 0 ? Guid.Empty : new Guid(player.Id, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0);

    private static string? ReadStringProperty(JsonObject obj, string name)
        => obj.TryGetPropertyValue(name, out var node) && node is JsonValue value && value.TryGetValue<string>(out var text)
            ? text
            : null;

    private static bool TryParseStrictObjectWithoutDuplicates(string rawJson, out JsonObject? result)
    {
        result = null;
        try
        {
            var bytes = Encoding.UTF8.GetBytes(rawJson);
            var reader = new Utf8JsonReader(bytes, new JsonReaderOptions { CommentHandling = JsonCommentHandling.Disallow, AllowTrailingCommas = false });
            if (!reader.Read() || reader.TokenType != JsonTokenType.StartObject)
            {
                return false;
            }

            if (!ValidateNoDuplicateKeys(ref reader))
            {
                return false;
            }

            var parsed = JsonNode.Parse(rawJson);
            if (parsed is not JsonObject obj)
            {
                return false;
            }

            result = obj;
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static bool ValidateNoDuplicateKeys(ref Utf8JsonReader reader)
    {
        var keys = new HashSet<string>(StringComparer.Ordinal);
        while (reader.Read())
        {
            if (reader.TokenType == JsonTokenType.EndObject)
            {
                return true;
            }

            if (reader.TokenType != JsonTokenType.PropertyName)
            {
                return false;
            }

            var key = reader.GetString();
            if (key is null || !keys.Add(key))
            {
                return false;
            }

            if (!reader.Read())
            {
                return false;
            }

            if (reader.TokenType == JsonTokenType.StartObject)
            {
                if (!ValidateNoDuplicateKeys(ref reader))
                {
                    return false;
                }
            }
            else if (reader.TokenType == JsonTokenType.StartArray)
            {
                if (!ValidateArrayNoDuplicateKeys(ref reader))
                {
                    return false;
                }
            }
        }

        return false;
    }

    private static bool ValidateArrayNoDuplicateKeys(ref Utf8JsonReader reader)
    {
        while (reader.Read())
        {
            if (reader.TokenType == JsonTokenType.EndArray)
            {
                return true;
            }

            if (reader.TokenType == JsonTokenType.StartObject)
            {
                if (!ValidateNoDuplicateKeys(ref reader))
                {
                    return false;
                }
            }
            else if (reader.TokenType == JsonTokenType.StartArray)
            {
                if (!ValidateArrayNoDuplicateKeys(ref reader))
                {
                    return false;
                }
            }
        }

        return false;
    }

    private sealed class TokenBucket(int burst, double ratePerSecond, DateTime nowUtc)
    {
        private readonly Lock _gate = new();
        private double _tokens = burst;
        private DateTime _lastRefillUtc = nowUtc;

        public bool TryTake(DateTime utcNow)
        {
            lock (this._gate)
            {
                if (utcNow > this._lastRefillUtc)
                {
                    var elapsed = (utcNow - this._lastRefillUtc).TotalSeconds;
                    this._tokens = Math.Min(burst, this._tokens + (elapsed * ratePerSecond));
                    this._lastRefillUtc = utcNow;
                }

                if (this._tokens < 1.0)
                {
                    return false;
                }

                this._tokens -= 1.0;
                return true;
            }
        }
    }
}
