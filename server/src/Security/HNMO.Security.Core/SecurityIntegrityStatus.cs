// <copyright file="SecurityIntegrityStatus.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Security.Core;

/// <summary>
/// Outcome of verifying an HNMO build integrity manifest without reflection or external crypto dependencies.
/// </summary>
public enum SecurityIntegrityStatus
{
    /// <summary>
    /// A signed manifest was present, its signature verified, and all listed files matched.
    /// </summary>
    Ok = 0,

    /// <summary>
    /// No manifest or signature was present (unsigned development build).
    /// </summary>
    Unsigned = 1,

    /// <summary>
    /// A manifest and signature were present, but the Ed25519 signature did not verify.
    /// </summary>
    SignatureInvalid = 2,

    /// <summary>
    /// The signature verified, but the manifest payload could not be parsed or listed no files.
    /// </summary>
    ManifestInvalid = 3,

    /// <summary>
    /// The signature verified, but one or more listed files are missing or have changed.
    /// </summary>
    FileMismatch = 4,
}
