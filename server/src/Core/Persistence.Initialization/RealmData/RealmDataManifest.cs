// <copyright file="RealmDataManifest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.RealmData;

/// <summary>Default immutable implementation of <see cref="IRealmDataManifest"/>.</summary>
public sealed class RealmDataManifest : IRealmDataManifest
{
    /// <inheritdoc />
    public required string Season { get; init; }

    /// <inheritdoc />
    public required int SchemaVersion { get; init; }

    /// <inheritdoc />
    public required IReadOnlyDictionary<string, int> TableCounts { get; init; }

    /// <inheritdoc />
    public required IReadOnlyList<RealmDataAssetEntry> TerrainAssets { get; init; }

    /// <inheritdoc />
    public required IReadOnlyList<RealmDataAssetEntry> LocalizationBundles { get; init; }
}
