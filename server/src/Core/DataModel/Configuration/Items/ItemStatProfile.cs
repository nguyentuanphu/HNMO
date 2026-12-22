// <copyright file="ItemStatProfile.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel.Configuration.Items;

/// <summary>
/// A profile with the terms of item stats and the formulas of item requirements.
/// </summary>
[Cloneable]
public partial class ItemStatProfile
{
    /// <summary>Gets the name of the default profile.</summary>
    public static string DefaultName => "default";

    /// <summary>Gets or sets the name.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>Gets or sets the level per item level.</summary>
    public int? LevelPerItemLevel { get; set; }

    /// <summary>Gets or sets the level to add for excellent items.</summary>
    public int? ExcellentLevelAdd { get; set; }

    /// <summary>Gets or sets the strength per option level.</summary>
    public int? StrengthPerOptionLevel { get; set; }

    /// <summary>Gets the terms of the stats.</summary>
    [MemberOfAggregate]
    public virtual ICollection<ItemStatTerms> StatTerms { get; protected set; } = null!;

    /// <summary>Gets the formulas of the requirements.</summary>
    [MemberOfAggregate]
    public virtual ICollection<ItemRequirementFormula> RequirementFormulas { get; protected set; } = null!;

    /// <inheritdoc />
    public override string ToString() => this.Name;
}
