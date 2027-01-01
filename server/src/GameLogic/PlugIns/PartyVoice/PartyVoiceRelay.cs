// <copyright file="PartyVoiceRelay.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#nullable enable

namespace HNMO.GameLogic.PlugIns.PartyVoice;

using System.Collections.Concurrent;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

/// <summary>
/// Per-season host configuration for opt-in peer-to-peer WebRTC party voice chat (item 35).
/// Off by default across all four seasons; empty STUN list means same-network (LAN) only.
/// No TURN support in v1.
/// </summary>
public sealed class PartyVoiceHostSettings
{
    /// <summary>Reserved <c>0xF5</c> subcode for Client -&gt; Server party voice signaling (<c>0x7D</c>/<c>0x7E</c> AN, <c>0x80</c>/<c>0x81</c> AE).</summary>
    public const byte ClientSignalSubCode = 0x82;

    /// <summary>Reserved <c>0xF5</c> subcode for Server -&gt; Client party voice signaling.</summary>
    public const byte ServerSignalSubCode = 0x83;

    /// <summary>Maximum allowed signaling JSON payload size in UTF-8 bytes.</summary>
    public const int MaxSignalBytes = 8192;

    /// <summary>Sustained signaling messages per second allowed per sender.</summary>
    public const double SignalsPerSecond = 20.0;

    /// <summary>Short burst allowance for initial ICE candidate trickle.</summary>
    public const double SignalBurst = 60.0;

    /// <summary>Gets or sets a value indicating whether party voice chat is enabled on this season (OFF by default).</summary>
    public bool Enabled { get; set; }

    /// <summary>Gets or sets the host-configured <c>stun:</c> URLs (empty = LAN-only; <c>turn:</c>/<c>turns:</c> are stripped).</summary>
    public List<string> StunUrls { get; set; } = [];

    /// <summary>Returns deduplicated valid <c>stun:</c> URLs only.</summary>
    public IReadOnlyList<string> GetSanitizedStunUrls()
    {
        var result = new List<string>();
        foreach (var raw in this.StunUrls)
        {
            var trimmed = raw?.Trim();
            if (string.IsNullOrEmpty(trimmed) || !trimmed.StartsWith("stun:", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (!result.Contains(trimmed, StringComparer.OrdinalIgnoreCase))
            {
                result.Add(trimmed);
            }
        }

        return result;
    }

    /// <summary>Resolves the default per-season settings file (<c>save/party-voice.json</c>).</summary>
    public static string ResolveDefaultPath() => Path.Combine(AppContext.BaseDirectory, "save", "party-voice.json");

    /// <summary>Loads settings from disk, falling back to default OFF with empty STUN list.</summary>
    public static PartyVoiceHostSettings Load(string? path = null)
    {
        var file = string.IsNullOrWhiteSpace(path) ? ResolveDefaultPath() : path;
        if (!File.Exists(file))
        {
            return new PartyVoiceHostSettings();
        }

        try
        {
            var loaded = JsonSerializer.Deserialize<PartyVoiceHostSettings>(File.ReadAllText(file));
            if (loaded is null)
            {
                return new PartyVoiceHostSettings();
            }

            loaded.StunUrls = [.. loaded.GetSanitizedStunUrls()];
            return loaded;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return new PartyVoiceHostSettings();
        }
    }

    /// <summary>Saves sanitized settings atomically to disk and updates <see cref="PartyVoiceServerRelay.CurrentSettings"/>.</summary>
    public static PartyVoiceHostSettings Save(PartyVoiceHostSettings settings, string? path = null)
    {
        var clean = new PartyVoiceHostSettings
        {
            Enabled = settings.Enabled,
            StunUrls = [.. settings.GetSanitizedStunUrls()],
        };
        var file = string.IsNullOrWhiteSpace(path) ? ResolveDefaultPath() : path;
        var dir = Path.GetDirectoryName(file);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        var tmp = file + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(clean, new JsonSerializerOptions { WriteIndented = true }));
        File.Move(tmp, file, overwrite: true);
        PartyVoiceServerRelay.UpdateSettings(clean);
        return clean;
    }
}

/// <summary>Validated party voice signaling message ready to forward (never logged).</summary>
/// <param name="Recipients">Target member character names (same party, excluding sender).</param>
/// <param name="RewrittenJson">Signaling JSON with <c>from</c> overwritten by the server.</param>
public sealed record PartyVoiceForward(IReadOnlyList<string> Recipients, string RewrittenJson);

/// <summary>
/// Validates, rate-limits, and rewrites WebRTC party voice signaling messages.
/// Never trusts client-supplied <c>from</c>, never forwards across parties or when disabled,
/// and never writes SDP/ICE payloads to logs.
/// </summary>
public sealed class PartyVoiceServerRelay
{
    /// <summary>Shared relay instance used by the game server handler and party leave/disconnect hooks.</summary>
    public static PartyVoiceServerRelay Shared { get; } = new();

