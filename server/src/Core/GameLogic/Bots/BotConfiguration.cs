// <copyright file="BotConfiguration.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Bots;

using System.ComponentModel.DataAnnotations;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Properties;

/// <summary>The settings of the bots.</summary>
public class BotConfiguration
{
    /// <summary>The most characters which a bot account can have.</summary>
    public const int MaxCharactersPerAccountLimit = 5;

    /// <summary>Gets or sets a value indicating whether there are bots.</summary>
    [Display(Name = nameof(PlugInResources.BotConfiguration_Enabled_Name), Description = nameof(PlugInResources.BotConfiguration_Enabled_Description), ResourceType = typeof(PlugInResources))]
    public bool Enabled { get; set; }

    /// <summary>Gets or sets a value indicating whether all bots are made anew at the next start. It's only done once.</summary>
    [Display(Name = nameof(PlugInResources.BotConfiguration_ResetBots_Name), Description = nameof(PlugInResources.BotConfiguration_ResetBots_Description), ResourceType = typeof(PlugInResources))]
    public bool ResetBots { get; set; }

    /// <summary>Gets or sets a value indicating whether all bots are deleted. It's only done once, and switches the bots off.</summary>
    [Display(Name = nameof(PlugInResources.BotConfiguration_PurgeBots_Name), Description = nameof(PlugInResources.BotConfiguration_PurgeBots_Description), ResourceType = typeof(PlugInResources))]
    public bool PurgeBots { get; set; }

    /// <summary>Gets or sets a value indicating whether new bots begin at level 1, without better items.</summary>
    [Display(Name = nameof(PlugInResources.BotConfiguration_StartAsFreshCharacters_Name), Description = nameof(PlugInResources.BotConfiguration_StartAsFreshCharacters_Description), ResourceType = typeof(PlugInResources))]
    public bool StartAsFreshCharacters { get; set; }

    /// <summary>Gets or sets a value indicating whether the number of bots depends on the time of the day (off by default).</summary>
    [Display(Name = nameof(PlugInResources.BotConfiguration_PresenceRotation_Name), Description = nameof(PlugInResources.BotConfiguration_PresenceRotation_Description), ResourceType = typeof(PlugInResources))]
    public bool PresenceRotation { get; set; }

    /// <summary>Gets or sets the part of the bots, in percent, which is always there.</summary>
    [Display(Name = nameof(PlugInResources.BotConfiguration_MinOnlineSharePercent_Name), Description = nameof(PlugInResources.BotConfiguration_MinOnlineSharePercent_Description), ResourceType = typeof(PlugInResources))]
    public int MinOnlineSharePercent { get; set; } = 60;

    /// <summary>Gets or sets the number of accounts.</summary>
    [Display(Name = nameof(PlugInResources.BotConfiguration_NumberOfAccounts_Name), Description = nameof(PlugInResources.BotConfiguration_NumberOfAccounts_Description), ResourceType = typeof(PlugInResources))]
    public int NumberOfAccounts { get; set; } = 10;

    /// <summary>Gets or sets the number of characters of each account.</summary>
    [Display(Name = nameof(PlugInResources.BotConfiguration_MaxCharactersPerAccount_Name), Description = nameof(PlugInResources.BotConfiguration_MaxCharactersPerAccount_Description), ResourceType = typeof(PlugInResources))]
    public int MaxCharactersPerAccount { get; set; } = MaxCharactersPerAccountLimit;

    /// <summary>Gets or sets how much of a server, in percent, the bots can fill.</summary>
    [Display(Name = nameof(PlugInResources.BotConfiguration_BotCapacityPercent_Name), Description = nameof(PlugInResources.BotConfiguration_BotCapacityPercent_Description), ResourceType = typeof(PlugInResources))]
    public int BotCapacityPercent { get; set; } = 60;

    /// <summary>Gets or sets a value indicating whether bots pay for their resets.</summary>
    [Display(Name = nameof(PlugInResources.BotConfiguration_BotsPayResetCosts_Name), Description = nameof(PlugInResources.BotConfiguration_BotsPayResetCosts_Description), ResourceType = typeof(PlugInResources))]
    public bool BotsPayResetCosts { get; set; }

    /// <summary>Gets or sets how many jewels of each kind a bot keeps.</summary>
    [Display(Name = nameof(PlugInResources.BotConfiguration_JewelStockPerKind_Name), Description = nameof(PlugInResources.BotConfiguration_JewelStockPerKind_Description), ResourceType = typeof(PlugInResources))]
    public int JewelStockPerKind { get; set; } = 10;

    /// <summary>Gets or sets how many potions of each kind a bot keeps.</summary>
    [Display(Name = nameof(PlugInResources.BotConfiguration_PotionStockCharges_Name), Description = nameof(PlugInResources.BotConfiguration_PotionStockCharges_Description), ResourceType = typeof(PlugInResources))]
    public int PotionStockCharges { get; set; } = 60;

