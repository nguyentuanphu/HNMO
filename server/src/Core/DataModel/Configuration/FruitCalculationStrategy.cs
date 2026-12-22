// <copyright file="FruitCalculationStrategy.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel.Configuration;

/// <summary>
/// The strategies for the calculation of fruits.
/// </summary>
public enum FruitCalculationStrategy
{
    /// <summary>The default strategy.</summary>
    Default = 0,

    /// <summary>The strategy of the Magic Gladiator.</summary>
    MagicGladiator = 1,

    /// <summary>The strategy of the Dark Lord.</summary>
    DarkLord = 2,
}
