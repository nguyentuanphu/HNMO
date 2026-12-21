// <copyright file="PacketReplayRunner.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.CoreParityHarness.Replay;

/// <summary>
/// Describes a byte-level or frame-level S2C replay mismatch.
/// </summary>
public sealed record PacketMismatch(
    string Label,
    RealmId Realm,
    int? FrameIndex,
    int? ByteOffset,
    string PacketTag,
    string Expected,
    string Actual,
    string Detail)
{
    /// <summary>Formats the mismatch line as <c>label / realm / input -&gt; expected vs actual</c>.</summary>
    public override string ToString()
    {
        var location = this.FrameIndex is { } fi
            ? this.ByteOffset is { } bo
                ? $"frame #{fi} offset {bo} ({this.PacketTag})"
                : $"frame #{fi} ({this.PacketTag})"
            : this.ByteOffset is { } sbo
                ? $"stream offset {sbo} ({this.PacketTag})"
                : this.PacketTag;
        return $"{this.Label} / {RealmCatalog.Get(this.Realm).Key} / {location} -> expected {this.Expected} vs actual {this.Actual} ({this.Detail})";
    }
}

/// <summary>
/// Result of comparing old vs new S2C decrypted packet streams for a realm.
/// </summary>
public sealed record PacketReplayReport(
    RealmId Realm,
    int OldS2CFrameCount,
    int NewS2CFrameCount,
    int ComparedByteCount,
    IReadOnlyList<PacketMismatch> Mismatches)
{
    /// <summary>Gets a value indicating whether the normalized S2C byte streams matched byte-for-byte.</summary>
    public bool Success => this.Mismatches.Count == 0;
}

/// <summary>
/// Compares normalized S2C decrypted packet streams byte-for-byte between old and new implementations.
/// Always refuses to run if <c>HNMO_DEVELOPER_HUB</c> is not set to <c>off</c>.
/// </summary>
public sealed class PacketReplayRunner
{
    private readonly PacketNormalizationPolicy _policy;
    private readonly Func<string, string?>? _getEnvironmentVariable;

    /// <summary>Initializes a new instance of the <see cref="PacketReplayRunner"/> class.</summary>
    public PacketReplayRunner(
        PacketNormalizationPolicy? policy = null,
        Func<string, string?>? getEnvironmentVariable = null)
    {
        this._policy = policy ?? PacketNormalizationPolicy.Default;
        this._getEnvironmentVariable = getEnvironmentVariable;
    }

