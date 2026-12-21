// <copyright file="Extensions.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.AttributeSystem;

/// <summary>
/// General extension methods for attribute system enum types.
/// </summary>
public static class Extensions
{
    /// <summary>
    /// Formats an <see cref="InputOperator"/> as its diagnostic operator symbol.
    /// </summary>
    /// <param name="inputOperator">The operator to format.</param>
    /// <returns>The operator symbol, or an empty string for unknown values.</returns>
    public static string AsString(this InputOperator inputOperator) => inputOperator switch
    {
        InputOperator.Add => "+",
        InputOperator.Multiply => "*",
        InputOperator.Exponentiate => "^",
        InputOperator.ExponentiateByAttribute => "^",
        InputOperator.Maximum => "<max>",
        InputOperator.Minimum => "<min>",
        _ => string.Empty,
    };
}
