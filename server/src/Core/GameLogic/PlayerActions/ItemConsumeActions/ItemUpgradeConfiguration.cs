// <copyright file="ItemUpgradeConfiguration.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.ItemConsumeActions;

using System.ComponentModel.DataAnnotations;
using HNMO.DataModel.Configuration.Items;
using HNMO.GameLogic.Properties;

/// <summary>The settings of something which adds an option to an item or raises it.</summary>
public class ItemUpgradeConfiguration
{
    /// <summary>Initializes a new instance of the <see cref="ItemUpgradeConfiguration"/> class.</summary>
    public ItemUpgradeConfiguration()
    {
    }

    /// <summary>Initializes a new instance of the <see cref="ItemUpgradeConfiguration"/> class.</summary>
    /// <param name="optionType">The type of the option.</param>
    /// <param name="addsOption">Whether an item without the option can get it.</param>
    /// <param name="increasesOption">Whether the option can be raised.</param>
    /// <param name="successChance">The chance, from 0 to 1.</param>
    /// <param name="failResult">What a failure does to the option.</param>
    public ItemUpgradeConfiguration(ItemOptionType optionType, bool addsOption, bool increasesOption, double successChance, ItemUpgradeConsumeHandlerPlugIn.ItemFailResult failResult)
    {
        this.OptionType = optionType;
        this.AddsOption = addsOption;
        this.IncreasesOption = increasesOption;
        this.SuccessChance = successChance;
        this.FailResult = failResult;
    }

    /// <summary>Gets or sets the type of the option.</summary>
    [Display(Name = nameof(PlugInResources.ItemUpgradeConfiguration_OptionType_Name), Description = nameof(PlugInResources.ItemUpgradeConfiguration_OptionType_Description), ResourceType = typeof(PlugInResources))]
    public ItemOptionType? OptionType { get; set; }

    /// <summary>Gets or sets a value indicating whether an item without the option can get it.</summary>
    [Display(Name = nameof(PlugInResources.ItemUpgradeConfiguration_AddsOption_Name), Description = nameof(PlugInResources.ItemUpgradeConfiguration_AddsOption_Description), ResourceType = typeof(PlugInResources))]
    public bool AddsOption { get; set; }

    /// <summary>Gets or sets a value indicating whether the option can be raised.</summary>
    [Display(Name = nameof(PlugInResources.ItemUpgradeConfiguration_IncreasesOption_Name), Description = nameof(PlugInResources.ItemUpgradeConfiguration_IncreasesOption_Description), ResourceType = typeof(PlugInResources))]
    public bool IncreasesOption { get; set; }

    /// <summary>Gets or sets the chance, from 0 to 1.</summary>
    [Display(Name = nameof(PlugInResources.ItemUpgradeConfiguration_SuccessChance_Name), Description = nameof(PlugInResources.ItemUpgradeConfiguration_SuccessChance_Description), ResourceType = typeof(PlugInResources))]
    public double SuccessChance { get; set; }

    /// <summary>Gets or sets what a failure does to the option.</summary>
    [Display(Name = nameof(PlugInResources.ItemUpgradeConfiguration_FailResult_Name), Description = nameof(PlugInResources.ItemUpgradeConfiguration_FailResult_Description), ResourceType = typeof(PlugInResources))]
    public ItemUpgradeConsumeHandlerPlugIn.ItemFailResult FailResult { get; set; }

    /// <summary>Gets or sets the type of another option which raises the chance, if any.</summary>
    [Display(Name = nameof(PlugInResources.ItemUpgradeConfiguration_BoostOptionType_Name), Description = nameof(PlugInResources.ItemUpgradeConfiguration_BoostOptionType_Description), ResourceType = typeof(PlugInResources))]
    public ItemOptionType? BoostOptionType { get; set; }

    /// <summary>Gets or sets what this other option adds to the chance, from 0 to 1.</summary>
    [Display(Name = nameof(PlugInResources.ItemUpgradeConfiguration_SuccessChanceBoost_Name), Description = nameof(PlugInResources.ItemUpgradeConfiguration_SuccessChanceBoost_Description), ResourceType = typeof(PlugInResources))]
    public double SuccessChanceBoost { get; set; }

    /// <summary>Copies the settings.</summary>
    /// <returns>The copy.</returns>
    public ItemUpgradeConfiguration Clone() => (ItemUpgradeConfiguration)this.MemberwiseClone();
}
