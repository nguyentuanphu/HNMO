// <copyright file="InputOperator.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.AttributeSystem;

/// <summary>
/// Defines the binary operator used by an <see cref="AttributeRelationship"/> to combine its summed inputs with its operand.
/// </summary>
/// <remarks>
/// Numeric ordinals are persisted in database columns and must never be renumbered.
/// </remarks>
public enum InputOperator
{
    /// <summary>
    /// Multiplies the input sum by the operand.
    /// </summary>
    Multiply = 0,

    /// <summary>
    /// Adds the operand to the input sum.
    /// </summary>
    Add = 1,

    /// <summary>
    /// Raises the input sum to the power of the operand.
    /// </summary>
    Exponentiate = 2,

    /// <summary>
    /// Raises the operand to the power of the input sum.
    /// </summary>
    ExponentiateByAttribute = 3,

    /// <summary>
    /// Selects the greater of the input sum and the operand.
    /// </summary>
    Maximum = 4,

    /// <summary>
    /// Selects the lesser of the input sum and the operand.
    /// </summary>
    Minimum = 5,
}
