// <copyright file="HolidayGiftCatalogEntry.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.HolidayGifts;

/// <summary>Describes one entry in the fixed 18-entry holiday gift catalog.</summary>
/// <param name="Key">The stable catalog key.</param>
/// <param name="NameEn">The English display name.</param>
/// <param name="NameVi">The Vietnamese display name.</param>
/// <param name="Group">The item definition group.</param>
/// <param name="Number">The item definition number.</param>
/// <param name="ItemLevel">The item level whose drop contents must be configured.</param>
/// <param name="Tier">The season eligibility tier.</param>
public sealed record HolidayGiftCatalogEntry(
    string Key,
    string NameEn,
    string NameVi,
    byte Group,
    short Number,
    byte ItemLevel,
    HolidayGiftTier Tier)
{
    /// <summary>Gets a value indicating whether this entry may drop in Classic mode.</summary>
    public bool IsClassicEligible => this.Tier == HolidayGiftTier.Classic;
}
