// <copyright file="EnterMiniGameAction.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.MiniGames;

using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Limits;
using HNMO.GameLogic.MiniGames;
using HNMO.GameLogic.PlayerActions.PlayerStore;
using HNMO.GameLogic.PlugIns.PeriodicTasks;
using HNMO.GameLogic.Views.Inventory;
using HNMO.GameLogic.Views.MiniGames;
using HNMO.Persistence;

/// <summary>Brings a player into a mini game.</summary>
public class EnterMiniGameAction
{
    private static readonly (byte Group, short Number) MirrorOfDimensions = (14, 111);
    private static readonly (byte Group, short Number) FreeDoppelgangerTicket = (13, 125);

    /// <summary>Lets the player in if it fulfills all conditions. It pays with a ticket and money.</summary>
    /// <param name="player">The player.</param>
    /// <param name="miniGameType">The type of the mini game.</param>
    /// <param name="gameLevel">The level of the mini game.</param>
    /// <param name="gameTicketInventoryIndex">The slot of the ticket; 0xFF if the client doesn't name any.</param>
    /// <returns>The task.</returns>
    /// <exception cref="InvalidOperationException">The player has no character in the world, or it has no class.</exception>
    /// <remarks>
    /// Unconfirmed: the player isn't told more than the answer, which follows the change of the map; and if there is no way to the
    /// entrance, the ticket and the money come back.
    /// </remarks>
    public ValueTask TryEnterMiniGameAsync(Player player, MiniGameType miniGameType, int gameLevel, byte gameTicketInventoryIndex) => player.RunPersistenceExclusiveAsync(async () =>
    {
        var (result, _) = await EnterAsync(player, miniGameType, gameLevel, gameTicketInventoryIndex).ConfigureAwait(false);
        player.Show<IShowMiniGameEnterResultPlugIn>(x => x.ShowResultAsync(miniGameType, result));
    });

    /// <summary>Lets the player in if it fulfills all conditions, without showing the answer.</summary>
    /// <param name="player">The player.</param>
    /// <param name="miniGameType">The type of the mini game.</param>
    /// <param name="gameLevel">The level of the mini game.</param>
    /// <param name="gameTicketInventoryIndex">The slot of the ticket; 0xFF if the client doesn't name any.</param>
    /// <returns>The answer, and whether it comes from the game itself, and not from the checks before.</returns>
    /// <exception cref="InvalidOperationException">The player has no character in the world, or it has no class.</exception>
    /// <remarks>Only the one who has the turn of the persistence may call it.</remarks>
    internal static async ValueTask<(EnterResult Result, bool IsFromGame)> EnterAsync(Player player, MiniGameType miniGameType, int gameLevel, byte gameTicketInventoryIndex)
    {
        if (player.SelectedCharacter?.CharacterClass is null)
        {
            throw new InvalidOperationException("Without a class nobody can enter a mini game.");
        }

        return await player.GameContext.Restrictions.RefuseInRealmAsync(player, RestrictedAction.Warp).ConfigureAwait(false)
            ? (EnterResult.Failed, false)
            : await TryEnterAsync(player, miniGameType, gameLevel, gameTicketInventoryIndex).ConfigureAwait(false);
    }

    /// <summary>Determines whether a mini game can be entered now.</summary>
    /// <param name="context">The running game.</param>
    /// <param name="definition">The mini game.</param>
    /// <param name="running">The running one, if there is one.</param>
    /// <returns><c>true</c>, if it's open.</returns>
    internal static async ValueTask<bool> IsOpenAsync(IGameContext context, MiniGameDefinition definition, MiniGameContext? running)
        => definition.MapCreationPolicy != MiniGameMapCreationPolicy.Shared
            || running is { IsJoinable: true }
            || (context.PlugInManager.GetStrategy<MiniGameType, IPeriodicMiniGameStartPlugIn>(definition.Type) is { } start
                && await start.GetDurationUntilNextStartAsync(context, definition).ConfigureAwait(false) == TimeSpan.Zero);

