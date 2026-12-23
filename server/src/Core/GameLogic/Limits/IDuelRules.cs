// <copyright file="IDuelRules.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Limits;

/// <summary>What other parts of the game say about who can fight a duel.</summary>
public interface IDuelRules
{
    /// <summary>Checks whether a character stays in the game without anybody who could answer.</summary>
    /// <param name="player">The player.</param>
    /// <returns><c>true</c> if so.</returns>
    bool IsUnattended(Player player);

    /// <summary>Checks whether a player is in an event.</summary>
    /// <param name="player">The player.</param>
    /// <returns><c>true</c> if so.</returns>
    bool IsInMiniGame(Player player);

    /// <summary>Checks whether the other player wants no questions from others.</summary>
    /// <param name="player">The one who asks.</param>
    /// <param name="target">The one who is asked.</param>
    /// <returns>The text for the one who asks; <c>null</c> if the other one can be asked.</returns>
    string? GetRequestRefusal(Player player, Player target);

    /// <summary>Checks whether one of both has a battle of the arena.</summary>
    /// <param name="player">The one who asks or answers.</param>
    /// <param name="target">The other one.</param>
    /// <returns>The text for the first one; <c>null</c> if there is no battle.</returns>
    string? GetBattleRefusal(Player player, Player target);
}
