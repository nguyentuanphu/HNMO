// <copyright file="ItemExtensions.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.ItemEditor;

/// <summary>
/// Extensions for <see cref="Item"/>.
/// </summary>
public static class ItemExtensions
{
    /// <summary>
    /// Returns the <see cref="Item"/> as <see cref="ItemViewModel"/>.
    /// </summary>
    /// <param name="item">The <see cref="Item"/>.</param>
    /// <returns>The <see cref="ItemViewModel"/>.</returns>
    public static ItemViewModel AsViewModel(this Item item)
    {
        return new ItemViewModel(null, item);
    }
}