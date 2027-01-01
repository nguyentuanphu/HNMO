// <copyright file="HolidayGiftTier.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.HolidayGifts;

/// <summary>Categorizes a fixed holiday gift catalog entry by season eligibility.</summary>
public enum HolidayGiftTier
{
    /// <summary>Eligible in Classic (0.97d) and later seasons.</summary>
    Classic = 0,

    /// <summary>Eligible in Season 6 / Arena and later seasons, excluded in Classic mode.</summary>
    General = 1,

    /// <summary>Season 9 holiday gift entry, excluded in Classic mode.</summary>
    SeasonNine = 2,
}
