// <copyright file="AutoPlayChoicesResponse.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.MuHelper;

/// <summary>Response describing stored Auto Play choices alongside host allow flags for Auto Reset and Return Summary.</summary>
/// <param name="AutoReset">Player's stored "reset by itself" choice.</param>
/// <param name="ReturnSummary">Player's stored "summary when I come back" choice.</param>
/// <param name="AutoResetAllowed">Whether the host currently allows automatic reset.</param>
/// <param name="ReturnSummaryAllowed">Whether the host currently allows the return summary.</param>
/// <param name="ReturnWhenBagFull">Player's return-when-bag-full choice.</param>
/// <param name="ReturnWhenOutOfPotions">Player's return-when-out-of-potions choice.</param>
/// <param name="SellJunk">Player's sell-junk choice.</param>
/// <param name="StopAfterMinutes">Player's stop timer in minutes.</param>
/// <param name="AlertOnDeath">Player's alert-on-death choice.</param>
/// <param name="AlertOnBagFull">Player's alert-on-bag-full choice.</param>
/// <param name="AutoReturnAfterDeath">Player's auto-return-after-death choice.</param>
public sealed record AutoPlayChoicesResponse(
    bool AutoReset,
    bool ReturnSummary,
    bool AutoResetAllowed,
    bool ReturnSummaryAllowed,
    bool ReturnWhenBagFull,
    bool ReturnWhenOutOfPotions,
    bool SellJunk,
    int StopAfterMinutes,
    bool AlertOnDeath,
    bool AlertOnBagFull,
    bool AutoReturnAfterDeath);
