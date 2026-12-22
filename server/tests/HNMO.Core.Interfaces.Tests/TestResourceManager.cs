// <copyright file="TestResourceManager.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces.Tests;

using System.Globalization;
using System.Resources;

/// <summary>
/// Resources in memory. Texts are added by culture; the empty name stands for the neutral texts.
/// </summary>
internal class TestResourceManager : ResourceManager
{
    private readonly Dictionary<string, Texts> _cultures = [];

    public string? this[string culture, string key]
    {
        set
        {
            if (!this._cultures.TryGetValue(culture, out var texts))
            {
                this._cultures.Add(culture, texts = new());
            }

            texts.Values[key] = value;
        }
    }

    /// <inheritdoc />
    protected override ResourceSet? InternalGetResourceSet(CultureInfo culture, bool createIfNotExists, bool tryParents)
    {
        if (this._cultures.TryGetValue(culture.Name, out var texts))
        {
            return texts;
        }

        return tryParents && culture.Name.Length > 0 ? this.InternalGetResourceSet(culture.Parent, createIfNotExists, true) : null;
    }

    private class Texts : ResourceSet
    {
        public Dictionary<string, string?> Values { get; } = [];

        /// <inheritdoc />
        public override string? GetString(string name) => this.Values.GetValueOrDefault(name);

        /// <inheritdoc />
        public override string? GetString(string name, bool ignoreCase) => this.GetString(name);
    }
}
