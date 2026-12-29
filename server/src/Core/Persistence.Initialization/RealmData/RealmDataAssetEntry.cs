// <copyright file="RealmDataAssetEntry.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.RealmData;

/// <summary>Describes a checksummed asset entry inside an <see cref="IRealmDataManifest"/>.</summary>
/// <param name="RelativePath">Relative path to the asset inside the realm bundle (must not be rooted or contain <c>..</c> segments).</param>
/// <param name="Sha256">Expected 64-character hexadecimal SHA-256 digest of the asset bytes.</param>
/// <param name="Locale">Optional locale code (for example, <c>en</c> or <c>vi</c> for localization bundles).</param>
public sealed record RealmDataAssetEntry(string RelativePath, string Sha256, string? Locale = null);
