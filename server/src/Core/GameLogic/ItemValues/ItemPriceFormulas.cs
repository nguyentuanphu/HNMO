// <copyright file="ItemPriceFormulas.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>Calculates the stored formulas for the base price of items.</summary>
/// <remarks>Unconfirmed: the variables have the names which the spec gives to the values, and the result is cut to a whole number.</remarks>
public sealed class ItemPriceFormulas : IItemPriceFormulaEvaluator
{
    /// <inheritdoc />
    public long Evaluate(string formula, ItemPriceVariables variables)
    {
        var values = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase)
        {
            [nameof(variables.Level)] = variables.Level,
            [nameof(variables.Durability)] = variables.Durability,
            [nameof(variables.MaxDurability)] = variables.MaxDurability,
            [nameof(variables.Value)] = variables.Value,
            [nameof(variables.DropLevel)] = variables.DropLevel,
            [nameof(variables.OptionLevel)] = variables.OptionLevel,
            [nameof(variables.OptionCount)] = variables.OptionCount,
            [nameof(variables.HealthRecoveryOptionLevel)] = variables.HealthRecoveryOptionLevel,
            [nameof(variables.AutomaticPrice)] = variables.AutomaticPrice,
        };
        return Formula.Calculate(formula, values) is { } result && Math.Abs(result) < long.MaxValue
            ? (long)result
            : throw new InvalidOperationException($"The price formula '{formula}' can't be calculated.");
    }
}
