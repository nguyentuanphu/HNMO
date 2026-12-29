// <copyright file="WeightedValue.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel.Configuration;

/// <summary>
/// A value with a relative selection weight in a <see cref="WeightedValueTable"/>.
/// </summary>
[Cloneable]
public partial class WeightedValue
{
    /// <summary>Gets or sets the value.</summary>
    public int Value { get; set; }

    /// <summary>Gets or sets the selection weight.</summary>
    public double Weight { get; set; }

    /// <inheritdoc />
    public override string ToString() => $"{this.Value} ({this.Weight})";
}
