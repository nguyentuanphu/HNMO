// <copyright file="LicenseValidationStatus.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Security.Core;

/// <summary>
/// Reason classification returned by <see cref="SecurityLicenseParser"/>.
/// </summary>
public enum LicenseValidationStatus
{
    /// <summary>The license signature and all constraints verified successfully.</summary>
    Valid = 0,

    /// <summary>No license bytes were provided.</summary>
    Missing = 1,

    /// <summary>The license JSON or base64 payload/signature could not be decoded.</summary>
    Malformed = 2,

    /// <summary>The Ed25519 signature did not verify against the public key.</summary>
    InvalidSignature = 3,

    /// <summary>The <c>maxPlayers</c> field was missing or below 1.</summary>
    InvalidPlayerCount = 4,

    /// <summary>The license expiry date is in the past.</summary>
    Expired = 5,

    /// <summary>The license is bound to a different machine identifier.</summary>
    MachineMismatch = 6,

    /// <summary>The license restricts seasons and does not include the requested season.</summary>
    SeasonMismatch = 7,
}
