// <copyright file="QuestStartAction.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Quests;

using System.Globalization;
using HNMO.DataModel.Configuration.Quests;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Limits;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Views.Quest;

/// <summary>Begins a quest.</summary>
public class QuestStartAction
{
    /// <summary>Begins a quest of the NPC with whom the player talks.</summary>
    /// <param name="player">The player.</param>
    /// <param name="group">The group of the quest.</param>
    /// <param name="number">The number.</param>
    /// <returns>The task.</returns>
    public ValueTask StartQuestAsync(Player player, short group, short number) => player.RunPersistenceExclusiveAsync(async () =>
    {
        var quest = player.GetQuest(group, number);
        var result = player.CreateRequest(quest).CheckStart();
        if (result == QuestRequestResult.ShowActiveQuest && player.GetQuestState(group)?.ActiveQuest is { } active)
        {
            player.Show<IQuestProgressPlugIn>(x => x.ShowQuestProgressAsync(active, false));
        }

        // The money can change until now, for example by a member of the party.
        var price = Math.Max(0, quest?.RequiredStartMoney ?? 0);
        if (result == QuestRequestResult.NotEnoughMoney || (result == QuestRequestResult.Allowed && price > 0 && !player.TryRemoveMoney(price)))
        {
            player.ShowMessage(string.Format(CultureInfo.InvariantCulture, PlayerMessage.NotEnoughMoneyToProceed, price));
        }
        else if (result == QuestRequestResult.Allowed)
        {
            await BeginAsync(player, quest!).ConfigureAwait(false);
        }
        else
        {
            // Unconfirmed: the client isn't told why.
        }
    });

    private static async ValueTask BeginAsync(Player player, QuestDefinition quest)
    {
        if (player.GetQuestState(quest.Group) is not { } state)
        {
            state = player.PersistenceContext.CreateNew<CharacterQuestState>();
            state.Group = quest.Group;
            player.SelectedCharacter!.QuestStates.Add(state);
        }

        await state.ClearAsync(player.PersistenceContext).ConfigureAwait(false);
        state.ActiveQuest = quest;
        player.Show<IQuestStartedPlugIn>(x => x.QuestStartedAsync(quest));
    }
}
