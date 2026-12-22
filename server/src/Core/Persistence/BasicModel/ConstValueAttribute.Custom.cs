// <copyright file="ConstValueAttribute.Custom.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.BasicModel;

/// <summary>The part which isn't generated.</summary>
public partial class ConstValueAttribute
{
    /// <summary>Initializes a new instance of the <see cref="ConstValueAttribute"/> class.</summary>
    /// <param name="value">The value.</param>
    /// <param name="definition">The definition.</param>
    /// <remarks>A constructor which is called by its arguments needs exactly as many parameters. Unconfirmed: the spec has only the name of this hand-written part.</remarks>
    public ConstValueAttribute(float value, global::HNMO.AttributeSystem.AttributeDefinition definition)
        : base(value, definition)
    {
    }
}
