// <copyright file="DeveloperHub.HostLink.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using HNMO.Integrity;
using HNMO.Interfaces;

/// <summary>
/// Offline verification and atomic state persistence helpers for linking the host folder to an HNMO Hub account.
/// Delegates shared verification and lock-protected state rules to <see cref="HostAccountLinkStore"/>.
/// </summary>
public static partial class DeveloperHub
{
    /// <summary>
    /// Verifies the persisted Hub account link receipt completely offline against the dedicated Hub link key,
    /// current machine/legacy-machine identity, current folder code, and anti-rollback constraints.
    /// </summary>
    /// <param name="machineId">Optional override machine ID; defaults to <see cref="MachineId"/>.</param>
    /// <param name="folderCode">Optional override folder code; defaults to <see cref="FolderCode"/>.</param>
    /// <param name="nowUtc">Optional UTC timestamp override for tests.</param>
    /// <param name="overridePublicKeyPem">Optional public key PEM override for tests.</param>
    /// <returns>A safe <see cref="HostHubLinkStatus"/> containing no secrets.</returns>
    public static HostHubLinkStatus IsHostLinkedToHub(
        string? machineId = null,
        string? folderCode = null,
        DateTimeOffset? nowUtc = null,
        byte[]? overridePublicKeyPem = null)
    {
#if !DEBUG
        if (overridePublicKeyPem is not null)
        {
            return new HostHubLinkStatus(false, null, null, [], null, "Runtime public key overrides are prohibited in Release builds.");
        }
#endif
        return IsHostLinkedToHubCore(machineId, folderCode, nowUtc, overridePublicKeyPem);
    }

    internal static HostHubLinkStatus IsHostLinkedToHubWithTestKey(
        string? machineId = null,
        string? folderCode = null,
        DateTimeOffset? nowUtc = null,
        byte[]? overridePublicKeyPem = null)
        => IsHostLinkedToHubCore(machineId, folderCode, nowUtc, overridePublicKeyPem);

    private static HostHubLinkStatus IsHostLinkedToHubCore(
        string? machineId,
        string? folderCode,
        DateTimeOffset? nowUtc,
        byte[]? overridePublicKeyPem)
    {
        var state = ReadState();
        var effectiveMachine = machineId ?? MachineId;
        var effectiveFolder = folderCode ?? FolderCode;
        var effectiveNow = nowUtc ?? DateTimeOffset.UtcNow;
        return HostAccountLinkStore.EvaluateOfflineStatusWithTestKey(
            state.HostAccountLink,
            state.HostAccountLinkMinRevision,
            state.HostAccountLinkClockHighWaterUtc,
            effectiveMachine,
            LegacyMachineId,
            effectiveFolder,
            effectiveNow,
            overridePublicKeyPem);
    }

    /// <summary>
    /// Verifies a signed Hub host-link receipt and atomically saves it (plus optional account token) into
    /// <c>save/developer-hub.json</c> (or memory state when <see cref="StateFile"/> is unset).
    /// </summary>
    /// <param name="payloadBase64">Base64-encoded claims payload.</param>
    /// <param name="signatureBase64">Base64-encoded Ed25519 signature.</param>
    /// <param name="keyId">Optional key ID from Hub envelope.</param>
    /// <param name="accountToken">Optional Hub account bearer token.</param>
    /// <param name="machineId">Optional override machine ID; defaults to <see cref="MachineId"/>.</param>
    /// <param name="folderCode">Optional override folder code; defaults to <see cref="FolderCode"/>.</param>
    /// <param name="nowUtc">Optional UTC timestamp override for tests.</param>
    /// <param name="overridePublicKeyPem">Optional public key PEM override for tests.</param>
    /// <param name="pinnedPublicKeyPem">Optional legacy parameter (refused/ignored in verification).</param>
    /// <returns>The <see cref="HostLinkValidationResult"/>; persisted only when valid.</returns>
    public static HostLinkValidationResult TrySaveHostAccountLink(
        string? payloadBase64,
        string? signatureBase64,
        string? keyId,
        string? accountToken,
        string? machineId = null,
        string? folderCode = null,
        DateTimeOffset? nowUtc = null,
        byte[]? overridePublicKeyPem = null,
        string? pinnedPublicKeyPem = null)
    {
        _ = pinnedPublicKeyPem;
#if !DEBUG
        if (overridePublicKeyPem is not null || !string.IsNullOrWhiteSpace(pinnedPublicKeyPem))
        {
            return new HostLinkValidationResult(HostLinkValidationStatus.InvalidSignature, "Runtime public key overrides and pinned keys are prohibited.");
        }
#endif
        return TrySaveHostAccountLinkCore(
            payloadBase64,
            signatureBase64,
            keyId,
            accountToken,
            machineId,
            folderCode,
            nowUtc,
            expectedNonce: null,
            overridePublicKeyPem);
    }

