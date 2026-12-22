// <copyright file="QuestDefinitionValidation.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel.Configuration.Quests;

using System.Globalization;

/// <summary>
/// Checks the limits of quests.
/// </summary>
public static class QuestDefinitionValidation
{
    /// <summary>The maximum number of conditions which the protocol allows.</summary>
    public const int MaximumWireConditions = 5;

    /// <summary>The maximum number of rewards which the protocol allows.</summary>
    public const int MaximumWireRewards = 5;

    /// <summary>Determines whether a type of rewards counts for <see cref="MaximumWireRewards"/>.</summary>
    /// <param name="rewardType">The type.</param>
    /// <returns><c>true</c> if it does.</returns>
    public static bool IsWireReward(this QuestRewardType rewardType)
    {
        return rewardType is QuestRewardType.Item or QuestRewardType.Experience or QuestRewardType.Money or QuestRewardType.GensAttribution;
    }

    /// <summary>Counts the conditions of a quest.</summary>
    /// <param name="quest">The quest.</param>
    /// <returns>The number of required items and kills.</returns>
    public static int GetConditionCount(QuestDefinition quest)
    {
        return (quest.RequiredItems?.Count ?? 0) + (quest.RequiredMonsterKills?.Count ?? 0);
    }

    /// <summary>Counts the rewards of a quest which count for <see cref="MaximumWireRewards"/>.</summary>
    /// <param name="quest">The quest.</param>
    /// <returns>The number of rewards.</returns>
    public static int GetWireRewardCount(QuestDefinition quest)
    {
        return quest.Rewards?.Count(x => x.RewardType.IsWireReward()) ?? 0;
    }

    /// <summary>Finds the quests of all monsters which exceed a limit.</summary>
    /// <param name="configuration">The configuration.</param>
    /// <returns>One violation for each of these quests.</returns>
    public static IReadOnlyList<QuestLimitViolation> GetLimitViolations(GameConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        return (configuration.Monsters ?? [])
            .SelectMany(x => x.Quests)
            .Distinct()
            .Select(x => new QuestLimitViolation(x, Describe(x), GetConditionCount(x), GetWireRewardCount(x)))
            .Where(x => x.ConditionCount > MaximumWireConditions || x.WireRewardCount > MaximumWireRewards)
            .ToList();
    }

    private static string Describe(QuestDefinition quest)
    {
        var numbers = string.Create(CultureInfo.InvariantCulture, $"({quest.Group}, {quest.Number})");
        var name = quest.Name.ValueInNeutralLanguage;
        return string.IsNullOrWhiteSpace(name) ? numbers : $"'{name}' {numbers}";
    }

    /// <summary>A quest which exceeds a limit.</summary>
    /// <param name="Quest">The quest.</param>
    /// <param name="QuestLabel">The name and the numbers of the quest.</param>
    /// <param name="ConditionCount">The number of conditions.</param>
    /// <param name="WireRewardCount">The number of rewards which count for the limit.</param>
    public sealed record QuestLimitViolation(QuestDefinition Quest, string QuestLabel, int ConditionCount, int WireRewardCount);
}
