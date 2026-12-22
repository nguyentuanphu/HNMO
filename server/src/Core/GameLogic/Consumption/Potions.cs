// <copyright file="Potions.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Consumption;

using HNMO.GameLogic.PlayerActions.ItemConsumeActions;

/// <summary>The settings of the potions and what they recover.</summary>
public static class Potions
{
    private const double DelayReductionPerLevel = 1 / 16.0;

    private static readonly TimeSpan Cooldown = TimeSpan.FromMilliseconds(500);

    /// <summary>Creates the settings of a potion for health or mana.</summary>
    /// <param name="size">The size.</param>
    /// <returns>The settings.</returns>
    public static RecoverConsumeHandlerConfiguration CreateHealthOrMana(PotionSize size) => CreateWithSteps(10 * (int)size, 50 * ((int)size + 1));

    /// <summary>Creates the settings of a potion for the shield.</summary>
    /// <param name="percentage">The recovered part of the shield, in percent: 20, 40 or 100.</param>
    /// <returns>The settings.</returns>
    public static RecoverConsumeHandlerConfiguration CreateShield(double percentage) => CreateWithSteps(percentage, 0);

    /// <summary>Creates the settings of an elite potion, which recovers everything at once.</summary>
    /// <param name="percentage">The recovered part of the maximum, in percent.</param>
    /// <returns>The settings.</returns>
    public static RecoverConsumeHandlerConfiguration CreateElite(double percentage) => new() { TotalRecoverPercentage = percentage, CooldownTime = Cooldown };

    /// <summary>Gets what a potion recovers, step by step. The caller stops when the character dies.</summary>
    /// <param name="settings">The settings of the potion.</param>
    /// <param name="maximum">The maximum of the recovered value, for example the maximum health.</param>
    /// <param name="potionLevel">The level of the potion.</param>
    /// <param name="characterLevel">The level of the character.</param>
    /// <returns>The waiting time before each step and its amount.</returns>
    public static IReadOnlyList<(TimeSpan Delay, double Amount)> GetSteps(RecoverConsumeHandlerConfiguration settings, double maximum, int potionLevel, int characterLevel)
    {
        var percentage = settings.TotalRecoverPercentage + (settings.RecoverPercentageIncreaseByPotionLevel * potionLevel);
        var total = (maximum * percentage / 100.0) + Math.Max(0, settings.AdditionalRecoverMinusCharacterLevel - characterLevel);
        var remainingDelay = 1 - (settings.RecoverDelayReductionByPotionLevel * potionLevel);
        if (settings.RecoverSteps.Count == 0 || remainingDelay <= 0)
        {
            return [(TimeSpan.Zero, total)];
        }

        return [.. settings.RecoverSteps.Select(step => (step.Delay * remainingDelay, total * step.RecoverPercentage / 100.0))];
    }

    private static RecoverConsumeHandlerConfiguration CreateWithSteps(double percentage, int additionalAmount) => new()
    {
        TotalRecoverPercentage = percentage,
        RecoverPercentageIncreaseByPotionLevel = 1,
        RecoverDelayReductionByPotionLevel = DelayReductionPerLevel,
        AdditionalRecoverMinusCharacterLevel = additionalAmount,
        CooldownTime = Cooldown,
        RecoverSteps =
        [
            new() { Delay = TimeSpan.FromMilliseconds(200), RecoverPercentage = 20 },
            new() { Delay = TimeSpan.FromMilliseconds(600), RecoverPercentage = 60 },
            new() { Delay = TimeSpan.FromMilliseconds(200), RecoverPercentage = 20 },
        ],
    };
}
