// <copyright file="EnterQuestMapAction.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions;

using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.PlayerActions.Quests;
using HNMO.GameLogic.Properties;

/// <summary>Brings a player to the map of a quest.</summary>
/// <remarks>Missing: which NPC does it. Any open dialog is enough.</remarks>
public abstract class EnterQuestMapAction
{
    private readonly short _questNumber;
    private readonly short _mapNumber;
    private readonly int _minimumLevel;
    private readonly int _price;

    /// <summary>Initializes a new instance of the <see cref="EnterQuestMapAction"/> class.</summary>
    /// <param name="questNumber">The number of the quest, in the first group.</param>
    /// <param name="mapNumber">The number of the map.</param>
    /// <param name="minimumLevel">The lowest level.</param>
    /// <param name="price">What it costs.</param>
    protected EnterQuestMapAction(short questNumber, short mapNumber, int minimumLevel, int price)
    {
        this._questNumber = questNumber;
        this._mapNumber = mapNumber;
        this._minimumLevel = minimumLevel;
        this._price = price;
    }

    /// <summary>Brings the player to the map.</summary>
    /// <param name="player">The player.</param>
    /// <returns>The task.</returns>
    /// <remarks>
    /// Unconfirmed: who has the quest or has finished it can enter, and who hasn't isn't told why; everybody pays for itself, also in a
    /// party; the level is the same for all classes; the player arrives at the spawn gate of the map, or else at any gate of it.
    /// </remarks>
    public async ValueTask TryEnterQuestMapAsync(Player player)
    {
        if (player.PlayerState.CurrentState != PlayerState.NpcDialogOpened
            || player.OpenedNpc is null
            || player.GetQuestState(0) is not { } state
            || (state.ActiveQuest?.Number != this._questNumber && !(state.LastFinishedQuest?.Number >= this._questNumber))
            || player.GameContext.Configuration.Maps.FirstOrDefault(x => x.Number == this._mapNumber && x.Discriminator == 0) is not { } map
            || (map.ExitGates.FirstOrDefault(x => x.IsSpawnGate) ?? map.ExitGates.FirstOrDefault()) is not { } gate
            || await player.GameContext.Restrictions.RefuseInRealmAsync(player, RestrictedAction.Warp).ConfigureAwait(false))
        {
            return;
        }

        var refusal = player.GameContext.WarpRules.GetRefusal(player, map);
        if (refusal is null && player.Attributes![Stats.Level] < this._minimumLevel)
        {
            refusal = player.GetText(() => PlayerMessage.LevelTooLowToEnterMap);
        }

        if (refusal is null && this._price > 0 && !player.TryRemoveMoney(this._price))
        {
            refusal = player.GetText(() => string.Format(PlayerMessage.Culture, PlayerMessage.NotEnoughMoneyToEnter, map.Name));
        }

        if (refusal is not null)
        {
            player.ShowMessage(() => refusal);
        }
        else if (!await player.WarpToAsync(gate).ConfigureAwait(false) && this._price > 0)
        {
            player.TryRemoveMoney(-this._price);
        }
        else
        {
            // The client is told by the change of the map.
        }
    }
}