    /// <summary>
    /// Compares the S2C frames captured from <paramref name="oldFrames"/> and <paramref name="newFrames"/>
    /// after applying allowlisted normalization rules. C2S frames in either sequence are ignored.
    /// </summary>
    public PacketReplayReport CompareFrames(
        string label,
        RealmId realm,
        IEnumerable<PacketFrame> oldFrames,
        IEnumerable<PacketFrame> newFrames)
    {
        DeveloperHubGuard.EnsureOff(this._getEnvironmentVariable);

        var oldS2C = PacketFrameReader.ExtractS2CFrames(oldFrames)
            .Select(f => this._policy.Normalize(realm, f))
            .ToArray();
        var newS2C = PacketFrameReader.ExtractS2CFrames(newFrames)
            .Select(f => this._policy.Normalize(realm, f))
            .ToArray();

        var mismatches = new List<PacketMismatch>();
        var comparedBytes = 0;

        if (oldS2C.Length != newS2C.Length)
        {
            mismatches.Add(new PacketMismatch(
                label,
                realm,
                FrameIndex: null,
                ByteOffset: null,
                PacketTag: "frame-count",
                Expected: oldS2C.Length.ToString(),
                Actual: newS2C.Length.ToString(),
                Detail: "S2C frame count mismatch"));
        }

        var pairCount = Math.Min(oldS2C.Length, newS2C.Length);
        var streamOffset = 0;
        for (var i = 0; i < pairCount; i++)
        {
            var oldFrame = oldS2C[i];
            var newFrame = newS2C[i];
            var tag = FormatPacketTag(oldFrame.Code, oldFrame.SubCode);

            if (oldFrame.Payload.Length != newFrame.Payload.Length)
            {
                mismatches.Add(new PacketMismatch(
                    label,
                    realm,
                    i,
                    streamOffset,
                    tag,
                    $"len={oldFrame.Payload.Length} ({PacketFrameReader.FormatHex(oldFrame.Payload)})",
                    $"len={newFrame.Payload.Length} ({PacketFrameReader.FormatHex(newFrame.Payload)})",
                    "S2C frame length mismatch"));
                streamOffset += oldFrame.Payload.Length;
                continue;
            }

            for (var b = 0; b < oldFrame.Payload.Length; b++)
            {
                // Treat a byte as masked only if both sides agree it is masked by an allowlisted rule.
                // If a rule masks only one side (e.g., different opcode), the mismatch must still surface.
                if (oldFrame.MaskedOffsets[b] && newFrame.MaskedOffsets[b])
                {
                    continue;
                }

                comparedBytes++;
                if (oldFrame.Payload[b] != newFrame.Payload[b])
                {
                    mismatches.Add(new PacketMismatch(
                        label,
                        realm,
                        i,
                        b,
                        tag,
                        $"0x{oldFrame.Payload[b]:X2}",
                        $"0x{newFrame.Payload[b]:X2}",
                        $"byte mismatch at frame offset {b}, stream offset {streamOffset + b}"));
                }
            }

            // When metadata stripping is disabled, compare the metadata fields strictly too.
            if (!this._policy.StripTimestamp && oldFrame.Timestamp != newFrame.Timestamp)
            {
                mismatches.Add(new PacketMismatch(
                    label,
                    realm,
                    i,
                    ByteOffset: null,
                    tag,
                    oldFrame.Timestamp.Ticks.ToString(),
                    newFrame.Timestamp.Ticks.ToString(),
                    "timestamp mismatch (not normalized)"));
            }

            if (!this._policy.StripConnectionId && !string.Equals(oldFrame.ConnectionId, newFrame.ConnectionId, StringComparison.Ordinal))
            {
                mismatches.Add(new PacketMismatch(
                    label,
                    realm,
                    i,
                    ByteOffset: null,
                    tag,
                    oldFrame.ConnectionId ?? "<null>",
                    newFrame.ConnectionId ?? "<null>",
                    "connectionId mismatch (not normalized)"));
            }

            if (!this._policy.StripSessionId && !string.Equals(oldFrame.SessionId, newFrame.SessionId, StringComparison.Ordinal))
            {
                mismatches.Add(new PacketMismatch(
                    label,
                    realm,
                    i,
                    ByteOffset: null,
                    tag,
                    oldFrame.SessionId ?? "<null>",
                    newFrame.SessionId ?? "<null>",
                    "sessionId mismatch (not normalized)"));
            }

            streamOffset += oldFrame.Payload.Length;
        }

        return new PacketReplayReport(realm, oldS2C.Length, newS2C.Length, comparedBytes, mismatches);
    }

    /// <summary>
    /// Compares two raw concatenated decrypted S2C byte streams by splitting both with
    /// <see cref="PacketFrameReader.ReadRawStream"/> and comparing frame-by-frame.
    /// </summary>
    public PacketReplayReport CompareRawS2CStreams(
        string label,
        RealmId realm,
        ReadOnlySpan<byte> oldStream,
        ReadOnlySpan<byte> newStream)
    {
        DeveloperHubGuard.EnsureOff(this._getEnvironmentVariable);

        var oldFrames = PacketFrameReader.ReadRawStream(oldStream, PacketDirection.S2C);
        var newFrames = PacketFrameReader.ReadRawStream(newStream, PacketDirection.S2C);
        return this.CompareFrames(label, realm, oldFrames, newFrames);
    }

    private static string FormatPacketTag(byte? code, byte? subCode)
    {
        if (code is null)
        {
            return "unknown";
        }

        return subCode is { } sc ? $"0x{code.Value:X2}-0x{sc:X2}" : $"0x{code.Value:X2}";
    }
}
