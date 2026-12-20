// <copyright file="LicenceHeartbeatVerifier.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Security.Core;

using System.Globalization;
using System.Text;
using System.Text.Json;

/// <summary>
/// Pure, reflection-free, NativeAOT-compatible Ed25519 verifier and canonical proof builder for
/// <c>POST /api/licence-heartbeat</c> (1.0.9 Task L).
/// </summary>
public static class LicenceHeartbeatVerifier
{
    /// <summary>Maximum allowed grace window duration accepted from a signed lease (7 days + 1 day slack).</summary>
    public static readonly TimeSpan MaxGraceWindow = TimeSpan.FromDays(8);

    /// <summary>Maximum allowed backward clock skew when comparing against persisted Hub time.</summary>
    public static readonly TimeSpan MaxClockSkew = TimeSpan.FromMinutes(5);

    /// <summary>Domain prefix string for signing request proofs.</summary>
    public const string ProofDomainText = "HNMO-LICENCE-HEARTBEAT-PROOF-V1\n";

    /// <summary>Gets the domain separation prefix required for signed heartbeat lease responses.</summary>
    public static ReadOnlySpan<byte> LeaseDomainPrefix => "HNMO-LICENCE-HEARTBEAT-V1\n"u8;

    /// <summary>Gets the domain separation prefix required for heartbeat request proofs.</summary>
    public static ReadOnlySpan<byte> ProofDomainPrefix => "HNMO-LICENCE-HEARTBEAT-PROOF-V1\n"u8;

    /// <summary>
    /// Builds the canonical UTF-8 proof message expected by the Hub's <c>POST /api/licence-heartbeat</c> endpoint.
    /// </summary>
    /// <param name="licenceId">Licence identifier.</param>
    /// <param name="machine">Canonical lowercase machine identifier.</param>
    /// <param name="legacyMachine">Optional lowercase legacy machine identifier (omitted if empty or equal to <paramref name="machine"/>).</param>
    /// <param name="bootId">Lowercase UUIDv4 process boot identifier.</param>
    /// <param name="sentAtUtc">ISO-8601 UTC timestamp string.</param>
    /// <param name="hasRealMachineId"><c>true</c> when <paramref name="machine"/> comes from a real OS system ID.</param>
    /// <returns>UTF-8 canonical message bytes.</returns>
    public static byte[] BuildProofMessage(
        string licenceId,
        string machine,
        string? legacyMachine,
        string bootId,
        string sentAtUtc,
        bool hasRealMachineId)
    {
        var cleanLegacy = !string.IsNullOrEmpty(legacyMachine)
            && !string.Equals(legacyMachine, machine, StringComparison.OrdinalIgnoreCase)
            ? legacyMachine.Trim().ToLowerInvariant()
            : string.Empty;
        var text = string.Concat(
            ProofDomainText,
            licenceId.Trim(),
            "\n",
            machine.Trim().ToLowerInvariant(),
            "\n",
            cleanLegacy,
            "\n",
            bootId.Trim().ToLowerInvariant(),
            "\n",
            sentAtUtc.Trim(),
            "\n",
            hasRealMachineId ? "1" : "0");
        return Encoding.UTF8.GetBytes(text);
    }

