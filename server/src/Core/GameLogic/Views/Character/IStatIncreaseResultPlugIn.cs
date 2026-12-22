// <copyright file="IStatIncreaseResultPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.Character;

using HNMO.AttributeSystem;

/// <summary>
/// Shows the result of raising a stat.
/// </summary>
public interface IStatIncreaseResultPlugIn : IViewPlugIn
{
    /// <summary>Shows how many points were added.</summary>
    /// <param name="statType">The stat.</param>
    /// <param name="addedPoints">The number of added points; 0 if it failed.</param>
    /// <returns>The task.</returns>
    ValueTask StatIncreaseResultAsync(AttributeDefinition statType, ushort addedPoints);
}
