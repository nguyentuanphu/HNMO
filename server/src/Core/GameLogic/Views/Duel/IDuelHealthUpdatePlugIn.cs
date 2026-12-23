// <copyright file="IDuelHealthUpdatePlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.Duel;

/// <summary>Shows the health of the two who fight.</summary>
public interface IDuelHealthUpdatePlugIn : IViewPlugIn
{
    /// <summary>Shows the health of the two who fight.</summary>
    /// <param name="duelRoom">The room.</param>
    /// <returns>The task.</returns>
    ValueTask UpdateHealthAsync(DuelRoom duelRoom);
}
