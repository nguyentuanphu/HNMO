// <copyright file="ValueTable.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Shared.Components;

using HNMO.Persistence;
using Microsoft.AspNetCore.Components;

/// <summary>Editable table for parsable value-type lists (§2.1.3).</summary>
/// <typeparam name="TValue">The parsable struct type.</typeparam>
public class ValueTable<TValue> : ComponentBase
    where TValue : struct, IParsable<TValue>
{
    /// <summary>Item count threshold above which the table starts collapsed.</summary>
    public const int CollapseThreshold = 10;

    /// <summary>Gets or sets the section label.</summary>
    [Parameter]
    public string Label { get; set; } = string.Empty;

    /// <summary>Gets or sets the bound value list.</summary>
    [Parameter]
    public IList<TValue>? Values { get; set; }

    /// <summary>Gets or sets the cascading persistence context.</summary>
    [CascadingParameter]
    public IContext? PersistenceContext { get; set; }

    /// <summary>Gets a value indicating whether the table should start collapsed.</summary>
    public bool StartsCollapsed => (this.Values?.Count ?? 0) > CollapseThreshold;
}
