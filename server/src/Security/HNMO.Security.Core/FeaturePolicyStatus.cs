// <copyright file="FeaturePolicyStatus.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Security.Core;

/// <summary>Outcome of verifying a signed Hub feature policy payload.</summary>
public enum FeaturePolicyStatus
{
    /// <summary>Signature, domain, machine binding, TTL, and monotonic revision are valid.</summary>
    Valid = 0,

    /// <summary>No signed feature policy payload was supplied.</summary>
    Missing = 1,

    /// <summary>The JSON envelope or inner claims payload is malformed or missing required fields.</summary>
    Malformed = 2,

    /// <summary>The Ed25519 signature did not verify under the <c>HNMO-FEATURE-POLICY-V1</c> domain prefix.</summary>
    InvalidSignature = 3,

    /// <summary>Outer JSON claims differed from the signed Base64 claims payload.</summary>
    EnvelopeMismatch = 4,

    /// <summary>The policy <c>version</c> field is unsupported.</summary>
    UnsupportedVersion = 5,

    /// <summary>The policy is bound to a different machine identity.</summary>
    MachineMismatch = 6,

    /// <summary>The policy is expired or exceeds the 14-day maximum TTL.</summary>
    Expired = 7,

    /// <summary>The policy revision regressed behind or replays a previously persisted revision.</summary>
    StaleRevision = 8,

    /// <summary>System clock moved backwards relative to persisted high-water mark or policy issuedAt.</summary>
    ClockRollback = 9,
}
