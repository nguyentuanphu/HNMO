// <copyright file="EnterMiniGameAction.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.MiniGames;

using HNMO.DataModel;
using HNMO.DataModel.Configuration.Items;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.GuildWar;
using HNMO.GameLogic.MiniGames;
using HNMO.GameLogic.PlayerActions.PlayerStore;
using HNMO.GameLogic.PlugIns.PeriodicTasks;
using HNMO.GameLogic.Views.Inventory;
using HNMO.GameLogic.Views.NPC;

/// <summary>
/// Player action which implements entering a mini game.
/// </summary>
public class EnterMiniGameAction
{
    private const int UndefinedTicketSlot = 0xFF;

    /// <summary>
    /// Tries to enter the mini game event of the specified type and level with the specified ticket item.
    /// </summary>
    /// <param name="player">The player.</param>
    /// <param name="miniGameType">The mini game type.</param>
    /// <param name="gameLevel">The mini game level.</param>
    /// <param name="gameTicketInventoryIndex">The inventory index of the ticket.</param>
    public async ValueTask TryEnterMiniGameAsync(Player player, MiniGameType miniGameType, int gameLevel, byte gameTicketInventoryIndex)
    {
        if (player.SelectedCharacter?.CharacterClass is null)
        {
            throw new InvalidOperationException("Character not selected or initialized.");
        }

        // The availability includes the entrance map, independently of the map requirements
        // below, which a running game may waive for rejoining players.
        var miniGameDefinition = player.GameContext.Configuration.MiniGameDefinitions
            .FirstOrDefault(def => def.Type == miniGameType && def.GameLevel == gameLevel && def.IsAvailable());
        if (miniGameDefinition is null
            || (miniGameDefinition.RequiresMasterClass && !player.SelectedCharacter.CharacterClass.IsMasterClass)
            || player.CurrentMiniGame is not null)
        {
            await ShowRefusalAsync(player, nameof(PlayerMessage.MiniGameEnterFailed)).ConfigureAwait(false);
            await player.InvokeViewPlugInAsync<IShowMiniGameEnterResultPlugIn>(p => p.ShowResultAsync(miniGameType, EnterResult.Failed)).ConfigureAwait(false);
            return;
        }

        if (IsBusy(player, miniGameType))
        {
            // Not while trading, in another NPC dialog, dead or duelling: the ticket and the fee are taken from an
            // inventory which a cancelled trade (or a closed crafting dialog) rolls back, and the warp can't leave
            // these states. The game's own entry NPC (e.g. the Messenger of Archangel) may have its dialog open.
            await ShowRefusalAsync(player, nameof(PlayerMessage.MiniGameEnterFailed)).ConfigureAwait(false);
            await player.InvokeViewPlugInAsync<IShowMiniGameEnterResultPlugIn>(p => p.ShowResultAsync(miniGameType, EnterResult.Failed)).ConfigureAwait(false);
            return;
        }

        var isSpecialCharacter = player.SelectedCharacter.IsSpecialCharacter();
        var characterLevel = player.Attributes![Stats.Level];
        var minLevel = isSpecialCharacter ? miniGameDefinition.MinimumSpecialCharacterLevel : miniGameDefinition.MinimumCharacterLevel;
        var maxLevel = isSpecialCharacter ? miniGameDefinition.MaximumSpecialCharacterLevel : miniGameDefinition.MaximumCharacterLevel;
        var requiresMasterLevel = miniGameDefinition.RequiresMasterClass;
        if (characterLevel < minLevel || (requiresMasterLevel && player.SelectedCharacter?.CharacterClass?.IsMasterClass is not true))
        {
            await ShowRefusalAsync(player, nameof(PlayerMessage.MiniGameCharacterLevelTooLowFormat), minLevel).ConfigureAwait(false);
            await player.InvokeViewPlugInAsync<IShowMiniGameEnterResultPlugIn>(p => p.ShowResultAsync(miniGameType, EnterResult.CharacterLevelTooLow)).ConfigureAwait(false);
            return;
        }

        if (characterLevel > maxLevel)
        {
            await ShowRefusalAsync(player, nameof(PlayerMessage.MiniGameCharacterLevelTooHighFormat), maxLevel).ConfigureAwait(false);
            await player.InvokeViewPlugInAsync<IShowMiniGameEnterResultPlugIn>(p => p.ShowResultAsync(miniGameType, EnterResult.CharacterLevelTooHigh)).ConfigureAwait(false);
            return;
        }

        // The mini game entrance warps the player directly, so the requirements of the map
        // are not checked by the usual warp actions. Some maps require equipped items.
        // A running game may waive them for rejoining players.
        var liveGame = player.GameContext.MiniGames.TryGetRunningMiniGame(miniGameDefinition, null);
        if (miniGameDefinition.Entrance?.Map is { } entranceMap
            && liveGame?.SkipMapEntryRequirements is not true
            && entranceMap.TryGetRequirementError(player, out var requirementError))
        {
            await player.ShowBlueMessageAsync(requirementError).ConfigureAwait(false);
            await player.InvokeViewPlugInAsync<IShowMiniGameEnterResultPlugIn>(p => p.ShowResultAsync(miniGameType, EnterResult.Failed)).ConfigureAwait(false);
            return;
        }

        if (!this.CheckTicketItem(miniGameDefinition, player, gameTicketInventoryIndex, out var ticketItem))
        {
            await ShowRefusalAsync(player, nameof(PlayerMessage.MiniGameTicketRequired)).ConfigureAwait(false);
            await player.InvokeViewPlugInAsync<IShowMiniGameEnterResultPlugIn>(p => p.ShowResultAsync(miniGameType, EnterResult.Failed)).ConfigureAwait(false);
            return;
        }

        if (!this.CheckEntranceFee(miniGameDefinition, player, out var entranceFee))
        {
            await ShowRefusalAsync(player, nameof(PlayerMessage.MiniGameEntranceFeeRequiredFormat), miniGameDefinition.EntranceFee).ConfigureAwait(false);
            await player.InvokeViewPlugInAsync<IShowMiniGameEnterResultPlugIn>(p => p.ShowResultAsync(miniGameType, EnterResult.NotEnoughMoney)).ConfigureAwait(false);
            return;
        }

        if (!this.CheckPlayerKillState(miniGameDefinition, player))
        {
            await ShowRefusalAsync(player, nameof(PlayerMessage.MiniGamePlayerKillersCantEnter)).ConfigureAwait(false);
            await player.InvokeViewPlugInAsync<IShowMiniGameEnterResultPlugIn>(p => p.ShowResultAsync(miniGameType, EnterResult.PlayerKillerCantEnter)).ConfigureAwait(false);
            return;
        }

        if (player.GuildWarContext is { State: GuildWarState.Started or GuildWarState.Requested })
        {
            await ShowRefusalAsync(player, nameof(PlayerMessage.MiniGameNotDuringGuildWar)).ConfigureAwait(false);
            await player.InvokeViewPlugInAsync<IShowMiniGameEnterResultPlugIn>(p => p.ShowResultAsync(miniGameType, EnterResult.Failed)).ConfigureAwait(false);
            return;
        }

        if (miniGameDefinition.MapCreationPolicy == MiniGameMapCreationPolicy.Shared)
        {
            var miniGameStrategy = player.GameContext.PlugInManager.GetStrategy<MiniGameType, IPeriodicMiniGameStartPlugIn>(miniGameDefinition.Type);
            if (miniGameStrategy is not null
                && await miniGameStrategy.GetDurationUntilNextStartAsync(player.GameContext, miniGameDefinition).ConfigureAwait(false) != TimeSpan.Zero
                && !IsJoinableRunningGame(player, miniGameDefinition))
            {
                await ShowRefusalAsync(player, nameof(PlayerMessage.MiniGameNotOpenFormat), miniGameDefinition.Name).ConfigureAwait(false);
                await player.InvokeViewPlugInAsync<IShowMiniGameEnterResultPlugIn>(p => p.ShowResultAsync(miniGameType, EnterResult.NotOpen)).ConfigureAwait(false);
                return;
            }
        }

        var consumedDailyEntry = false;
        var consumedAccountId = Guid.Empty;
        var consumedEntryCount = 0;
        var playerRules = PlugIns.GameplayRules.PlayerRulesPlugIn.For(player.GameContext);
        var ccDailyLimit = playerRules.EventDailyLimitEnabled ? playerRules.EventDailyLimit : 0;
        var ccRealmKey = HNMO.Persistence.ObjectExtensions.GetId(player.GameContext.Configuration).ToString("N");
        if (miniGameType == MiniGameType.ChaosCastle
            && ccDailyLimit > 0
            && player.Account is { IsBot: false } ccAccount)
        {
            consumedAccountId = HNMO.Persistence.ObjectExtensions.GetId(ccAccount);
            if (!EventEntryAndRankingService.Shared.TryConsumeDailyEntry(
                consumedAccountId,
                EventEntryAndRankingService.ChaosCastleEventKey,
                out consumedEntryCount,
                out var usedToday,
                out var loadFailed,
                player.GameContext.ServerTimeZone,
                ccDailyLimit,
                ccRealmKey))
            {
                var isVi = string.Equals(player.Culture?.TwoLetterISOLanguageName, "vi", StringComparison.OrdinalIgnoreCase);
                var msg = loadFailed
                    ? (isVi
                        ? "Tạm thời không kiểm tra được lượt tham gia Hỗn Nguyên Lâu hôm nay. Hãy thử lại sau."
                        : "Daily Chaos Castle entry count is temporarily unavailable. Please try again.")
                    : (isVi
                        ? $"Đã đạt giới hạn tham gia Hỗn Nguyên Lâu hôm nay ({usedToday}/{ccDailyLimit}). Hãy quay lại vào ngày mai."
                        : $"Daily Chaos Castle entry limit reached ({usedToday}/{ccDailyLimit}). Try again tomorrow.");
                await player.ShowBlueMessageAsync(msg).ConfigureAwait(false);
                await player.InvokeViewPlugInAsync<IShowMiniGameEnterResultPlugIn>(p => p.ShowResultAsync(miniGameType, EnterResult.Failed)).ConfigureAwait(false);
                return;
            }

            consumedDailyEntry = true;
        }

        var entrance = miniGameDefinition.Entrance ?? throw new InvalidOperationException("mini game entrance not defined");
        var miniGame = await player.GameContext.MiniGames.GetOrCreateAsync(miniGameDefinition, player).ConfigureAwait(false);

        var enterResult = await miniGame.TryEnterAsync(player).ConfigureAwait(false);
        if (enterResult == EnterResult.Success)
        {
            if (consumedDailyEntry)
            {
                var msg = string.Equals(player.Culture?.TwoLetterISOLanguageName, "vi", StringComparison.OrdinalIgnoreCase)
                    ? $"Lượt Hỗn Nguyên Lâu hôm nay: {consumedEntryCount}/{ccDailyLimit}."
                    : $"Chaos Castle entry {consumedEntryCount}/{ccDailyLimit} today.";
                await player.ShowBlueMessageAsync(msg).ConfigureAwait(false);
            }
            if (entranceFee > 0)
            {
                player.TryRemoveMoney(entranceFee);
            }

            if (ticketItem is not null)
            {
                await MiniGameTickets.UseAsync(player, ticketItem).ConfigureAwait(false);
            }

            if (!miniGameDefinition.AllowParty && player.Party is { } party)
            {
                await party.KickMySelfAsync(player).ConfigureAwait(false);
            }

            await player.MagicEffectList.ClearEffectsAfterDeathAsync().ConfigureAwait(false);

            if (player.ShopStorage?.StoreOpen ?? false)
            {
                var storeCloseAction = new CloseStoreAction();
                await storeCloseAction.CloseStoreAsync(player).ConfigureAwait(false);
            }

            await player.RemoveSummonAsync().ConfigureAwait(false);
            await player.MagicEffectList.ClearEffectsAfterDeathAsync().ConfigureAwait(false);
            await player.WarpToAsync(entrance).ConfigureAwait(false);
        }
        else
        {
            if (consumedDailyEntry)
            {
                EventEntryAndRankingService.Shared.ReleaseDailyEntry(
                    consumedAccountId,
                    EventEntryAndRankingService.ChaosCastleEventKey,
                    player.GameContext.ServerTimeZone,
                    ccRealmKey);
            }

            await player.InvokeViewPlugInAsync<IShowMiniGameEnterResultPlugIn>(p => p.ShowResultAsync(miniGameType, enterResult)).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Internal path allowing a server-side bot to enter an eligible scheduled mini game without requiring
    /// or consuming a ticket item or entrance fee (creates no items). Real players must always use
    /// <see cref="TryEnterMiniGameAsync"/>.
    /// </summary>
    /// <param name="bot">The bot player.</param>
    /// <param name="miniGameDefinition">The mini game definition.</param>
    /// <returns><see langword="true"/> when the bot entered the event.</returns>
    internal async ValueTask<bool> TryEnterBotWithoutTicketOrFeeAsync(Player bot, MiniGameDefinition miniGameDefinition)
    {
        if (bot.Account?.IsBot != true
            || bot.SelectedCharacter?.CharacterClass is null
            || bot.CurrentMiniGame is not null
            || !miniGameDefinition.IsAvailable()
            || (miniGameDefinition.RequiresMasterClass && !bot.SelectedCharacter.CharacterClass.IsMasterClass)
            || IsBusy(bot, miniGameDefinition.Type)
            || !this.CheckPlayerKillState(miniGameDefinition, bot)
            || miniGameDefinition.Entrance is not { } entrance)
        {
            return false;
        }

        var isSpecialCharacter = bot.SelectedCharacter.IsSpecialCharacter();
        var characterLevel = bot.Attributes![Stats.Level];
        var minLevel = isSpecialCharacter ? miniGameDefinition.MinimumSpecialCharacterLevel : miniGameDefinition.MinimumCharacterLevel;
        var maxLevel = isSpecialCharacter ? miniGameDefinition.MaximumSpecialCharacterLevel : miniGameDefinition.MaximumCharacterLevel;
        if (characterLevel < minLevel || characterLevel > maxLevel)
        {
            return false;
        }

        var miniGame = await bot.GameContext.MiniGames.GetOrCreateAsync(miniGameDefinition, bot).ConfigureAwait(false);
        var enterResult = await miniGame.TryEnterAsync(bot).ConfigureAwait(false);
        if (enterResult != EnterResult.Success)
        {
            return false;
        }

        if (!miniGameDefinition.AllowParty && bot.Party is { } party)
        {
            await party.KickMySelfAsync(bot).ConfigureAwait(false);
        }

        await bot.MagicEffectList.ClearEffectsAfterDeathAsync().ConfigureAwait(false);
        await bot.RemoveSummonAsync().ConfigureAwait(false);
        await bot.WarpToAsync(entrance).ConfigureAwait(false);
        return bot.CurrentMiniGame is not null;
    }

    /// <summary>
    /// Shows the reason why the player can't enter the mini game. The client only knows a fixed set of
    /// refusal codes per event, and they don't cover every case the server checks - so the reason is
    /// told in plain words, by the npc the player is talking to, or as a system message when the entry
    /// was requested without an open npc dialog.
    /// </summary>
    /// <param name="player">The player which tried to enter.</param>
    /// <param name="messageKey">The resource key of the reason, see <see cref="PlayerMessage"/>.</param>
    /// <param name="arguments">The format arguments of the message.</param>
    private static async ValueTask ShowRefusalAsync(Player player, string messageKey, params object?[] arguments)
    {
        var reason = player.GetLocalizedMessage(messageKey, arguments);
        if (player.OpenedNpc is { } npc)
        {
            await player.InvokeViewPlugInAsync<IShowMessageOfObjectPlugIn>(p => p.ShowMessageOfObjectAsync(reason, npc)).ConfigureAwait(false);
        }
        else
        {
            await player.ShowBlueMessageAsync(reason).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Determines whether a running game of the definition exists which players may
    /// still join, e.g. to rejoin an ongoing event.
    /// </summary>
    /// <param name="player">The player.</param>
    /// <param name="miniGameDefinition">The mini game definition.</param>
    /// <returns><c>true</c> if a joinable game is running; otherwise, <c>false</c>.</returns>
    private static bool IsJoinableRunningGame(Player player, MiniGameDefinition miniGameDefinition)
    {
        return player.GameContext.MiniGames.TryGetRunningMiniGame(miniGameDefinition, null)?.IsJoinable is true;
    }

    private bool CheckPlayerKillState(MiniGameDefinition miniGameDefinition, Player player)
    {
        if (miniGameDefinition.ArePlayerKillersAllowedToEnter)
        {
            return true;
        }

        // As in the Season 6/9 server suites, outlaws of every stage (the Warning stage included) can't enter.
        return player.SelectedCharacter?.State < HeroState.PlayerKillWarning;
    }

    private bool CheckTicketItem(MiniGameDefinition miniGameDefinition, Player player, byte gameTicketInventoryIndex, out Item? ticketItem)
    {
        ticketItem = null;

        if (miniGameDefinition.TicketItem is not { } ticketItemDefinition)
        {
            return true;
        }

        if (gameTicketInventoryIndex != UndefinedTicketSlot)
        {
            ticketItem = player.Inventory?.GetItem(gameTicketInventoryIndex);
            if (this.IsValidTicket(ticketItem, ticketItemDefinition, miniGameDefinition))
            {
                return true;
            }
        }

        foreach (var candidateItem in player.Inventory?.FindItemsByDefinition(ticketItemDefinition) ?? Enumerable.Empty<Item>())
        {
            if (this.IsValidTicket(candidateItem, ticketItemDefinition, miniGameDefinition))
            {
                ticketItem = candidateItem;
                return true;
            }
        }

        // The regular ticket is preferred, because the free ticket is usually bought.
        ticketItem = FreeTicketItems.Find(player, miniGameDefinition, gameTicketInventoryIndex);
        return ticketItem is not null;
    }

    private bool IsValidTicket(Item? ticketItem, ItemDefinition requiredItemDefinition, MiniGameDefinition miniGameDefinition)
    {
        return ticketItem is not null
            && requiredItemDefinition.Equals(ticketItem.Definition)
            && ticketItem.Durability > 0
            && ticketItem.Level == miniGameDefinition.TicketItemLevel;
    }

    /// <summary>
    /// Determines whether the player is busy with something else: dead, duelling (or watching a duel), trading,
    /// or in the dialog of an NPC which isn't the entry NPC of the mini game.
    /// </summary>
    /// <param name="player">The player.</param>
    /// <param name="miniGameType">The type of the mini game the player wants to enter.</param>
    /// <returns><c>true</c>, if the player can't enter now.</returns>
    internal static bool IsBusy(Player player, MiniGameType miniGameType)
    {
        if (!player.IsAlive || player.DuelRoom is not null)
        {
            return true;
        }

        var state = player.PlayerState.CurrentState;
        if (state == PlayerState.EnteredWorld)
        {
            return false;
        }

        return state != PlayerState.NpcDialogOpened || !IsEntryNpcOpened(player, miniGameType);
    }

    private static bool IsEntryNpcOpened(Player player, MiniGameType miniGameType)
    {
        if (player.OpenedNpc?.Definition is not { } npc)
        {
            return false;
        }

        return (miniGameType, npc.NpcWindow) switch
        {
            (MiniGameType.BloodCastle, NpcWindow.BloodCastle) => true,
            (MiniGameType.DevilSquare, NpcWindow.DevilSquare) => true,
            (MiniGameType.IllusionTemple, NpcWindow.IllusionTemple) => true,
            (MiniGameType.Doppelganger, NpcWindow.LugardDoppelgangerEntry) => true,
            (MiniGameType.ImperialGuardian, NpcWindow.JerintGaionEvententry) => true,

            // The Kanturu entry is only accepted from the gateway NPC (KanturuEnterRequestHandlerPlugIn).
            (MiniGameType.Kanturu, _) => true,
            _ => false,
        };
    }

    private bool CheckEntranceFee(MiniGameDefinition miniGameDefinition, Player player, out int entranceFee)
    {
        entranceFee = Math.Max(miniGameDefinition.EntranceFee, 0);
        return entranceFee <= player.Money;
    }
}