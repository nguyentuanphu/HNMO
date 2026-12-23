// <copyright file="IMoneyDistribution.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>Splits money.</summary>
public interface IMoneyDistribution
{
    /// <summary>Splits an amount by weights, so that nothing is left.</summary>
    /// <param name="amount">The amount.</param>
    /// <param name="weights">The weights. If none is above zero, all count the same.</param>
    /// <returns>The parts, in the order of the weights.</returns>
    IReadOnlyList<uint> Split(uint amount, IReadOnlyList<long> weights);
}