    /// <summary>Finds the ticket which a player would give away. A free one is only taken if there is no other.</summary>
    /// <remarks>
    /// The definitions of the Doppelganger event don't name its tickets. There the named one is taken first, also if it's a free one, and the level doesn't matter.
    /// Unconfirmed: without a ticket in the named slot, the one in the lowest slot is taken.
    /// </remarks>
    /// <param name="player">The player.</param>
    /// <param name="definition">The mini game.</param>
    /// <param name="slot">The place of the ticket which the player has chosen.</param>
    /// <returns>The ticket, if there is one.</returns>
    internal static Item? FindTicket(Player player, MiniGameDefinition definition, byte slot)
    {
        var nowUtc = player.GameContext.Clock.UtcNow;
        if (definition.Type == MiniGameType.Doppelganger)
        {
            return player.Inventory?.Items
                .Where(x => x.Durability > 0 && !ItemExpiration.IsExpired(x, nowUtc) && (IsKind(x, MirrorOfDimensions) || IsKind(x, FreeDoppelgangerTicket)))
                .OrderBy(x => x.ItemSlot != slot)
                .ThenBy(x => IsKind(x, FreeDoppelgangerTicket))
                .ThenBy(x => x.ItemSlot)
                .FirstOrDefault();
        }

        if (definition.TicketItem is not { } kind)
        {
            return null;
        }

        return player.Inventory?.Items
            .Where(x => x.Definition == kind && x.Durability > 0 && !ItemExpiration.IsExpired(x, nowUtc) && x.Level == definition.TicketItemLevel)
            .OrderBy(x => x.ItemSlot != slot)
            .ThenBy(x => x.ItemSlot)
            .FirstOrDefault()
            ?? player.GameContext.MiniGameRules.FindFreeTicket(player, definition, slot);
    }

    private static bool IsKind(Item item, (byte Group, short Number) kind) => item.Definition is { } definition && (definition.Group, definition.Number) == kind;

    private static async ValueTask<(EnterResult Result, bool IsFromGame)> TryEnterAsync(Player player, MiniGameType type, int gameLevel, byte ticketSlot)
    {
        var context = player.GameContext;
        if (context.Configuration.MiniGameDefinitions.FirstOrDefault(x => x.Type == type && x.GameLevel == gameLevel && x.IsAvailable(context)) is not { Entrance: { Map: { } map } entrance } definition
            || player is not { SelectedCharacter: { } character, Attributes: { } attributes })
        {
            return (EnterResult.Failed, false);
        }

        var running = context.MiniGames.TryGetRunningMiniGame(definition, player);
        var ticket = FindTicket(player, definition, ticketSlot);
        var (minimum, maximum) = definition.GetLevelRange(player);
        var fee = Math.Max(0, definition.EntranceFee);
        var entry = new MiniGameEntry
        {
            IsAvailable = true,
            IsInMiniGame = player.CurrentMiniGame is not null,
            IsClassRefused = definition.RequiresMasterClass && character.CharacterClass is not { IsMasterClass: true },
            IsBusy = IsBusy(player, type),
            Level = (int)attributes[Stats.Level],
            MinimumLevel = minimum,
            MaximumLevel = maximum,
            FulfillsMapRequirements = running?.SkipMapEntryRequirements is true || !map.TryGetRequirementError(player, out _),
            HasTicket = ticket is not null || (definition.TicketItem is null && type != MiniGameType.Doppelganger),
            Money = player.Money,
            Fee = fee,
            IsRefusedAsOutlaw = !definition.ArePlayerKillersAllowedToEnter && character.State >= HeroState.PlayerKillWarning,
            IsInGuildWar = player.IsInGuildWar,
            IsOpen = await IsOpenAsync(context, definition, running).ConfigureAwait(false),
        };
        var result = entry.Check();
        if (result != EnterResult.Success)
        {
            return (result, false);
        }

        if (await context.MiniGames.GetOrCreateAsync(definition, player).ConfigureAwait(false) is not { } game)
        {
            return (EnterResult.NotOpen, true);
        }

        result = await game.TryEnterAsync(player).ConfigureAwait(false);
        return (result == EnterResult.Success ? await PayAndGoAsync(player, game, game.GetEntrance() ?? entrance, ticket, fee).ConfigureAwait(false) : result, true);
    }

    /// <summary>Checks whether the player does something else.</summary>
    /// <remarks>Without any dialog the player isn't busy, also if the entrance is an NPC.</remarks>
    private static bool IsBusy(Player player, MiniGameType type)
    {
        if (!player.IsAlive || player.DuelRoom is not null || player.HasOfferedItems)
        {
            return true;
        }

        var state = player.PlayerState.CurrentState;
        return state != PlayerState.EnteredWorld && (state != PlayerState.NpcDialogOpened || !IsEntrance(player.OpenedNpc?.Definition.NpcWindow, type));
    }

