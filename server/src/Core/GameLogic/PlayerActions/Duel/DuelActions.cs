// <copyright file="DuelActions.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Duel;

using System.Globalization;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Limits;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Views.Duel;
using HNMO.GameLogic.Views.Inventory;

/// <summary>Everything a client can ask for about duels.</summary>
/// <remarks>
/// Missing until their parts are there, see <see cref="IDuelRules"/>: offline players, players who don't want any requests, mini games and
/// the battles of the arena.
/// </remarks>
public class DuelActions
{
    /// <summary>Asks another player for a duel. The question doesn't end by itself.</summary>
    /// <param name="player">The one who asks.</param>
    /// <param name="target">The one who is asked.</param>
    /// <returns>The task.</returns>
    public async ValueTask HandleDuelRequestAsync(Player player, Player target)
    {
        if (player.DuelRoom is not null)
        {
            player.ShowMessage(PlayerMessage.AlreadyInDuel);
            return;
        }

        if (target.DuelRoom is not null)
        {
            player.ShowMessage(string.Format(CultureInfo.InvariantCulture, PlayerMessage.OtherPlayerAlreadyInDuel, target.Name));
            return;
        }

        var rules = player.GameContext.DuelRules;
        if (target.Account?.IsBot is true || rules.IsUnattended(target))
        {
            Show(player, DuelStartResult.Refused, target);
            return;
        }

        if (rules.GetRequestRefusal(player, target) is { } refusal)
        {
            player.ShowMessage(refusal);
            return;
        }

        if (this.Check(player, target) != DuelStartResult.Success)
        {
            return;
        }

        if (await player.GameContext.DuelRoomManager.GetFreeDuelRoomAsync(player, target).ConfigureAwait(false) is not { } room)
        {
            Show(player, DuelStartResult.FailedByNoFreeRoom, target);
            return;
        }

        if (room.TryBegin())
        {
            target.Show<IShowDuelRequestPlugIn>(x => x.ShowDuelRequestAsync(player));
        }
    }

    /// <summary>Answers a question for a duel.</summary>
    /// <param name="player">The one who was asked.</param>
    /// <param name="target">The one who has asked.</param>
    /// <param name="accepted">Whether the answer is yes.</param>
    /// <returns>The task.</returns>
    /// <remarks>Unconfirmed: if it can't start, both see the result, and the one who answers also the reason.</remarks>
    public ValueTask HandleDuelResponseAsync(Player player, Player target, bool accepted)
    {
        if (player.DuelRoom is not { } room || target.DuelRoom != room || room.Requester != target || room.Opponent != player || !room.TryAccept())
        {
            return default;
        }

        var result = this.Check(player, target);
        if (result != DuelStartResult.Success)
        {
            room.Fail(DuelState.DuelStartFailed);
            Show(target, result, player);
        }
        else if (!accepted)
        {
            room.Fail(DuelState.DuelRefused);
            Show(target, DuelStartResult.Refused, player);
        }
        else if (room.Area is not { FirstPlayerGate: not null, SecondPlayerGate: not null })
        {
            Fail(room);
        }
        else if (player.GameContext.Configuration.DuelConfiguration!.EntranceFee is var fee && !TryPay(player, target, fee))
        {
            Fail(room);
        }
        else
        {
            Show(player, DuelStartResult.Success, target);
            Show(target, DuelStartResult.Success, player);
            room.Start(fee);
        }

        return default;
    }

    /// <summary>Gives up.</summary>
    /// <param name="player">The player.</param>
    /// <returns>The task.</returns>
    public ValueTask HandleStopDuelRequestAsync(Player player)
    {
        if (player.DuelRoom is { } room && room.GetOpponent(player) is not null)
        {
            room.Leave(player);
        }

        return default;
    }

    /// <summary>Goes to a duel to watch it.</summary>
    /// <param name="player">The player.</param>
    /// <param name="requestedDuelIndex">The index of the area.</param>
    /// <returns>The task.</returns>
    /// <remarks>Unconfirmed: nothing is shown if nobody fights there. The order of what is shown is unconfirmed too.</remarks>
    public async ValueTask HandleDuelChannelJoinRequestAsync(Player player, byte requestedDuelIndex)
    {
        if (player.DuelRoom is not null)
        {
            player.ShowMessage(PlayerMessage.AlreadyInDuel);
            return;
        }

        if ((player.PlayerState.CurrentState != PlayerState.EnteredWorld && player.PlayerState.CurrentState != PlayerState.NpcDialogOpened)
            || player.GameContext.DuelRoomManager.GetRoom(requestedDuelIndex) is not { Area.SpectatorsGate: { } gate } room
            || room.TryAddSpectator(player) is not { } isAdded)
        {
            return;
        }

        if (!isAdded)
        {
            player.ShowMessage(PlayerMessage.DuelChannelIsFull);
        }
        else
        {
            await room.BringToAsync(player, gate).ConfigureAwait(false);
        }
    }

