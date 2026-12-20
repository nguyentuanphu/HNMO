// <copyright file="ClientManifestFileEntry.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ClientLauncher.Core;

/// <summary>
/// A downloadable file entry in a signed client update manifest (<c>HNMO-CLIENT-MANIFEST-V1</c>).
/// </summary>
/// <param name="RelativePath">Normalized slash-separated relative path.</param>
/// <param name="Sha256">Expected lowercase SHA-256 hex string.</param>
/// <param name="Size">Expected byte count.</param>
/// <param name="Url">HTTP/HTTPS download URL.</param>
/// <param name="Executable">Whether Unix execute permissions (<c>0755</c>) must be set on macOS/Linux.</param>
public sealed record ClientManifestFileEntry(
    string RelativePath,
    string Sha256,
    long Size,
    string Url,
    bool Executable = false);
