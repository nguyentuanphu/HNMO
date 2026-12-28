// <copyright file="ItemTable.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Shared.Components;

using HNMO.Persistence;
using Microsoft.AspNetCore.Components;

/// <summary>Editable table for configuration and entity collections (§2.1.3).</summary>
/// <typeparam name="TItem">The item type.</typeparam>
public class ItemTable<TItem> : ComponentBase
    where TItem : class
{
    /// <summary>Item count threshold above which the table starts collapsed and shows search.</summary>
    public const int CollapseThreshold = 10;

    /// <summary>Default page size (100).</summary>
    public const int DefaultPageSize = 100;

    /// <summary>Gets or sets the section label.</summary>
    [Parameter]
    public string Label { get; set; } = string.Empty;

    /// <summary>Gets or sets the bound item collection.</summary>
    [Parameter]
    public ICollection<TItem>? Items { get; set; }

    /// <summary>Gets or sets the cascading persistence context.</summary>
    [CascadingParameter]
    public IContext? PersistenceContext { get; set; }

    /// <summary>Gets a value indicating whether the table should start collapsed and show search.</summary>
    public bool StartsCollapsed => (this.Items?.Count ?? 0) > CollapseThreshold;
}
