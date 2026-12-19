// <copyright file="HostLinkValidationStatus.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Integrity;

/// <summary>
/// Verification outcome codes for <see cref="HostLinkVerifier.Verify"/>.
/// </summary>
public enum HostLinkValidationStatus
{
    /// <summary>The receipt signature, claims, machine binding, folder binding, and anti-rollback checks passed.</summary>
    Valid = 0,

    /// <summary>No receipt payload or signature was supplied.</summary>
    Missing = 1,

    /// <summary>The base64 payload or JSON structure is malformed.</summary>
    InvalidPayload = 2,

    /// <summary>The Ed25519 signature, domain separator, or embedded Hub link public key verification failed.</summary>
    InvalidSignature = 3,

    /// <summary>The receipt schema version <c>v</c> is unsupported.</summary>
    UnsupportedVersion = 4,

    /// <summary>The receipt issuer <c>iss</c> is not <c>hnmo-hub</c>.</summary>
    InvalidIssuer = 5,

    /// <summary>Required claims (<c>accountId</c>, <c>unlimitedSeasons</c>, <c>machine</c>, <c>rev</c>) failed validation.</summary>
    ClaimsInvalid = 6,

    /// <summary>The current host machine ID and legacy machine ID do not match the receipt.</summary>
    MachineMismatch = 7,

    /// <summary>The current folder identity code does not match the receipt's bound folder code.</summary>
    FolderMismatch = 8,

    /// <summary>The receipt revision is strictly older than the persisted monotonic minimum revision.</summary>
    StaleRevision = 9,

    /// <summary>The current clock is significantly behind the persisted anti-rollback high-water mark.</summary>
    ClockRollback = 10,

    /// <summary>The receipt <c>expiresAtUtc</c> timestamp has passed.</summary>
    Expired = 11,
}
