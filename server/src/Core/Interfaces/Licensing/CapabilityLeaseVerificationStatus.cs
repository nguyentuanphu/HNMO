// <copyright file="CapabilityLeaseVerificationStatus.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

/// <summary>Status returned by <see cref="ICapabilityLeaseVerifier.Verify"/>.</summary>
public enum CapabilityLeaseVerificationStatus
{
    /// <summary>Signature, claims, expiration, host, realm, and nonce checks all passed.</summary>
    Valid = 0,

    /// <summary>Payload or signature framing/JSON claims were missing or malformed.</summary>
    InvalidFormat = 1,

    /// <summary>Signature verification failed.</summary>
    InvalidSignature = 2,

    /// <summary>The lease expiration timestamp is at or before the current UTC time.</summary>
    Expired = 3,

    /// <summary>The lease nonce was already accepted (or replay tracker capacity was exhausted).</summary>
    ReplayedNonce = 4,

    /// <summary>The lease host identifier did not match the expected host identifier.</summary>
    HostMismatch = 5,

    /// <summary>The requested realm was not listed in the lease's allowed realms.</summary>
    RealmNotAllowed = 6,
}
