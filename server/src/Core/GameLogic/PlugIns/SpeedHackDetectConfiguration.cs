// <copyright file="SpeedHackDetectConfiguration.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

/// <summary>The settings of the checks for players who are faster than they can be.</summary>
public class SpeedHackDetectConfiguration
{
    /// <summary>Gets or sets a value indicating whether the account is banned after too many warnings.</summary>
    public bool AutoBan { get; set; }

    /// <summary>Gets or sets a value indicating whether the player is disconnected after too many warnings.</summary>
    public bool DisconnectOnViolation { get; set; }

    /// <summary>Gets or sets a value indicating whether everything is only logged.</summary>
    public bool ObserveOnly { get; set; }

    /// <summary>Gets or sets how many warnings come before a punishment.</summary>
    public int MaxWarnings { get; set; } = 3;

    /// <summary>Gets or sets for how many seconds after a warning no other one counts.</summary>
    public int AlertDebounceSeconds { get; set; } = 5;

    /// <summary>Gets or sets after how many hours a warning is forgotten.</summary>
    public int WarningHistoryHours { get; set; } = 1;

    /// <summary>Gets or sets a value indicating whether walking too fast has consequences.</summary>
    public bool EnforceWalkSpeed { get; set; }

    /// <summary>Gets or sets over how many seconds the walked way is measured. Without a positive number it is 15.</summary>
    public int WalkSpeedWindowSeconds { get; set; } = 15;

    /// <summary>Gets or sets how many milliseconds more than the measured time a way may need, at the usual speed.</summary>
    public int WalkSpeedToleranceMs { get; set; } = 2000;

    /// <summary>Gets or sets how many tiles the start of a walk may be away from the player.</summary>
    public int MaxAllowedWalkStartOffset { get; set; } = 5;

    /// <summary>Gets or sets how many tiles a target may be outside of the area of a skill, because it moves meanwhile.</summary>
    public int SkillHitAreaRangeSlack { get; set; } = 2;

    /// <summary>Gets or sets for how many milliseconds the same hits cannot come again. With 0 they can.</summary>
    public int SkillHitCounterReplayWindowMs { get; set; } = 1000;

    /// <summary>Gets or sets for how many seconds after a skill its targets can be hit. With 0 there is no limit.</summary>
    public int SkillHitMaxAreaToHitDelaySeconds { get; set; } = 10;

    /// <summary>Gets or sets from which score on there is a warning.</summary>
    public double ViolationScoreRejectThreshold { get; set; } = 6;

    /// <summary>Gets or sets after how many minutes half of the score is gone.</summary>
    public double ViolationScoreHalfLifeMinutes { get; set; } = 5;

    /// <summary>Gets or sets how many attacks can come at once.</summary>
    public double MaxAttackTokens { get; set; } = 5;

    /// <summary>Gets or sets the time between two attacks without any speed, in milliseconds.</summary>
    public double AttackSpeedBaseDelayMs { get; set; } = 450;

    /// <summary>Gets or sets by how many milliseconds each point of attack speed makes it shorter.</summary>
    public double AttackSpeedScalingFactor { get; set; } = 1.2;

    /// <summary>Gets or sets the shortest time between two attacks, in milliseconds.</summary>
    public double AttackSpeedMinIntervalMs { get; set; } = 60;

    /// <summary>Gets or sets the time between two spells without any speed, in milliseconds.</summary>
    public double MagicSpeedBaseDelayMs { get; set; } = 450;

    /// <summary>Gets or sets by how many milliseconds each point of the speed of magic makes it shorter.</summary>
    public double MagicSpeedScalingFactor { get; set; } = 1.2;

    /// <summary>Gets or sets the shortest time between two spells, in milliseconds.</summary>
    public double MagicSpeedMinIntervalMs { get; set; } = 60;

    /// <summary>Gets or sets how many milliseconds the clock of a client may run ahead between two reports.</summary>
    public int PingClockToleranceMs { get; set; } = 3000;

    /// <summary>Gets or sets how much more attack speed than the server a client may report.</summary>
    public int PingAttackSpeedTolerance { get; set; } = 20;

    /// <summary>Gets or sets the skills with their own speed.</summary>
    public IList<AttackSpeedProfile> AttackSpeedProfiles { get; set; } = [];
}