    /// <summary>Stops watching a duel.</summary>
    /// <param name="player">The player.</param>
    /// <returns>The task.</returns>
    public async ValueTask HandleDuelChannelQuitRequestAsync(Player player)
    {
        if (player.DuelRoom is not { } room || room.GetOpponent(player) is not null)
        {
            return;
        }

        room.Leave(player);
        await room.SendAwayAsync(player).ConfigureAwait(false);
    }

    private static void Show(Player player, DuelStartResult result, Player opponent)
        => player.Show<IShowDuelRequestResultPlugIn>(x => x.ShowDuelRequestResultAsync(result, opponent));

    private static void Fail(DuelRoom room)
    {
        room.Fail(DuelState.DuelStartFailed);
        Show(room.Requester, DuelStartResult.FailedByError, room.Opponent);
        Show(room.Opponent, DuelStartResult.FailedByError, room.Requester);
    }

    /// <summary>Takes the fee from both, or from nobody.</summary>
    private static bool TryPay(Player first, Player second, int fee)
    {
        if (!first.TryRemoveMoney(fee))
        {
            first.ShowMessage(PlayerMessage.NotEnoughMoney);
            return false;
        }

        if (second.TryRemoveMoney(fee))
        {
            return true;
        }

        // It comes back even if the player has got so much meanwhile that it's more than the maximum.
        first.TryRemoveMoney(-fee);
        second.ShowMessage(PlayerMessage.NotEnoughMoney);
        return false;
    }

    /// <summary>Checks whether two players may fight a duel, and tells the first one why not.</summary>
    private DuelStartResult Check(Player player, Player target)
    {
        if (player == target
            || player is not { SelectedCharacter: { } character, Attributes: { } attributes }
            || target is not { SelectedCharacter: { } targetCharacter, Attributes: { } targetAttributes })
        {
            return DuelStartResult.FailedByError;
        }

        // The state of the dead follows a little later.
        var rules = player.GameContext.DuelRules;
        var states = new[] { player.PlayerState.CurrentState, target.PlayerState.CurrentState };
        var message = player.CurrentMap is null || player.CurrentMap != target.CurrentMap ? PlayerMessage.DuelRequestMustBeOnSameMap
            : rules.IsInMiniGame(player) ? PlayerMessage.NoDuelDuringMiniGame
            : character.State >= HeroState.PlayerKiller2ndStage ? PlayerMessage.NoDuelWhileBeingPlayerKiller
            : targetCharacter.State >= HeroState.PlayerKiller2ndStage ? PlayerMessage.NoDuelWithPlayerKiller
            : player.IsInGuildWar || target.IsInGuildWar ? PlayerMessage.NoDuelDuringGuildWar
            : rules.GetBattleRefusal(player, target) is { } refusal ? refusal
            : !player.GameContext.SelfDefense.CanArrangeDuel(player, target) ? PlayerMessage.NoDuelDuringSelfDefense
            : states.Contains(PlayerState.NpcDialogOpened) ? PlayerMessage.NoDuelWithOpenedNpcDialog
            : states.Any(x => x != PlayerState.EnteredWorld) || !player.IsAlive || !target.IsAlive ? PlayerMessage.NoDuelWithWrongState
            : null;
        if (message is not null)
        {
            player.ShowMessage(message);
            return DuelStartResult.FailedByError;
        }

        var result = player.GameContext.Configuration.DuelConfiguration is not { } settings ? DuelStartResult.FailedByError
            : Math.Min(attributes[Stats.Level], targetAttributes[Stats.Level]) < settings.MinimumCharacterLevel ? DuelStartResult.FailedByTooLowLevel
            : Math.Min(player.Money, target.Money) < settings.EntranceFee ? DuelStartResult.FailedByNotEnoughMoney
            : DuelStartResult.Success;
        if (result != DuelStartResult.Success)
        {
            Show(player, result, target);
        }

        return result;
    }
}
