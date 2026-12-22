// <copyright file="ItemOption.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel.Configuration.Items;

using HNMO.DataModel.Attributes;

/// <summary>
/// An option of an item.
/// </summary>
[Cloneable]
public partial class ItemOption
{
    /// <summary>Gets or sets the number of the option.</summary>
    public int Number { get; set; }

    /// <summary>Gets or sets the sub type of the option.</summary>
    public int SubOptionType { get; set; }

    /// <summary>Gets or sets the type of the option.</summary>
    public virtual ItemOptionType? OptionType { get; set; }

    /// <summary>Gets or sets the effect of the option.</summary>
    [MemberOfAggregate]
    [Required]
    public virtual PowerUpDefinition? PowerUpDefinition { get; set; }

    /// <inheritdoc />
    public override string ToString() => this.Describe(this.PowerUpDefinition);

    private protected string Describe(PowerUpDefinition? powerUp) => $"{this.OptionType}: {powerUp} ({this.Number})";
}
