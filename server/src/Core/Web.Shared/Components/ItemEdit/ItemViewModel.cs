// <copyright file="ItemViewModel.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Shared.Components.ItemEdit;

using HNMO.DataModel.Entities;

/// <summary>View model wrapping an editable <see cref="Item"/> (§2.1.3).</summary>
public sealed class ItemViewModel(Item item)
{
    /// <summary>Gets the underlying item entity.</summary>
    public Item Item { get; } = item ?? throw new ArgumentNullException(nameof(item));

    /// <summary>Gets the item display name.</summary>
    public string DisplayName => this.Item.Definition?.Name.ToString() ?? "Unknown Item";
}
