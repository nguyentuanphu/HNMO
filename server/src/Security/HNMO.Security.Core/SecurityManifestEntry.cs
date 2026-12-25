// <copyright file="SecurityManifestEntry.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Security.Core;

/// <summary>
/// A single file entry inside a signed HNMO integrity manifest.
/// </summary>
/// <param name="Path">Relative forward-slash path of the protected file.</param>
/// <param name="Sha256">Expected lowercase hexadecimal SHA-256 hash.</param>
/// <param name="Role">Optional enforcement role (for example, <c>credit</c>).</param>
public sealed record SecurityManifestEntry(string Path, string Sha256, string? Role = null)
{
    /// <summary>
    /// Gets a value indicating whether this entry protects a shipped developer-credit or fixed-theme artifact.
    /// </summary>
    public bool IsCredit => string.Equals(this.Role, "credit", StringComparison.OrdinalIgnoreCase);
}
