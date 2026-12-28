// <copyright file="ItemOptionList.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Shared.Components.ItemEdit;

using HNMO.DataModel.Entities;

/// <summary>Lists and filters option links for an edited <see cref="Item"/> (§2.1.3).</summary>
public sealed class ItemOptionList(Item item)
{
    /// <summary>Gets the current item option links.</summary>
    public IReadOnlyList<ItemOptionLink> Options => item.ItemOptions?.ToList() ?? [];
}