    /// <summary>Gets or sets the maps which bots don't enter.</summary>
    [Display(Name = nameof(PlugInResources.BotConfiguration_MapsForbiddenForBots_Name), Description = nameof(PlugInResources.BotConfiguration_MapsForbiddenForBots_Description), ResourceType = typeof(PlugInResources))]
    public ICollection<GameMapDefinition> MapsForbiddenForBots { get; set; } = [];

    /// <summary>Gets or sets the login names, separated by commas, of more accounts whose characters are played like bots.</summary>
    [Display(Name = nameof(PlugInResources.BotConfiguration_ProofOfConceptAccounts_Name), Description = nameof(PlugInResources.BotConfiguration_ProofOfConceptAccounts_Description), ResourceType = typeof(PlugInResources))]
    public string ProofOfConceptAccounts { get; set; } = string.Empty;

    /// <summary>Gets or sets a value indicating whether bots leave bosses, golden monsters and the places of players to these.</summary>
    [Display(Name = nameof(PlugInResources.BotConfiguration_ForbidBossAndGoldenTargets_Name), Description = nameof(PlugInResources.BotConfiguration_ForbidBossAndGoldenTargets_Description), ResourceType = typeof(PlugInResources))]
    public bool ForbidBossAndGoldenTargets { get; set; } = true;

    /// <summary>Gets or sets the highest level of the items which bots wear.</summary>
    [Display(Name = nameof(PlugInResources.BotConfiguration_MaxWearItemLevel_Name), Description = nameof(PlugInResources.BotConfiguration_MaxWearItemLevel_Description), ResourceType = typeof(PlugInResources))]
    public int MaxWearItemLevel { get; set; } = 9;

    /// <summary>Gets or sets a value indicating whether bots wear excellent items.</summary>
    [Display(Name = nameof(PlugInResources.BotConfiguration_AllowExcellentGear_Name), Description = nameof(PlugInResources.BotConfiguration_AllowExcellentGear_Description), ResourceType = typeof(PlugInResources))]
    public bool AllowExcellentGear { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether bots wear ancient items.</summary>
    [Display(Name = nameof(PlugInResources.BotConfiguration_AllowAncientGear_Name), Description = nameof(PlugInResources.BotConfiguration_AllowAncientGear_Description), ResourceType = typeof(PlugInResources))]
    public bool AllowAncientGear { get; set; }

    /// <summary>Gets or sets a value indicating whether bots get wings at certain levels.</summary>
    [Display(Name = nameof(PlugInResources.BotConfiguration_AutoEquipMilestoneWings_Name), Description = nameof(PlugInResources.BotConfiguration_AutoEquipMilestoneWings_Description), ResourceType = typeof(PlugInResources))]
    public bool AutoEquipMilestoneWings { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether bots count in the number of players which the server list and the host see.</summary>
    [Display(Name = nameof(PlugInResources.BotConfiguration_IncludeBotsInLoadIndicators_Name), Description = nameof(PlugInResources.BotConfiguration_IncludeBotsInLoadIndicators_Description), ResourceType = typeof(PlugInResources))]
    public bool IncludeBotsInLoadIndicators { get; set; } = true;

    /// <summary>Gets the highest level of worn items which counts.</summary>
    /// <returns>A level from 0 to 15.</returns>
    public int GetEffectiveMaxWearItemLevel() => Math.Clamp(this.MaxWearItemLevel, 0, 15);

    /// <summary>Determines whether bots stay away from a map.</summary>
    /// <param name="map">The map.</param>
    /// <returns><c>true</c>, if they do.</returns>
    public bool IsMapForbidden(GameMapDefinition? map) => map is not null && this.MapsForbiddenForBots.Any(x => x.Number == map.Number);

    /// <summary>Gets the number of characters of each account which counts.</summary>
    /// <param name="gameConfigurationLimit">The limit for all accounts; without one if it isn't above 0.</param>
    /// <returns>A number from 1 to 5.</returns>
    public int GetEffectiveCharactersPerAccount(int? gameConfigurationLimit = null)
        => Math.Clamp(this.MaxCharactersPerAccount, 1, gameConfigurationLimit is > 0 and var limit ? Math.Min(MaxCharactersPerAccountLimit, limit) : MaxCharactersPerAccountLimit);

    /// <summary>Gets the part of a server for bots which counts.</summary>
    /// <returns>A percentage from 1 to 100.</returns>
    public int GetEffectiveBotCapacityPercent() => Math.Clamp(this.BotCapacityPercent, 1, 100);

    /// <summary>Gets the number of jewels of each kind which counts.</summary>
    /// <returns>A number from 0 to 100.</returns>
    public int GetEffectiveJewelStockPerKind() => Math.Clamp(this.JewelStockPerKind, 0, 100);

    /// <summary>Gets the number of potions which counts.</summary>
    /// <returns>A number from 10 to 255.</returns>
    public int GetEffectivePotionStockCharges() => Math.Clamp(this.PotionStockCharges, 10, 255);

    /// <summary>Gets the login names in <see cref="ProofOfConceptAccounts"/>.</summary>
    /// <returns>The names, each one once.</returns>
    public IReadOnlyList<string> ParseProofOfConceptAccounts()
        => [.. this.ProofOfConceptAccounts.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct(StringComparer.OrdinalIgnoreCase)];
}
