// <copyright file="AttackTokens.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.SpeedChecks;

using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Skills;

/// <summary>How many attacks a player can do now. Each one takes a token, and with the time they come back.</summary>
public sealed class AttackTokens
{
    private (DateTime Time, double Tokens)? _last;

    /// <summary>Gets the shortest time between two attacks.</summary>
    /// <param name="baseDelay">The time without any speed, in milliseconds.</param>
    /// <param name="speed">The speed.</param>
    /// <param name="factor">By how much each point of speed makes it shorter.</param>
    /// <param name="minimum">The shortest time.</param>
    /// <returns>The time in milliseconds.</returns>
    public static double GetInterval(double baseDelay, double speed, double factor, double minimum)
        => Math.Max(1, Math.Max(minimum, baseDelay - (speed * factor)));

    /// <summary>Gets the shortest time between two uses of a skill by a player.</summary>
    /// <param name="settings">The settings.</param>
    /// <param name="player">The player.</param>
    /// <param name="skill">The skill; <c>null</c> for an attack without one.</param>
    /// <returns>The time in milliseconds.</returns>
    public static double GetInterval(SpeedHackDetectConfiguration settings, Player player, Skill? skill)
    {
        if (skill is not null
            && (Find(skill.Number) ?? Find(SkillUse.GetBaseSkill(skill).Number)) is { } profile)
        {
            return GetInterval(profile.BaseDelayMs, GetSpeed(profile.SpeedSource), profile.ScalingFactor, profile.MinimumIntervalMs);
        }

        return skill?.DamageType is DamageType.Wizardry or DamageType.Curse
            ? GetInterval(settings.MagicSpeedBaseDelayMs, GetSpeed(AttackSpeedSource.MagicSpeed), settings.MagicSpeedScalingFactor, settings.MagicSpeedMinIntervalMs)
            : GetInterval(settings.AttackSpeedBaseDelayMs, GetSpeed(AttackSpeedSource.AttackSpeed), settings.AttackSpeedScalingFactor, settings.AttackSpeedMinIntervalMs);

        AttackSpeedProfile? Find(short number) => settings.AttackSpeedProfiles.FirstOrDefault(x => x.SkillId == number);

        float GetSpeed(AttackSpeedSource source) => player.Attributes?[source == AttackSpeedSource.MagicSpeed ? Stats.MagicSpeed : Stats.AttackSpeed] ?? 0;
    }

    /// <summary>Takes a token.</summary>
    /// <param name="now">The present time.</param>
    /// <param name="interval">After how many milliseconds a token comes back.</param>
    /// <param name="maximum">The most tokens.</param>
    /// <returns><c>false</c> if there is none.</returns>
    public bool TryTake(DateTime now, double interval, double maximum)
    {
        var tokens = this._last is { } last ? Math.Min(maximum, last.Tokens + ((now - last.Time).TotalMilliseconds / interval)) : maximum;
        var isFirst = this._last is null;
        var isAllowed = isFirst || tokens >= 1;
        this._last = (now, isAllowed ? tokens - 1 : tokens);
        return isAllowed;
    }
}
