// <copyright file="SecurityIntegrityResult.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Security.Core;

/// <summary>
/// Result of verifying an HNMO build integrity manifest.
/// </summary>
/// <param name="Status">The verification outcome.</param>
/// <param name="Message">Human-readable verification summary.</param>
/// <param name="MismatchedFiles">Listed files that were missing or modified.</param>
/// <param name="BuildStamp">Build stamp parsed from the manifest, if present.</param>
/// <param name="VerifiedFileCount">Number of manifest entries parsed from the signed manifest.</param>
/// <param name="MismatchedCreditFiles">Credit-tagged files that were missing or modified.</param>
public sealed record SecurityIntegrityResult(
    SecurityIntegrityStatus Status,
    string Message,
    IReadOnlyList<string> MismatchedFiles,
    string BuildStamp = "",
    int VerifiedFileCount = 0,
    IReadOnlyList<string>? MismatchedCreditFiles = null)
{
    /// <summary>
    /// Gets a value indicating whether any credit-tagged file failed integrity verification.
    /// </summary>
    public bool HasCreditMismatch => this.MismatchedCreditFiles is { Count: > 0 };

    /// <summary>
    /// Determines whether startup should be refused for this result.
    /// </summary>
    /// <param name="allowOnMismatch">When <c>true</c>, file hash mismatches only warn instead of refusing.</param>
    /// <param name="requireSigned">When <c>true</c>, an unsigned build without a manifest/signature is also refused.</param>
    /// <returns><c>true</c> if startup must be refused.</returns>
    public bool ShouldRefuseStartup(bool allowOnMismatch, bool requireSigned = false)
        => this.ShouldRefuseStartup(allowOnMismatch, requireSigned, isPackagedBuild: false);

    /// <summary>
    /// Determines whether startup should be refused for this result, unconditionally refusing credit tampering
    /// in packaged builds.
    /// </summary>
    /// <param name="allowOnMismatch">When <c>true</c>, non-credit file hash mismatches only warn instead of refusing.</param>
    /// <param name="requireSigned">When <c>true</c>, an unsigned build without a manifest/signature is also refused.</param>
    /// <param name="isPackagedBuild">Whether the binary was compiled as a packaged build.</param>
    /// <returns><c>true</c> if startup must be refused.</returns>
    public bool ShouldRefuseStartup(bool allowOnMismatch, bool requireSigned, bool isPackagedBuild) => this.Status switch
    {
        SecurityIntegrityStatus.SignatureInvalid => true,
        SecurityIntegrityStatus.ManifestInvalid => true,
        SecurityIntegrityStatus.FileMismatch => (isPackagedBuild && this.HasCreditMismatch) || !allowOnMismatch,
        SecurityIntegrityStatus.Unsigned => requireSigned,
        _ => false,
    };
}
