// <copyright file="SpeedHackDetectConfiguration.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.ComponentModel.DataAnnotations;
using HNMO.GameLogic.Properties;

/// <summary>The settings of the checks for players who are faster than they can be.</summary>
public class SpeedHackDetectConfiguration
{
    /// <summary>Gets or sets a value indicating whether the account is banned after too many warnings.</summary>
    [Display(Name = nameof(PlugInResources.SpeedHackDetectConfiguration_AutoBan_Caption), ResourceType = typeof(PlugInResources))]
    public bool AutoBan { get; set; }

    /// <summary>Gets or sets a value indicating whether the player is disconnected after too many warnings.</summary>
    [Display(Name = nameof(PlugInResources.SpeedHackDetectConfiguration_DisconnectOnViolation_Caption), ResourceType = typeof(PlugInResources))]
    public bool DisconnectOnViolation { get; set; }

    /// <summary>Gets or sets a value indicating whether everything is only logged.</summary>
    [Display(Name = nameof(PlugInResources.SpeedHackDetectConfiguration_ObserveOnly_Caption), ResourceType = typeof(PlugInResources))]
    public bool ObserveOnly { get; set; }

    /// <summary>Gets or sets how many warnings come before a punishment.</summary>
    [Display(Name = nameof(PlugInResources.SpeedHackDetectConfiguration_MaxWarnings_Caption), ResourceType = typeof(PlugInResources))]
    public int MaxWarnings { get; set; } = 3;

    /// <summary>Gets or sets for how many seconds after a warning no other one counts.</summary>
    [Display(Name = nameof(PlugInResources.SpeedHackDetectConfiguration_AlertDebounceSeconds_Caption), ResourceType = typeof(PlugInResources))]
    public int AlertDebounceSeconds { get; set; } = 5;

    /// <summary>Gets or sets after how many hours a warning is forgotten.</summary>
    [Display(Name = nameof(PlugInResources.SpeedHackDetectConfiguration_WarningHistoryHours_Caption), ResourceType = typeof(PlugInResources))]
    public int WarningHistoryHours { get; set; } = 1;

    /// <summary>Gets or sets a value indicating whether walking too fast has consequences.</summary>
    [Display(Name = nameof(PlugInResources.SpeedHackDetectConfiguration_EnforceWalkSpeed_Caption), ResourceType = typeof(PlugInResources))]
    public bool EnforceWalkSpeed { get; set; }

    /// <summary>Gets or sets over how many seconds the walked way is measured. Without a positive number it is 15.</summary>
    [Display(Name = nameof(PlugInResources.SpeedHackDetectConfiguration_WalkSpeedWindowSeconds_Caption), ResourceType = typeof(PlugInResources))]
    public int WalkSpeedWindowSeconds { get; set; } = 15;

    /// <summary>Gets or sets how many milliseconds more than the measured time a way may need, at the usual speed.</summary>
    [Display(Name = nameof(PlugInResources.SpeedHackDetectConfiguration_WalkSpeedToleranceMs_Caption), ResourceType = typeof(PlugInResources))]
    public int WalkSpeedToleranceMs { get; set; } = 2000;

    /// <summary>Gets or sets how many tiles the start of a walk may be away from the player.</summary>
    [Display(Name = nameof(PlugInResources.SpeedHackDetectConfiguration_MaxAllowedWalkStartOffset_Caption), ResourceType = typeof(PlugInResources))]
    public int MaxAllowedWalkStartOffset { get; set; } = 5;

    /// <summary>Gets or sets how many tiles a target may be outside of the area of a skill, because it moves meanwhile.</summary>
    [Display(Name = nameof(PlugInResources.SpeedHackDetectConfiguration_SkillHitAreaRangeSlack_Caption), ResourceType = typeof(PlugInResources))]
    public int SkillHitAreaRangeSlack { get; set; } = 2;

    /// <summary>Gets or sets for how many milliseconds the same hits cannot come again. With 0 they can.</summary>
    [Display(Name = nameof(PlugInResources.SpeedHackDetectConfiguration_SkillHitCounterReplayWindowMs_Caption), ResourceType = typeof(PlugInResources))]
    public int SkillHitCounterReplayWindowMs { get; set; } = 1000;

