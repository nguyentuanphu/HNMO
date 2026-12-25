// <copyright file="IntegrityResult.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.Integrity;

using System.Collections.Generic;

/// <summary>
/// The result of an HNMO build integrity check.
/// </summary>
/// <param name="Status">The outcome.</param>
/// <param name="Message">A human-readable, HNMO-branded summary suitable for logging.</param>
/// <param name="MismatchedFiles">The listed files that were missing or changed (empty unless <see cref="IntegrityStatus.FileMismatch"/>).</param>
/// <param name="MismatchedCreditFiles">Credit-tagged files that were missing or changed.</param>
/// <param name="UnreadableFiles">The files another program held during the check: neither changed nor checked.</param>
public sealed record IntegrityResult(
    IntegrityStatus Status,
    string Message,
    IReadOnlyList<string> MismatchedFiles,
    IReadOnlyList<string>? MismatchedCreditFiles = null,
    IReadOnlyList<string>? UnreadableFiles = null)
{
    /// <summary>Gets a value indicating whether the check found nothing wrong but couldn't read everything.</summary>
    public bool IsIncomplete => this.Status == IntegrityStatus.Ok && this.UnreadableFiles is { Count: > 0 };

    /// <summary>
    /// Gets a value indicating whether any credit-tagged manifest entry was modified or missing.
    /// </summary>
    public bool HasCreditMismatch => this.MismatchedCreditFiles is { Count: > 0 };

    /// <summary>
    /// Gets a value indicating whether the server should refuse to start for this result. A present-but-invalid
    /// signature always blocks startup; a changed file in a validly-signed build (a tampered release) blocks startup
    /// too, unless the host opted out with <c>Integrity:OnMismatch</c> = <c>warn</c> (<paramref name="allowOnMismatch"/>),
    /// except packaged builds unconditionally block when any credit-tagged artifact was modified.
    /// </summary>
    /// <param name="allowOnMismatch">Whether the host chose to only warn on a changed non-credit file instead of refusing.</param>
    /// <returns><c>true</c> if startup should be refused.</returns>
    public bool ShouldRefuseStartup(bool allowOnMismatch)
        => this.ShouldRefuseStartup(allowOnMismatch, IntegrityVerifier.IsPackagedBuild);

    /// <summary>
    /// Gets a value indicating whether the server should refuse to start for this result.
    /// </summary>
    /// <param name="allowOnMismatch">Whether non-credit file mismatches only warn instead of refusing.</param>
    /// <param name="isPackagedBuild">Whether the running assembly was compiled with <c>HnmoPackagedBuild=true</c>.</param>
    /// <returns><c>true</c> if startup should be refused.</returns>
    public bool ShouldRefuseStartup(bool allowOnMismatch, bool isPackagedBuild) => this.Status switch
    {
        IntegrityStatus.SignatureInvalid => true,
        IntegrityStatus.ManifestInvalid => true,
        IntegrityStatus.FileMismatch => (isPackagedBuild && this.HasCreditMismatch) || !allowOnMismatch,
        _ => false,
    };
}
