// <copyright file="CustomRanksConfiguration.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

/// <summary>Configuration for <see cref="CustomRanksPlugIn"/>.</summary>
public class CustomRanksConfiguration
{
    /// <summary>Gets or sets a value indicating whether custom ranks are enabled.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether the active title is shown by the nameplate.</summary>
    public bool ShowByNameplate { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether the active title is shown in chat.</summary>
    public bool ShowInChat { get; set; } = true;

    /// <summary>Gets or sets the state file key passed to <see cref="IHnmoStateStore"/>.</summary>
    public string? FileName { get; set; } = "custom-ranks-state.json";

    /// <summary>Gets or sets the rank tiers.</summary>
    public IList<CustomRankTierConfiguration> Tiers { get; set; } =
    [
        new() { Id = "novice", Enabled = true, Priority = 10, TitleEn = "[Explorer]", TitleVi = "[Tân Thủ]", ColorHex = "#93c5fd", MinLevel = 150 },
        new() { Id = "veteran", Enabled = true, Priority = 20, TitleEn = "[Veteran]", TitleVi = "[Chiến Binh]", ColorHex = "#86efac", MinLevel = 350, MinResets = 1 },
        new() { Id = "achiever", Enabled = true, Priority = 30, TitleEn = "[Achiever]", TitleVi = "[Kỳ Tích]", ColorHex = "#c4b5fd", MinMissionsClaimed = 10 },
        new() { Id = "vip", Enabled = true, Priority = 40, TitleEn = "[VIP]", TitleVi = "[VIP]", ColorHex = "#fcd34d", MinVipLevel = 1 },
        new() { Id = "legend", Enabled = true, Priority = 50, TitleEn = "[Legend]", TitleVi = "[Huyền Thoại]", ColorHex = "#fb7185", MinResets = 10 },
        new() { Id = "arena-bronze", Enabled = true, Priority = 60, TitleEn = "[Arena Bronze]", TitleVi = "[Đấu trường Đồng]", ColorHex = "#cd7f32", MinArenaRating = 1 },
        new() { Id = "arena-silver", Enabled = true, Priority = 70, TitleEn = "[Arena Silver]", TitleVi = "[Đấu trường Bạc]", ColorHex = "#c0c0c0", MinArenaRating = 1100 },
        new() { Id = "arena-gold", Enabled = true, Priority = 80, TitleEn = "[Arena Gold]", TitleVi = "[Đấu trường Vàng]", ColorHex = "#ffd700", MinArenaRating = 1250 },
        new() { Id = "arena-platinum", Enabled = true, Priority = 90, TitleEn = "[Arena Platinum]", TitleVi = "[Đấu trường Bạch kim]", ColorHex = "#9fe2e8", MinArenaRating = 1400 },
        new() { Id = "arena-diamond", Enabled = true, Priority = 100, TitleEn = "[Arena Diamond]", TitleVi = "[Đấu trường Kim cương]", ColorHex = "#7dd3fc", MinArenaRating = 1600 },
    ];
}
