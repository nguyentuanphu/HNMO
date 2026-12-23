// <copyright file="IDoppelgangerEventViewPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.MiniGames;

using HNMO.GameLogic.MiniGames;

/// <summary>Shows a game with Doppelgangers.</summary>
public interface IDoppelgangerEventViewPlugIn : IViewPlugIn
{
    /// <summary>The last place on the path which the client can show.</summary>
    public const byte MaximumPathPosition = 23;

    /// <summary>Shows how far the game is.</summary>
    /// <param name="state">The state.</param>
    /// <returns>The task.</returns>
    ValueTask ShowStateAsync(DoppelgangerState state);

    /// <summary>Shows how far the first monster is.</summary>
    /// <param name="position">The place on the path, beginning with 0.</param>
    /// <returns>The task.</returns>
    ValueTask ShowMonsterPositionAsync(int position);

    /// <summary>Shows the Ice Walker.</summary>
    /// <param name="position">The place on the path, beginning with 0.</param>
    /// <returns>The task.</returns>
    ValueTask ShowIceWalkerAsync(int position);

    /// <summary>Shows that the Ice Walker is gone.</summary>
    /// <returns>The task.</returns>
    ValueTask HideIceWalkerAsync();

    /// <summary>Shows the time until the Ice Walker must be dead.</summary>
    /// <returns>The task.</returns>
    ValueTask ShowIceWalkerCountdownAsync();

    /// <summary>Shows the time and the players.</summary>
    /// <param name="remainingTime">The time which is left.</param>
    /// <param name="players">The players with their places on the path.</param>
    /// <returns>The task.</returns>
    ValueTask ShowPlayInfoAsync(TimeSpan remainingTime, IReadOnlyCollection<(Player Player, int Position)> players);

    /// <summary>Shows how many monsters have reached the magic circle.</summary>
    /// <param name="goalCount">The number of monsters.</param>
    /// <param name="maximumGoalCount">The number with which the game is lost.</param>
    /// <returns>The task.</returns>
    ValueTask ShowMonsterGoalAsync(int goalCount, int maximumGoalCount);

    /// <summary>Shows how the game has ended.</summary>
    /// <param name="result">The result.</param>
    /// <returns>The task.</returns>
    ValueTask ShowResultAsync(DoppelgangerResult result);
}
