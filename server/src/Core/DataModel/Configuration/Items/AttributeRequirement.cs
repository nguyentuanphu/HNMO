// <copyright file="AttributeRequirement.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel.Configuration.Items;

using HNMO.AttributeSystem;

/// <summary>
/// A requirement of an attribute.
/// </summary>
[Cloneable]
public partial class AttributeRequirement
{
    /// <summary>Gets or sets the attribute.</summary>
    [Required]
    public virtual AttributeDefinition? Attribute { get; set; }

    /// <summary>Gets or sets the minimum value.</summary>
    public int MinimumValue { get; set; }

    /// <summary>Gets or sets the minimum item level, if there is one.</summary>
    public byte? MinimumItemLevel { get; set; }

    /// <inheritdoc />
    public override string ToString() => $"{this.Attribute}: {this.MinimumValue}";
}
