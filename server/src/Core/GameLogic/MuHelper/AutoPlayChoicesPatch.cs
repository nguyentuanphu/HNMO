// <copyright file="AutoPlayChoicesPatch.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.MuHelper;

/// <summary>Partial Auto Play choices update; omitted (<c>null</c>) fields preserve stored values.</summary>
/// <param name="AutoReset">Optional "reset by itself" choice.</param>
/// <param name="ReturnSummary">Optional "summary when I come back" choice.</param>
/// <param name="ReturnWhenBagFull">Optional return-when-bag-full choice.</param>
/// <param name="ReturnWhenOutOfPotions">Optional return-when-out-of-potions choice.</param>
/// <param name="SellJunk">Optional sell-junk choice.</param>
/// <param name="StopAfterMinutes">Optional stop timer in minutes (0–1440).</param>
/// <param name="AlertOnDeath">Optional alert-on-death choice.</param>
/// <param name="AlertOnBagFull">Optional alert-on-bag-full choice.</param>
/// <param name="AutoReturnAfterDeath">Optional auto-return-after-death choice.</param>
public sealed record AutoPlayChoicesPatch(
    bool? AutoReset = null,
    bool? ReturnSummary = null,
    bool? ReturnWhenBagFull = null,
    bool? ReturnWhenOutOfPotions = null,
    bool? SellJunk = null,
    int? StopAfterMinutes = null,
    bool? AlertOnDeath = null,
    bool? AlertOnBagFull = null,
    bool? AutoReturnAfterDeath = null);
