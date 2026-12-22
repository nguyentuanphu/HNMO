// <copyright file="ItemOptionLink.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel.Entities;

using HNMO.DataModel.Configuration.Items;

/// <summary>
/// An option of an item.
/// </summary>
[Cloneable]
public partial class ItemOptionLink
{
    /// <summary>Gets or sets the option.</summary>
    [Required]
    public virtual IncreasableItemOption? ItemOption { get; set; }

    /// <summary>Gets or sets the level of the option.</summary>
    public int Level { get; set; }

    /// <summary>Gets or sets the index.</summary>
    public int Index { get; set; }

    /// <summary>Creates a copy, which refers to the same option.</summary>
    /// <returns>The copy.</returns>
    public virtual ItemOptionLink Clone()
    {
        var clone = new ItemOptionLink();
        clone.AssignValues(this);
        return clone;
    }

    /// <summary>Takes over all values of another link.</summary>
    /// <param name="otherLink">The other link.</param>
    public void AssignValues(ItemOptionLink otherLink)
    {
        this.ItemOption = otherLink.ItemOption;
        this.Level = otherLink.Level;
        this.Index = otherLink.Index;
    }

    /// <inheritdoc />
    public override string ToString()
    {
        // The level of the link always counts here, also when the option follows the level of the item.
        var ofLevel = this.ItemOption?.LevelDependentOptions?.FirstOrDefault(x => x.Level == this.Level);
        return (ofLevel?.PowerUpDefinition ?? this.ItemOption?.PowerUpDefinition)?.ToString() ?? "empty";
    }
}
