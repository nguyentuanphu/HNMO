// <copyright file="EnterResult.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.MiniGames;

/// <summary>The answer to a player who wants to enter a mini game.</summary>
public enum EnterResult
{
    /// <summary>The player enters.</summary>
    Success,

    /// <summary>The player can't enter.</summary>
    Failed,

    /// <summary>The mini game isn't open.</summary>
    NotOpen,

    /// <summary>The level of the character is too high.</summary>
    CharacterLevelTooHigh,

    /// <summary>The level of the character is too low.</summary>
    CharacterLevelTooLow,

    /// <summary>There is no free place.</summary>
    Full,

    /// <summary>The player can't pay the fee.</summary>
    NotEnoughMoney,

    /// <summary>The character is an outlaw.</summary>
    PlayerKillerCantEnter,
}