    /// <summary>Verifies a signed heartbeat lease JSON envelope against one or more trusted Hub licence SPKI PEM public keys.</summary>
    /// <param name="leaseJson">Raw UTF-8 JSON bytes of the lease response.</param>
    /// <param name="licencePublicKeysPem">Ordered list of trusted Hub licence SPKI PEM public keys.</param>
    /// <param name="expectedLicenceId">Licence ID sent in the request.</param>
    /// <param name="expectedMachine">Machine ID sent in the request.</param>
    /// <param name="expectedBootId">Boot UUIDv4 sent in the request.</param>
    /// <param name="persistedHubUtc">Optional previously verified Hub UTC high-water timestamp for anti-replay.</param>
    /// <returns>Fail-closed validation result.</returns>
    public static LicenceHeartbeatValidationResult VerifyWithKeys(
        ReadOnlySpan<byte> leaseJson,
        IReadOnlyList<byte[]> licencePublicKeysPem,
        string expectedLicenceId,
        string expectedMachine,
        string expectedBootId,
        DateTimeOffset? persistedHubUtc = null)
    {
        if (licencePublicKeysPem.Count == 0)
        {
            return new(LicenceHeartbeatStatus.InvalidSignature, false, "No Hub licence public key provided.");
        }

        LicenceHeartbeatValidationResult? firstResult = null;
        foreach (var keyPem in licencePublicKeysPem)
        {
            if (keyPem.Length == 0)
            {
                continue;
            }

            var current = Verify(leaseJson, keyPem, expectedLicenceId, expectedMachine, expectedBootId, persistedHubUtc);
            firstResult ??= current;
            if (current.IsValid || current.Status != LicenceHeartbeatStatus.InvalidSignature)
            {
                return current;
            }
        }

        return firstResult ?? new(LicenceHeartbeatStatus.InvalidSignature, false, "No Hub licence public key provided.");
    }

    /// <summary>Verifies a signed heartbeat lease JSON envelope against a single trusted Hub licence SPKI PEM public key.</summary>
    /// <param name="leaseJson">Raw UTF-8 JSON bytes of the lease response.</param>
    /// <param name="licencePublicKeyPem">Trusted Hub licence SPKI PEM public key.</param>
    /// <param name="expectedLicenceId">Licence ID sent in the request.</param>
    /// <param name="expectedMachine">Machine ID sent in the request.</param>
    /// <param name="expectedBootId">Boot UUIDv4 sent in the request.</param>
    /// <param name="persistedHubUtc">Optional previously verified Hub UTC high-water timestamp for anti-replay.</param>
    /// <returns>Fail-closed validation result.</returns>
    public static LicenceHeartbeatValidationResult Verify(
        ReadOnlySpan<byte> leaseJson,
        byte[] licencePublicKeyPem,
        string expectedLicenceId,
        string expectedMachine,
        string expectedBootId,
        DateTimeOffset? persistedHubUtc = null)
    {
        if (leaseJson.IsEmpty)
        {
            return new(LicenceHeartbeatStatus.Missing, false, "No heartbeat lease response was provided.");
        }

        if (licencePublicKeyPem.Length == 0)
        {
            return new(LicenceHeartbeatStatus.InvalidSignature, false, "No Hub licence public key provided.");
        }

        if (!TryParseLeaseObject(leaseJson, requireEnvelope: true, out var outer, out var payloadB64, out var signatureB64, out var versionError))
        {
            return versionError
                ? new(LicenceHeartbeatStatus.UnsupportedVersion, false, "Heartbeat lease version is unsupported.")
                : new(LicenceHeartbeatStatus.Malformed, false, "Heartbeat lease JSON envelope could not be parsed.");
        }

        if (string.IsNullOrWhiteSpace(payloadB64) || string.IsNullOrWhiteSpace(signatureB64))
        {
            return new(LicenceHeartbeatStatus.InvalidSignature, false, "Heartbeat lease is missing payload or signature.");
        }

        byte[] payloadBytes;
        byte[] signatureBytes;
        try
        {
            payloadBytes = Convert.FromBase64String(payloadB64);
            signatureBytes = Convert.FromBase64String(signatureB64);
        }
        catch (FormatException)
        {
            return new(LicenceHeartbeatStatus.Malformed, false, "Heartbeat lease payload or signature is not valid Base64.");
        }

        if (!Ed25519Verifier.VerifyDomainSeparatedPem(LeaseDomainPrefix, payloadBytes, signatureBytes, licencePublicKeyPem))
        {
            return new(LicenceHeartbeatStatus.InvalidSignature, false, "Heartbeat lease Ed25519 signature verification failed.");
        }

        if (!TryParseLeaseObject(payloadBytes, requireEnvelope: false, out var signed, out _, out _, out var signedVersionError))
        {
            return signedVersionError
                ? new(LicenceHeartbeatStatus.UnsupportedVersion, false, "Signed heartbeat lease version is unsupported.")
                : new(LicenceHeartbeatStatus.Malformed, false, "Signed heartbeat lease claims are missing or invalid.");
        }

        if (!ClaimsMatch(outer, signed))
        {
            return new(LicenceHeartbeatStatus.EnvelopeMismatch, false, "Top-level heartbeat lease fields do not match signed claims.");
        }

        if (!string.Equals(signed.LicenceId, expectedLicenceId.Trim(), StringComparison.Ordinal))
        {
            return new(LicenceHeartbeatStatus.LicenceIdMismatch, false, "Heartbeat lease licenceId does not match this licence.");
        }

        if (!string.Equals(signed.Machine, expectedMachine, StringComparison.OrdinalIgnoreCase))
        {
            return new(LicenceHeartbeatStatus.MachineMismatch, false, "Heartbeat lease machine does not match this computer.");
        }

        if (!string.Equals(signed.BootId, expectedBootId, StringComparison.OrdinalIgnoreCase))
        {
            return new(LicenceHeartbeatStatus.BootIdMismatch, false, "Heartbeat lease bootId does not match this process boot.");
        }

        if (signed.GraceExpiresUtc < signed.HubUtc || (signed.GraceExpiresUtc - signed.HubUtc) > MaxGraceWindow)
        {
            return new(LicenceHeartbeatStatus.InvalidTimestamp, false, "Heartbeat lease grace window is invalid or exceeds bounds.");
        }

        if (persistedHubUtc is { } hw && signed.HubUtc + MaxClockSkew < hw)
        {
            return new(LicenceHeartbeatStatus.ClockRollback, false, "Heartbeat lease hubUtc moved backwards behind persisted high-water time.");
        }

        return new(LicenceHeartbeatStatus.Valid, true, $"Heartbeat lease verified ({signed.Status}).", signed);
    }

