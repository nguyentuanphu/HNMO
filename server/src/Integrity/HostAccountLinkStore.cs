// <copyright file="HostAccountLinkStore.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Integrity;

using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using HNMO.Interfaces;

/// <summary>
/// Atomic <c>save/developer-hub.json</c> persistence and offline verification helper for HNMO Hub host links.
/// Shared directly between the server (<c>DeveloperHub</c>) and Bridge/Launcher without duplicating lock or verification logic.
/// </summary>
public static class HostAccountLinkStore
{
    /// <summary>JSON property name matching <c>DeveloperHubState.HostAccountLink</c>.</summary>
    public const string LinkPropertyName = "HostAccountLink";

    /// <summary>JSON property name matching <c>DeveloperHubState.HostAccountToken</c>.</summary>
    public const string TokenPropertyName = "HostAccountToken";

    /// <summary>JSON property name matching <c>DeveloperHubState.HostAccountLinkMinRevision</c>.</summary>
    public const string MinRevisionPropertyName = "HostAccountLinkMinRevision";

    /// <summary>JSON property name matching <c>DeveloperHubState.HostAccountLinkClockHighWaterUtc</c>.</summary>
    public const string ClockHighWaterPropertyName = "HostAccountLinkClockHighWaterUtc";

    private static readonly JsonSerializerOptions WriteJsonOptions = new() { WriteIndented = true };

    /// <summary>
    /// Evaluates an in-memory <see cref="HostAccountLinkState"/> offline against current machine/folder identity
    /// and anti-rollback state.
    /// </summary>
    /// <param name="link">Stored link receipt, or <see langword="null"/> if unlinked.</param>
    /// <param name="minRevision">Persisted monotonic minimum accepted revision.</param>
    /// <param name="clockHighWaterUtc">Persisted monotonic UTC high-water timestamp.</param>
    /// <param name="machineId">Current primary machine ID.</param>
    /// <param name="legacyMachineId">Current legacy machine ID.</param>
    /// <param name="folderCode">Current folder identity code.</param>
    /// <param name="nowUtc">Current UTC timestamp.</param>
    /// <param name="overridePublicKeyPem">Optional PEM public key override for tests.</param>
    /// <returns>A safe <see cref="HostHubLinkStatus"/> containing no secrets.</returns>
    public static HostHubLinkStatus EvaluateOfflineStatus(
        HostAccountLinkState? link,
        long minRevision,
        DateTimeOffset? clockHighWaterUtc,
        string? machineId,
        string? legacyMachineId,
        string? folderCode,
        DateTimeOffset nowUtc,
        byte[]? overridePublicKeyPem = null)
    {
        if (link is null)
        {
            return new HostHubLinkStatus(false, null, null, [], null, "Not linked");
        }

        var effectiveHighWater = MaxTimestamp(clockHighWaterUtc, link.ClockHighWaterUtc);
        var effectiveKeyPem = overridePublicKeyPem ?? IntegrityVerifier.LoadEmbeddedHubLinkKeyPem();
        if (effectiveKeyPem is not { Length: > 0 }
            && HostLinkVerifier.TryValidatePinnedPublicKey(link.PinnedPublicKeyPem, link.KeyId, out var pinnedBytes))
        {
            effectiveKeyPem = pinnedBytes;
        }

        var verification = HostLinkVerifier.Verify(
            link.Payload,
            link.Signature,
            link.KeyId,
            machineId,
            legacyMachineId,
            folderCode,
            nowUtc,
            persistedMinRevision: minRevision,
            persistedClockHighWaterUtc: effectiveHighWater,
            overridePublicKeyPem: effectiveKeyPem);

        if (!verification.IsValid || verification.Claims is null)
        {
            return new HostHubLinkStatus(false, null, null, [], null, verification.Reason);
        }

        return new HostHubLinkStatus(
            true,
            verification.Claims.MaskedEmail,
            verification.Claims.AccountId,
            verification.Claims.AuthMethods,
            link.LinkedAtUtc ?? verification.Claims.IssuedAtUtc,
            verification.Reason);
    }

