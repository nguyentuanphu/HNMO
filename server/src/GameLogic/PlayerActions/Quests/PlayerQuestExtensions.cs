// <copyright file="PlayerQuestExtensions.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Quests;

using HNMO.DataModel.Configuration.Quests;

/// <summary>
/// Quest related extension methods.
/// </summary>
public static class PlayerQuestExtensions
{
    /// <summary>
    /// Gets the state of the quest.
    /// </summary>
    /// <param name="player">The player.</param>
    /// <param name="group">The group of the quest.</param>
    /// <param name="number">The number of the quest.</param>
    /// <returns>The quest state, if found; Otherwise, <c>null</c>.</returns>
    public static CharacterQuestState? GetQuestState(this Player player, short group, short number)
    {
        return player.SelectedCharacter?.QuestStates.FirstOrDefault(state => state.Group == group && (state.ActiveQuest?.Number == number || state.ActiveQuest?.StartingNumber == number));
    }

    /// <summary>
    /// Gets the state of the quest of a group.
    /// </summary>
    /// <param name="player">The player.</param>
    /// <param name="group">The group of the quest.</param>
    /// <returns>The quest state, if found; Otherwise, <c>null</c>.</returns>
    public static CharacterQuestState? GetQuestState(this Player player, short group)
    {
        return player.SelectedCharacter?.QuestStates.FirstOrDefault(state => state.Group == group);
    }

    /// <summary>
    /// Gets the quest definition for the specified group and number depending on the players character class.
    /// </summary>
    /// <param name="player">The player.</param>
    /// <param name="group">The group.</param>
    /// <param name="number">The number.</param>
    /// <returns>The quest definition for the specified group and number depending on the players character class.</returns>
    public static QuestDefinition? GetQuest(this Player player, short group, short number)
    {
        var possibleQuestsOfGroup = player.OpenedNpc?.Definition.Quests
                .Where(q => q.Group == group)
                .Where(q => q.QualifiedCharacter is null || Equals(q.QualifiedCharacter, player.SelectedCharacter?.CharacterClass))
                .Where(q => !q.EvolvesIntoInactiveClass(player))
                .Where(q => !q.LeadsToEvolutionOfLastClass(player))
                .OrderBy(q => q.Number)
                .ToList();
        if (possibleQuestsOfGroup is null)
        {
            return null;
        }

        // Several quests can have the same starting number; then the next one which isn't finished counts.
        var questState = player.GetQuestState(group);
        return possibleQuestsOfGroup.Find(q => q.Number == number)
               ?? possibleQuestsOfGroup.Find(q => q.StartingNumber == number && !questState.HasFinishedForGood(q))
               ?? possibleQuestsOfGroup.Find(q => q.StartingNumber == number);
    }

    /// <summary>
    /// Gets the available quests of the currently opened NPC depending on the players character class.
    /// </summary>
    /// <param name="player">The player.</param>
    /// <returns>The available quests of the currently opened NPC depending on the players character class.</returns>
    public static IEnumerable<QuestDefinition> GetAvailableQuestsOfOpenedNpc(this Player player)
    {
        return player.OpenedNpc?.Definition.Quests
                   .Where(q => q.QualifiedCharacter is null
                               || Equals(q.QualifiedCharacter, player.SelectedCharacter?.CharacterClass))
                   .Where(q => q.MinimumCharacterLevel <= player.Level
                               && (q.MaximumCharacterLevel == default || q.MaximumCharacterLevel >= player.Level))
                   .Where(q => !player.GetQuestState(q.Group).HasFinishedForGood(q))
                   .Where(q => !q.EvolvesIntoInactiveClass(player))
                   .Where(q => !q.LeadsToEvolutionOfLastClass(player))
               ?? Enumerable.Empty<QuestDefinition>();
    }

    /// <summary>
    /// Determines whether the quest rewards the player with an evolution into the next
    /// generation class, which is inactive (<see cref="CharacterClass.IsActive"/>).
    /// </summary>
    /// <param name="quest">The quest.</param>
    /// <param name="player">The player.</param>
    /// <returns><c>true</c>, if the quest evolves the character of the player into an inactive class; Otherwise, <c>false</c>.</returns>
    public static bool EvolvesIntoInactiveClass(this QuestDefinition quest, Player player)
    {
        return player.SelectedCharacter?.CharacterClass?.NextGenerationClass is { } next
               && (!next.IsActive || !PlugIns.ClassicRules.IsClassAllowed(next.Number))
               && quest.RewardsEvolution();
    }

    /// <summary>
    /// Determines whether the quest leads to a class evolution (it's the evolution quest or one before it in the same
    /// group at the opened NPC), although the character is already in its last class. That happens when the character
    /// didn't get its class by the quests, e.g. when a game master changed it. Quests which it finished don't count.
    /// </summary>
    /// <param name="quest">The quest.</param>
    /// <param name="player">The player.</param>
    /// <returns><c>true</c>, if the quest leads to an evolution which the character can't do anymore; Otherwise, <c>false</c>.</returns>
    public static bool LeadsToEvolutionOfLastClass(this QuestDefinition quest, Player player)
    {
        return player.SelectedCharacter?.CharacterClass is { NextGenerationClass: null }
               && player.OpenedNpc?.Definition.Quests.Any(q => q.Group == quest.Group && q.Number >= quest.Number && q.RewardsEvolution()) is true
               && !(player.GetQuestState(quest.Group)?.LastFinishedQuest?.Number >= quest.Number);
    }

    private static bool RewardsEvolution(this QuestDefinition quest)
    {
        return quest.Rewards.Any(reward => reward.RewardType is QuestRewardType.CharacterEvolutionFirstToSecond or QuestRewardType.CharacterEvolutionSecondToThird);
    }
}