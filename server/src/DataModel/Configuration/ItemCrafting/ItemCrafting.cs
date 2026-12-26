// <copyright file="ItemCrafting.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel.Configuration.ItemCrafting;

using HNMO.Annotations;
using HNMO.Interfaces;

/// <summary>
/// Description of IItemCrafting.
/// </summary>
[Cloneable]
public partial class ItemCrafting
{
    /// <summary>
    /// Gets or sets the number.
    /// </summary>
    /// <remarks>
    /// Referenced by the client with this number. Numbers above 255 can only be sent by
    /// clients which send it as a 16-bit value.
    /// </remarks>
    public short Number { get; set; }

    /// <summary>
    /// Gets or sets the name.
    /// </summary>
    public LocalizedString Name { get; set; }

    /// <summary>
    /// Gets or sets the name of the item crafting handler class.
    /// </summary>
    public string ItemCraftingHandlerClassName { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the version of the original game which introduced this crafting.
    /// </summary>
    /// <remarks>
    /// It's informational, like the version of items, skills and other content. Nothing reads it, so the panel doesn't show it.
    /// </remarks>
    [System.ComponentModel.Browsable(false)]
    public GameVersion IntroducedIn { get; set; }

    /// <summary>
    /// Gets or sets the simple crafting settings.
    /// </summary>
    [MemberOfAggregate]
    public virtual SimpleCraftingSettings? SimpleCraftingSettings { get; set; }
}