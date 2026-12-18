// <copyright file="HostLinkValidationResult.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Integrity;

/// <summary>
/// Outcome returned by <see cref="HostLinkVerifier.Verify"/>.
/// </summary>
/// <param name="Status">Specific validation outcome status.</param>
/// <param name="Reason">Diagnostic summary message suitable for logs/status details (contains no secrets).</param>
/// <param name="Claims">Verified claims when <see cref="Status"/> is <see cref="HostLinkValidationStatus.Valid"/>.</param>
public sealed record HostLinkValidationResult(
    HostLinkValidationStatus Status,
    string Reason,
    HostLinkClaims? Claims = null)
{
    /// <summary>Gets a value indicating whether verification succeeded.</summary>
    public bool IsValid => this.Status == HostLinkValidationStatus.Valid;
}
