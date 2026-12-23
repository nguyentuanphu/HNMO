// <copyright file="IIllusionTempleEventStateViewPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.MiniGames;

using HNMO.GameLogic.MiniGames;

/// <summary>Shows how far a game in the Illusion Temple is.</summary>
public interface IIllusionTempleEventStateViewPlugIn : IViewPlugIn
{
    /// <summary>Shows the state.</summary>
    /// <param name="templeNumber">The number of the temple.</param>
    /// <param name="state">The new state.</param>
    /// <returns>The task.</returns>
    ValueTask ChangeEventStateAsync(byte templeNumber, IllusionTempleEventStatus state);
}
