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
/// <param name="FolderMismatchWarning">
/// <see langword="true"/> when the machine matches on the same computer, <see cref="IsValid"/> succeeds cleanly,
/// and the receipt's bound folder differs from the current save folder (triggering silent refresh when online).
/// </param>
public sealed record HostLinkValidationResult(
    HostLinkValidationStatus Status,
    string Reason,
    HostLinkClaims? Claims = null,
    bool FolderMismatchWarning = false)
{
    /// <summary>Gets a value indicating whether verification succeeded.</summary>
    public bool IsValid => this.Status == HostLinkValidationStatus.Valid;
}
