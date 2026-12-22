// <copyright file="RegenerationRule.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>
/// The rule by which one value regenerates over time. It applies to dead players as well, and in every realm.
/// </summary>
/// <param name="Interval">The time in which an active player recovers the full amount.</param>
/// <param name="RestingInterval">The time in which a resting player recovers the full amount.</param>
public sealed record RegenerationRule(TimeSpan Interval, TimeSpan RestingInterval)
{
    /// <summary>The seconds without a disturbance after which the shield recovers.</summary>
    public const float DefaultMinimumHiatus = 10;

    /// <summary>Gets the rule for mana.</summary>
    public static RegenerationRule Mana { get; } = new(TimeSpan.FromSeconds(3), TimeSpan.FromSeconds(5)) { RestingAddsActiveShare = true };

    /// <summary>Gets the rule for health.</summary>
    public static RegenerationRule Health { get; } = new(TimeSpan.FromSeconds(7), TimeSpan.FromSeconds(5));

    /// <summary>Gets the rule for ability.</summary>
    public static RegenerationRule Ability { get; } = new(TimeSpan.FromSeconds(3), TimeSpan.FromSeconds(3));

    /// <summary>Gets the rule for the shield.</summary>
    public static RegenerationRule Shield { get; } = new(TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1)) { MinimumHiatus = DefaultMinimumHiatus };

    /// <summary>Gets the rules in the order in which they are applied.</summary>
    public static IReadOnlyList<RegenerationRule> All { get; } = [Mana, Health, Ability, Shield];

    /// <summary>Gets a value indicating whether resting adds to the active recovery instead of replacing it.</summary>
    public bool RestingAddsActiveShare { get; init; }

    /// <summary>
    /// Gets the seconds without a disturbance which this value needs before it recovers. A value which has them also
    /// needs an active shield recovery. <c>null</c> when it always recovers.
    /// </summary>
    public float? MinimumHiatus { get; init; }

    /// <summary>Gets the part of the full amount which is recovered.</summary>
    /// <param name="elapsed">The time since the last regeneration.</param>
    /// <param name="isResting">Whether the player rests.</param>
    /// <returns>The factor; above 1 when more than the interval went by.</returns>
    public float GetFactor(TimeSpan elapsed, bool isResting)
    {
        if (!isResting)
        {
            return (float)(elapsed / this.Interval);
        }

        var factor = (float)(elapsed / this.RestingInterval);
        return this.RestingAddsActiveShare ? factor + (float)(elapsed / this.Interval) : factor;
    }

    /// <summary>Gets the current value after some time. A rule whose conditions are met never returns more than the maximum.</summary>
    /// <param name="state">The state before.</param>
    /// <param name="conditions">The conditions of the player.</param>
    /// <param name="elapsed">The time since the last regeneration, from a clock which can't be set back.</param>
    /// <returns>The new current value.</returns>
    public float Regenerate(ResourceState state, RegenerationConditions conditions, TimeSpan elapsed)
    {
        if (this.MinimumHiatus is { } minimum && (conditions.ShieldRecoveryActive < 1 || conditions.ShieldRecoveryHiatus < minimum))
        {
            return state.Current;
        }

        var amount = ((state.Maximum * state.Multiplier) + state.Absolute) * this.GetFactor(elapsed, conditions.Resting > 0);
        return state.ChangeTo(Math.Min(state.Current + amount, state.Maximum));
    }
}
