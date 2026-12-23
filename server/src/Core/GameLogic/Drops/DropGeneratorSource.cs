// <copyright file="DropGeneratorSource.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using HNMO.GameLogic.Bridge;

/// <summary>Gives the generator for a catalog, and only makes a new one when the catalog has changed.</summary>
/// <param name="random">The random source; by default the static one.</param>
internal sealed class DropGeneratorSource(IRandomizer? random = null)
{
    private volatile CatalogGenerator? _last;

    /// <summary>Gets the generator.</summary>
    /// <param name="catalog">The catalog.</param>
    /// <returns>The generator.</returns>
    public DefaultDropGenerator Get(DropCatalog catalog)
    {
        // Two callers can come at the same time. At worst, both make a generator.
        if (this._last is { } last && last.Catalog == catalog)
        {
            return last.Generator;
        }

        var generator = new DefaultDropGenerator(catalog.Configuration, random);
        this._last = new(catalog, generator);
        return generator;
    }

    /// <summary>One object, so that nobody sees only a half of it.</summary>
    private sealed record CatalogGenerator(DropCatalog Catalog, DefaultDropGenerator Generator);
}