    private static bool ClaimsMatch(LicenceHeartbeatClaims outer, LicenceHeartbeatClaims signed)
        => outer.Version == signed.Version
            && string.Equals(outer.LicenceId, signed.LicenceId, StringComparison.Ordinal)
            && string.Equals(outer.Machine, signed.Machine, StringComparison.Ordinal)
            && string.Equals(outer.BootId, signed.BootId, StringComparison.Ordinal)
            && outer.HubUtc == signed.HubUtc
            && outer.GraceExpiresUtc == signed.GraceExpiresUtc
            && string.Equals(outer.Status, signed.Status, StringComparison.Ordinal)
            && outer.WithdrawnExtras == signed.WithdrawnExtras
            && outer.AllowedConcurrentBoots == signed.AllowedConcurrentBoots
            && outer.ObservedConcurrentBoots == signed.ObservedConcurrentBoots
            && outer.ConcurrentFlag == signed.ConcurrentFlag
            && outer.LegacyMoved == signed.LegacyMoved
            && outer.LegacyRetired == signed.LegacyRetired
            && string.Equals(outer.NoticeEn, signed.NoticeEn, StringComparison.Ordinal)
            && string.Equals(outer.NoticeVi, signed.NoticeVi, StringComparison.Ordinal)
            && outer.Revision == signed.Revision
            && string.Equals(outer.MigratedLicence, signed.MigratedLicence, StringComparison.Ordinal);

    private static bool IsValidStatus(string status)
        => status is "active" or "concurrent-flagged" or "withdrawn-extras" or "legacy-rejected";

    private static ReadOnlySpan<byte> StripUtf8Bom(ReadOnlySpan<byte> bytes)
        => bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF
            ? bytes[3..]
            : bytes;

