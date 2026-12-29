// <copyright file="ItemCrafting.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel.Configuration.ItemCrafting;

/// <summary>
/// A crafting of items.
/// </summary>
[Cloneable]
public partial class ItemCrafting
{
    /// <summary>Gets or sets the number.</summary>
    public byte Number { get; set; }

    /// <summary>Gets or sets the name.</summary>
    public LocalizedString Name { get; set; }

    /// <summary>Gets or sets the name of the class which handles the crafting.</summary>
    public string ItemCraftingHandlerClassName { get; set; } = string.Empty;

    /// <summary>Gets or sets the version which introduced the crafting.</summary>
    public GameVersion IntroducedIn { get; set; }

    /// <summary>Gets or sets the settings of a simple crafting.</summary>
    [MemberOfAggregate]
    public virtual SimpleCraftingSettings? SimpleCraftingSettings { get; set; }
}
