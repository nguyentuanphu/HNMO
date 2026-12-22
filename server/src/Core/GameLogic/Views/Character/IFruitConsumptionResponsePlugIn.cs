// <copyright file="IFruitConsumptionResponsePlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.Character;

using HNMO.AttributeSystem;

/// <summary>
/// Shows the result of eating a fruit.
/// </summary>
public interface IFruitConsumptionResponsePlugIn : IViewPlugIn
{
    /// <summary>Shows the result.</summary>
    /// <param name="result">The result.</param>
    /// <param name="statPoints">The number of points.</param>
    /// <param name="statAttribute">The stat.</param>
    /// <returns>The task.</returns>
    ValueTask ShowResponseAsync(FruitConsumptionResult result, ushort statPoints, AttributeDefinition statAttribute);
}
