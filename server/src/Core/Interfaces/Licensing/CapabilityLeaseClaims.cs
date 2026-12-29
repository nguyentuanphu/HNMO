// <copyright file="CapabilityLeaseClaims.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

/// <summary>Verified claims carried inside a signed capability lease payload.</summary>
/// <param name="HostId">Target host identifier permitted to use the lease.</param>
/// <param name="AllowedRealms">Realm keys authorized by the lease.</param>
/// <param name="PlanTier">Plan tier identifier granted by the lease.</param>
/// <param name="ExpUtc">UTC expiration timestamp of the lease.</param>
/// <param name="Nonce">Unique nonce preventing replay until expiration.</param>
public sealed record CapabilityLeaseClaims(
    string HostId,
    IReadOnlyList<string> AllowedRealms,
    string PlanTier,
    DateTimeOffset ExpUtc,
    string Nonce);