    private static bool TryParseLeaseObject(
        ReadOnlySpan<byte> jsonBytes,
        bool requireEnvelope,
        out LicenceHeartbeatClaims claims,
        out string? payloadB64,
        out string? signatureB64,
        out bool unsupportedVersion)
    {
        claims = null!;
        payloadB64 = null;
        signatureB64 = null;
        unsupportedVersion = false;

        int? version = null;
        string? licenceId = null;
        string? machine = null;
        string? bootId = null;
        DateTimeOffset? hubUtc = null;
        DateTimeOffset? graceExpiresUtc = null;
        string? status = null;
        bool? withdrawnExtras = null;
        int? allowedConcurrentBoots = null;
        int? observedConcurrentBoots = null;
        bool? concurrentFlag = null;
        bool? legacyMoved = null;
        bool? legacyRetired = null;
        string? noticeEn = null;
        string? noticeVi = null;
        long? revision = null;
        string? migratedLicence = null;

        try
        {
            var reader = new Utf8JsonReader(StripUtf8Bom(jsonBytes), new JsonReaderOptions { CommentHandling = JsonCommentHandling.Disallow });
            if (!reader.Read() || reader.TokenType != JsonTokenType.StartObject)
            {
                return false;
            }

            var sawEndObject = false;
            while (reader.Read())
            {
                if (reader.TokenType == JsonTokenType.EndObject)
                {
                    sawEndObject = true;
                    break;
                }

                if (reader.TokenType != JsonTokenType.PropertyName)
                {
                    return false;
                }

                if (reader.ValueTextEquals("version"u8))
                {
                    if (!reader.Read() || reader.TokenType != JsonTokenType.Number || !reader.TryGetInt32(out var v))
                    {
                        return false;
                    }

                    version = v;
                }
                else if (reader.ValueTextEquals("licenceId"u8))
                {
                    if (!TryReadNonEmptyString(ref reader, out licenceId))
                    {
                        return false;
                    }
                }
                else if (reader.ValueTextEquals("machine"u8))
                {
                    if (!TryReadNonEmptyString(ref reader, out machine))
                    {
                        return false;
                    }
                }
                else if (reader.ValueTextEquals("bootId"u8))
                {
                    if (!TryReadNonEmptyString(ref reader, out bootId))
                    {
                        return false;
                    }
                }
                else if (reader.ValueTextEquals("hubUtc"u8))
                {
                    if (!TryReadIsoUtc(ref reader, out var parsed))
                    {
                        return false;
                    }

                    hubUtc = parsed;
                }
                else if (reader.ValueTextEquals("graceExpiresUtc"u8))
                {
                    if (!TryReadIsoUtc(ref reader, out var parsed))
                    {
                        return false;
                    }

                    graceExpiresUtc = parsed;
                }
                else if (reader.ValueTextEquals("status"u8))
                {
                    if (!TryReadNonEmptyString(ref reader, out status))
                    {
                        return false;
                    }
                }
                else if (reader.ValueTextEquals("withdrawnExtras"u8))
                {
                    if (!TryReadBool(ref reader, out var b))
                    {
                        return false;
                    }

                    withdrawnExtras = b;
                }
                else if (reader.ValueTextEquals("allowedConcurrentBoots"u8))
                {
                    if (!reader.Read() || reader.TokenType != JsonTokenType.Number || !reader.TryGetInt32(out var n) || n < 1)
                    {
                        return false;
                    }

                    allowedConcurrentBoots = n;
                }
                else if (reader.ValueTextEquals("observedConcurrentBoots"u8))
                {
                    if (!reader.Read() || reader.TokenType != JsonTokenType.Number || !reader.TryGetInt32(out var n) || n < 0)
                    {
                        return false;
                    }

                    observedConcurrentBoots = n;
                }
                else if (reader.ValueTextEquals("concurrentFlag"u8))
                {
                    if (!TryReadBool(ref reader, out var b))
                    {
                        return false;
                    }

                    concurrentFlag = b;
                }
                else if (reader.ValueTextEquals("legacyMoved"u8))
                {
                    if (!TryReadBool(ref reader, out var b))
                    {
                        return false;
                    }

                    legacyMoved = b;
                }
                else if (reader.ValueTextEquals("legacyRetired"u8))
                {
                    if (!TryReadBool(ref reader, out var b))
                    {
                        return false;
                    }

                    legacyRetired = b;
                }
                else if (reader.ValueTextEquals("noticeEn"u8))
                {
                    if (!TryReadStringAllowEmpty(ref reader, out noticeEn))
                    {
                        return false;
                    }
                }
                else if (reader.ValueTextEquals("noticeVi"u8))
                {
                    if (!TryReadStringAllowEmpty(ref reader, out noticeVi))
                    {
                        return false;
                    }
                }
                else if (reader.ValueTextEquals("revision"u8))
                {
                    if (!reader.Read() || reader.TokenType != JsonTokenType.Number || !reader.TryGetInt64(out var rev) || rev < 0)
                    {
                        return false;
                    }

                    revision = rev;
                }
                else if (reader.ValueTextEquals("migratedLicence"u8))
                {
                    if (!reader.Read())
                    {
                        return false;
                    }

                    if (reader.TokenType == JsonTokenType.Null)
                    {
                        migratedLicence = null;
                    }
                    else if (reader.TokenType == JsonTokenType.String)
                    {
                        var val = reader.GetString();
                        if (val is null || val.Length == 0)
                        {
                            migratedLicence = null;
                        }
                        else if (string.IsNullOrWhiteSpace(val))
                        {
                            return false;
                        }
                        else
                        {
                            migratedLicence = val;
                        }
                    }
                    else
                    {
                        return false;
                    }
                }
                else if (requireEnvelope && reader.ValueTextEquals("payload"u8))
                {
                    if (!TryReadNonEmptyString(ref reader, out payloadB64))
                    {
                        return false;
                    }
                }
                else if (requireEnvelope && reader.ValueTextEquals("signature"u8))
                {
                    if (!TryReadNonEmptyString(ref reader, out signatureB64))
                    {
                        return false;
                    }
                }
                else
                {
                    if (!reader.Read())
                    {
                        return false;
                    }

                    reader.Skip();
                }
            }

            if (!sawEndObject || reader.Read())
            {
                return false;
            }
        }
        catch (JsonException)
        {
            return false;
        }

        if (version is null)
        {
            return false;
        }

        if (version != 1)
        {
            unsupportedVersion = true;
            return false;
        }

        if (licenceId is null
            || machine is null
            || bootId is null
            || hubUtc is null
            || graceExpiresUtc is null
            || status is null
            || !IsValidStatus(status)
            || withdrawnExtras is null
            || allowedConcurrentBoots is null
            || observedConcurrentBoots is null
            || concurrentFlag is null
            || legacyMoved is null
            || legacyRetired is null
            || noticeEn is null
            || noticeVi is null
            || revision is null)
        {
            return false;
        }

        claims = new LicenceHeartbeatClaims(
            version.Value,
            licenceId,
            machine,
            bootId,
            hubUtc.Value,
            graceExpiresUtc.Value,
            status,
            withdrawnExtras.Value,
            allowedConcurrentBoots.Value,
            observedConcurrentBoots.Value,
            concurrentFlag.Value,
            legacyMoved.Value,
            legacyRetired.Value,
            noticeEn,
            noticeVi,
            revision.Value,
            migratedLicence);
        return true;
    }

