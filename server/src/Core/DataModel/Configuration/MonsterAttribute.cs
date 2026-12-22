// <copyright file="MonsterAttribute.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel.Configuration;

using HNMO.AttributeSystem;

/// <summary>
/// The value of an attribute of a monster.
/// </summary>
[Cloneable]
public partial class MonsterAttribute
{
    /// <summary>Gets or sets the attribute.</summary>
    public virtual AttributeDefinition? AttributeDefinition { get; set; }

    /// <summary>Gets or sets the value.</summary>
    public float Value { get; set; }

    /// <inheritdoc />
    public override string ToString() => $"{this.AttributeDefinition}: {this.Value}";
}
