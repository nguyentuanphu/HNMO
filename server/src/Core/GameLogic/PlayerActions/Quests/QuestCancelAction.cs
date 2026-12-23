// <copyright file="QuestCancelAction.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Quests;

using HNMO.GameLogic.Views.Quest;

/// <summary>Gives up a quest.</summary>
public class QuestCancelAction
{
    /// <summary>Gives up an active quest. What was paid for it is lost.</summary>
    /// <param name="player">The player.</param>
    /// <param name="group">The group of the quest.</param>
    /// <param name="number">The number.</param>
    /// <returns>The task.</returns>
    public ValueTask CancelQuestAsync(Player player, short group, short number) => player.RunPersistenceExclusiveAsync(async () =>
    {
        if (player.GetQuestState(group, number) is { ActiveQuest: { } quest } state)
        {
            await state.ClearAsync(player.PersistenceContext).ConfigureAwait(false);
            player.Show<IQuestCancelledPlugIn>(x => x.QuestCancelledAsync(quest));
        }
    });
}
