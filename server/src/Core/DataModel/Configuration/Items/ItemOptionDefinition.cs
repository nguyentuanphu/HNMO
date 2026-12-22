// <copyright file="ItemOptionDefinition.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel.Configuration.Items;

/// <summary>
/// A definition of item options.
/// </summary>
[Cloneable]
public partial class ItemOptionDefinition
{
    /// <summary>Gets or sets the name.</summary>
    public LocalizedString Name { get; set; }

    /// <summary>Gets or sets a value indicating whether options are added randomly.</summary>
    public bool AddsRandomly { get; set; }

    /// <summary>Gets or sets the chance that options are added.</summary>
    public float AddChance { get; set; }

    /// <summary>Gets or sets the maximum number of options per item.</summary>
    public int MaximumOptionsPerItem { get; set; }

    /// <summary>Gets the possible options.</summary>
    [MemberOfAggregate]
    public virtual ICollection<IncreasableItemOption> PossibleOptions { get; protected set; } = null!;

    /// <inheritdoc />
    public override string ToString() => this.Name.ToString() ?? string.Empty;
}
