// <copyright file="IShowMiniGameEnterResultPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.MiniGames;

using HNMO.DataModel.Configuration;
using HNMO.GameLogic.PlayerActions.MiniGames;

/// <summary>Shows whether the player could enter a mini game.</summary>
public interface IShowMiniGameEnterResultPlugIn : IViewPlugIn
{
    /// <summary>Shows whether the player could enter a mini game.</summary>
    /// <param name="miniGameType">The type of the mini game.</param>
    /// <param name="enterResult">The answer.</param>
    /// <returns>The task.</returns>
    ValueTask ShowResultAsync(MiniGameType miniGameType, EnterResult enterResult);
}