    /// <summary>
    /// Verifies a signed receipt and builds a normalized <see cref="HostAccountLinkState"/> when valid.
    /// </summary>
    /// <param name="payloadBase64">Base64 claims JSON.</param>
    /// <param name="signatureBase64">Base64 Ed25519 signature.</param>
    /// <param name="keyId">Optional key ID.</param>
    /// <param name="machineId">Current primary machine ID.</param>
    /// <param name="legacyMachineId">Current legacy machine ID.</param>
    /// <param name="folderCode">Current folder identity code.</param>
    /// <param name="nowUtc">Current UTC timestamp.</param>
    /// <param name="existingMinRevision">Existing monotonic minimum revision.</param>
    /// <param name="existingClockHighWaterUtc">Existing monotonic UTC high-water timestamp.</param>
    /// <param name="overridePublicKeyPem">Optional PEM public key override for tests.</param>
    /// <param name="linkState">Outputs the populated state on success.</param>
    /// <param name="nextMinRevision">Outputs the updated monotonic minimum revision.</param>
    /// <param name="nextClockHighWaterUtc">Outputs the updated monotonic high-water timestamp.</param>
    /// <returns>The validation result.</returns>
    public static HostLinkValidationResult TryCreateLinkState(
        string? payloadBase64,
        string? signatureBase64,
        string? keyId,
        string? machineId,
        string? legacyMachineId,
        string? folderCode,
        DateTimeOffset nowUtc,
        long existingMinRevision,
        DateTimeOffset? existingClockHighWaterUtc,
        byte[]? overridePublicKeyPem,
        out HostAccountLinkState? linkState,
        out long nextMinRevision,
        out DateTimeOffset nextClockHighWaterUtc,
        string? pinnedPublicKeyPem = null)
    {
        linkState = null;
        nextMinRevision = existingMinRevision;
        nextClockHighWaterUtc = existingClockHighWaterUtc is { } prev && prev > nowUtc ? prev : nowUtc;

        var embeddedKey = IntegrityVerifier.LoadEmbeddedHubLinkKeyPem();
        byte[]? effectiveKeyPem = embeddedKey is { Length: > 0 } ? embeddedKey : overridePublicKeyPem;
        string? safePinnedPem = null;
        if (embeddedKey is not { Length: > 0 } && !string.IsNullOrWhiteSpace(pinnedPublicKeyPem))
        {
            if (!HostLinkVerifier.TryValidatePinnedPublicKey(pinnedPublicKeyPem, keyId, out var validatedPinned))
            {
                return new HostLinkValidationResult(HostLinkValidationStatus.InvalidSignature, "Hub link pinned public key is invalid or collides with another key purpose.");
            }

            safePinnedPem = pinnedPublicKeyPem.Trim();
            effectiveKeyPem ??= validatedPinned;
        }

        var verification = HostLinkVerifier.Verify(
            payloadBase64,
            signatureBase64,
            keyId,
            machineId,
            legacyMachineId,
            folderCode,
            nowUtc,
            persistedMinRevision: existingMinRevision,
            persistedClockHighWaterUtc: existingClockHighWaterUtc,
            overridePublicKeyPem: effectiveKeyPem);

        if (!verification.IsValid || verification.Claims is null)
        {
            return verification;
        }

        var claims = verification.Claims;
        nextMinRevision = Math.Max(existingMinRevision, claims.Revision);
        linkState = new HostAccountLinkState
        {
            Payload = payloadBase64!.Trim(),
            Signature = signatureBase64!.Trim(),
            KeyId = string.IsNullOrWhiteSpace(keyId) ? null : keyId.Trim(),
            PinnedPublicKeyPem = safePinnedPem,
            AccountId = claims.AccountId,
            MaskedEmail = claims.MaskedEmail,
            AuthMethods = [.. claims.AuthMethods],
            Machine = claims.Machine,
            LegacyMachine = claims.LegacyMachine,
            Folder = claims.Folder,
            Revision = claims.Revision,
            IssuedAtUtc = claims.IssuedAtUtc,
            LinkedAtUtc = nowUtc,
            ClockHighWaterUtc = nextClockHighWaterUtc,
        };
        return verification;
    }

