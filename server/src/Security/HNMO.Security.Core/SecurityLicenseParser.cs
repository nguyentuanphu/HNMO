// <copyright file="SecurityLicenseParser.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Security.Core;

using System.Globalization;
using System.Text.Json;

/// <summary>
/// Pure, reflection-free parser and cryptographic verifier for HNMO <c>license.hnmo</c> payloads.
/// </summary>
public static class SecurityLicenseParser
{
    /// <summary>Default player cap when no valid license is active.</summary>
    public const int DefaultMaximumPlayers = 10;

    /// <summary>Default allowed concurrent folders when a license omits <c>folders</c>.</summary>
    public const int DefaultFolders = 1;

    /// <summary>Maximum allowed concurrent folders clamped on any license.</summary>
    public const int MaximumFolders = 50;

    /// <summary>Maximum allowed length of a normalized feature identifier.</summary>
    public const int MaxFeatureIdLength = 48;

    /// <summary>Maximum number of feature identifiers accepted in a license or feature-policy array.</summary>
    public const int MaxFeatureCount = 256;

    /// <summary>Canonicalizes legacy feature identifiers (for example <c>ultimate-autoplay:boss-alerts</c>) without validating syntax.</summary>
    /// <param name="normalizedLowercaseId">Lowercase trimmed feature identifier.</param>
    /// <returns>Canonical identifier.</returns>
    public static string CanonicalizeFeatureAlias(string normalizedLowercaseId)
        => string.Equals(normalizedLowercaseId, "ultimate-autoplay:boss-alerts", StringComparison.Ordinal)
            ? "ultimate-autoplay:boss-focus"
            : normalizedLowercaseId;

    /// <summary>Validates, normalizes, and canonicalizes a feature identifier matching <c>[a-z0-9][a-z0-9:_-]{1,47}</c>.</summary>
    /// <param name="value">Raw feature identifier.</param>
    /// <returns>The canonical normalized lowercase identifier, or <c>null</c> if invalid.</returns>
    public static string? NormalizeFeatureId(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var normalized = value.Trim().ToLowerInvariant();
        if (normalized.Length < 2 || normalized.Length > MaxFeatureIdLength)
        {
            return null;
        }

        var first = normalized[0];
        if (!((first >= 'a' && first <= 'z') || (first >= '0' && first <= '9')))
        {
            return null;
        }

        for (int i = 1; i < normalized.Length; i++)
        {
            var ch = normalized[i];
            var ok = (ch >= 'a' && ch <= 'z')
                || (ch >= '0' && ch <= '9')
                || ch == ':'
                || ch == '_'
                || ch == '-';
            if (!ok)
            {
                return null;
            }
        }

        return CanonicalizeFeatureAlias(normalized);
    }

    /// <summary>Normalizes a season identifier token without falling back to a default season.</summary>
    /// <param name="value">Raw season value.</param>
    /// <returns>Normalized lowercase season key, or an empty string if null or invalid.</returns>
    public static string NormalizeSeasonKey(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return string.Empty;
        }

        var normalized = value.Trim().ToLowerInvariant();
        if (normalized.Length > 32)
        {
            return string.Empty;
        }

        foreach (var ch in normalized)
        {
            if ((ch < 'a' || ch > 'z') && (ch < '0' || ch > '9') && ch != '-' && ch != '_')
            {
                return string.Empty;
            }
        }

