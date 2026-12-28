// <copyright file="FindTheGmConfiguration.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.InvasionEvents;

using System.ComponentModel.DataAnnotations;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.PlugIns.PeriodicTasks;
using HNMO.GameLogic.Properties;
using HNMO.Interfaces;

/// <summary>The settings of the Find the GM invasion event.</summary>
public class FindTheGmConfiguration : PeriodicInvasionConfiguration
{
    /// <summary>Gets the default settings for Find the GM.</summary>
    public static FindTheGmConfiguration Default => new()
    {
        Timetable = Every(TimeSpan.FromHours(6), new(1, 0)),
        PreStartMessageDelay = TimeSpan.FromSeconds(3),
        TaskDuration = TimeSpan.FromMinutes(15),
        ForceSingleMap = true,
        StartMessage = LocalizedString.FromResource(() => PlayerMessage.FindTheGmDefaultStartMessage),
        EndMessage = LocalizedString.FromResource(() => PlayerMessage.FindTheGmDefaultEndMessage),
        Mobs =
        [
            new InvasionSpawnConfiguration
            {
                MonsterId = 378,
                Count = 1,
                MapIds = [0, 3, 2],
                MapStrategy = SpawnMapStrategy.RandomMap,
            },
        ],
    };

    /// <summary>Gets or sets the shared state file name for recording winners.</summary>
    [Display(Name = nameof(PlugInResources.FindTheGmConfiguration_FileName_Name), ResourceType = typeof(PlugInResources))]
    public string FileName { get; set; } = "hnmo-state.json";

    /// <summary>Gets or sets the coin reward per winner.</summary>
    [Range(0, 1_000_000)]
    [Display(Name = nameof(PlugInResources.FindTheGmConfiguration_RewardCoins_Name), ResourceType = typeof(PlugInResources))]
    public int RewardCoins { get; set; } = 50;

    /// <summary>Gets or sets the coin currency awarded to winners.</summary>
    [Display(Name = nameof(PlugInResources.FindTheGmConfiguration_RewardCoinType_Name), ResourceType = typeof(PlugInResources))]
    public CashShopCoinType RewardCoinType { get; set; } = CashShopCoinType.WCoinC;

    /// <summary>Gets or sets the Zen reward per winner.</summary>
    [Range(0, 2_000_000_000)]
    [Display(Name = nameof(PlugInResources.FindTheGmConfiguration_RewardZen_Name), ResourceType = typeof(PlugInResources))]
    public int RewardZen { get; set; } = 500_000;

    /// <summary>Gets or sets the maximum distinct winner accounts per run.</summary>
    [Range(1, 20)]
    [Display(Name = nameof(PlugInResources.FindTheGmConfiguration_MaxWinners_Name), ResourceType = typeof(PlugInResources))]
    public int MaxWinners { get; set; } = 1;
}
