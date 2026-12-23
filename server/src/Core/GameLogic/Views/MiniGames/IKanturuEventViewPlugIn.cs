// <copyright file="IKanturuEventViewPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.MiniGames;

using HNMO.GameLogic.MiniGames;

/// <summary>Shows the event in Kanturu.</summary>
public interface IKanturuEventViewPlugIn : IViewPlugIn
{
    /// <summary>Shows the event to a player who asks for it.</summary>
    /// <param name="state">The state.</param>
    /// <param name="detailState">How far the state itself is.</param>
    /// <param name="canEnter">Whether the player can enter.</param>
    /// <param name="userCount">The number of players who are in.</param>
    /// <param name="remainTime">The time until the next state.</param>
    /// <returns>The task.</returns>
    ValueTask ShowStateInfoAsync(KanturuState state, byte detailState, bool canEnter, int userCount, TimeSpan remainTime);

    /// <summary>Shows whether the player enters.</summary>
    /// <param name="success">Whether the player enters.</param>
    /// <returns>The task.</returns>
    ValueTask ShowEnterResultAsync(bool success);

    /// <summary>Shows a new state.</summary>
    /// <param name="state">The state.</param>
    /// <param name="detailState">How far the state itself is.</param>
    /// <returns>The task.</returns>
    ValueTask ShowStateChangeAsync(KanturuState state, byte detailState);

    /// <summary>Shows how the fight has ended.</summary>
    /// <param name="victory">Whether the players have won.</param>
    /// <returns>The task.</returns>
    ValueTask ShowBattleResultAsync(bool victory);

    /// <summary>Shows the time for the fight.</summary>
    /// <param name="timeLimit">The time.</param>
    /// <returns>The task.</returns>
    ValueTask ShowTimeLimitAsync(TimeSpan timeLimit);

    /// <summary>Shows how many monsters and players are left.</summary>
    /// <param name="monsterCount">The number of monsters.</param>
    /// <param name="userCount">The number of players.</param>
    /// <returns>The task.</returns>
    ValueTask ShowMonsterUserCountAsync(int monsterCount, int userCount);

    /// <summary>Shows an attack of Maya on the whole map.</summary>
    /// <param name="isStorm">Whether it is a storm, or a rain of stones.</param>
    /// <returns>The task.</returns>
    ValueTask ShowMayaWideAreaAttackAsync(bool isStorm);
}
