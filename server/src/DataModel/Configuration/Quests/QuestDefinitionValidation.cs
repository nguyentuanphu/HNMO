// <copyright file="QuestDefinitionValidation.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel.Configuration.Quests;

using System.Globalization;

/// <summary>
/// Shared validation limits for <see cref="QuestDefinition"/> instances so runtime configuration
/// never silently truncates quest conditions or wire rewards past MU protocol limits.
/// </summary>
public static class QuestDefinitionValidation
{
    /// <summary>
    /// Describes a quest definition whose condition or wire-reward count exceeds protocol limits.
    /// </summary>
    /// <param name="Quest">The violating quest definition.</param>
    /// <param name="QuestLabel">The invariant/English quest label for diagnostics.</param>
    /// <param name="ConditionCount">The configured condition count.</param>
    /// <param name="WireRewardCount">The configured wire-reward count.</param>
    public sealed record QuestLimitViolation(
        QuestDefinition Quest,
        string QuestLabel,
        int ConditionCount,
        int WireRewardCount);

    /// <summary>
    /// The maximum total number of conditions (<see cref="QuestDefinition.RequiredItems"/> plus
    /// <see cref="QuestDefinition.RequiredMonsterKills"/>) supported by quest state and progress packets.
    /// </summary>
    public const int MaximumWireConditions = 5;

    /// <summary>
    /// The maximum number of wire rewards supported by quest state and progress packets.
    /// Non-wire rewards (<see cref="QuestRewardType.Skill"/>, <see cref="QuestRewardType.Attribute"/>,
    /// <see cref="QuestRewardType.LevelUpPoints"/>, evolution rewards, <see cref="QuestRewardType.Undefined"/>)
    /// do not consume wire slots.
    /// </summary>
    public const int MaximumWireRewards = 5;

    /// <summary>
    /// Determines whether the specified <see cref="QuestRewardType"/> consumes a wire reward slot
    /// in quest state/progress packets.
    /// </summary>
    /// <param name="rewardType">The quest reward type.</param>
    /// <returns><c>true</c> if encoded on the wire; otherwise, <c>false</c>.</returns>
    public static bool IsWireReward(this QuestRewardType rewardType) => rewardType switch
    {
        QuestRewardType.Item => true,
        QuestRewardType.Experience => true,
        QuestRewardType.Money => true,
        QuestRewardType.GensAttribution => true,
        _ => false,
    };

    /// <summary>
    /// Gets the total number of quest conditions (<see cref="QuestDefinition.RequiredItems"/> plus
    /// <see cref="QuestDefinition.RequiredMonsterKills"/>).
    /// </summary>
    /// <param name="quest">The quest definition.</param>
    /// <returns>The total condition count.</returns>
    public static int GetConditionCount(QuestDefinition quest)
        => (quest.RequiredItems?.Count ?? 0) + (quest.RequiredMonsterKills?.Count ?? 0);

    /// <summary>
    /// Gets the number of wire-encoded rewards configured on <paramref name="quest"/>.
    /// </summary>
    /// <param name="quest">The quest definition.</param>
    /// <returns>The wire reward count.</returns>
    public static int GetWireRewardCount(QuestDefinition quest)
        => quest.Rewards?.Count(reward => reward.RewardType.IsWireReward()) ?? 0;

    /// <summary>
    /// Inspects every quest definition in <paramref name="configuration"/> and returns any quests
    /// exceeding <see cref="MaximumWireConditions"/> conditions or <see cref="MaximumWireRewards"/> wire rewards
    /// without throwing.
    /// </summary>
    /// <param name="configuration">The game configuration.</param>
    /// <returns>All quest limit violations found in <paramref name="configuration"/>.</returns>
    public static IReadOnlyList<QuestLimitViolation> GetLimitViolations(GameConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        var violations = new List<QuestLimitViolation>();
        var quests = (configuration.Monsters ?? [])
            .SelectMany(monster => monster.Quests ?? Enumerable.Empty<QuestDefinition>())
            .Distinct();

        foreach (var quest in quests)
        {
            var conditionCount = GetConditionCount(quest);
            var wireRewardCount = GetWireRewardCount(quest);
            if (conditionCount > MaximumWireConditions || wireRewardCount > MaximumWireRewards)
            {
                violations.Add(new QuestLimitViolation(quest, DescribeQuest(quest), conditionCount, wireRewardCount));
            }
        }

        return violations;
    }

    /// <summary>
    /// Returns localized validation errors if <paramref name="quest"/> exceeds the wire condition or reward limit.
    /// </summary>
    /// <param name="quest">The quest definition.</param>
    /// <returns>Zero or more localized validation error messages.</returns>
    public static IEnumerable<string> GetLimitErrors(QuestDefinition quest)
    {
        var culture = HNMO.DataModel.Properties.Resources.Culture ?? CultureInfo.CurrentUICulture;
        var label = DescribeQuest(quest);
        var conditionCount = GetConditionCount(quest);
        if (conditionCount > MaximumWireConditions)
        {
            yield return string.Format(
                culture,
                HNMO.DataModel.Properties.Resources.QuestConditionLimitExceeded,
                label,
                conditionCount,
                MaximumWireConditions);
        }

        var wireRewardCount = GetWireRewardCount(quest);
        if (wireRewardCount > MaximumWireRewards)
        {
            yield return string.Format(
                culture,
                HNMO.DataModel.Properties.Resources.QuestWireRewardLimitExceeded,
                label,
                wireRewardCount,
                MaximumWireRewards);
        }
    }

    /// <summary>
    /// Validates every quest definition in <paramref name="configuration"/>, failing fast if any quest
    /// exceeds <see cref="MaximumWireConditions"/> conditions or <see cref="MaximumWireRewards"/> wire rewards.
    /// </summary>
    /// <param name="configuration">The game configuration.</param>
    /// <exception cref="InvalidOperationException">Thrown when one or more quests exceed the limits.</exception>
    public static void Validate(GameConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        var quests = (configuration.Monsters ?? [])
            .SelectMany(monster => monster.Quests ?? Enumerable.Empty<QuestDefinition>())
            .Distinct();

        var errors = quests.SelectMany(GetLimitErrors).ToList();
        if (errors.Count > 0)
        {
            throw new InvalidOperationException(string.Join(" ", errors));
        }
    }

    /// <summary>
    /// Validates a single <see cref="QuestDefinition"/>, failing fast if it exceeds protocol limits.
    /// </summary>
    /// <param name="quest">The quest definition.</param>
    /// <exception cref="InvalidOperationException">Thrown when the quest exceeds condition or wire reward limits.</exception>
    public static void Validate(QuestDefinition quest)
    {
        ArgumentNullException.ThrowIfNull(quest);

        var errors = GetLimitErrors(quest).ToList();
        if (errors.Count > 0)
        {
            throw new InvalidOperationException(string.Join(" ", errors));
        }
    }

    private static string DescribeQuest(QuestDefinition quest)
    {
        var name = quest.Name.ValueInNeutralLanguage;
        return string.IsNullOrWhiteSpace(name)
            ? FormattableString.Invariant($"({quest.Group}, {quest.Number})")
            : FormattableString.Invariant($"'{name}' ({quest.Group}, {quest.Number})");
    }
}
