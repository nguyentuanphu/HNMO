// <copyright file="LicenceHeartbeatClaims.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Security.Core;

/// <summary>Verified claims from a signed Hub <c>/api/licence-heartbeat</c> lease response.</summary>
/// <param name="Version">Schema version (currently <c>1</c>).</param>
/// <param name="LicenceId">Licence identifier covered by the lease.</param>
/// <param name="Machine">Canonical machine identifier bound by the Hub.</param>
/// <param name="BootId">Process boot UUIDv4 echoed from the request.</param>
/// <param name="HubUtc">Authoritative Hub UTC timestamp when the lease was issued.</param>
/// <param name="GraceExpiresUtc">UTC expiry of the offline grace window anchored to <paramref name="HubUtc"/>.</param>
/// <param name="Status">Hub status string (<c>active</c>, <c>concurrent-flagged</c>, <c>withdrawn-extras</c>, or <c>legacy-rejected</c>).</param>
/// <param name="WithdrawnExtras"><c>true</c> when paid extras were withdrawn (server falls back to Free 10 + all features).</param>
/// <param name="AllowedConcurrentBoots">Allowed concurrent boot IDs (1 + active linked second-machine add-ons).</param>
/// <param name="ObservedConcurrentBoots">Active boot IDs seen by the Hub within the 2.5-hour window.</param>
/// <param name="ConcurrentFlag"><c>true</c> when <paramref name="ObservedConcurrentBoots"/> exceeds <paramref name="AllowedConcurrentBoots"/>.</param>
/// <param name="LegacyMoved"><c>true</c> when this response performed the one-time L4 legacy-to-real migration.</param>
/// <param name="LegacyRetired"><c>true</c> when the licence's legacy computer-name binding has been permanently retired.</param>
/// <param name="NoticeEn">Optional plain English notice from the Hub.</param>
/// <param name="NoticeVi">Optional plain Vietnamese notice from the Hub.</param>
/// <param name="Revision">Monotonic licence revision reported by the Hub.</param>
/// <param name="MigratedLicence">Optional signed replacement <c>license.hnmo</c> text included inside the signed claims on L4 move.</param>
public sealed record LicenceHeartbeatClaims(
    int Version,
    string LicenceId,
    string Machine,
    string BootId,
    DateTimeOffset HubUtc,
    DateTimeOffset GraceExpiresUtc,
    string Status,
    bool WithdrawnExtras,
    int AllowedConcurrentBoots,
    int ObservedConcurrentBoots,
    bool ConcurrentFlag,
    bool LegacyMoved,
    bool LegacyRetired,
    string NoticeEn,
    string NoticeVi,
    long Revision,
    string? MigratedLicence = null);
