// <copyright file="PacketNormalizer.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.CoreParityHarness.Replay;

using System.Text.Json.Serialization;

/// <summary>
/// Explicit allowlisted byte-mask rule applied to a single S2C packet opcode/subcode before byte-for-byte comparison.
/// </summary>
public sealed record PacketByteMaskRule
{
    /// <summary>Gets the stable identifier of the rule (for example, <c>s2c-server-timestamp</c>).</summary>
    [JsonPropertyName("name")]
    public required string Name { get; init; }

    /// <summary>Gets the documented reason this field is volatile across runs (timestamps, connection IDs, ephemeral session IDs).</summary>
    [JsonPropertyName("reason")]
    public required string Reason { get; init; }

    /// <summary>Gets the optional realm key scope (<c>null</c> or <c>all</c> applies to all four realms).</summary>
    [JsonPropertyName("realm")]
    public string? Realm { get; init; }

    /// <summary>Gets the packet code byte matched by this rule.</summary>
    [JsonPropertyName("packetCode")]
    public required byte PacketCode { get; init; }

    /// <summary>Gets the optional packet sub-code byte matched by this rule.</summary>
    [JsonPropertyName("packetSubCode")]
    public byte? PacketSubCode { get; init; }

    /// <summary>Gets the 0-based byte offset inside the complete decrypted packet frame.</summary>
    [JsonPropertyName("offset")]
    public required int Offset { get; init; }

    /// <summary>Gets the number of bytes masked starting at <see cref="Offset"/>.</summary>
    [JsonPropertyName("length")]
    public required int Length { get; init; }

    /// <summary>Checks whether this rule applies to the specified realm and packet frame.</summary>
    public bool Matches(RealmId realm, PacketFrame frame)
    {
        if (this.Offset < 0 || this.Length <= 0)
        {
            return false;
        }

        if (!RealmCatalog.SelectorMatches(this.Realm, realm))
        {
            return false;
        }

        if (frame.Code != this.PacketCode)
        {
            return false;
        }

        if (this.PacketSubCode is { } subCode && frame.SubCode != subCode)
        {
            return false;
        }

        return true;
    }
}

/// <summary>
/// Documented normalization allowlist for packet replay comparisons.
/// Only explicitly allowlisted metadata fields and packet byte-offset rules are normalized;
/// every other byte is compared verbatim.
/// </summary>
public sealed class PacketNormalizationPolicy
{
    /// <summary>
    /// Standard allowlisted metadata fields excluded from S2C byte-stream equality:
    /// capture timestamps, connection IDs, and ephemeral session IDs.
    /// </summary>
    public static IReadOnlyList<string> StandardStrippedMetadataFields { get; } =
    [
        "timestamp (PacketFrame.Timestamp — wall-clock capture delta varies across runs)",
        "connectionId (PacketFrame.ConnectionId — ephemeral socket/connection GUID varies per replay)",
        "sessionId (PacketFrame.SessionId — ephemeral capture session identifier varies per replay)",
    ];

    /// <summary>Default policy: strips only documented metadata fields, zero byte masks.</summary>
    public static PacketNormalizationPolicy Default { get; } = new(
        stripTimestamp: true,
        stripConnectionId: true,
        stripSessionId: true,
        byteMaskRules: []);

    /// <summary>Strict policy: no metadata stripping and no byte masks.</summary>
    public static PacketNormalizationPolicy None { get; } = new(
        stripTimestamp: false,
        stripConnectionId: false,
        stripSessionId: false,
        byteMaskRules: []);

    /// <summary>Initializes a new instance of the <see cref="PacketNormalizationPolicy"/> class.</summary>
    public PacketNormalizationPolicy(
        bool stripTimestamp = true,
        bool stripConnectionId = true,
        bool stripSessionId = true,
        IReadOnlyList<PacketByteMaskRule>? byteMaskRules = null)
    {
        this.StripTimestamp = stripTimestamp;
        this.StripConnectionId = stripConnectionId;
        this.StripSessionId = stripSessionId;
        this.ByteMaskRules = byteMaskRules is null ? [] : byteMaskRules.ToArray();
    }

    /// <summary>Gets a value indicating whether frame timestamps are stripped during comparison.</summary>
    public bool StripTimestamp { get; }

    /// <summary>Gets a value indicating whether connection IDs are stripped during comparison.</summary>
    public bool StripConnectionId { get; }

    /// <summary>Gets a value indicating whether ephemeral session IDs are stripped during comparison.</summary>
    public bool StripSessionId { get; }

    /// <summary>Gets the explicit allowlisted byte-mask rules for volatile in-packet fields.</summary>
    public IReadOnlyList<PacketByteMaskRule> ByteMaskRules { get; }

    /// <summary>Creates a policy with the standard metadata allowlist plus explicit byte-mask rules.</summary>
    public static PacketNormalizationPolicy WithByteRules(params PacketByteMaskRule[] rules)
        => new(stripTimestamp: true, stripConnectionId: true, stripSessionId: true, byteMaskRules: rules);

    /// <summary>Applies this policy to a single frame and returns the masked byte copy and mask flags.</summary>
    public NormalizedPacketFrame Normalize(RealmId realm, PacketFrame frame)
    {
        var bytes = frame.Payload.ToArray();
        var masked = new bool[bytes.Length];

        foreach (var rule in this.ByteMaskRules)
        {
            if (!rule.Matches(realm, frame))
            {
                continue;
            }

            var end = Math.Min(bytes.Length, rule.Offset + rule.Length);
            for (var i = rule.Offset; i < end; i++)
            {
                bytes[i] = 0x00;
                masked[i] = true;
            }
        }

        return new NormalizedPacketFrame(
            frame.Direction,
            bytes,
            masked,
            this.StripTimestamp ? TimeSpan.Zero : frame.Timestamp,
            this.StripConnectionId ? null : frame.ConnectionId,
            this.StripSessionId ? null : frame.SessionId,
            frame.Code,
            frame.SubCode);
    }

    /// <summary>Returns a human-readable summary of every active normalization rule.</summary>
    public IReadOnlyList<string> DescribeAllowlist()
    {
        var lines = new List<string>();
        if (this.StripTimestamp)
        {
            lines.Add(StandardStrippedMetadataFields[0]);
        }

        if (this.StripConnectionId)
        {
            lines.Add(StandardStrippedMetadataFields[1]);
        }

        if (this.StripSessionId)
        {
            lines.Add(StandardStrippedMetadataFields[2]);
        }

        foreach (var rule in this.ByteMaskRules)
        {
            var sub = rule.PacketSubCode is { } sc ? $"-0x{sc:X2}" : string.Empty;
            var realm = string.IsNullOrWhiteSpace(rule.Realm) ? "all" : rule.Realm;
            lines.Add($"byte-mask '{rule.Name}' [realm={realm}, packet=0x{rule.PacketCode:X2}{sub}, offset={rule.Offset}, len={rule.Length}] — {rule.Reason}");
        }

        return lines;
    }
}

/// <summary>
/// Frame bytes and metadata after applying <see cref="PacketNormalizationPolicy"/>.
/// </summary>
public sealed record NormalizedPacketFrame(
    PacketDirection Direction,
    byte[] Payload,
    bool[] MaskedOffsets,
    TimeSpan Timestamp,
    string? ConnectionId,
    string? SessionId,
    byte? Code,
    byte? SubCode);
