// <copyright file="QuestSelectAction.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Quests;

using HNMO.GameLogic.Limits;
using HNMO.GameLogic.Views.Quest;

/// <summary>Selects a quest of an NPC, to read about it.</summary>
public class QuestSelectAction
{
    /// <summary>Selects a quest.</summary>
    /// <param name="player">The player.</param>
    /// <param name="group">The group of the quest.</param>
    /// <param name="number">The number.</param>
    /// <returns>The task.</returns>
    public ValueTask SelectQuestAsync(Player player, short group, short number)
    {
        var quest = player.GetQuest(group, number);
        switch (player.CreateRequest(quest).CheckSelection())
        {
            case QuestRequestResult.ShowActiveQuest when player.GetQuestState(group)?.ActiveQuest is { } active:
                player.Show<IQuestProgressPlugIn>(x => x.ShowQuestProgressAsync(active, false));
                break;

            // Unconfirmed: the client is told the number with which the quest is offered.
            case QuestRequestResult.Allowed when quest!.StartingNumber == number && quest.Number != number:
                player.Show<IQuestStepInfoPlugIn>(x => x.ShowQuestStepInfoAsync(group, quest.StartingNumber));
                break;
            default:
                break;
        }

        return default;
    }
}
