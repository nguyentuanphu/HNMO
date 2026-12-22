// <copyright file="IItemPriceFormulaEvaluator.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>
/// Evaluates the text of a price formula.
/// </summary>
public interface IItemPriceFormulaEvaluator
{
    /// <summary>Evaluates a formula.</summary>
    /// <param name="formula">The formula.</param>
    /// <param name="variables">The values of its variables.</param>
    /// <returns>The base price.</returns>
    long Evaluate(string formula, ItemPriceVariables variables);
}
