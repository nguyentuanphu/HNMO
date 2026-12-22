// <copyright file="LocalizedStringResources.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Resources;
using System.Runtime.CompilerServices;
using System.Threading;

/// <summary>
/// The registered sources of texts. A source key has the name of the source and the key of the resource.
/// </summary>
public static class LocalizedStringResources
{
    /// <summary>The character between the name of the source and the key of the resource.</summary>
    public const char KeySeparator = '/';

    private static readonly Lock Sync = new();

    private static readonly Dictionary<string, ResourceManager> Sources = [];

    private static readonly Dictionary<ResourceManager, string> Names = [];

    // Every culture of the system has to be tried to find the available ones, so the result is kept.
    private static readonly ConditionalWeakTable<ResourceManager, IReadOnlyList<CultureInfo>> Cultures = [];

    /// <summary>Registers a source. Registering it again under the same name changes nothing.</summary>
    /// <param name="name">The name of the source.</param>
    /// <param name="resourceManager">The resources.</param>
    /// <exception cref="ArgumentException">The name is empty or contains '/' or '|'.</exception>
    /// <exception cref="ArgumentNullException">The resources are <c>null</c>.</exception>
    /// <exception cref="InvalidOperationException">The name belongs to other resources.</exception>
    public static void Register(string name, ResourceManager resourceManager)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Contains(KeySeparator) || name.Contains('|'))
        {
            throw new ArgumentException($"The name must not be empty and must not contain '{KeySeparator}' or '|'.", nameof(name));
        }

        ArgumentNullException.ThrowIfNull(resourceManager);
        lock (Sync)
        {
            if (!Sources.TryAdd(name, resourceManager) && Sources[name] != resourceManager)
            {
                throw new InvalidOperationException($"The name '{name}' belongs to other resources.");
            }

            Names.TryAdd(resourceManager, name);
        }
    }

    /// <summary>Gets the name of a source. If it has several, the first one counts.</summary>
    /// <param name="resourceManager">The resources.</param>
    /// <param name="name">The name.</param>
    /// <returns><c>true</c> if the source is registered.</returns>
    public static bool TryGetName(ResourceManager resourceManager, [NotNullWhen(true)] out string? name)
    {
        lock (Sync)
        {
            return Names.TryGetValue(resourceManager, out name);
        }
    }

    /// <summary>Creates a source key.</summary>
    /// <param name="sourceName">The name of the source.</param>
    /// <param name="resourceKey">The key of the resource.</param>
    /// <returns>The source key.</returns>
    public static string CreateSourceKey(string sourceName, string resourceKey) => $"{sourceName}{KeySeparator}{resourceKey}";

    /// <summary>Finds the registered source of a source key.</summary>
    /// <param name="sourceKey">The source key.</param>
    /// <param name="resourceManager">The resources.</param>
    /// <param name="resourceKey">The key of the resource. It does not have to exist.</param>
    /// <returns><c>true</c> if the key has both parts and its source is registered.</returns>
    public static bool TryResolve(string? sourceKey, [NotNullWhen(true)] out ResourceManager? resourceManager, [NotNullWhen(true)] out string? resourceKey)
    {
        resourceManager = null;
        resourceKey = null;
        var end = sourceKey?.IndexOf(KeySeparator) ?? -1;
        if (end <= 0 || end == sourceKey!.Length - 1)
        {
            return false;
        }

        lock (Sync)
        {
            if (!Sources.TryGetValue(sourceKey[..end], out resourceManager))
            {
                return false;
            }
        }

        resourceKey = sourceKey[(end + 1)..];
        return true;
    }

    /// <summary>Finds the cultures which have resources of their own, ordered by name.</summary>
    /// <param name="resourceManager">The resources.</param>
    /// <returns>The cultures, without the invariant one.</returns>
    internal static IReadOnlyList<CultureInfo> GetCultures(ResourceManager resourceManager)
    {
        return Cultures.GetValue(resourceManager, source => CultureInfo.GetCultures(CultureTypes.AllCultures)
            .Where(x => x.Name.Length > 0 && source.GetResourceSet(x, true, false) is not null)
            .OrderBy(x => x.Name, StringComparer.Ordinal)
            .ToList()
            .AsReadOnly());
    }
}
