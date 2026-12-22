// <copyright file="Extensions.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.AttributeSystem;

/// <summary>
/// Formatting extensions for attribute formula operators.
/// </summary>
public static class Extensions
{
    /// <summary>
    /// Returns the symbolic representation of <paramref name="inputOperator"/>, or <see cref="string.Empty"/> when unrecognized.
    /// </summary>
    /// <param name="inputOperator">The operator value to format.</param>
    /// <returns>The diagnostic operator symbol.</returns>
    public static string AsString(this InputOperator inputOperator)
    {
        return DiagnosticFormatter.MapOperatorSymbol(inputOperator);
    }
}
