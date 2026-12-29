// <copyright file="EnterQuestMapAction.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions;

using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlayerActions.Quests;
using HNMO.GameLogic.Properties;

/// <summary>Brings a player (and eligible nearby party members) to the map of a quest.</summary>
public abstract class EnterQuestMapAction
{
    private const double PartyWarpRange = 15.0;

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

    /// <summary>Brings the player (and eligible nearby party members) to the map.</summary>
    /// <param name="player">The player.</param>
    /// <returns>The task.</returns>
    public ValueTask TryEnterQuestMapAsync(Player player) => this.TryEnterQuestMapAsync(player, requireOpenDialog: true);

    /// <summary>Brings the player (and eligible nearby party members) to the map.</summary>
    /// <param name="player">The player.</param>
    /// <param name="requireOpenDialog">Whether the player must already be in <see cref="PlayerState.NpcDialogOpened"/> with an open NPC.</param>
    /// <returns>The task.</returns>
    public async ValueTask TryEnterQuestMapAsync(Player player, bool requireOpenDialog)
    {
        if ((requireOpenDialog && (player.PlayerState.CurrentState != PlayerState.NpcDialogOpened || player.OpenedNpc is null))
            || player.GetQuestState(0) is not { } state
            || (state.ActiveQuest?.Number != this._questNumber && !(state.LastFinishedQuest?.Number >= this._questNumber))
            || player.GameContext.Configuration.Maps.FirstOrDefault(x => x.Number == this._mapNumber && x.Discriminator == 0) is not { } map
            || (map.ExitGates.FirstOrDefault(x => x.IsSpawnGate) ?? map.ExitGates.FirstOrDefault()) is not { } gate
            || await player.GameContext.Restrictions.RefuseInRealmAsync(player, RestrictedAction.Warp).ConfigureAwait(false))
        {
            return;
        }

        var sourceMap = player.CurrentMap;
        var sourcePos = player.Position;
        var nearbyMembers = player.Party?.PartyList
            .OfType<Player>()
            .Where(m => m != player
                && m.IsAlive
                && m.CurrentMap == sourceMap
                && m.DuelRoom is null
                && !m.HasOfferedItems
                && NpcAttack.IsInRange(sourcePos, m.Position, (int)PartyWarpRange))
            .ToList() ?? [];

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
            return;
        }

        if (!await player.WarpToAsync(gate).ConfigureAwait(false))
        {
            if (this._price > 0)
            {
                player.TryRemoveMoney(-this._price);
            }

            return;
        }

        foreach (var member in nearbyMembers)
        {
            await this.TryWarpPartyMemberAsync(member, map, gate).ConfigureAwait(false);
        }
    }

    private async ValueTask TryWarpPartyMemberAsync(Player member, GameMapDefinition map, ExitGate gate)
    {
        if (await member.GameContext.Restrictions.RefuseInRealmAsync(member, RestrictedAction.Warp).ConfigureAwait(false)
            || member.GameContext.WarpRules.GetRefusal(member, map) is not null
            || member.Attributes is null
            || member.Attributes[Stats.Level] < this._minimumLevel)
        {
            return;
        }

        if (this._price > 0 && !member.TryRemoveMoney(this._price))
        {
            return;
        }

        if (!await member.WarpToAsync(gate).ConfigureAwait(false) && this._price > 0)
        {
            member.TryRemoveMoney(-this._price);
        }
    }
}