    /// <summary>Gets or sets for how many seconds after a skill its targets can be hit. With 0 there is no limit.</summary>
    [Display(Name = nameof(PlugInResources.SpeedHackDetectConfiguration_SkillHitMaxAreaToHitDelaySeconds_Caption), ResourceType = typeof(PlugInResources))]
    public int SkillHitMaxAreaToHitDelaySeconds { get; set; } = 10;

    /// <summary>Gets or sets from which score on there is a warning.</summary>
    [Display(Name = nameof(PlugInResources.SpeedHackDetectConfiguration_ViolationScoreRejectThreshold_Caption), ResourceType = typeof(PlugInResources))]
    public double ViolationScoreRejectThreshold { get; set; } = 6;

    /// <summary>Gets or sets after how many minutes half of the score is gone.</summary>
    [Display(Name = nameof(PlugInResources.SpeedHackDetectConfiguration_ViolationScoreHalfLifeMinutes_Caption), ResourceType = typeof(PlugInResources))]
    public double ViolationScoreHalfLifeMinutes { get; set; } = 5;

    /// <summary>Gets or sets how many attacks can come at once.</summary>
    [Display(Name = nameof(PlugInResources.SpeedHackDetectConfiguration_MaxAttackTokens_Caption), ResourceType = typeof(PlugInResources))]
    public double MaxAttackTokens { get; set; } = 5;

    /// <summary>Gets or sets the time between two attacks without any speed, in milliseconds.</summary>
    [Display(Name = nameof(PlugInResources.SpeedHackDetectConfiguration_AttackSpeedBaseDelayMs_Caption), ResourceType = typeof(PlugInResources))]
    public double AttackSpeedBaseDelayMs { get; set; } = 450;

    /// <summary>Gets or sets by how many milliseconds each point of attack speed makes it shorter.</summary>
    [Display(Name = nameof(PlugInResources.SpeedHackDetectConfiguration_AttackSpeedScalingFactor_Caption), ResourceType = typeof(PlugInResources))]
    public double AttackSpeedScalingFactor { get; set; } = 1.2;

    /// <summary>Gets or sets the shortest time between two attacks, in milliseconds.</summary>
    [Display(Name = nameof(PlugInResources.SpeedHackDetectConfiguration_AttackSpeedMinIntervalMs_Caption), ResourceType = typeof(PlugInResources))]
    public double AttackSpeedMinIntervalMs { get; set; } = 60;

    /// <summary>Gets or sets the time between two spells without any speed, in milliseconds.</summary>
    [Display(Name = nameof(PlugInResources.SpeedHackDetectConfiguration_MagicSpeedBaseDelayMs_Caption), ResourceType = typeof(PlugInResources))]
    public double MagicSpeedBaseDelayMs { get; set; } = 450;

    /// <summary>Gets or sets by how many milliseconds each point of the speed of magic makes it shorter.</summary>
    [Display(Name = nameof(PlugInResources.SpeedHackDetectConfiguration_MagicSpeedScalingFactor_Caption), ResourceType = typeof(PlugInResources))]
    public double MagicSpeedScalingFactor { get; set; } = 1.2;

    /// <summary>Gets or sets the shortest time between two spells, in milliseconds.</summary>
    [Display(Name = nameof(PlugInResources.SpeedHackDetectConfiguration_MagicSpeedMinIntervalMs_Caption), ResourceType = typeof(PlugInResources))]
    public double MagicSpeedMinIntervalMs { get; set; } = 60;

    /// <summary>Gets or sets how many milliseconds the clock of a client may run ahead between two reports.</summary>
    [Display(Name = nameof(PlugInResources.SpeedHackDetectConfiguration_PingClockToleranceMs_Caption), ResourceType = typeof(PlugInResources))]
    public int PingClockToleranceMs { get; set; } = 3000;

    /// <summary>Gets or sets how much more attack speed than the server a client may report.</summary>
    [Display(Name = nameof(PlugInResources.SpeedHackDetectConfiguration_PingAttackSpeedTolerance_Caption), ResourceType = typeof(PlugInResources))]
    public int PingAttackSpeedTolerance { get; set; } = 20;

    /// <summary>Gets or sets the skills with their own speed.</summary>
    [Display(Name = nameof(PlugInResources.SpeedHackDetectConfiguration_AttackSpeedProfiles_Caption), Description = nameof(PlugInResources.SpeedHackDetectConfiguration_AttackSpeedProfiles_Description), ResourceType = typeof(PlugInResources))]
    public IList<AttackSpeedProfile> AttackSpeedProfiles { get; set; } = [];
}
