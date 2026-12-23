// <copyright file="ImperialGuardianEnterResult.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.MiniGames;

/// <summary>Whether a player can enter the fortress of the Imperial Guardian. Unconfirmed: the names, which are those of the packet.</summary>
public enum ImperialGuardianEnterResult
{
    /// <summary>The player enters.</summary>
    Success,

    /// <summary>The fortress isn't open.</summary>
    NotOpen,

    /// <summary>The player has no ticket.</summary>
    MissingTicket,

    /// <summary>There is no free place.</summary>
    Full,

    /// <summary>Another game in the zone still runs.</summary>
    ZoneTimeRemaining,

    /// <summary>Only parties can enter.</summary>
    PartyRequired,

    /// <summary>The level of the character is too low.</summary>
    CharacterLevelTooLow,
}
