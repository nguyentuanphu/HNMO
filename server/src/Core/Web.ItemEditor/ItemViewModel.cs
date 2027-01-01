// <copyright file="ItemViewModel.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.ItemEditor;

using HNMO.DataModel;
using HNMO.DataModel.Entities;

/// <summary>View model for rendering an <see cref="Item"/> inside the item-grid editor (§3.6).</summary>
public sealed class ItemViewModel
{
    /// <summary>Initializes a new instance of the <see cref="ItemViewModel"/> class.</summary>
    /// <param name="item">The underlying item.</param>
    public ItemViewModel(Item item)
    {
        this.Item = item ?? throw new ArgumentNullException(nameof(item));
    }

    /// <summary>Gets the underlying item.</summary>
    public Item Item { get; }

    /// <summary>Gets the resolved relative icon path (§3.6).</summary>
    public string IconPath => GetIconPath(this.Item);

    /// <summary>Computes the relative icon path for <paramref name="item"/>.</summary>
    /// <param name="item">The item.</param>
    /// <returns>The relative URL path.</returns>
    public static string GetIconPath(Item item) => global::HNMO.DataModel.ItemExtensions.GetIconPath(item);
}
