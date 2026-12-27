// <copyright file="CustomRankTierConfiguration.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

/// <summary>One title tier in <see cref="CustomRanksConfiguration"/>.</summary>
public class CustomRankTierConfiguration
{
    /// <summary>Gets or sets the unique rank identifier.</summary>
    public string Id { get; set; } = string.Empty;

    /// <summary>Gets or sets a value indicating whether this tier is enabled.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>Gets or sets priority used for automatic selection (higher wins).</summary>
    public int Priority { get; set; }

    /// <summary>Gets or sets the English display title.</summary>
    public string TitleEn { get; set; } = string.Empty;

    /// <summary>Gets or sets the Vietnamese display title.</summary>
    public string TitleVi { get; set; } = string.Empty;

    /// <summary>Gets or sets the nameplate color hex string.</summary>
    public string ColorHex { get; set; } = "#ffffff";

    /// <summary>Gets or sets the minimum normal level requirement.</summary>
    public int MinLevel { get; set; }

    /// <summary>Gets or sets the minimum master level requirement.</summary>
    public int MinMasterLevel { get; set; }

    /// <summary>Gets or sets the minimum reset count requirement.</summary>
    public int MinResets { get; set; }

    /// <summary>Gets or sets the minimum VIP level requirement.</summary>
    public int MinVipLevel { get; set; }

    /// <summary>Gets or sets the minimum number of claimed missions.</summary>
    public int MinMissionsClaimed { get; set; }

    /// <summary>Gets or sets the minimum Arena rating requirement.</summary>
    public int MinArenaRating { get; set; }

    /// <summary>Gets or sets an optional achievement key required to unlock this rank.</summary>
    public string RequiredAchievementKey { get; set; } = string.Empty;
}
