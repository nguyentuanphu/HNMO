// <copyright file="IIllusionTempleHolyItemRelicsViewPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.MiniGames;

/// <summary>Shows who has got the relic in the Illusion Temple.</summary>
public interface IIllusionTempleHolyItemRelicsViewPlugIn : IViewPlugIn
{
    /// <summary>Shows who has got the relic.</summary>
    /// <param name="playerId">The id of the player.</param>
    /// <param name="playerName">The name of the player.</param>
    /// <returns>The task.</returns>
    ValueTask ShowHolyItemRelicsAsync(ushort playerId, string playerName);
}
