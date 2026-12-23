// <copyright file="QuestExtensions.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Quests;

using HNMO.DataModel.Configuration.Quests;
using HNMO.DataModel.Entities;
using HNMO.Persistence;

/// <summary>What is done with the state of a quest.</summary>
public static class QuestExtensions
{
    /// <summary>The group of the quests which change the class. Their numbers follow each other.</summary>
    private const short LegacyGroup = 0;

    /// <summary>Ends the active quest. What was done for it is forgotten.</summary>
    /// <param name="questState">The state of the group.</param>
    /// <param name="persistenceContext">The context which stores the state.</param>
    /// <returns>The task.</returns>
    public static async ValueTask ClearAsync(this CharacterQuestState questState, IContext persistenceContext)
    {
        questState.ActiveQuest = null;
        questState.ClientActionPerformed = false;
        var requirements = questState.RequirementStates.ToList();
        questState.RequirementStates.Clear();
        foreach (var requirement in requirements)
        {
            await persistenceContext.DeleteAsync(requirement).ConfigureAwait(false);
        }
    }

    /// <summary>Gets how many monsters were killed for the active quest.</summary>
    /// <param name="questState">The state of the group.</param>
    /// <param name="requirement">Which monsters have to be killed.</param>
    /// <returns>The number.</returns>
    internal static int GetKills(this CharacterQuestState questState, QuestMonsterKillRequirement requirement)
        => questState.RequirementStates.FirstOrDefault(x => x.Requirement == requirement)?.KillCount ?? 0;

    /// <summary>Checks whether a quest was finished before.</summary>
    /// <param name="quest">The quest.</param>
    /// <param name="state">The state of its group, if there is one.</param>
    /// <returns><c>true</c> if it was.</returns>
    /// <remarks>
    /// Only the last finished quest is stored. Unconfirmed: in the group whose numbers follow each other, the earlier ones count as finished
    /// too. Otherwise a character could finish them again.
    /// </remarks>
    internal static bool IsFinishedIn(this QuestDefinition quest, CharacterQuestState? state)
        => state?.LastFinishedQuest is { } last && (last == quest || (quest.Group == LegacyGroup && last.Number >= quest.Number));
}
