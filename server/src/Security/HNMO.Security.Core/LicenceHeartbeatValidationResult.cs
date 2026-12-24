// <copyright file="LicenceHeartbeatValidationResult.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Security.Core;

/// <summary>Result of verifying a signed Hub <c>/api/licence-heartbeat</c> lease envelope.</summary>
/// <param name="Status">Detailed verification status.</param>
/// <param name="IsValid"><c>true</c> when all cryptographic and binding checks succeeded.</param>
/// <param name="Message">Human-readable validation message.</param>
/// <param name="Claims">Verified signed claims when <paramref name="IsValid"/> is <c>true</c>.</param>
public sealed record LicenceHeartbeatValidationResult(
    LicenceHeartbeatStatus Status,
    bool IsValid,
    string Message,
    LicenceHeartbeatClaims? Claims = null);
