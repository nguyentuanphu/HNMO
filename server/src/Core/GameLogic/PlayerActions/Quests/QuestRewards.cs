// <copyright file="QuestRewards.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Quests;

using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration.Quests;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Gens;
using HNMO.GameLogic.Limits;
using HNMO.GameLogic.Views.Character;
using HNMO.GameLogic.Views.Inventory;
using HNMO.GameLogic.Views.Quest;
using Microsoft.Extensions.Logging;

/// <summary>Gives what a player gets for a quest.</summary>
internal static class QuestRewards
{
    /// <summary>Gives everything. If one reward fails, the others still come.</summary>
    /// <param name="player">The player.</param>
    /// <param name="quest">The quest.</param>
    /// <returns>The task.</returns>
    public static async ValueTask GiveAsync(Player player, QuestDefinition quest)
    {
        foreach (var reward in quest.Rewards)
        {
            await player.RunLoggedAsync(async () =>
            {
                await GiveAsync(player, quest, reward).ConfigureAwait(false);

                var isClassEvolution = reward.RewardType is QuestRewardType.CharacterEvolutionFirstToSecond or QuestRewardType.CharacterEvolutionSecondToThird;

                // Always notify client immediately on class evolution (even outside group 0) so no re-login is needed.
                if (quest.Group == 0 || isClassEvolution)
                {
                    ValueTask ShowAsync(ILegacyQuestRewardPlugIn view) => view.ShowAsync(player, reward.RewardType, reward.Value, reward.AttributeReward);
                    player.Show<ILegacyQuestRewardPlugIn>(ShowAsync);
                    if (player.CurrentMap is { } map)
                    {
                        await map.NotifyAsync(player, x => x.ShowAsync<ILegacyQuestRewardPlugIn>(ShowAsync)).ConfigureAwait(false);
                    }
                }

                if (isClassEvolution)
                {
                    player.Show<IUpdateCharacterStatsPlugIn>(x => x.UpdateCharacterStatsAsync());
                }
            }).ConfigureAwait(false);
        }
    }

    /// <summary>Gets the items of a reward.</summary>
    /// <param name="reward">The reward.</param>
    /// <returns>The same item as often as the player gets it.</returns>
    /// <remarks>Unconfirmed: the value is the number of items. At least one comes.</remarks>
    public static IEnumerable<Item> GetItems(this QuestReward reward)
        => reward is { RewardType: QuestRewardType.Item, ItemReward: { Definition: not null } item } ? Enumerable.Repeat(item, Math.Max(1, reward.Value)) : [];

    /// <summary>Raises a stored value of a character. A new one is made if there is none.</summary>
    /// <param name="player">The player.</param>
    /// <param name="character">Its character.</param>
    /// <param name="attribute">The attribute.</param>
    /// <param name="value">What is added.</param>
    internal static void Raise(Player player, Character character, AttributeDefinition attribute, int value)
    {
        if (character.Attributes.FirstOrDefault(x => x.Definition == attribute) is not { } stat)
        {
            stat = player.PersistenceContext.CreateNew<StatAttribute>(attribute, 0f);
            character.Attributes.Add(stat);
        }

        stat.Value += value;
        if (player.Attributes!.GetOrCreateAttribute(attribute) != stat)
        {
            // A new value isn't known in the world yet.
            player.Attributes.AddElement(new SimpleElement(value, AggregateType.AddRaw), attribute);
        }
    }

    /// <summary>Gives the character the next class. Values which only this class has are added.</summary>
    /// <param name="player">The player.</param>
    /// <param name="character">Its character.</param>
    /// <remarks>Unconfirmed: what the new class calculates in another way counts when the character comes into the world again.</remarks>
    internal static void Evolve(Player player, Character character)
    {
        var next = character.CharacterClass!.NextGenerationClass!;
        character.CharacterClass = next;
        foreach (var stat in next.StatAttributes.Where(x => x.Attribute is not null && character.Attributes.All(known => known.Definition != x.Attribute)).ToList())
        {
            var created = player.PersistenceContext.CreateNew<StatAttribute>(stat.Attribute!, stat.BaseValue);
            character.Attributes.Add(created);
            if (player.Attributes is { } liveAttributes && liveAttributes.GetOrCreateAttribute(stat.Attribute!) != created)
            {
                liveAttributes.AddElement(new SimpleElement(stat.BaseValue, AggregateType.AddRaw), stat.Attribute!);
            }
        }
    }

    private static async ValueTask GiveAsync(Player player, QuestDefinition quest, QuestReward reward)
    {
        var character = player.SelectedCharacter!;
        switch (reward.RewardType)
        {
            case QuestRewardType.Experience:
                await player.AddExperienceAsync(reward.Value).ConfigureAwait(false);
                break;
            case QuestRewardType.Money when !player.TryAddMoney(reward.Value):
                player.Logger.LogWarning("The character {Character} couldn't carry {Money} for the quest {Quest}.", character.Id, reward.Value, quest.Number);
                break;
            case QuestRewardType.Item:
                await GiveItemsAsync(player, reward).ConfigureAwait(false);
                break;
            case QuestRewardType.GensAttribution:
                await GensRegister.AddContributionAsync(player, reward.Value).ConfigureAwait(false);
                break;
            case QuestRewardType.LevelUpPoints:
                character.LevelUpPoints += reward.Value;
                break;
            case QuestRewardType.CharacterEvolutionFirstToSecond or QuestRewardType.CharacterEvolutionSecondToThird:
                Evolve(player, character);
                break;
            case QuestRewardType.Attribute when reward.AttributeReward is { } attribute:
                Raise(player, character, attribute, reward.Value);

                // Who gets more points for each level also gets them for the levels since the quest was possible.
                if (attribute == Stats.PointsPerLevelUp || attribute == Stats.GainHeroStatusQuestCompleted)
                {
                    character.LevelUpPoints += PointLimits.GetPointsOfQuest((int)player.Attributes![Stats.Level], quest.MinimumCharacterLevel, reward.Value);
                }

                break;
            case QuestRewardType.Skill when reward.SkillReward is { } skill:
                player.SkillList!.Learn(skill);
                break;
            default:
                break;
        }
    }

    private static async ValueTask GiveItemsAsync(Player player, QuestReward reward)
    {
        foreach (var template in reward.GetItems())
        {
            var item = player.CreateStoredItem(template);
            player.GameContext.QuestRules.MarkReward(player, item);
            if (!await player.Inventory!.AddItemAsync(item).ConfigureAwait(false))
            {
                throw new InvalidOperationException("The free space is gone.");
            }

            player.Show<IItemAppearPlugIn>(x => x.ItemAppearAsync(item));
            ItemExpirySender.QueueItemExpiry(player, item);
        }
    }
}
