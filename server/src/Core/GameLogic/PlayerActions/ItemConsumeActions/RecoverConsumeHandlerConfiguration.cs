// <copyright file="RecoverConsumeHandlerConfiguration.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.ItemConsumeActions;

using System.ComponentModel.DataAnnotations;
using HNMO.GameLogic.Properties;

/// <summary>The settings of a potion which recovers health, mana or shield.</summary>
public class RecoverConsumeHandlerConfiguration
{
    /// <summary>Gets or sets the recovered part of the maximum value, in percent.</summary>
    [Display(Name = nameof(PlugInResources.RecoverConsumeHandlerConfiguration_TotalRecoverPercentage_Name), ResourceType = typeof(PlugInResources))]
    public double TotalRecoverPercentage { get; set; }

    /// <summary>Gets or sets the additional percentage for each level of the potion.</summary>
    [Display(Name = nameof(PlugInResources.RecoverConsumeHandlerConfiguration_RecoverPercentageIncreaseByPotionLevel_Name), ResourceType = typeof(PlugInResources))]
    public double RecoverPercentageIncreaseByPotionLevel { get; set; }

    /// <summary>Gets or sets the part of the delays which each level of the potion takes away. At 1 in total, there are no delays.</summary>
    [Display(Name = nameof(PlugInResources.RecoverConsumeHandlerConfiguration_RecoverDelayReductionByPotionLevel_Name), Description = nameof(PlugInResources.RecoverConsumeHandlerConfiguration_RecoverDelayReductionByPotionLevel_Description), ResourceType = typeof(PlugInResources))]
    public double RecoverDelayReductionByPotionLevel { get; set; }

    /// <summary>Gets or sets an additional amount. The level of the character is subtracted from it, but it doesn't fall below 0.</summary>
    [Display(Name = nameof(PlugInResources.RecoverConsumeHandlerConfiguration_AdditionalRecoverMinusCharacterLevel_Name), Description = nameof(PlugInResources.RecoverConsumeHandlerConfiguration_AdditionalRecoverMinusCharacterLevel_Description), ResourceType = typeof(PlugInResources))]
    public int AdditionalRecoverMinusCharacterLevel { get; set; }

    /// <summary>Gets or sets how long the player has to wait for the next potion.</summary>
    [Display(Name = nameof(PlugInResources.RecoverConsumeHandlerConfiguration_CooldownTime_Name), Description = nameof(PlugInResources.RecoverConsumeHandlerConfiguration_CooldownTime_Description), ResourceType = typeof(PlugInResources))]
    public TimeSpan CooldownTime { get; set; }

    /// <summary>Gets or sets the steps. Without steps, the whole amount is recovered at once.</summary>
    [Display(Name = nameof(PlugInResources.RecoverConsumeHandlerConfiguration_RecoverSteps_Name), Description = nameof(PlugInResources.RecoverConsumeHandlerConfiguration_RecoverSteps_Description), ResourceType = typeof(PlugInResources))]
    public ICollection<RecoverStep> RecoverSteps { get; set; } = new List<RecoverStep>();
}
