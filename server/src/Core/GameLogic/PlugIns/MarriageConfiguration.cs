// <copyright file="MarriageConfiguration.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

/// <summary>Configuration for <see cref="MarriagePlugIn"/>.</summary>
public class MarriageConfiguration
{
    /// <summary>Gets or sets the state file key passed to <see cref="IHnmoStateStore"/>.</summary>
    public string? FileName { get; set; } = "hnmo-state.json";

    /// <summary>Gets or sets the minimum level required for both characters to marry.</summary>
    public int MinimumLevel { get; set; } = 100;

    /// <summary>Gets or sets a value indicating whether ceremonies require both players near the ceremony spot.</summary>
    public bool RequireCeremonyLocation { get; set; } = true;

    /// <summary>Gets or sets the ceremony map number (Devias = 2).</summary>
    public int CeremonyMapNumber { get; set; } = 2;

    /// <summary>Gets or sets the ceremony X coordinate.</summary>
    public int CeremonyX { get; set; } = 210;

    /// <summary>Gets or sets the ceremony Y coordinate.</summary>
    public int CeremonyY { get; set; } = 23;

    /// <summary>Gets or sets the maximum tile distance from ceremony coordinates.</summary>
    public int CeremonyRadius { get; set; } = 18;

    /// <summary>Gets or sets the Zen cost paid by the proposer upon marriage acceptance.</summary>
    public int CeremonyZenCost { get; set; } = 1_000_000;

    /// <summary>Gets or sets a value indicating whether married players can customize their partner title.</summary>
    public bool AllowCustomTitle { get; set; } = true;

    /// <summary>Gets or sets the English default title template containing <c>{spouse}</c>.</summary>
    public string DefaultTitleEn { get; set; } = "Heart of {spouse}";

    /// <summary>Gets or sets the Vietnamese default title template containing <c>{spouse}</c>.</summary>
    public string DefaultTitleVi { get; set; } = "Phu thê cùng {spouse}";

    /// <summary>Gets or sets the experience percentage bonus when both spouses are active.</summary>
    public int CoupleExpBonusPercent { get; set; } = 10;

    /// <summary>Gets or sets the flat defense bonus when both spouses are active.</summary>
    public int CoupleDefenseBonus { get; set; } = 15;

    /// <summary>Gets or sets the Zen fee charged when initiating divorce.</summary>
    public int DivorceZenFee { get; set; } = 2_000_000;

    /// <summary>Gets or sets the cooldown in hours after divorce before remarrying.</summary>
    public int RemarryCooldownHours { get; set; } = 24;

    /// <summary>Gets or sets a value indicating whether spouses may teleport to each other.</summary>
    public bool AllowSpouseWarp { get; set; } = true;
}