    /// <summary>
    /// Reads and offline-verifies the host-link status from <paramref name="stateFile"/> without network calls.
    /// </summary>
    /// <param name="stateFile">Path to <c>save/developer-hub.json</c>.</param>
    /// <param name="machineId">Current primary machine ID.</param>
    /// <param name="legacyMachineId">Current legacy machine ID.</param>
    /// <param name="folderCode">Current folder code.</param>
    /// <param name="nowUtc">Current UTC timestamp.</param>
    /// <param name="overridePublicKeyPem">Optional PEM public key override for tests.</param>
    /// <returns>Offline-verified <see cref="HostHubLinkStatus"/>.</returns>
    public static HostHubLinkStatus ReadStatus(
        string? stateFile,
        string? machineId,
        string? legacyMachineId,
        string? folderCode,
        DateTimeOffset? nowUtc = null,
        byte[]? overridePublicKeyPem = null)
    {
        if (string.IsNullOrWhiteSpace(stateFile) || !File.Exists(stateFile))
        {
            return new HostHubLinkStatus(false, null, null, [], null, "Not linked");
        }

        try
        {
            var root = ReadRoot(stateFile!);
            var link = DeserializeLink(root);
            var minRevision = ReadInt64(root, MinRevisionPropertyName);
            var highWater = ReadDateTimeOffset(root, ClockHighWaterPropertyName);
            return EvaluateOfflineStatus(
                link,
                minRevision,
                highWater,
                machineId,
                legacyMachineId,
                folderCode,
                nowUtc ?? DateTimeOffset.UtcNow,
                overridePublicKeyPem);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return new HostHubLinkStatus(false, null, null, [], null, "Unable to read host-link state.");
        }
    }

    /// <summary>
    /// Reads the stored Hub account token from <paramref name="stateFile"/> for Hub API calls (never expose to UI/logs).
    /// </summary>
    /// <param name="stateFile">Path to <c>save/developer-hub.json</c>.</param>
    /// <returns>The non-empty token or <see langword="null"/>.</returns>
    public static string? TryReadAccountToken(string? stateFile)
    {
        if (string.IsNullOrWhiteSpace(stateFile) || !File.Exists(stateFile))
        {
            return null;
        }

        try
        {
            var root = ReadRoot(stateFile!);
            var token = root[TokenPropertyName]?.GetValue<string>()?.Trim();
            return string.IsNullOrEmpty(token) ? null : token;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException)
        {
            return null;
        }
    }

