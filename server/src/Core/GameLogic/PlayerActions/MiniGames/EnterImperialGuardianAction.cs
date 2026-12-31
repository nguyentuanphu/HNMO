// <copyright file="EnterImperialGuardianAction.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.MiniGames;

using System.Globalization;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.MiniGames;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Views.Inventory;
using HNMO.GameLogic.Views.MiniGames;

/// <summary>Brings a player into the fortress of the Imperial Guardian.</summary>
public class EnterImperialGuardianAction
{
    private const byte TicketGroup = 14;
    private const short WeekdayTicket = 102;
    private const short SundayTicket = 109;

    private readonly EnterMiniGameAction _action = new();

    /// <summary>Gets the day which is played now.</summary>
    /// <param name="gameContext">The running game, whose time zone counts.</param>
    /// <param name="eventDefinition">The settings, which can fix the day.</param>
    /// <returns>The day, from 1 for Monday to 7 for Sunday.</returns>
    public static byte GetDay(IGameContext gameContext, ImperialGuardianEventDefinition eventDefinition)
    {
        if (eventDefinition.FixedDay is >= 1 and <= ImperialGuardianGame.Sunday)
        {
            return eventDefinition.FixedDay;
        }

        var zone = (gameContext as GameContext)?.ServerTimeZone ?? TimeZoneInfo.Local;
        var day = TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(gameContext.Clock.UtcNow, DateTimeKind.Utc), zone).DayOfWeek;
        return day == DayOfWeek.Sunday ? (byte)ImperialGuardianGame.Sunday : (byte)day;
    }

    /// <summary>Lets the player in if it fulfills all conditions. It pays with one use of its own ticket, after it has really entered.</summary>
    /// <param name="player">The player. If it's already in a mini game, or doesn't talk to the NPC of the entrance, nothing happens.</param>
    /// <returns>The task.</returns>
    /// <remarks>
    /// It doesn't matter whether the feature is switched on; it only has the settings of the game. Of several tickets, the one in the
    /// lowest slot is used, whatever its level is.
    /// </remarks>
    public ValueTask TryEnterAsync(Player player) => player.RunPersistenceExclusiveAsync(async () =>
    {
        if (player.SelectedCharacter?.CharacterClass is null
            || player.CurrentMiniGame is not null
            || player.OpenedNpc?.Definition.NpcWindow != NpcWindow.JerintGaionEvententry
            || player.HasOfferedItems)
        {
            return;
        }

        var context = player.GameContext;
        var settings = new FeaturePlugInContainer(context.PlugInManager).GetPlugIn<ImperialGuardianFeaturePlugIn>()?.Configuration ?? new();
        var day = GetDay(context, settings);
        if (context.Configuration.MiniGameDefinitions.FirstOrDefault(x => x.Type == MiniGameType.ImperialGuardian && x.GameLevel == day && x.IsAvailable(context)) is not { } definition)
        {
            Refuse(ImperialGuardianEnterResult.NotOpen);
            return;
        }

        if (settings.IsPartyRequired && player.Party is null)
        {
            Refuse(ImperialGuardianEnterResult.PartyRequired);
            return;
        }

        if (FindTicket(player, day, context.Clock.UtcNow) is not { } ticket)
        {
            Refuse(ImperialGuardianEnterResult.MissingTicket);
            return;
        }

        var minimum = definition.GetLevelRange(player).Minimum;
        if ((player.Attributes?[Stats.Level] ?? 0) < minimum)
        {
            // The client shows nothing for this answer.
            player.ShowMessage(() => string.Format(CultureInfo.InvariantCulture, PlayerMessage.ImperialGuardianLevelTooLow, minimum));
            Refuse(ImperialGuardianEnterResult.CharacterLevelTooLow);
            return;
        }

        await this._action.TryEnterMiniGameAsync(player, MiniGameType.ImperialGuardian, day, ticket.ItemSlot).ConfigureAwait(false);
        if (definition.TicketItem is null && player.CurrentMiniGame is { } enteredGame)
        {
            if (!await PayAsync(player, ticket).ConfigureAwait(false))
            {
                var safeMap = enteredGame.Map.Definition.SafezoneMap ?? context.Configuration.Maps.FirstOrDefault(x => x.Number == 0);
                if (safeMap?.ExitGates.Where(x => x.IsSpawnGate).ToList().FirstOrDefault() is { } gate)
                {
                    await player.WarpToAsync(gate).ConfigureAwait(false);
                }

                player.LeaveMiniGame(enteredGame);
                Refuse(ImperialGuardianEnterResult.MissingTicket);
                return;
            }
        }

        void Refuse(ImperialGuardianEnterResult result)
            => player.Show<IImperialGuardianViewPlugIn>(x => x.ShowEnterResultAsync(result, day, 0, ImperialGuardianWeather.Sun, TimeSpan.Zero));
    });

    private static Item? FindTicket(Player player, byte day, DateTime nowUtc)
    {
        var number = day == ImperialGuardianGame.Sunday ? SundayTicket : WeekdayTicket;
        return player.Inventory?.Items
            .Where(x => x.Definition is { Group: TicketGroup } kind && kind.Number == number && x.Durability >= 1 && !ItemExpiration.IsExpired(x, nowUtc))
            .MinBy(x => x.ItemSlot);
    }

    private static async ValueTask<bool> PayAsync(Player player, Item ticket)
    {
        var slot = ticket.ItemSlot;
        var isLastUse = ticket.Durability < 2;
        if (!await player.TryUseUpAsync(ticket, isLastUse ? null : 1).ConfigureAwait(false))
        {
            return false;
        }

        if (isLastUse)
        {
            player.Show<IItemRemovedPlugIn>(x => x.RemoveItemAsync(slot));
        }
        else
        {
            player.Show<IItemDurabilityChangedPlugIn>(x => x.ItemDurabilityChangedAsync(ticket, true));
        }

        return true;
    }
}