    internal static HostLinkValidationResult TrySaveHostAccountLinkWithTestKey(
        string? payloadBase64,
        string? signatureBase64,
        string? keyId,
        string? accountToken,
        string? machineId = null,
        string? folderCode = null,
        DateTimeOffset? nowUtc = null,
        byte[]? overridePublicKeyPem = null,
        string? expectedNonce = null)
        => TrySaveHostAccountLinkCore(
            payloadBase64,
            signatureBase64,
            keyId,
            accountToken,
            machineId,
            folderCode,
            nowUtc,
            expectedNonce,
            overridePublicKeyPem);

    private static HostLinkValidationResult TrySaveHostAccountLinkCore(
        string? payloadBase64,
        string? signatureBase64,
        string? keyId,
        string? accountToken,
        string? machineId,
        string? folderCode,
        DateTimeOffset? nowUtc,
        string? expectedNonce,
        byte[]? overridePublicKeyPem)
    {
        var effectiveMachine = machineId ?? MachineId;
        var effectiveFolder = folderCode ?? FolderCode;
        var effectiveNow = nowUtc ?? DateTimeOffset.UtcNow;

        HostLinkValidationResult validationResult = new(HostLinkValidationStatus.Missing, "Not evaluated");
        ChangeState(state =>
        {
            var minRev = Math.Max(state.HostAccountLinkMinRevision, state.HostAccountLink?.Revision ?? 0);
            var highWater = state.HostAccountLink?.ClockHighWaterUtc is { } linkClock
                && (state.HostAccountLinkClockHighWaterUtc is null || linkClock > state.HostAccountLinkClockHighWaterUtc)
                ? linkClock
                : state.HostAccountLinkClockHighWaterUtc;

            validationResult = HostAccountLinkStore.TryCreateLinkStateWithTestKey(
                payloadBase64,
                signatureBase64,
                keyId,
                effectiveMachine,
                LegacyMachineId,
                effectiveFolder,
                effectiveNow,
                minRev,
                highWater,
                overridePublicKeyPem,
                out var nextLink,
                out var nextMinRevision,
                out var nextClockHighWaterUtc,
                expectedNonce);

            if (!validationResult.IsValid || nextLink is null)
            {
                return;
            }

            state.HostAccountLink = nextLink;
            if (!string.IsNullOrWhiteSpace(accountToken))
            {
                state.HostAccountToken = accountToken.Trim();
            }

            state.HostAccountLinkMinRevision = nextMinRevision;
            state.HostAccountLinkClockHighWaterUtc = nextClockHighWaterUtc;
        });

        return validationResult;
    }

    /// <summary>
    /// Atomically clears the host-account link receipt and bearer token without affecting any other Hub state
    /// or stopping any running realm process.
    /// </summary>
    public static void ClearHostAccountLink()
    {
        ChangeState(state =>
        {
            state.HostAccountLink = null;
            state.HostAccountToken = null;
        });
    }
}
