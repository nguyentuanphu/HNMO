// <copyright file="IntegritySignatureMode.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Security.Core;

/// <summary>
/// Selects how an integrity manifest signature was domain-separated when signed.
/// </summary>
public enum IntegritySignatureMode
{
    /// <summary>
    /// Verifies the Ed25519 signature directly over the exact <c>HNMO.integrity.json</c> bytes.
    /// </summary>
    RawManifest = 0,

    /// <summary>
    /// Verifies the Ed25519 signature over <c>HNMO-INTEGRITY-V1\n</c> concatenated with the manifest bytes.
    /// </summary>
    DomainSeparatedV1 = 1,
}
