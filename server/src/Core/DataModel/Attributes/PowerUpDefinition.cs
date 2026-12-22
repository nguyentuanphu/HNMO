// <copyright file="PowerUpDefinition.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel.Attributes;

using System.Globalization;
using HNMO.AttributeSystem;

/// <summary>
/// A power-up of an attribute.
/// </summary>
[Cloneable]
public partial class PowerUpDefinition
{
    /// <summary>Gets or sets the target attribute.</summary>
    public virtual AttributeDefinition? TargetAttribute { get; set; }

    /// <summary>Gets or sets the value of the boost.</summary>
    [MemberOfAggregate]
    public virtual PowerUpDefinitionValue? Boost { get; set; }

    /// <inheritdoc />
    public override string ToString() => $"{this.DescribeBoost()} {this.TargetAttribute?.GetDisplayName()}";

    private string DescribeBoost()
    {
        if (this.Boost?.ConstantValue is { Value: > 0 } constant)
        {
            return constant.Value.ToString(CultureInfo.InvariantCulture);
        }

        if (this.Boost?.RelatedValues?.FirstOrDefault() is not { } relation)
        {
            return "0";
        }

        var input = relation.InputAttribute?.GetDisplayName();
        var symbol = relation.InputOperator.AsString();
        return relation.InputOperator == InputOperator.ExponentiateByAttribute
            ? $"{relation.InputOperand} {symbol} {input}"
            : $"{input} {symbol} {relation.InputOperand}";
    }
}
