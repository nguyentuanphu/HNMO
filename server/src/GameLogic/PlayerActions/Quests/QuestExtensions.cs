// <copyright file="QuestExtensions.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Quests;

using System.Globalization;
using HNMO.DataModel.Configuration.Quests;
using HNMO.Persistence;

/// <summary>
/// Extensions regarding quests.
/// </summary>
public static class QuestExtensions
{
    /// <summary>
    /// The group of the class quests, which are done in the order of their numbers.
    /// </summary>
    public const short ClassQuestGroup = 0;

    /// <summary>
    /// Determines whether the quest can be done only once and the character has finished it already.
    /// </summary>
    /// <param name="questState">The state of the quest group of the character, if there is one.</param>
    /// <param name="quest">The quest.</param>
    /// <returns><c>true</c>, if the quest can't be started again; otherwise, <c>false</c>.</returns>
    public static bool HasFinishedForGood(this CharacterQuestState? questState, QuestDefinition quest)
    {
        if (questState is null || quest.Repeatable || questState.Group != quest.Group)
        {
            return false;
        }

        if (questState.LastFinishedQuest is { } last
            && (last.Number == quest.Number || (quest.Group == ClassQuestGroup && last.Number > quest.Number)))
        {
            return true;
        }

        return GetFinishedNumbers(questState).Contains(quest.Number);
    }

    /// <summary>
    /// Notes the quest as the last finished one of its group, and keeps the numbers of all which can be done only once.
    /// </summary>
    /// <param name="questState">The state of the quest group.</param>
    /// <param name="quest">The finished quest.</param>
    public static void SetFinished(this CharacterQuestState questState, QuestDefinition quest)
    {
        var numbers = GetFinishedNumbers(questState);

        // The quest before may have been finished when there was no list yet.
        foreach (var finished in new[] { questState.LastFinishedQuest, quest })
        {
            if (finished is { Repeatable: false } && !numbers.Contains(finished.Number))
            {
                numbers.Add(finished.Number);
            }
        }

        questState.LastFinishedQuest = quest;
        questState.FinishedQuestNumbers = numbers.Count == 0
            ? null
            : string.Join(',', numbers.Select(number => number.ToString(CultureInfo.InvariantCulture)));
    }

    /// <summary>
    /// Clears the quest state for the specified player.
    /// </summary>
    /// <param name="questState">State of the quest.</param>
    /// <param name="persistenceContext">The persistence context of the player.</param>
    public static async ValueTask ClearAsync(this CharacterQuestState questState, IContext persistenceContext)
    {
        questState.ActiveQuest = null;
        questState.ClientActionPerformed = false;
        foreach (var requirementState in questState.RequirementStates)
        {
            await persistenceContext.DeleteAsync(requirementState).ConfigureAwait(false);
        }

        questState.RequirementStates.Clear();
    }

    private static List<short> GetFinishedNumbers(CharacterQuestState questState)
    {
        var numbers = new List<short>();
        foreach (var text in (questState.FinishedQuestNumbers ?? string.Empty).Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            if (short.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var number))
            {
                numbers.Add(number);
            }
        }

        return numbers;
    }
}