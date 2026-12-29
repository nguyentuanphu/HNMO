// <copyright file="IRealmDataSource.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.RealmData;

/// <summary>Provides access to a realm data bundle manifest and its raw asset payloads.</summary>
public interface IRealmDataSource
{
    /// <summary>Gets the manifest describing this realm data bundle.</summary>
    /// <returns>The realm data manifest.</returns>
    IRealmDataManifest GetManifest();

    /// <summary>Checks whether an asset exists at <paramref name="relativePath"/>.</summary>
    /// <param name="relativePath">The bundle-relative asset path.</param>
    /// <returns><c>true</c> if the path is valid and present; otherwise, <c>false</c>.</returns>
    bool Exists(string relativePath);

    /// <summary>Reads the raw bytes of the asset at <paramref name="relativePath"/>.</summary>
    /// <param name="relativePath">The bundle-relative asset path.</param>
    /// <returns>A copy of the asset bytes if present and valid; otherwise, <c>null</c>.</returns>
    byte[]? ReadAsset(string relativePath);
}
