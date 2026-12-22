// <copyright file="ItemRequirementFormula.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel.Configuration.Items;

using HNMO.AttributeSystem;

/// <summary>
/// A formula for a requirement of an item.
/// </summary>
[Cloneable]
public partial class ItemRequirementFormula
{
    /// <summary>Gets or sets the attribute.</summary>
    public virtual AttributeDefinition? Attribute { get; set; }

    /// <summary>Gets or sets a value indicating whether the base is kept.</summary>
    public bool KeepBase { get; set; }

    /// <summary>Gets or sets the number to add.</summary>
    public int Add { get; set; }

    /// <summary>Gets or sets the weight of the level.</summary>
    public int LevelWeight { get; set; }

    /// <summary>Gets or sets the percentage.</summary>
    public int Percent { get; set; }

    /// <summary>Gets or sets a value indicating whether the level requirement is the basis.</summary>
    public bool LevelRequirementBasis { get; set; }
}
