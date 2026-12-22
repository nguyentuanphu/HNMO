// <copyright file="LogoutType.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.Login;

/// <summary>
/// The ways of leaving the game.
/// </summary>
public enum LogoutType : byte
{
    /// <summary>The client closes.</summary>
    CloseGame,

    /// <summary>The player selects another character.</summary>
    BackToCharacterSelection,

    /// <summary>The player selects another server.</summary>
    BackToServerSelection,
}