        return normalized;
    }

    /// <summary>
    /// Verifies and parses <paramref name="licenseBytes"/> against a set of candidate PEM public keys.
    /// </summary>
    /// <param name="licenseBytes">Raw <c>license.hnmo</c> UTF-8 JSON bytes.</param>
    /// <param name="publicKeysPem">Candidate PEM public keys tried in priority order.</param>
    /// <param name="machineId">Current machine identity string.</param>
    /// <param name="today">Current UTC date.</param>
    /// <param name="legacyMachineId">Optional legacy machine identity string.</param>
    /// <param name="season">Current season identifier (defaults to <c>s6</c>).</param>
    /// <returns>Structured validation result.</returns>
    public static LicenseValidationResult VerifyWithKeys(
        byte[]? licenseBytes,
        IReadOnlyList<byte[]> publicKeysPem,
        string machineId,
        DateOnly today,
        string? legacyMachineId = null,
        string? season = null)
        => VerifyWithKeys(licenseBytes, publicKeysPem, machineId, today, legacyMachineId, season, legacyRetired: false);

    /// <summary>
    /// Verifies and parses <paramref name="licenseBytes"/> against a set of candidate PEM public keys,
    /// honouring retired legacy bindings.
    /// </summary>
    /// <param name="licenseBytes">Raw <c>license.hnmo</c> UTF-8 JSON bytes.</param>
    /// <param name="publicKeysPem">Candidate PEM public keys tried in priority order.</param>
    /// <param name="machineId">Current machine identity string.</param>
    /// <param name="today">Current UTC date.</param>
    /// <param name="legacyMachineId">Optional legacy machine identity string.</param>
    /// <param name="season">Current season identifier (defaults to <c>s6</c>).</param>
    /// <param name="legacyRetired"><c>true</c> when this licence's legacy computer-name binding was retired by the Hub.</param>
    /// <returns>Structured validation result.</returns>
    public static LicenseValidationResult VerifyWithKeys(
        byte[]? licenseBytes,
        IReadOnlyList<byte[]> publicKeysPem,
        string machineId,
        DateOnly today,
        string? legacyMachineId,
        string? season,
        bool legacyRetired)
    {
        if (publicKeysPem.Count == 0)
        {
            return Default(LicenseValidationStatus.InvalidSignature, $"No public key is embedded: up to {DefaultMaximumPlayers} players at once.");
        }

        LicenseValidationResult? firstResult = null;
        foreach (var keyPem in publicKeysPem)
        {
            if (keyPem.Length == 0)
            {
                continue;
            }

            var current = Verify(licenseBytes, keyPem, machineId, today, legacyMachineId, season, legacyRetired);
            firstResult ??= current;
            if (current.IsValid || current.Status != LicenseValidationStatus.InvalidSignature)
            {
                return current;
            }
        }

        return firstResult ?? Default(LicenseValidationStatus.InvalidSignature, $"No public key is embedded: up to {DefaultMaximumPlayers} players at once.");
    }

    /// <summary>
    /// Verifies and parses <paramref name="licenseBytes"/> against a single SPKI PEM Ed25519 public key.
    /// </summary>
    /// <param name="licenseBytes">Raw <c>license.hnmo</c> UTF-8 JSON bytes.</param>
    /// <param name="publicKeyPem">Ed25519 public key in PEM format.</param>
    /// <param name="machineId">Current machine identity string.</param>
    /// <param name="today">Current UTC date.</param>
    /// <param name="legacyMachineId">Optional legacy machine identity string.</param>
    /// <param name="season">Current season identifier (defaults to <c>s6</c>).</param>
    /// <returns>Structured validation result.</returns>
    public static LicenseValidationResult Verify(
        byte[]? licenseBytes,
        byte[] publicKeyPem,
        string machineId,
        DateOnly today,
        string? legacyMachineId = null,
        string? season = null)
        => Verify(licenseBytes, publicKeyPem, machineId, today, legacyMachineId, season, legacyRetired: false);

    /// <summary>
    /// Verifies and parses <paramref name="licenseBytes"/> against a single SPKI PEM Ed25519 public key,
    /// honouring the licence's signed <c>legacyAllowed</c> claim and Hub-retired legacy bindings.
    /// </summary>
    /// <param name="licenseBytes">Raw <c>license.hnmo</c> UTF-8 JSON bytes.</param>
    /// <param name="publicKeyPem">Ed25519 public key in PEM format.</param>
    /// <param name="machineId">Current machine identity string.</param>
    /// <param name="today">Current UTC date.</param>
    /// <param name="legacyMachineId">Optional legacy machine identity string.</param>
    /// <param name="season">Current season identifier (defaults to <c>s6</c>).</param>
    /// <param name="legacyRetired"><c>true</c> when this licence's legacy computer-name binding was retired by the Hub.</param>
    /// <returns>Structured validation result.</returns>
    public static LicenseValidationResult Verify(
        byte[]? licenseBytes,
        byte[] publicKeyPem,
        string machineId,
        DateOnly today,
        string? legacyMachineId,
        string? season,
        bool legacyRetired)
    {
        if (licenseBytes is null)
        {
            return Default(LicenseValidationStatus.Missing, $"No license: up to {DefaultMaximumPlayers} players at once.");
        }

        if (!TryParseEnvelope(licenseBytes, out var payloadBytes, out var signatureBytes))
        {
            return Default(LicenseValidationStatus.Malformed, $"The license file can't be read: up to {DefaultMaximumPlayers} players at once.");
        }

        if (!Ed25519Verifier.VerifyPem(payloadBytes, signatureBytes, publicKeyPem))
        {
            return Default(LicenseValidationStatus.InvalidSignature, $"The license's signature is not valid: up to {DefaultMaximumPlayers} players at once.");
        }

        if (!TryParsePayload(payloadBytes, out var payload))
        {
            return Default(LicenseValidationStatus.Malformed, $"The license file can't be read: up to {DefaultMaximumPlayers} players at once.");
        }

        if (!payload.HasMaxPlayers)
        {
            return Default(LicenseValidationStatus.Malformed, $"The license file can't be read: up to {DefaultMaximumPlayers} players at once.");
        }

        if (payload.MaxPlayers < 1)
        {
            return Default(LicenseValidationStatus.InvalidPlayerCount, "The license allows no players; ignored.");
        }

        if (payload.Expires is { } end && today > end)
        {
            return new LicenseValidationResult(
                LicenseValidationStatus.Expired,
                false,
                DefaultMaximumPlayers,
                payload.Licensee,
                end,
                $"The license of {payload.Licensee} expired on {end:yyyy-MM-dd}: up to {DefaultMaximumPlayers} players at once.");
        }

        if (!string.IsNullOrEmpty(payload.Machine)
            && !string.Equals(payload.Machine, machineId, StringComparison.OrdinalIgnoreCase))
        {
            var matchedLegacy = !string.IsNullOrEmpty(legacyMachineId)
                && string.Equals(payload.Machine, legacyMachineId, StringComparison.OrdinalIgnoreCase);
            var legacyPermitted = matchedLegacy && !legacyRetired && payload.LegacyAllowed != false;
            if (!legacyPermitted)
            {
                var detail = matchedLegacy
                    ? $"The license of {payload.Licensee} no longer accepts the legacy computer-name id (this computer is {machineId}): up to {DefaultMaximumPlayers} players at once."
                    : $"The license of {payload.Licensee} is for another computer (this one is {machineId}): up to {DefaultMaximumPlayers} players at once.";
                return new LicenseValidationResult(
                    LicenseValidationStatus.MachineMismatch,
                    false,
                    DefaultMaximumPlayers,
                    payload.Licensee,
                    payload.Expires,
                    detail,
                    LicenceId: payload.Id,
                    Revision: payload.Revision,
                    LegacyAllowed: payload.LegacyAllowed,
                    OtherMachine: matchedLegacy ? null : payload.Machine);
            }
        }

        if (payload.Seasons is { } allowedSeasons)
        {
            var currentSeason = season is null ? "s6" : NormalizeSeasonKey(season);
            if (string.IsNullOrEmpty(currentSeason) || !allowedSeasons.Contains(currentSeason))
            {
                return new LicenseValidationResult(
                    LicenseValidationStatus.SeasonMismatch,
                    false,
                    DefaultMaximumPlayers,
                    payload.Licensee,
                    payload.Expires,
                    $"The license of {payload.Licensee} doesn't include this season ({currentSeason}): up to {DefaultMaximumPlayers} players at once.",
                    allowedSeasons,
                    LicenceId: payload.Id,
                    Revision: payload.Revision,
                    LegacyAllowed: payload.LegacyAllowed);
            }
        }

        var until = payload.Expires is { } last ? $" until {last:yyyy-MM-dd}" : string.Empty;
        return new LicenseValidationResult(
            LicenseValidationStatus.Valid,
            true,
            payload.MaxPlayers,
            payload.Licensee,
            payload.Expires,
            $"Licensed to {payload.Licensee}: up to {payload.MaxPlayers} players at once{until}.",
            payload.Seasons,
            payload.Folders,
            payload.Features,
            payload.FeatureAddonOnly,
            payload.Id,
            payload.Revision,
            payload.LegacyAllowed);
    }

    private static LicenseValidationResult Default(LicenseValidationStatus status, string message)
        => new(status, false, DefaultMaximumPlayers, null, null, message);

    private static ReadOnlySpan<byte> StripUtf8Bom(ReadOnlySpan<byte> bytes)
        => bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF
            ? bytes[3..]
            : bytes;

    internal static bool TryParseEnvelope(ReadOnlySpan<byte> bytes, out byte[] payloadBytes, out byte[] signatureBytes)
    {
        payloadBytes = Array.Empty<byte>();
        signatureBytes = Array.Empty<byte>();
        string? payloadB64 = null;
        string? signatureB64 = null;

        try
        {
            var reader = new Utf8JsonReader(StripUtf8Bom(bytes), new JsonReaderOptions { CommentHandling = JsonCommentHandling.Disallow });
            if (!reader.Read() || reader.TokenType != JsonTokenType.StartObject)
            {
                return false;
            }

            while (reader.Read())
            {
                if (reader.TokenType == JsonTokenType.EndObject)
                {
                    break;
                }

                if (reader.TokenType != JsonTokenType.PropertyName)
                {
                    return false;
                }

                if (reader.ValueTextEquals("payload"u8))
                {
                    if (!reader.Read() || reader.TokenType != JsonTokenType.String)
                    {
                        return false;
                    }

                    payloadB64 = reader.GetString();
                }
                else if (reader.ValueTextEquals("signature"u8))
                {
                    if (!reader.Read() || reader.TokenType != JsonTokenType.String)
                    {
                        return false;
                    }

                    signatureB64 = reader.GetString();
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

            if (payloadB64 is null || signatureB64 is null)
            {
                return false;
            }

            payloadBytes = Convert.FromBase64String(payloadB64);
            signatureBytes = Convert.FromBase64String(signatureB64);
            return true;
        }
        catch (Exception ex) when (ex is JsonException or FormatException)
        {
            return false;
        }
    }

    private static bool TryParsePayload(ReadOnlySpan<byte> payloadBytes, out ParsedPayload payload)
    {
        payload = new ParsedPayload { Folders = DefaultFolders };
        try
        {
            var reader = new Utf8JsonReader(StripUtf8Bom(payloadBytes), new JsonReaderOptions { CommentHandling = JsonCommentHandling.Disallow });
            if (!reader.Read() || reader.TokenType != JsonTokenType.StartObject)
            {
                return false;
            }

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

                if (reader.ValueTextEquals("maxPlayers"u8))
                {
                    if (!reader.Read() || reader.TokenType != JsonTokenType.Number || !reader.TryGetInt32(out var maxPlayers))
                    {
                        return false;
                    }

                    payload.HasMaxPlayers = true;
                    payload.MaxPlayers = maxPlayers;
                }
                else if (reader.ValueTextEquals("licensee"u8))
                {
                    if (!reader.Read())
                    {
                        return false;
                    }

                    payload.Licensee = reader.TokenType switch
                    {
                        JsonTokenType.String => reader.GetString(),
                        JsonTokenType.Null => null,
                        _ => throw new JsonException("Invalid licensee token."),
                    };
                }
                else if (reader.ValueTextEquals("expires"u8))
                {
                    if (!reader.Read())
                    {
                        return false;
                    }

                    if (reader.TokenType == JsonTokenType.String)
                    {
                        var dateStr = reader.GetString();
                        if (!DateOnly.TryParseExact(dateStr, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsedDate))
                        {
                            return false;
                        }

                        payload.Expires = parsedDate;
                    }
                    else
                    {
                        reader.Skip();
                    }
                }
                else if (reader.ValueTextEquals("machine"u8))
                {
                    if (!reader.Read())
                    {
                        return false;
                    }

                    if (reader.TokenType == JsonTokenType.String)
                    {
                        payload.Machine = reader.GetString();
                    }
                    else
                    {
                        reader.Skip();
                    }
                }
                else if (reader.ValueTextEquals("folders"u8))
                {
                    if (!reader.Read())
                    {
                        return false;
                    }

                    if (reader.TokenType == JsonTokenType.Number && reader.TryGetInt32(out var count))
                    {
                        payload.Folders = Math.Clamp(count, DefaultFolders, MaximumFolders);
                    }
                    else
                    {
                        reader.Skip();
                    }
                }
                else if (reader.ValueTextEquals("seasons"u8))
                {
                    if (!reader.Read())
                    {
                        return false;
                    }

                    if (reader.TokenType == JsonTokenType.StartArray)
                    {
                        var seasons = new List<string>();
                        while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
                        {
                            if (reader.TokenType == JsonTokenType.String)
                            {
                                var normalized = NormalizeSeasonKey(reader.GetString());
                                if (!string.IsNullOrEmpty(normalized) && !seasons.Contains(normalized))
                                {
                                    seasons.Add(normalized);
                                }
                            }
                            else
                            {
                                reader.Skip();
                            }
                        }

                        payload.Seasons = seasons;
                    }
                    else
                    {
                        reader.Skip();
                    }
                }
                else if (reader.ValueTextEquals("features"u8))
                {
                    if (!reader.Read())
                    {
                        return false;
                    }

                    if (reader.TokenType == JsonTokenType.StartArray)
                    {
                        var features = new List<string>();
                        var seen = new HashSet<string>(StringComparer.Ordinal);
                        while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
                        {
                            if (reader.TokenType == JsonTokenType.String)
                            {
                                var normalized = NormalizeFeatureId(reader.GetString());
                                if (normalized is not null && features.Count < MaxFeatureCount && seen.Add(normalized))
                                {
                                    features.Add(normalized);
                                }
                            }
                            else
                            {
                                reader.Skip();
                            }
                        }

                        payload.Features = features;
                    }
                    else
                    {
                        reader.Skip();
                    }
                }
                else if (reader.ValueTextEquals("featureAddonOnly"u8))
                {
                    if (!reader.Read())
                    {
                        return false;
                    }

                    if (reader.TokenType is JsonTokenType.True or JsonTokenType.False)
                    {
                        payload.FeatureAddonOnly = reader.GetBoolean();
                    }
                    else
                    {
                        reader.Skip();
                    }
                }
                else if (reader.ValueTextEquals("id"u8))
                {
                    if (!reader.Read())
                    {
                        return false;
                    }

                    if (reader.TokenType == JsonTokenType.String)
                    {
                        payload.Id = reader.GetString();
                    }
                    else
                    {
                        reader.Skip();
                    }
                }
                else if (reader.ValueTextEquals("legacyAllowed"u8))
                {
                    if (!reader.Read())
                    {
                        return false;
                    }

                    if (reader.TokenType is JsonTokenType.True or JsonTokenType.False)
                    {
                        payload.LegacyAllowed = reader.GetBoolean();
                    }
                    else
                    {
                        reader.Skip();
                    }
                }
                else if (reader.ValueTextEquals("revision"u8))
                {
                    if (!reader.Read())
                    {
                        return false;
                    }

                    if (reader.TokenType == JsonTokenType.Number && reader.TryGetInt64(out var rev))
                    {
                        payload.Revision = rev;
                    }
                    else
                    {
                        reader.Skip();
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

            return false;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private struct ParsedPayload
    {
        public bool HasMaxPlayers;
        public int MaxPlayers;
        public string? Licensee;
        public DateOnly? Expires;
        public string? Machine;
        public List<string>? Seasons;
        public List<string>? Features;
        public int Folders;
        public long? Revision;
        public bool FeatureAddonOnly;
        public string? Id;
        public bool? LegacyAllowed;
    }
}
