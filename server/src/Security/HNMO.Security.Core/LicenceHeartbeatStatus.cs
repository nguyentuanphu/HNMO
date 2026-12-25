// <copyright file="LicenceHeartbeatStatus.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Security.Core;

/// <summary>Outcome of verifying a signed Hub <c>/api/licence-heartbeat</c> lease envelope.</summary>
public enum LicenceHeartbeatStatus
{
    /// <summary>Signature, domain, outer-claim parity, request binding, and timestamps verified cleanly.</summary>
    Valid = 0,

    /// <summary>No lease bytes were supplied.</summary>
    Missing = 1,

    /// <summary>The JSON envelope or signed payload was malformed or missing required fields.</summary>
    Malformed = 2,

    /// <summary>The Ed25519 signature did not verify under <c>HNMO-LICENCE-HEARTBEAT-V1\n</c>.</summary>
    InvalidSignature = 3,

    /// <summary>Top-level envelope fields did not match the signed Base64 payload claims.</summary>
    EnvelopeMismatch = 4,

    /// <summary>The lease <c>version</c> field is unsupported.</summary>
    UnsupportedVersion = 5,

    /// <summary>The lease <c>licenceId</c> did not match the requested licence.</summary>
    LicenceIdMismatch = 6,

    /// <summary>The lease <c>machine</c> did not match the requested machine identity.</summary>
    MachineMismatch = 7,

    /// <summary>The lease <c>bootId</c> did not match the requested process boot identity.</summary>
    BootIdMismatch = 8,

    /// <summary>The <c>hubUtc</c> or <c>graceExpiresUtc</c> window was invalid or exceeded bounds.</summary>
    InvalidTimestamp = 9,

    /// <summary>The lease <c>hubUtc</c> moved backwards behind the previously persisted Hub high-water clock.</summary>
    ClockRollback = 10,
}
