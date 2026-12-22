// <copyright file="PowerUpDefinitionValue.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel.Attributes;

using System.ComponentModel;
using HNMO.AttributeSystem;

/// <summary>
/// The value of a boost.
/// </summary>
[Cloneable]
public partial class PowerUpDefinitionValue
{
    /// <summary>Gets the constant value.</summary>
    [MemberOfAggregate]
    [Browsable(false)]
    public SimpleElement ConstantValue { get; protected set; } = null!;

    /// <summary>Gets the related values.</summary>
    [MemberOfAggregate]
    public virtual ICollection<AttributeRelationship> RelatedValues { get; protected set; } = null!;

    /// <summary>Gets or sets the highest value, if there is one.</summary>
    public float? MaximumValue { get; set; }

    /// <summary>Gets the constant value, scaled by a factor.</summary>
    /// <param name="durabilityFactor">The factor. With 1, the result is <see cref="ConstantValue"/> itself.</param>
    /// <returns>The scaled value.</returns>
    public SimpleElement GetSimpleValueElement(float durabilityFactor = 1)
    {
        return durabilityFactor == 1
            ? this.ConstantValue
            : new SimpleElement(this.ConstantValue.Value * durabilityFactor, this.ConstantValue.AggregateType);
    }

    /// <inheritdoc />
    public override string ToString()
    {
        return $"{this.ConstantValue?.Value ?? 0} + {string.Join(" + ", this.RelatedValues.Select(x => $"({x})"))}";
    }
}
