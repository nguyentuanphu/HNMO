// <copyright file="CapabilityLeaseVerificationResult.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

/// <summary>Outcome of verifying a signed capability lease.</summary>
/// <param name="Status">The verification status code.</param>
/// <param name="Claims">Parsed claims when available and signature-verified; otherwise <c>null</c>.</param>
/// <param name="Reason">Short diagnostic explanation.</param>
public sealed record CapabilityLeaseVerificationResult(
    CapabilityLeaseVerificationStatus Status,
    CapabilityLeaseClaims? Claims,
    string Reason);
