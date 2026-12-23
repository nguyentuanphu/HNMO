// <copyright file="PlayerQuestExtensions.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Quests;

using HNMO.DataModel.Configuration.Quests;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Limits;

/// <summary>What a player has to do with quests.</summary>
public static class PlayerQuestExtensions
{
    /// <summary>Gets the state of an active quest.</summary>
    /// <param name="player">The player.</param>
    /// <param name="group">The group of the quest.</param>
    /// <param name="number">The number of the quest.</param>
    /// <returns>The state; <c>null</c> if this quest isn't active.</returns>
    public static CharacterQuestState? GetQuestState(this Player player, short group, short number)
        => player.GetQuestState(group) is { ActiveQuest: { } quest } state && quest.Number == number ? state : null;

    /// <summary>Gets the state of a group of quests.</summary>
    /// <param name="player">The player.</param>
    /// <param name="group">The group.</param>
    /// <returns>The state; <c>null</c> if the character never had a quest of the group.</returns>
    public static CharacterQuestState? GetQuestState(this Player player, short group)
        => player.SelectedCharacter?.QuestStates?.FirstOrDefault(x => x.Group == group);

    /// <summary>Gets a quest of the NPC with whom the player talks.</summary>
    /// <param name="player">The player.</param>
    /// <param name="group">The group of the quest.</param>
    /// <param name="number">The number of the quest, or the one with which it's offered.</param>
    /// <returns>The quest; <c>null</c> if the NPC doesn't have it for the class of the character.</returns>
    /// <remarks>
    /// Unconfirmed: only the quests of this NPC. Quests with the same number can belong to different classes. The number of the quest
    /// comes before the one with which another quest is offered.
    /// </remarks>
    public static QuestDefinition? GetQuest(this Player player, short group, short number)
    {
        var quests = player.GetQuestsOfOpenedNpc().Where(x => x.Group == group).ToList();
        return quests.Find(x => x.Number == number) ?? quests.Find(x => x.StartingNumber == number);
    }

    /// <summary>Gets what the NPC with whom the player talks offers to the character.</summary>
    /// <param name="player">The player.</param>
    /// <returns>The quests.</returns>
    /// <remarks>Unconfirmed: quests which the character can't begin aren't offered. A quest which is active is no offer either.</remarks>
    public static IEnumerable<QuestDefinition> GetAvailableQuestsOfOpenedNpc(this Player player)
        => player.GetQuestsOfOpenedNpc().Where(x => player.CreateRequest(x).CheckSelection() == QuestRequestResult.Allowed);

    /// <summary>Checks whether a quest would give the character a class which can't be played here.</summary>
    /// <param name="quest">The quest.</param>
    /// <param name="player">The player.</param>
    /// <returns><c>true</c> if the character can't have this quest.</returns>
    /// <remarks>Unconfirmed: a class which has no next one counts too.</remarks>
    public static bool EvolvesIntoInactiveClass(this QuestDefinition quest, Player player)
    {
        var realm = player.GameContext.Realm;
        return quest.Rewards.Any(x => x.IsEvolution() && (
            (x.RewardType == QuestRewardType.CharacterEvolutionSecondToThird && realm == RealmKind.Classic)
            || player.SelectedCharacter?.CharacterClass?.NextGenerationClass is not { IsActive: true } next
            || !player.GameContext.CharacterRules.IsClassAllowed(realm, next)));
    }

    /// <summary>Checks whether a reward changes the class.</summary>
    /// <param name="reward">The reward.</param>
    /// <returns><c>true</c> if it does.</returns>
    internal static bool IsEvolution(this QuestReward reward)
        => reward.RewardType is QuestRewardType.CharacterEvolutionFirstToSecond or QuestRewardType.CharacterEvolutionSecondToThird;

    /// <summary>Gets what decides whether the player can have a quest.</summary>
    /// <param name="player">The player.</param>
    /// <param name="quest">The quest; <c>null</c> if it wasn't found.</param>
    /// <returns>The request.</returns>
    internal static QuestRequest CreateRequest(this Player player, QuestDefinition? quest)
    {
        if (quest is null || quest.EvolvesIntoInactiveClass(player))
        {
            return new();
        }

        var state = player.GetQuestState(quest.Group);
        return new()
        {
            Exists = true,
            HasActiveQuestInGroup = state?.ActiveQuest is not null,
            IsFinished = quest.IsFinishedIn(state),
            IsRepeatable = quest.Repeatable,
            Level = (int)(player.Attributes?[Stats.Level] ?? 0),
            MinimumLevel = quest.MinimumCharacterLevel,
            MaximumLevel = quest.MaximumCharacterLevel,
            Money = player.Money,
            RequiredMoney = quest.RequiredStartMoney,
        };
    }

    private static IEnumerable<QuestDefinition> GetQuestsOfOpenedNpc(this Player player)
        => player.PlayerState.CurrentState == PlayerState.NpcDialogOpened && player.IsAlive && player.OpenedNpc?.Definition.Quests is { } quests
            ? quests.Where(x => x.QualifiedCharacter is null || x.QualifiedCharacter == player.SelectedCharacter?.CharacterClass)
            : [];
}
