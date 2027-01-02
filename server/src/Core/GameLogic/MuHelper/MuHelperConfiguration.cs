// <copyright file="MuHelperConfiguration.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.MuHelper;

using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using System.Text.Json.Serialization;
using HNMO.GameLogic.Properties;

/// <summary>The settings for the helper of the client.</summary>
public class MuHelperConfiguration
{
    /// <summary>Gets or sets the price for each level of the character, for one stage after the other. The last one stays.</summary>
    [Display(Name = nameof(PlugInResources.MuHelperConfiguration_CostPerStage_Name), Description = nameof(PlugInResources.MuHelperConfiguration_CostPerStage_Description), ResourceType = typeof(PlugInResources))]
    public IList<int> CostPerStage { get; set; } = [];

    /// <summary>Gets or sets the time after which it costs again.</summary>
    [Display(Name = nameof(PlugInResources.MuHelperConfiguration_PayInterval_Name), ResourceType = typeof(PlugInResources))]
    public TimeSpan PayInterval { get; set; }

    /// <summary>Gets or sets the length of a stage.</summary>
    [Display(Name = nameof(PlugInResources.MuHelperConfiguration_StageInterval_Name), Description = nameof(PlugInResources.MuHelperConfiguration_StageInterval_Description), ResourceType = typeof(PlugInResources))]
    public TimeSpan StageInterval { get; set; }

    /// <summary>Gets or sets a value indicating whether players can use it.</summary>
    [Display(Name = nameof(PlugInResources.MuHelperConfiguration_Enabled_Name), Description = nameof(PlugInResources.MuHelperConfiguration_Enabled_Description), ResourceType = typeof(PlugInResources))]
    public bool Enabled { get; set; }

    /// <summary>Gets or sets the lowest level.</summary>
    [Display(Name = nameof(PlugInResources.MuHelperConfiguration_MinLevel_Name), ResourceType = typeof(PlugInResources))]
    public int MinLevel { get; set; }

    /// <summary>Gets or sets the lowest level for a VIP. It only counts if it's below the usual one.</summary>
    [Display(Name = nameof(PlugInResources.MuHelperConfiguration_VipMinLevel_Name), ResourceType = typeof(PlugInResources))]
    public int VipMinLevel { get; set; }

    /// <summary>Gets or sets the highest level. Master levels don't count.</summary>
    [Display(Name = nameof(PlugInResources.MuHelperConfiguration_MaxLevel_Name), ResourceType = typeof(PlugInResources))]
    public int MaxLevel { get; set; }

    /// <summary>Gets or sets the minimum VIP level ID required for <see cref="AutoPlayFeatureMode.HigherVip"/> features.</summary>
    public int HigherVipMinLevel { get; set; } = 2;

    /// <summary>Gets or sets the daily Auto Play time limit in minutes (0 = unlimited; never applies to bots).</summary>
    public int DailyLimitMinutes { get; set; }

    /// <summary>Gets or sets the host time zone ID used for daily Auto Play resets (empty uses local time).</summary>
    public string TimeZoneId { get; set; } = string.Empty;

    /// <summary>Gets or sets a value indicating whether players may turn on Auto Play's automatic reset option.</summary>
    public bool AllowAutoReset { get; set; }

    /// <summary>Gets or sets a value indicating whether players may turn on Auto Play's return-summary option.</summary>
    public bool AllowReturnSummary { get; set; }

    /// <summary>Gets or sets the 27 per-feature access modes for Auto-Play.</summary>
    public AutoPlayFeatureModes FeatureModes { get; set; } = new();

    /// <summary>Gets or sets the default Auto-Play settings for newly initialized characters.</summary>
    public MuHelperDefaultSettings DefaultCharacterSettings { get; set; } = new();

    /// <summary>Gets or sets unknown or future JSON fields preserved across round-trips.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? ExtensionData { get; set; }

    /// <summary>Gets the lowest level for a player.</summary>
    /// <param name="isVip">Whether the player is a VIP.</param>
    /// <returns>The level.</returns>
    public int GetMinimumLevel(bool isVip) => isVip ? Math.Min(this.VipMinLevel, this.MinLevel) : this.MinLevel;
}
