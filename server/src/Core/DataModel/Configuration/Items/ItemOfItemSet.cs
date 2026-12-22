// <copyright file="ItemOfItemSet.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel.Configuration.Items;

using System.Text.Json.Serialization;

/// <summary>
/// An item as a part of a set.
/// </summary>
[Cloneable]
public partial class ItemOfItemSet
{
    /// <summary>Gets or sets the discriminator of the ancient set, or 0 if the set is not ancient.</summary>
    public int AncientSetDiscriminator { get; set; }

    /// <summary>Gets or sets the set.</summary>
    public virtual ItemSetGroup? ItemSetGroup { get; set; }

    /// <summary>Gets or sets the item.</summary>
    public virtual ItemDefinition? ItemDefinition { get; set; }

    /// <summary>Gets or sets the bonus option.</summary>
    public virtual IncreasableItemOption? BonusOption { get; set; }

    /// <summary>Gets the names of the set and of the item.</summary>
    [JsonIgnore]
    public string Name => $"{this.ItemSetGroup?.Name} {this.ItemDefinition?.Name}";

    /// <inheritdoc />
    public override string ToString() => this.BonusOption?.PowerUpDefinition?.ToString() ?? string.Empty;
}