    private static bool IsEntrance(NpcWindow? window, MiniGameType type) => type switch
    {
        MiniGameType.Kanturu => true,
        MiniGameType.BloodCastle => window == NpcWindow.BloodCastle,
        MiniGameType.DevilSquare => window == NpcWindow.DevilSquare,
        MiniGameType.IllusionTemple => window == NpcWindow.IllusionTemple,
        MiniGameType.Doppelganger => window == NpcWindow.LugardDoppelgangerEntry,
        MiniGameType.ImperialGuardian => window == NpcWindow.JerintGaionEvententry,
        _ => false,
    };

    private static async ValueTask<EnterResult> PayAndGoAsync(Player player, MiniGameContext game, ExitGate entrance, Item? ticket, int fee)
    {
        if (fee > 0 && !player.TryRemoveMoney(fee))
        {
            player.LeaveMiniGame(game);
            return EnterResult.NotEnoughMoney;
        }

        var (isThere, isShown) = (false, false);
        var slot = ticket?.ItemSlot ?? 0;
        int? amount = ticket?.Durability > 1 ? 1 : null;
        TemporaryItem? ticketCopy = null;
        Guid? originalTicketId = null;
        var ticketWasMultiUse = amount is not null;
        var ticketUses = 0;
        var ticketBound = false;
        if (ticket is not null)
        {
            originalTicketId = ticket.GetId();
            ticketUses = amount ?? (int)Math.Max(1, Math.Round(ticket.Durability));
            ticketCopy = new TemporaryItem();
            ticketCopy.AssignValues(ticket);
            ticketCopy.Durability = ticketUses;
            ticketBound = player.GameContext.Restrictions.IsBound(ticket);
        }

        try
        {
            isThere = ticket is null ? await GoAsync().ConfigureAwait(false) : await player.TryGiveAwayAsync(ticket, amount, GoAsync).ConfigureAwait(false);
            if (isThere && game is HostedMiniGame hosted)
            {
                hosted.RecordEntry(player, fee, ticketCopy, originalTicketId, ticketWasMultiUse, ticketUses, ticketBound);
            }
        }
        finally
        {
            if (!isThere)
            {
                player.LeaveMiniGame(game);
                if (fee > 0 && !player.TryRemoveMoney(-fee) && game is HostedMiniGame failedHosted && player.SelectedCharacter is { } ch)
                {
                    MiniGameRefundStore.ForContext(player.GameContext).RecordEntry(
                        failedHosted.RefundInstanceId,
                        ch.Id,
                        player.Account?.LoginName ?? string.Empty,
                        game.Definition.Type,
                        game.Definition.GameLevel,
                        fee,
                        ticketCopy: null,
                        originalTicketItemId: null,
                        ticketWasMultiUse: false,
                        ticketUses: 0,
                        ticketIsBound: false,
                        player.GameContext.Clock.UtcNow,
                        readyForRefund: true);
                    player.ShowMessage(() => player.GetText(
                        $"Your event entry fee ({fee:N0} Zen) is waiting because your Zen is at the limit.",
                        $"Phí vào sự kiện ({fee:N0} Zen) đang được giữ lại do đã đạt giới hạn Zen."));
                }

                if (isShown && player.Inventory?.GetItem(slot) is { } item)
                {
                    ShowTicket(item);
                }
            }
        }

        return isThere ? EnterResult.Success : EnterResult.Failed;

        async ValueTask<bool> GoAsync()
        {
            if (ticket is not null)
            {
                isShown = true;
                ShowTicket(amount is null ? null : ticket);
            }

            if (!game.Definition.AllowParty)
            {
                player.Party?.Remove(player);
            }

            await new CloseStoreAction().CloseStoreAsync(player).ConfigureAwait(false);
            await player.DismissSummonAsync().ConfigureAwait(false);
            await player.MagicEffectList.ClearEffectsAfterDeathAsync().ConfigureAwait(false);
            return await player.WarpToMiniGameAsync(game, entrance).ConfigureAwait(false);
        }

        void ShowTicket(Item? item)
        {
            if (item is null)
            {
                player.Show<IItemRemovedPlugIn>(x => x.RemoveItemAsync(slot));
            }
            else if (amount is null)
            {
                player.Show<IItemAppearPlugIn>(x => x.ItemAppearAsync(item));
                ItemExpirySender.QueueItemExpiry(player, item);
            }
            else
            {
                player.Show<IItemDurabilityChangedPlugIn>(x => x.ItemDurabilityChangedAsync(item, true));
            }
        }
    }
}