    /// <summary>Per-season host settings resolver (OFF by default with empty STUN list until configured by host).</summary>
    public static PartyVoiceHostSettings CurrentSettings { get; set; } = PartyVoiceHostSettings.Load();

    private static readonly object SettingsReloadGate = new();
    private static long _lastSettingsCheckMs;
    private static DateTime _lastSettingsWriteUtc = DateTime.MinValue;

    /// <summary>
    /// Returns live settings, re-reading <c>save/party-voice.json</c> at most once per second if its timestamp changed.
    /// Ensures AdminPanel saves reach game servers running in separate processes.
    /// </summary>
    public static PartyVoiceHostSettings GetLiveSettings(long nowMs, string? path = null)
    {
        lock (SettingsReloadGate)
        {
            if (nowMs - _lastSettingsCheckMs < 1000)
            {
                return CurrentSettings;
            }

            _lastSettingsCheckMs = nowMs;
            var file = string.IsNullOrWhiteSpace(path) ? PartyVoiceHostSettings.ResolveDefaultPath() : path;
            try
            {
                if (!File.Exists(file))
                {
                    if (_lastSettingsWriteUtc != DateTime.MinValue)
                    {
                        _lastSettingsWriteUtc = DateTime.MinValue;
                        CurrentSettings = new PartyVoiceHostSettings();
                    }

                    return CurrentSettings;
                }

                var writeUtc = File.GetLastWriteTimeUtc(file);
                if (writeUtc != _lastSettingsWriteUtc)
                {
                    _lastSettingsWriteUtc = writeUtc;
                    CurrentSettings = PartyVoiceHostSettings.Load(file);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Keep previous valid in-memory settings on transient read errors.
            }

            return CurrentSettings;
        }
    }

    private readonly ConcurrentDictionary<string, TokenBucket> _configBuckets = new(StringComparer.Ordinal);

    /// <summary>Rate-limits <c>config-request</c> messages per sender (burst 5, 1/s).</summary>
    public bool TryAllowConfigRequest(string senderName, long nowMs)
    {
        if (string.IsNullOrWhiteSpace(senderName))
        {
            return false;
        }

        var bucket = this._configBuckets.GetOrAdd(senderName, _ => new TokenBucket(5.0, nowMs));
        return bucket.TryTake(1.0, 5.0, nowMs);
    }

    /// <summary>Raised whenever the host updates Party Voice settings in the Admin Panel.</summary>
    public static event Action<PartyVoiceHostSettings>? SettingsChanged;

    /// <summary>Updates <see cref="CurrentSettings"/> and notifies listeners.</summary>
    public static void UpdateSettings(PartyVoiceHostSettings settings)
    {
        CurrentSettings = settings;
        SettingsChanged?.Invoke(settings);
    }

    /// <summary>Builds the <c>0xF5 0x83</c> config JSON sent to web clients (no secrets, STUN only).</summary>
    public static string BuildConfigJson(PartyVoiceHostSettings settings)
    {
        var payload = new
        {
            kind = "config",
            enabled = settings.Enabled,
            stunUrls = settings.GetSanitizedStunUrls(),
        };
        return JsonSerializer.Serialize(payload);
    }

    private static readonly HashSet<string> AllowedKinds = new(StringComparer.Ordinal)
    {
        "join",
        "offer-request",
        "leave",
        "offer",
        "answer",
        "ice",
    };

    private readonly ConcurrentDictionary<string, TokenBucket> _buckets = new(StringComparer.Ordinal);
    private readonly double _refillPerSecond;
    private readonly double _burst;

    /// <summary>Initializes a new instance of the <see cref="PartyVoiceServerRelay"/> class.</summary>
    /// <param name="refillPerSecond">Sustained messages per second per sender.</param>
    /// <param name="burst">Short burst capacity per sender.</param>
    public PartyVoiceServerRelay(
        double refillPerSecond = PartyVoiceHostSettings.SignalsPerSecond,
        double burst = PartyVoiceHostSettings.SignalBurst)
    {
        this._refillPerSecond = refillPerSecond;
        this._burst = burst;
    }

    /// <summary>Drops rate-limit state when a player leaves the party or disconnects.</summary>
    /// <param name="memberName">Character name that left.</param>
    public void OnMemberLeft(string memberName)
    {
        if (!string.IsNullOrEmpty(memberName))
        {
            this._buckets.TryRemove(memberName, out _);
            this._configBuckets.TryRemove(memberName, out _);
        }
    }

    /// <summary>
    /// Validates an incoming signaling JSON payload and returns the authoritative forward plan,
    /// or <see langword="null"/> if it must be dropped.
    /// </summary>
    /// <param name="serverSenderName">Authoritative sender character name from the game session.</param>
    /// <param name="enabled">Whether the host switch is enabled for this season.</param>
    /// <param name="partyMemberNames">Current members of the sender's party on this server.</param>
    /// <param name="rawJson">Raw client signaling JSON.</param>
    /// <param name="nowMs">Monotonic timestamp in milliseconds.</param>
    /// <returns>A <see cref="PartyVoiceForward"/> or <see langword="null"/>.</returns>
    public PartyVoiceForward? TryValidateAndRewrite(
        string serverSenderName,
        bool enabled,
        IReadOnlyCollection<string> partyMemberNames,
        string? rawJson,
        long nowMs)
    {
        if (!enabled
            || string.IsNullOrWhiteSpace(serverSenderName)
            || string.IsNullOrEmpty(rawJson)
            || partyMemberNames.Count < 2)
        {
            return null;
        }

        if (Encoding.UTF8.GetByteCount(rawJson) > PartyVoiceHostSettings.MaxSignalBytes)
        {
            return null;
        }

        var partySet = new HashSet<string>(partyMemberNames, StringComparer.Ordinal);
        if (!partySet.Contains(serverSenderName))
        {
            return null;
        }

        var bucket = this._buckets.GetOrAdd(serverSenderName, _ => new TokenBucket(this._burst, nowMs));
        if (!bucket.TryTake(this._refillPerSecond, this._burst, nowMs))
        {
            return null;
        }

        JsonDocument doc;
        try
        {
            doc = JsonDocument.Parse(rawJson);
        }
        catch (JsonException)
        {
            return null;
        }

        using (doc)
        {
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return null;
            }

            // Refuse duplicate JSON keys (e.g. {"kind":"join","kind":"ice"}) to prevent ambiguous parsing.
            var seenKeys = new HashSet<string>(StringComparer.Ordinal);
            foreach (var prop in root.EnumerateObject())
            {
                if (!seenKeys.Add(prop.Name))
                {
                    return null;
                }
            }

            if (!root.TryGetProperty("kind", out var kindProp)
                || kindProp.ValueKind != JsonValueKind.String
                || kindProp.GetString() is not { } kind
                || !AllowedKinds.Contains(kind))
            {
                return null;
            }

            var recipients = new List<string>();
            if (root.TryGetProperty("to", out var toProp) && toProp.ValueKind != JsonValueKind.Null)
            {
                if (toProp.ValueKind != JsonValueKind.String)
                {
                    return null;
                }

                var to = toProp.GetString();
                if (string.IsNullOrEmpty(to)
                    || string.Equals(to, serverSenderName, StringComparison.Ordinal)
                    || !partySet.Contains(to))
                {
                    return null;
                }

                recipients.Add(to);
            }
            else
            {
                foreach (var member in partySet)
                {
                    if (!string.Equals(member, serverSenderName, StringComparison.Ordinal))
                    {
                        recipients.Add(member);
                    }
                }
            }

            if (recipients.Count == 0)
            {
                return null;
            }

            // Rewrite JSON with server-authenticated "from" (never trust client-supplied "from").
            var rewritten = new JsonObject();
            foreach (var prop in root.EnumerateObject())
            {
                if (string.Equals(prop.Name, "from", StringComparison.Ordinal))
                {
                    continue;
                }

                rewritten[prop.Name] = JsonNode.Parse(prop.Value.GetRawText());
            }

            rewritten["from"] = serverSenderName;
            return new PartyVoiceForward(recipients, rewritten.ToJsonString());
        }
    }

    private sealed class TokenBucket(double initialTokens, long nowMs)
    {
        private readonly object _gate = new();
        private double _tokens = initialTokens;
        private long _lastMs = nowMs;

        public bool TryTake(double refillPerSecond, double burst, long currentMs)
        {
            lock (this._gate)
            {
                var elapsedSec = Math.Max(0, (currentMs - this._lastMs) / 1000.0);
                this._tokens = Math.Min(burst, this._tokens + (elapsedSec * refillPerSecond));
                this._lastMs = currentMs;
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
