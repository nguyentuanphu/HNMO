// <copyright file="ChatCommandController.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Shared.Services;

using HNMO.Web.Shared.Models;

/// <summary>Provides chat command filtering for Admin UI tables (§2.1.4).</summary>
public sealed class ChatCommandController
{
    /// <summary>Filters chat command view items by optional <paramref name="searchTerm"/>.</summary>
    /// <param name="items">All chat command items.</param>
    /// <param name="searchTerm">Optional substring filter.</param>
    /// <returns>The matching items.</returns>
    public static IReadOnlyList<ChatCommandViewItem> Filter(
        IEnumerable<ChatCommandViewItem> items,
        string? searchTerm = null)
    {
        ArgumentNullException.ThrowIfNull(items);
        if (string.IsNullOrWhiteSpace(searchTerm))
        {
            return items.ToList();
        }

        var term = searchTerm.Trim();
        return items
            .Where(i => i.Command.Contains(term, StringComparison.OrdinalIgnoreCase)
                        || i.Description.Contains(term, StringComparison.OrdinalIgnoreCase))
            .ToList();
    }
}
