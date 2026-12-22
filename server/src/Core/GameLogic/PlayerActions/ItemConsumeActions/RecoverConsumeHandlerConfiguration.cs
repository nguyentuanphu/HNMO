// <copyright file="RecoverConsumeHandlerConfiguration.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.ItemConsumeActions;

/// <summary>The settings of a potion which recovers health, mana or shield.</summary>
public class RecoverConsumeHandlerConfiguration
{
    /// <summary>Gets or sets the recovered part of the maximum value, in percent.</summary>
    public double TotalRecoverPercentage { get; set; }

    /// <summary>Gets or sets the additional percentage for each level of the potion.</summary>
    public double RecoverPercentageIncreaseByPotionLevel { get; set; }

    /// <summary>Gets or sets the part of the delays which each level of the potion takes away. At 1 in total, there are no delays.</summary>
    public double RecoverDelayReductionByPotionLevel { get; set; }

    /// <summary>Gets or sets an additional amount. The level of the character is subtracted from it, but it doesn't fall below 0.</summary>
    public int AdditionalRecoverMinusCharacterLevel { get; set; }

    /// <summary>Gets or sets how long the player has to wait for the next potion.</summary>
    public TimeSpan CooldownTime { get; set; }

    /// <summary>Gets or sets the steps. Without steps, the whole amount is recovered at once.</summary>
    public ICollection<RecoverStep> RecoverSteps { get; set; } = new List<RecoverStep>();
}
