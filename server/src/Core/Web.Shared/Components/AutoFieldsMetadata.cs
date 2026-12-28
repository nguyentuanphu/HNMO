// <copyright file="AutoFieldsMetadata.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Shared.Components;

using System.Collections.Concurrent;
using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.Reflection;
using HNMO.DataModel.Composition;

/// <summary>Discovers, filters, and orders properties for <c>AutoFields</c> and <c>CreationAutoFields</c> (§5.1.1).</summary>
public static class AutoFieldsMetadata
{
    private static readonly ConcurrentDictionary<Type, IReadOnlyList<PropertyInfo>> Cache = new();

    /// <summary>Discovers and caches editable properties on <paramref name="modelType"/>.</summary>
    /// <param name="modelType">The model type.</param>
    /// <returns>The discovered properties.</returns>
    public static IReadOnlyList<PropertyInfo> CreatePropertyMetadata(Type modelType)
    {
        ArgumentNullException.ThrowIfNull(modelType);
        return Cache.GetOrAdd(modelType, static type =>
        {
            return type
                .GetProperties(BindingFlags.Instance | BindingFlags.Public | BindingFlags.FlattenHierarchy)
                .Where(p => p.GetIndexParameters().Length == 0
                            && !p.IsDefined(typeof(TransientAttribute), inherit: true)
                            && (p.GetCustomAttribute<BrowsableAttribute>(inherit: true)?.Browsable ?? true)
                            && !p.Name.StartsWith("Raw", StringComparison.Ordinal)
                            && !p.Name.StartsWith("Joined", StringComparison.Ordinal))
                .ToList();
        });
    }

    /// <summary>Filters and deterministically orders properties for rendering (§5.1.1).</summary>
    /// <param name="modelType">The model type.</param>
    /// <param name="hideCollections">Whether to exclude generic properties.</param>
    /// <param name="searchTerm">Optional search filter.</param>
    /// <param name="creationMode">Whether to exclude <see cref="HiddenAtCreationAttribute"/> properties.</param>
    /// <returns>The ordered property list.</returns>
    public static IReadOnlyList<PropertyInfo> GetProperties(
        Type modelType,
        bool hideCollections = false,
        string? searchTerm = null,
        bool creationMode = false)
    {
        IEnumerable<PropertyInfo> query = CreatePropertyMetadata(modelType);

        if (creationMode)
        {
            query = query.Where(p => !p.IsDefined(typeof(HiddenAtCreationAttribute), inherit: true));
        }

        if (hideCollections)
        {
            query = query.Where(p => !p.PropertyType.IsGenericType);
        }

        if (!string.IsNullOrWhiteSpace(searchTerm))
        {
            var term = searchTerm.Trim();
            query = query.Where(p =>
                p.Name.Contains(term, StringComparison.OrdinalIgnoreCase)
                || (p.GetCustomAttribute<DisplayAttribute>()?.GetName()?.Contains(term, StringComparison.OrdinalIgnoreCase) ?? false));
        }

        return query
            .OrderBy(p => p.GetCustomAttribute<DisplayAttribute>()?.GetOrder() ?? int.MinValue)
            .ThenByDescending(p => p.PropertyType == typeof(string))
            .ThenByDescending(p => p.PropertyType.IsValueType)
            .ThenBy(p => p.PropertyType.IsGenericType)
            .ToList();
    }
}
