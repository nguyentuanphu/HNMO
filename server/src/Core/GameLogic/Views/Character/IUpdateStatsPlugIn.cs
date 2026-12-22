// <copyright file="IUpdateStatsPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.Character;

using HNMO.AttributeSystem;

/// <summary>
/// Shows single stats which change often, like health and mana.
/// </summary>
public interface IUpdateStatsPlugIn : IViewPlugIn
{
    /// <summary>Shows the new value of a stat.</summary>
    /// <param name="attribute">The stat.</param>
    /// <param name="value">The new value.</param>
    /// <returns>The task.</returns>
    ValueTask UpdateStatsAsync(AttributeDefinition attribute, float value);
}
