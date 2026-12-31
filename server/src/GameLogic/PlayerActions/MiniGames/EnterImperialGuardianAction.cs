// <copyright file="EnterImperialGuardianAction.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.MiniGames;

using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.MiniGames;
using HNMO.GameLogic.MiniGames.ImperialGuardian;
using HNMO.GameLogic.Views.Inventory;

/// <summary>
/// Action to enter the imperial guardian event.
/// </summary>
/// <remarks>
/// Each day of the week has its own <see cref="MiniGameDefinition"/>, whose game level is the day
/// (1 = monday, ..., 7 = sunday). From monday to saturday, a Gaion's Order is required to enter,
/// on sunday a Complete Secromicon. Each player needs an own ticket, so the definitions don't define
/// a ticket item. Instead, the ticket is checked and consumed here.
/// </remarks>
public class EnterImperialGuardianAction
{
    private const byte UndefinedTicketSlot = 0xFF;
    private const byte TicketGroup = 14;
    private const short GaionsOrderNumber = 102;
    private const short CompleteSecromiconNumber = 109;
    private const byte OpenAccessTicketGroup = 13;
    private const short OpenAccessTicketNumber = 127;

    private readonly EnterMiniGameAction _enterAction = new();

    /// <summary>
    /// Gets the day of the week of the event (1 = monday, ..., 7 = sunday).
    /// </summary>
    /// <param name="gameContext">The game context.</param>
    /// <param name="eventDefinition">The definition of the event.</param>
    /// <returns>The day of the week.</returns>
    public static byte GetDay(IGameContext gameContext, ImperialGuardianEventDefinition eventDefinition)
    {
        if (eventDefinition.FixedDay is >= 1 and <= ImperialGuardianEventDefinition.Sunday)
        {
            return eventDefinition.FixedDay;
        }

        var dayOfWeek = TimeZoneInfo.ConvertTime(DateTime.UtcNow, gameContext.ServerTimeZone).DayOfWeek;
        return dayOfWeek == DayOfWeek.Sunday ? ImperialGuardianEventDefinition.Sunday : (byte)dayOfWeek;
    }

    /// <summary>
    /// Tries to enter the imperial guardian event.
    /// </summary>
    /// <param name="player">The player.</param>
    public async ValueTask TryEnterAsync(Player player)
    {
        var eventDefinition = ImperialGuardianFeaturePlugIn.GetEventDefinition(player.GameContext);
        var day = GetDay(player.GameContext, eventDefinition);
        var definition = player.GameContext.Configuration.MiniGameDefinitions
            .FirstOrDefault(d => d.Type == MiniGameType.ImperialGuardian && d.GameLevel == day && d.IsAvailable());
        if (definition is null)
        {
            await ShowResultAsync(player, ImperialGuardianEnterResult.NotOpen, day).ConfigureAwait(false);
            return;
        }

        if (eventDefinition.IsPartyRequired && player.Party is null)
        {
            await ShowResultAsync(player, ImperialGuardianEnterResult.PartyRequired, day).ConfigureAwait(false);
            return;
        }

        if (FindTicket(player, day) is not { } ticket)
        {
            await ShowResultAsync(player, ImperialGuardianEnterResult.MissingTicket, day).ConfigureAwait(false);
            return;
        }

        if ((player.Attributes?[Stats.Level] ?? 0) < definition.MinimumCharacterLevel)
        {
            // The client doesn't show a message for this result.
            await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.ImperialGuardianLevelTooLow), definition.MinimumCharacterLevel).ConfigureAwait(false);
            await ShowResultAsync(player, ImperialGuardianEnterResult.CharacterLevelTooLow, day).ConfigureAwait(false);
            return;
        }

        await player.RunPersistenceExclusiveAsync(async () =>
        {
            if (FindTicket(player, day) is not { } currentTicket)
            {
                await ShowResultAsync(player, ImperialGuardianEnterResult.MissingTicket, day).ConfigureAwait(false);
                return;
            }

            if (definition.TicketItem is not null)
            {
                await this._enterAction.TryEnterMiniGameAsync(player, MiniGameType.ImperialGuardian, day, currentTicket.ItemSlot).ConfigureAwait(false);
                return;
            }

            var previousDurability = currentTicket.Durability;
            var previousSlot = currentTicket.ItemSlot;
            await MiniGameTickets.UseAsync(player, currentTicket).ConfigureAwait(false);
            if (currentTicket.Durability >= previousDurability)
            {
                await ShowResultAsync(player, ImperialGuardianEnterResult.MissingTicket, day).ConfigureAwait(false);
                return;
            }

            await this._enterAction.TryEnterMiniGameAsync(player, MiniGameType.ImperialGuardian, day, UndefinedTicketSlot).ConfigureAwait(false);
            if (player.CurrentMiniGame is not ImperialGuardianContext)
            {
                // Entry failed after consuming the fallback ticket: restore it so nobody loses a ticket without entering.
                currentTicket.Durability = previousDurability;
                if (player.Inventory is { } inventory && !inventory.Items.Contains(currentTicket))
                {
                    await inventory.AddItemAsync(previousSlot, currentTicket).ConfigureAwait(false);
                }
                else
                {
                    await player.InvokeViewPlugInAsync<HNMO.GameLogic.Views.Inventory.IItemDurabilityChangedPlugIn>(
                        p => p.ItemDurabilityChangedAsync(currentTicket, false)).ConfigureAwait(false);
                }
            }
        }).ConfigureAwait(false);
    }

    /// <summary>
    /// Finds the ticket which is required to enter the event on the day.
    /// </summary>
    /// <param name="player">The player.</param>
    /// <param name="day">The day of the week.</param>
    /// <returns>The ticket, or <c>null</c> if the player has none.</returns>
    internal static Item? FindTicket(Player player, byte day)
    {
        var ticketNumber = day == ImperialGuardianEventDefinition.Sunday ? CompleteSecromiconNumber : GaionsOrderNumber;
        return FindItem(TicketGroup, ticketNumber)
            ?? (day == ImperialGuardianEventDefinition.Sunday ? FindItem(OpenAccessTicketGroup, OpenAccessTicketNumber) : null);

        Item? FindItem(byte group, short number) => player.Inventory?.Items.FirstOrDefault(item =>
            item.Durability > 0
            && item.Definition is { } definition
            && definition.Group == group
            && definition.Number == number);
    }

    private static ValueTask ShowResultAsync(Player player, ImperialGuardianEnterResult result, byte day)
    {
        return player.InvokeViewPlugInAsync<IImperialGuardianViewPlugIn>(p => p.ShowEnterResultAsync(result, day, 0, ImperialGuardianWeather.Sun, TimeSpan.Zero));
    }
}
