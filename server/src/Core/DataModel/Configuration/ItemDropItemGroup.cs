// <copyright file="ItemDropItemGroup.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel.Configuration;

/// <summary>
/// A drop group which belongs to an item.
/// </summary>
[Cloneable]
public partial class ItemDropItemGroup : DropItemGroup
{
    /// <summary>Gets or sets the level of the source item.</summary>
    public byte SourceItemLevel { get; set; }

    /// <summary>Gets or sets the amount of money.</summary>
    public int MoneyAmount { get; set; }

    /// <summary>Gets or sets the minimum level.</summary>
    public byte MinimumLevel { get; set; }

    /// <summary>Gets or sets the maximum level.</summary>
    public byte MaximumLevel { get; set; }

    /// <summary>Gets or sets the required level of the character.</summary>
    public short RequiredCharacterLevel { get; set; }

    /// <summary>Gets or sets the effect of the drop.</summary>
    public ItemDropEffect DropEffect { get; set; }
}