    /// <summary>
    /// Reads the persisted <see cref="HostAccountLinkState"/> from <paramref name="stateFile"/>, if present.
    /// </summary>
    /// <param name="stateFile">Path to <c>save/developer-hub.json</c>.</param>
    /// <returns>The stored state, or <see langword="null"/> if absent or unreadable.</returns>
    public static HostAccountLinkState? TryReadCurrentLink(string? stateFile)
    {
        if (string.IsNullOrWhiteSpace(stateFile) || !File.Exists(stateFile))
        {
            return null;
        }

        try
        {
            return DeserializeLink(ReadRoot(stateFile!));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    /// <summary>
    /// Verifies a signed receipt and atomically persists it alongside optional <paramref name="accountToken"/> into <paramref name="stateFile"/>.
    /// </summary>
    /// <param name="stateFile">Path to <c>save/developer-hub.json</c>.</param>
    /// <param name="payloadBase64">Base64 claims JSON.</param>
    /// <param name="signatureBase64">Base64 Ed25519 signature.</param>
    /// <param name="keyId">Optional key ID.</param>
    /// <param name="accountToken">Optional Hub account bearer token (retained strictly in state file).</param>
    /// <param name="machineId">Current primary machine ID.</param>
    /// <param name="legacyMachineId">Current legacy machine ID.</param>
    /// <param name="folderCode">Current folder identity code.</param>
    /// <param name="nowUtc">Current UTC timestamp.</param>
    /// <param name="overridePublicKeyPem">Optional PEM public key override for tests.</param>
    /// <param name="result">Outputs the verification result.</param>
    /// <param name="pinnedPublicKeyPem">Optional TLS-fetched PEM to pin when no embedded Hub link key exists.</param>
    /// <returns><see langword="true"/> if verified and saved; otherwise <see langword="false"/>.</returns>
    public static bool TrySaveVerifiedLink(
        string stateFile,
        string? payloadBase64,
        string? signatureBase64,
        string? keyId,
        string? accountToken,
        string? machineId,
        string? legacyMachineId,
        string? folderCode,
        DateTimeOffset nowUtc,
        byte[]? overridePublicKeyPem,
        out HostLinkValidationResult result,
        string? pinnedPublicKeyPem = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(stateFile);

        try
        {
            using var stateLock = SharedStateFile.Lock(stateFile);
            var root = ReadRootOrEmpty(stateFile);
            var existingLink = DeserializeLink(root);
            var existingMinRev = Math.Max(ReadInt64(root, MinRevisionPropertyName), existingLink?.Revision ?? 0);
            var existingHighWater = MaxTimestamp(ReadDateTimeOffset(root, ClockHighWaterPropertyName), existingLink?.ClockHighWaterUtc);

            result = TryCreateLinkState(
                payloadBase64,
                signatureBase64,
                keyId,
                machineId,
                legacyMachineId,
                folderCode,
                nowUtc,
                existingMinRev,
                existingHighWater,
                overridePublicKeyPem,
                out var linkState,
                out var nextMinRevision,
                out var nextClockHighWaterUtc,
                pinnedPublicKeyPem);

            if (!result.IsValid || linkState is null)
            {
                return false;
            }

            root[LinkPropertyName] = JsonSerializer.SerializeToNode(linkState);
            if (!string.IsNullOrWhiteSpace(accountToken))
            {
                root[TokenPropertyName] = accountToken.Trim();
            }

            root[MinRevisionPropertyName] = nextMinRevision;
            root[ClockHighWaterPropertyName] = nextClockHighWaterUtc;
            SharedStateFile.Replace(stateFile, root.ToJsonString(WriteJsonOptions));
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            result = new HostLinkValidationResult(HostLinkValidationStatus.Missing, "Failed to save host-link state atomically.");
            return false;
        }
    }

    /// <summary>
    /// Atomically removes the stored host-account link and token from <paramref name="stateFile"/> without affecting other fields.
    /// </summary>
    /// <param name="stateFile">Path to <c>save/developer-hub.json</c>.</param>
    public static void ClearLink(string? stateFile)
    {
        if (string.IsNullOrWhiteSpace(stateFile) || !File.Exists(stateFile))
        {
            return;
        }

        try
        {
            using var stateLock = SharedStateFile.Lock(stateFile!);
            var root = ReadRootOrEmpty(stateFile!);
            root.Remove(LinkPropertyName);
            root.Remove(TokenPropertyName);
            SharedStateFile.Replace(stateFile!, root.ToJsonString(WriteJsonOptions));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    /// <summary>
    /// Atomically clears any local link/token and advances <see cref="MinRevisionPropertyName"/> past
    /// <paramref name="revokedRevision"/> so older receipts from a revoked Hub link cannot be replayed.
    /// </summary>
    /// <param name="stateFile">Path to <c>save/developer-hub.json</c>.</param>
    /// <param name="revokedRevision">Revision reported by Hub when unlinked/revoked, if available.</param>
    public static void RecordRevokedRevisionAndClearLink(string? stateFile, long? revokedRevision)
    {
        if (string.IsNullOrWhiteSpace(stateFile))
        {
            return;
        }

        try
        {
            using var stateLock = SharedStateFile.Lock(stateFile);
            var root = File.Exists(stateFile) ? ReadRootOrEmpty(stateFile) : [];
            var existingLink = DeserializeLink(root);
            var currentMin = ReadInt64(root, MinRevisionPropertyName);
            var highestRev = Math.Max(currentMin, Math.Max(existingLink?.Revision ?? 0, revokedRevision ?? 0));
            if (highestRev > 0)
            {
                root[MinRevisionPropertyName] = highestRev + 1;
            }

            root.Remove(LinkPropertyName);
            root.Remove(TokenPropertyName);
            SharedStateFile.Replace(stateFile, root.ToJsonString(WriteJsonOptions));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    private static DateTimeOffset? MaxTimestamp(DateTimeOffset? left, DateTimeOffset? right) => (left, right) switch
    {
        (null, null) => null,
        (not null, null) => left,
        (null, not null) => right,
        ({ } l, { } r) => l >= r ? l : r,
    };

    private static JsonObject ReadRoot(string stateFile)
        => JsonNode.Parse(File.ReadAllText(stateFile)) as JsonObject ?? [];

    private static JsonObject ReadRootOrEmpty(string stateFile)
    {
        if (!File.Exists(stateFile))
        {
            return [];
        }

        try
        {
            return ReadRoot(stateFile);
        }
        catch (JsonException)
        {
            return [];
        }
    }

    private static HostAccountLinkState? DeserializeLink(JsonObject root)
    {
        var node = root[LinkPropertyName];
        if (node is not JsonObject)
        {
            return null;
        }

        try
        {
            return node.Deserialize<HostAccountLinkState>();
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static long ReadInt64(JsonObject root, string name)
    {
        if (root[name] is JsonValue val && val.TryGetValue<long>(out var num))
        {
            return num;
        }

        return 0;
    }

    private static DateTimeOffset? ReadDateTimeOffset(JsonObject root, string name)
    {
        if (root[name] is JsonValue val && val.TryGetValue<DateTimeOffset>(out var dto))
        {
            return dto;
        }

        return null;
    }
}