    private static bool TryReadNonEmptyString(ref Utf8JsonReader reader, out string? value)
    {
        value = null;
        if (!reader.Read() || reader.TokenType != JsonTokenType.String)
        {
            return false;
        }

        var str = reader.GetString();
        if (string.IsNullOrWhiteSpace(str))
        {
            return false;
        }

        value = str;
        return true;
    }

    private static bool TryReadStringAllowEmpty(ref Utf8JsonReader reader, out string? value)
    {
        value = null;
        if (!reader.Read() || reader.TokenType != JsonTokenType.String)
        {
            return false;
        }

        value = reader.GetString() ?? string.Empty;
        return true;
    }

    private static bool TryReadBool(ref Utf8JsonReader reader, out bool value)
    {
        value = false;
        if (!reader.Read() || reader.TokenType is not (JsonTokenType.True or JsonTokenType.False))
        {
            return false;
        }

        value = reader.GetBoolean();
        return true;
    }

    private static bool TryReadIsoUtc(ref Utf8JsonReader reader, out DateTimeOffset timestamp)
    {
        timestamp = default;
        if (!TryReadNonEmptyString(ref reader, out var str) || str is null || char.IsWhiteSpace(str[0]) || !str.EndsWith('Z'))
        {
            return false;
        }

        return DateTimeOffset.TryParse(
            str,
            CultureInfo.InvariantCulture,
            DateTimeStyles.AdjustToUniversal,
            out timestamp);
    }
}
