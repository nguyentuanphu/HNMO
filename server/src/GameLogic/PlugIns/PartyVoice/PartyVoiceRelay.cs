// <copyright file="PartyVoiceRelay.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#nullable enable

namespace HNMO.GameLogic.PlugIns.PartyVoice;

using System.Collections.Concurrent;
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
    /// <summary>Reserved <c>0xF5</c> subcode for Client -&gt; Server party voice signaling (<c>0x7D</c>/<c>0x7E</c> are taken).</summary>
    public const byte ClientSignalSubCode = 0x80;

    /// <summary>Reserved <c>0xF5</c> subcode for Server -&gt; Client party voice signaling.</summary>
    public const byte ServerSignalSubCode = 0x81;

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

        JsonObject? obj;
        try
        {
            obj = JsonNode.Parse(rawJson) as JsonObject;
        }
        catch (JsonException)
        {
            return null;
        }

        if (obj is null)
        {
            return null;
        }

        var kind = obj["kind"]?.GetValue<string>();
        if (kind is null || !AllowedKinds.Contains(kind))
        {
            return null;
        }

        // Always overwrite "from" with the server-authenticated character name.
        obj["from"] = serverSenderName;

        var recipients = new List<string>();
        if (obj.TryGetPropertyValue("to", out var toNode) && toNode is not null)
        {
            string? to;
            try
            {
                to = toNode.GetValue<string>();
            }
            catch (InvalidOperationException)
            {
                return null;
            }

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

        return new PartyVoiceForward(recipients, obj.ToJsonString());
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
