// <copyright file="IRealmDataManifest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.RealmData;

/// <summary>Declarative metadata describing a clean-room realm data bundle.</summary>
public interface IRealmDataManifest
{
    /// <summary>Gets the target realm season identifier (<c>s6</c>, <c>s9</c>, <c>arena</c>, or <c>classic</c>).</summary>
    string Season { get; }

    /// <summary>Gets the manifest schema version (must be positive).</summary>
    int SchemaVersion { get; }

    /// <summary>Gets the declared row count for each table key.</summary>
    IReadOnlyDictionary<string, int> TableCounts { get; }

    /// <summary>Gets the checksummed terrain (<c>.att</c>) asset entries.</summary>
    IReadOnlyList<RealmDataAssetEntry> TerrainAssets { get; }

    /// <summary>Gets the checksummed localization bundle entries (R0 allows <c>en</c> and <c>vi</c> only).</summary>
    IReadOnlyList<RealmDataAssetEntry> LocalizationBundles { get; }
}
