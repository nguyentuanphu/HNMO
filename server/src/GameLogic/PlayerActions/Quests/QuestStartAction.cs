// <copyright file="QuestStartAction.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Quests;

using HNMO.DataModel.Configuration.Quests;
using HNMO.GameLogic.Views.Inventory;
using HNMO.GameLogic.Views.Quest;

/// <summary>
/// A player action which implements the starting of a quest.
/// </summary>
public class QuestStartAction
{
    private const short LegacyQuestGroup = 0;
    /// <summary>
    /// Tries to start the quest of the given group and number for the specified player.
    /// </summary>
    /// <param name="player">The player.</param>
    /// <param name="group">The group.</param>
    /// <param name="number">The number.</param>
    public async ValueTask StartQuestAsync(Player player, short group, short number)
    {
        using var loggerScope = player.Logger.BeginScope(this.GetType());
        var quest = player.GetQuest(group, number);
        if (quest is null)
        {
            player.Logger.LogWarning("Failed, quest not found");
            return;
        }

        if (quest.MinimumCharacterLevel > player.Level || (quest.MaximumCharacterLevel > 0 && quest.MaximumCharacterLevel < player.Level))
        {
            player.Logger.LogDebug("Failed, character level {0} not in allowed range {1} to {2}.", player.Level, quest.MinimumCharacterLevel, quest.MaximumCharacterLevel);
            return;
        }

        if (PlugIns.GameplayRules.PlayerRulesPlugIn.For(player.GameContext).IsOff(quest) && !player.HasStarted(quest))
        {
            await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.QuestIsSwitchedOff)).ConfigureAwait(false);
            return;
        }

        var questState = player.SelectedCharacter!.QuestStates.FirstOrDefault(q => q.Group == group);
        if (questState is null)
        {
            questState = player.PersistenceContext.CreateNew<CharacterQuestState>();
            questState.Group = group;
            player.SelectedCharacter.QuestStates.Add(questState);
        }

        if (questState.ActiveQuest != null)
        {
            player.Logger.LogDebug("There is already an active quest of this group.");
            await player.InvokeViewPlugInAsync<IQuestProgressPlugIn>(p => p.ShowQuestProgressAsync(questState.ActiveQuest, false)).ConfigureAwait(false);
            return;
        }

        if (questState.HasFinishedForGood(quest))
        {
            player.Logger.LogDebug("The quest is not repeatable.");
            return;
        }

        if (!HasCompletedGroupZeroPrerequisites(player, quest))
        {
            player.Logger.LogDebug("Failed, prior Group 0 class quest prerequisite is not completed for quest {0}.", quest.Number);
            await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.NpcQuestsNeedHigherLevel)).ConfigureAwait(false);
            return;
        }

        if (quest.RequiredStartMoney > 0)
        {
            if (player.TryRemoveMoney(quest.RequiredStartMoney))
            {
                await player.InvokeViewPlugInAsync<IUpdateMoneyPlugIn>(p => p.UpdateMoneyAsync()).ConfigureAwait(false);
            }
            else
            {
                await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.NotEnoughMoneyToProceed)).ConfigureAwait(false);
                return;
            }
        }

        await questState.ClearAsync(player.PersistenceContext).ConfigureAwait(false);
        questState.ActiveQuest = quest;
        await player.InvokeViewPlugInAsync<IQuestStartedPlugIn>(p => p.QuestStartedAsync(quest)).ConfigureAwait(false);
    }

    /// <summary>
    /// Ensures that any lower-numbered Group 0 class quests available to the player's class
    /// have been completed before starting a later Group 0 quest (preventing Marlon/Combo lockout).
    /// </summary>
    /// <param name="player">The player.</param>
    /// <param name="quest">The target quest.</param>
    /// <returns><c>true</c> if prerequisites are satisfied; otherwise <c>false</c>.</returns>
    internal static bool HasCompletedGroupZeroPrerequisites(Player player, QuestDefinition quest)
    {
        if (quest.Group != LegacyQuestGroup || quest.Number <= 0 || player.SelectedCharacter is null)
        {
            return true;
        }

        var characterClass = player.SelectedCharacter.CharacterClass;
        var playerRules = PlugIns.GameplayRules.PlayerRulesPlugIn.For(player.GameContext);
        var priorNumbers = player.GameContext.Configuration.Monsters
            .SelectMany(m => m.Quests)
            .Where(q => q.Group == LegacyQuestGroup
                        && q.Number < quest.Number
                        && q.IsAvailableInRealm()
                        && !playerRules.IsOff(q)
                        && (q.QualifiedCharacter is null || Equals(q.QualifiedCharacter, characterClass))
                        && !q.LeadsToEvolutionOfLastClass(player))
            .Select(q => q.Number)
            .ToList();

        if (priorNumbers.Count == 0)
        {
            return true;
        }

        var requiredPreviousNumber = priorNumbers.Max();
        var lastFinishedNumber = player.GetQuestState(LegacyQuestGroup)?.LastFinishedQuest?.Number;
        return lastFinishedNumber is not null && lastFinishedNumber >= requiredPreviousNumber;
    }
}