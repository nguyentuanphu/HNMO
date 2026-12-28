// <copyright file="PlugInController.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Shared.Services;

using HNMO.Web.Shared.Models;

/// <summary>Provides plug-in configuration filtering for Admin UI lists (§2.1.4).</summary>
public sealed class PlugInController
{
    /// <summary>Filters plug-in view items by <paramref name="filter"/> and optional <paramref name="searchTerm"/>.</summary>
    /// <param name="items">All plug-in view items.</param>
    /// <param name="filter">The active state filter.</param>
    /// <param name="searchTerm">Optional substring filter.</param>
    /// <returns>The matching items.</returns>
    public static IReadOnlyList<PlugInConfigurationViewItem> Filter(
        IEnumerable<PlugInConfigurationViewItem> items,
        PlugInActiveFilter filter,
        string? searchTerm = null)
    {
        ArgumentNullException.ThrowIfNull(items);
        var query = filter switch
        {
            PlugInActiveFilter.Active => items.Where(i => i.IsActive),
            PlugInActiveFilter.Inactive => items.Where(i => !i.IsActive),
            _ => items,
        };

        if (!string.IsNullOrWhiteSpace(searchTerm))
        {
            var term = searchTerm.Trim();
            query = query.Where(i => i.Name.Contains(term, StringComparison.OrdinalIgnoreCase)
                                     || i.TypeName.Contains(term, StringComparison.OrdinalIgnoreCase));
        }

        return query.ToList();
    }
}
