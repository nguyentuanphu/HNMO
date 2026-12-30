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
                .Where(q => q.IsAvailableInRealm())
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
        => player.GetQuestsOfOpenedNpcForClass()
            .Where(q => !player.IsSwitchedOff(q))
            .Where(q => q.IsInProgressFor(player) || QuestStartAction.HasCompletedGroupZeroPrerequisites(player, q));

    /// <summary>
    /// Determines whether the host switched a quest off, so that the player can't start it. A started quest can be finished.
    /// </summary>
    /// <param name="player">The player.</param>
    /// <param name="quest">The quest.</param>
    /// <returns><c>true</c>, if the player can't start it.</returns>
    public static bool IsSwitchedOff(this Player player, QuestDefinition quest)
        => PlugIns.GameplayRules.PlayerRulesPlugIn.For(player.GameContext).IsOff(quest) && !player.HasStarted(quest);

    /// <summary>
    /// Gets the quests of the currently opened NPC which fit to the player, also the ones which the host switched off.
    /// </summary>
    /// <param name="player">The player.</param>
    /// <returns>The quests.</returns>
    public static IEnumerable<QuestDefinition> GetQuestsOfOpenedNpcForClass(this Player player)
    {
        return player.OpenedNpc?.Definition.Quests
                   .Where(q => q.IsAvailableInRealm())
                   .Where(q => q.IsInLevelRangeOf(player) || q.IsInProgressFor(player))
                   .Where(q => !player.GetQuestState(q.Group).HasFinishedForGood(q))
                   .Where(q => player.IsQuestOfClass(q) || q.IsInProgressFor(player))
               ?? Enumerable.Empty<QuestDefinition>();
    }

    /// <summary>
    /// Determines whether the quest exists in this realm: Classic 0.97d has only the quests of its time.
    /// Characters keep the stored state of other quests, but can't start, progress or complete them.
    /// </summary>
    /// <param name="quest">The quest.</param>
    /// <returns><see langword="true"/>, if the quest is available.</returns>
    public static bool IsAvailableInRealm(this QuestDefinition quest)
        => PlugIns.ClassicRules.IsQuestAllowed(quest.Group, quest.Number);

    /// <summary>
    /// Determines whether the player is doing the quest already: it's the active quest of its group.
    /// </summary>
    /// <param name="quest">The quest.</param>
    /// <param name="player">The player.</param>
    /// <returns><c>true</c>, if the quest is the active quest of the player; Otherwise, <c>false</c>.</returns>
    public static bool IsInProgressFor(this QuestDefinition quest, Player player)
    {
        return Equals(player.GetQuestState(quest.Group)?.ActiveQuest, quest);
    }

    /// <summary>
    /// Determines whether the level of the player is in the level range of the quest, which is required to start it.
    /// A started quest stays available when the player leaves the range, e.g. by the experience of its monster kills,
    /// so that it can still be completed.
    /// </summary>
    /// <param name="quest">The quest.</param>
    /// <param name="player">The player.</param>
    /// <returns><c>true</c>, if the level of the player is in the level range of the quest; Otherwise, <c>false</c>.</returns>
    public static bool IsInLevelRangeOf(this QuestDefinition quest, Player player)
    {
        return quest.MinimumCharacterLevel <= player.Level
               && (quest.MaximumCharacterLevel == default || quest.MaximumCharacterLevel >= player.Level);
    }

    /// <summary>
    /// Determines whether a quest of any NPC is for the player's class and not for lower levels only. The player may have
    /// to reach its level first.
    /// </summary>
    /// <param name="player">The player.</param>
    /// <param name="quest">The quest.</param>
    /// <returns><c>true</c>, if the player can do it now or later.</returns>
    public static bool IsQuestOfClass(this Player player, QuestDefinition quest)
        => (quest.QualifiedCharacter is null || Equals(quest.QualifiedCharacter, player.SelectedCharacter?.CharacterClass))
           && (quest.MaximumCharacterLevel == default || quest.MaximumCharacterLevel >= player.Level)
           && !quest.EvolvesIntoInactiveClass(player)
           && !quest.LeadsToEvolutionOfLastClass(player);

    /// <summary>
    /// Determines whether the player is doing a quest now.
    /// </summary>
    /// <param name="player">The player.</param>
    /// <param name="quest">The quest.</param>
    /// <returns><c>true</c>, if the player started it and hasn't finished it yet.</returns>
    public static bool HasStarted(this Player player, QuestDefinition quest)
        => player.SelectedCharacter?.QuestStates.Any(s => s.ActiveQuest is { } active && active.Group == quest.Group && active.Number == quest.Number) is true;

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