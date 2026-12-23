// <copyright file="QuestClientAction.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Quests;

/// <summary>Notes that the client did what a quest asks for, for example that it opened a window.</summary>
public class QuestClientAction
{
    /// <summary>Notes it.</summary>
    /// <param name="player">The player.</param>
    /// <param name="group">The group of the quest.</param>
    /// <param name="number">The number.</param>
    public void ClientAction(Player player, short group, short number) => player.RunInBackground(() => player.ChangeStoredDataAsync(
        () =>
        {
            if (player.GetQuestState(group, number) is { ActiveQuest.RequiresClientAction: true } state)
            {
                state.ClientActionPerformed = true;
            }
        },
        () => default));
}
