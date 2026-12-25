// <copyright file="BotTestScript.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Bots.TestRuns;

using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Configuration.Quests;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.MiniGames;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlayerActions;
using HNMO.GameLogic.PlayerActions.Items;
using HNMO.GameLogic.PlayerActions.MiniGames;
using HNMO.GameLogic.PlayerActions.Quests;
using HNMO.GameLogic.PlayerActions.Trade;
using HNMO.GameLogic.Views.Trade;
using HNMO.Pathfinding;
using HNMO.Persistence;

/// <summary>
/// Plays what the bots of a test run don't do by themselves, or hardly ever: a trade between two of them, a mix, a quest, an event. It uses the
/// actions behind the packets of a player and looks afterwards whether everything is where it belongs.
/// </summary>
/// <remarks>
/// A bot is taken out of its own play for that moment (<see cref="BotPlayer.IsPaused"/>). A fault is written down, and the run
/// goes on.
/// </remarks>
internal sealed class BotTestScript(BotTestWorld world, IReadOnlyList<BotTestParticipant> bots, TimeSpan duration)
{
    private const int TalkRange = 3;
    private const string NotTried = "";

    /// <summary>The first level which only the chaos machine raises.</summary>
    private const byte MixedLevel = 9;
    private const int MaximumEventGuests = 10;

    /// <summary>These ones are entered with a ticket, alone or with others, and need nothing else.</summary>
    private static readonly MiniGameType[] EventTypes = [MiniGameType.DevilSquare, MiniGameType.BloodCastle, MiniGameType.ChaosCastle];

    private static readonly TimeSpan PausePatience = TimeSpan.FromSeconds(10);

    /// <summary>The exit countdown and the way home, after the game itself.</summary>
    private static readonly TimeSpan EventEndPatience = TimeSpan.FromMinutes(3);

    private readonly TimeSpan _betweenTries = TimeSpan.FromTicks(Math.Clamp((duration / 10).Ticks, TimeSpan.FromSeconds(20).Ticks, TimeSpan.FromMinutes(5).Ticks));
    private readonly HashSet<MiniGameDefinition> _triedEvents = [];
    private readonly TradeRequestAction _tradeRequest = new();
    private readonly TradeAcceptAction _tradeAccept = new();
    private readonly TradeMoneyAction _tradeMoney = new();
    private readonly TradeButtonAction _tradeButton = new();
    private readonly TradeCancelAction _tradeCancel = new();
    private readonly MoveItemAction _moveItem = new();
    private readonly TalkNpcAction _talk = new();
    private readonly CloseNpcDialogAction _closeDialog = new();
    private readonly QuestStartAction _questStart = new();
    private readonly QuestClientAction _questClient = new();
    private readonly QuestCompletionAction _questCompletion = new();
    private readonly QuestCancelAction _questCancel = new();
    private readonly EnterMiniGameAction _enterEvent = new();
    private RunningEvent? _event;

    /// <summary>
    /// Tries the next thing of each part.
    /// </summary>
    /// <param name="elapsed">How long the run took so far.</param>
    /// <param name="cancellationToken">Ends the run.</param>
    /// <returns>The task.</returns>
    public async ValueTask PlayAsync(TimeSpan elapsed, CancellationToken cancellationToken)
    {
        await this.TryAsync(BotTestParts.Events, () => this.PlayEventAsync(cancellationToken)).ConfigureAwait(false);
        if (cancellationToken.IsCancellationRequested)
        {
            return;
        }

        // Two bots at a time, so that the others go on hunting.
        var free = bots.Where(bot => bot.NextTry <= elapsed && IsFree(bot.Bot)).OrderBy(bot => bot.NextTry).Take(2).ToList();
        foreach (var bot in free)
        {
            bot.NextTry = elapsed + this._betweenTries;
        }

        if (free.Count == 2)
        {
            await this.TryAsync(BotTestParts.Trade, () => this.PlayTradeAsync(free[0].Bot!, free[1].Bot!, cancellationToken)).ConfigureAwait(false);
        }

        foreach (var bot in free.Take(1))
        {
            await this.TryAsync(BotTestParts.ChaosMachine, () => this.PlayMixAsync(bot.Bot!, cancellationToken)).ConfigureAwait(false);
        }

        foreach (var bot in free)
        {
            await this.TryAsync(BotTestParts.Quests, () => this.PlayQuestAsync(bot, cancellationToken)).ConfigureAwait(false);
        }
    }

    private static bool IsFree(BotPlayer? bot)
        => bot is { IsAlive: true, IsPaused: false, IsOnShoppingTrip: false, IsOnChaosMachineTrip: false, CurrentMiniGame: null, CurrentMap: not null, SelectedCharacter: not null, Inventory: not null, AwaitsMasterRestart: false, AwaitsFaultRestart: false }
           && bot.PlayerState.CurrentState == PlayerState.EnteredWorld;

    private static string Describe(Item item)
        => $"{item.Definition?.Group}-{item.Definition?.Number}+{item.Level}/{item.ItemOptions.Count}/{item.Durability:0}/{item.Serial}";

    private static List<string> DescribeItems(params ReadOnlySpan<BotPlayer> players)
    {
        var result = new List<string>();
        foreach (var player in players)
        {
            result.AddRange(player.Inventory!.Items.Select(Describe));
            result.AddRange(player.TemporaryStorage?.Items.Select(Describe) ?? []);
        }

        result.Sort(StringComparer.Ordinal);
        return result;
    }

    private static async ValueTask<bool> GoToAsync(BotPlayer bot, GameMapDefinition map, Point place)
    {
        await bot.WarpToAsync(new ExitGate { Map = map, X1 = place.X, X2 = place.X, Y1 = place.Y, Y2 = place.Y }).ConfigureAwait(false);
        return bot.CurrentMap?.Definition.Number == map.Number && bot.PlayerState.CurrentState == PlayerState.EnteredWorld;
    }

    private async ValueTask TryAsync(BotTestParts part, Func<ValueTask> play)
    {
        if (!world.Parts.HasFlag(part))
        {
            return;
        }

        try
        {
            await play().ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            world.Problems.Add(true, part.ToString(), "The test itself failed", "The test itself failed", ex);
        }
    }

    /// <summary>
    /// Takes a bot out of its own play.
    /// </summary>
    /// <param name="bot">The bot.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>Lets it go on when it is disposed; <c>null</c> when it can't be used now.</returns>
    private static async ValueTask<Pause?> PauseAsync(BotPlayer bot, CancellationToken cancellationToken)
    {
        if (!IsFree(bot))
        {
            return null;
        }

        var pause = new Pause(bot);
        try
        {
            await bot.StopWalkingAsync().ConfigureAwait(false);

            // What it is doing at this very moment ends first.
            var end = DateTime.UtcNow + PausePatience;
            while (bot.IsNavigating && DateTime.UtcNow < end)
            {
                await Task.Delay(50, cancellationToken).ConfigureAwait(false);
            }

            // So does what it has planned for this place, like a sale to the merchant next to it.
            await bot.RunPersistenceExclusiveAsync(bot.DrainPendingBotActionsAsync, cancellationToken).ConfigureAwait(false);
            if (!bot.IsNavigating && bot.IsAlive && bot.CurrentMap is not null && bot.PlayerState.CurrentState == PlayerState.EnteredWorld)
            {
                await bot.StopWalkingAsync().ConfigureAwait(false);
                return pause;
            }
        }
        catch
        {
            pause.Dispose();
            throw;
        }

        pause.Dispose();
        return null;
    }

    private async ValueTask PlayTradeAsync(BotPlayer giver, BotPlayer taker, CancellationToken cancellationToken)
    {
        using var firstPause = await PauseAsync(giver, cancellationToken).ConfigureAwait(false);
        using var secondPause = await PauseAsync(taker, cancellationToken).ConfigureAwait(false);
        if (firstPause is null || secondPause is null
            || giver.SelectedCharacter?.CharacterClass?.HomeMap is not { } town
            || BotTestWorld.FindStart(town) is not { } place
            || !await GoToAsync(giver, town, place).ConfigureAwait(false)
            || !await GoToAsync(taker, town, place).ConfigureAwait(false))
        {
            return;
        }

        if (giver.Money <= 0 && !giver.TryAddMoney(1000))
        {
            return;
        }

        var item = giver.Inventory!.Items
            .Where(i => i.ItemSlot > InventoryConstants.LastEquippableItemSlotIndex && i.Definition is { IsTradable: true } && taker.Inventory!.CheckInvSpace(i) is not null)
            .SelectRandom();
        var offered = item is null ? null : Describe(item);
        var itemsBefore = DescribeItems(giver, taker);
        var takerItemsBefore = DescribeItems(taker);
        var (giverMoney, takerMoney) = (giver.Money, taker.Money);
        var room = Math.Max(0, (long)world.Configuration.MaximumInventoryMoney - takerMoney);
        var zen = (int)Math.Min(Math.Max(1, giverMoney / 10), room);
        var fault = await this.TradeAsync(giver, taker, item, (uint)zen).ConfigureAwait(false);
        if (fault is not null)
        {
            // Whoever still has the window open gets the own things back, as when a player closes it.
            await this._tradeCancel.CancelTradeAsync(giver).ConfigureAwait(false);
            await this._tradeCancel.CancelTradeAsync(taker).ConfigureAwait(false);
        }

        var itemsAfter = DescribeItems(giver, taker);
        var takerItemsAfter = DescribeItems(taker);
        var isWrong = false;
        if (!itemsAfter.SequenceEqual(itemsBefore, StringComparer.Ordinal))
        {
            isWrong = true;
            var missing = string.Join(", ", itemsBefore.Except(itemsAfter, StringComparer.Ordinal));
            var added = string.Join(", ", itemsAfter.Except(itemsBefore, StringComparer.Ordinal));
            world.PartLog.Fail(BotTestParts.Trade, giver, "The two bots don't have the same items as before the trade", $"missing: {missing}; new: {added}");
        }

        if ((long)giver.Money + taker.Money != (long)giverMoney + takerMoney)
        {
            isWrong = true;
            world.PartLog.Fail(BotTestParts.Trade, giver, "The two bots don't have the same zen as before the trade", $"{(long)giverMoney + takerMoney} before, {(long)giver.Money + taker.Money} after");
        }

        if (fault is not null)
        {
            world.PartLog.Fail(BotTestParts.Trade, giver, fault, $"with {taker.Name}, {offered ?? "no item"}, {zen} zen");
        }
        else if (!isWrong && (taker.Money != takerMoney + zen || (offered is not null && takerItemsAfter.Count != takerItemsBefore.Count + 1)))
        {
            world.PartLog.Fail(BotTestParts.Trade, giver, "The trade ended, but the item or the zen didn't change hands", $"with {taker.Name}, {offered ?? "no item"}, {zen} zen");
        }
        else if (!isWrong)
        {
            world.PartLog.Work(BotTestParts.Trade, giver.Name);
            world.PartLog.Work(BotTestParts.Trade, taker.Name);
        }
        else
        {
            // Written down above.
        }
    }

    /// <summary>One trade from the request to the end.</summary>
    /// <returns>The step which didn't work, or <c>null</c>.</returns>
    private async ValueTask<string?> TradeAsync(BotPlayer giver, BotPlayer taker, Item? item, uint zen)
    {
        if (!await this._tradeRequest.RequestTradeAsync(giver, taker).ConfigureAwait(false))
        {
            return "The trade request was refused";
        }

        await this._tradeAccept.HandleTradeAcceptAsync(taker, true).ConfigureAwait(false);
        if (giver.PlayerState.CurrentState != PlayerState.TradeOpened || taker.PlayerState.CurrentState != PlayerState.TradeOpened)
        {
            return "The trade didn't open";
        }

        if (item is not null)
        {
            if (giver.TemporaryStorage?.CheckInvSpace(item) is not { } slot)
            {
                return "The trade window has no room for one item";
            }

            await this._moveItem.MoveItemAsync(giver, item.ItemSlot, Storages.Inventory, slot, Storages.Trade).ConfigureAwait(false);
            if (!giver.TemporaryStorage.Items.Contains(item))
            {
                return "The item couldn't be put into the trade";
            }
        }

        await this._tradeMoney.TradeMoneyAsync(giver, zen).ConfigureAwait(false);
        if (giver.TradingMoney != zen)
        {
            return "The zen couldn't be put into the trade";
        }

        await this._tradeButton.TradeButtonChangedAsync(giver, TradeButtonState.Checked).ConfigureAwait(false);
        await this._tradeButton.TradeButtonChangedAsync(taker, TradeButtonState.Checked).ConfigureAwait(false);
        return giver.PlayerState.CurrentState == PlayerState.EnteredWorld && taker.PlayerState.CurrentState == PlayerState.EnteredWorld
            ? null
            : "The trade didn't end when both had agreed";
    }

    /// <summary>
    /// Mixes a worn piece from +9 to +10. Hardly a bot ever has one with luck and the jewels for it, so the test makes it one.
    /// </summary>
    private async ValueTask PlayMixAsync(BotPlayer bot, CancellationToken cancellationToken)
    {
        if (BotChaosMachineHandler.GetChaosMachine(world.Configuration) is not { } goblin
            || BotChaosMachineHandler.FindUpgradeCrafting(goblin, MixedLevel) is not { SimpleCraftingSettings: { } settings }
            || this.FindPlace(goblin) is not var (map, npcPlace))
        {
            return;
        }

        using var pause = await PauseAsync(bot, cancellationToken).ConfigureAwait(false);
        var piece = bot.Inventory!.Items
            .Where(i => i.ItemSlot < InventoryConstants.EquippableSlotsCount && i.Level <= MixedLevel && i.Definition is { } definition
                && BotGearPlanner.IsPlannedGear(definition, includeShields: true)
                && definition.MaximumItemLevel > MixedLevel
                && (BotJewelHandler.HasLuck(i) || FindLuck(definition) is not null)
                && CanWearMixed(bot, i))
            .SelectRandom();
        if (pause is null || piece is null
            || BotChaosMachineHandler.FindStandingPoint(new GameMapTerrain(map), npcPlace, TalkRange) is not { } place
            || !await GoToAsync(bot, map, place).ConfigureAwait(false))
        {
            return;
        }

        if (bot.CurrentMap!.GetNpcsInRange(npcPlace, TalkRange).FirstOrDefault(n => Equals(n.Definition, goblin)) is not { } npc)
        {
            world.PartLog.Fail(BotTestParts.ChaosMachine, bot, "The chaos machine isn't where the game data says", $"{map.Name}");
            return;
        }

        if (!BotJewelHandler.HasLuck(piece))
        {
            var luck = bot.PersistenceContext.CreateNew<ItemOptionLink>();
            luck.ItemOption = FindLuck(piece.Definition!);
            piece.ItemOptions.Add(luck);
        }

        piece.Level = MixedLevel;
        foreach (var requirement in settings.RequiredItems.Where(r => r.PossibleItems.Count > 0))
        {
            for (var i = 0; i < requirement.MinimumAmount; i++)
            {
                await this.TryGiveAsync(bot, requirement.PossibleItems.First(), 0).ConfigureAwait(false);
            }
        }

        // The tax of a castle can come on top.
        var price = BotChaosMachineHandler.GetHighestPrice(settings) * 2;
        if (bot.Money < price)
        {
            bot.TryAddMoney((int)(price - bot.Money));
        }

        if (BotChaosMachineHandler.PlanMix(bot, goblin, piece) is not { } plan)
        {
            // No room in the bag.
            return;
        }

        var (item, slot, level, zen) = (plan.Item, plan.Item.ItemSlot, plan.Item.Level, bot.Money);
        if (!await BotChaosMachineHandler.MixAtAsync(bot, npc, plan).ConfigureAwait(false))
        {
            return;
        }

        var survived = bot.Inventory.Items.Contains(item);
        if (bot.Money >= zen)
        {
            world.PartLog.Fail(BotTestParts.ChaosMachine, bot, "A mix cost no zen", item.ToString());
        }
        else if (survived && (item.Level != level + 1 || item.ItemSlot != slot))
        {
            world.PartLog.Fail(BotTestParts.ChaosMachine, bot, "A mix gave the piece back, but not one level higher or not at its place", $"{item}, {level} before, slot {slot} before, {item.ItemSlot} after");
        }
        else
        {
            // Better, or gone: both are how it should be.
        }
    }

    private static bool CanWearMixed(BotPlayer bot, Item piece)
    {
        var mixed = BotGearPlanner.UpgradedCopy(piece);
        mixed.Level = MixedLevel + 1;
        return BotGearPlanner.MeetsRequirementsOnBaseStats(bot, mixed);
    }

    private static IncreasableItemOption? FindLuck(ItemDefinition definition)
        => definition.PossibleItemOptions.SelectMany(options => options.PossibleOptions).FirstOrDefault(option => option.OptionType == ItemOptionTypes.Luck);

    private (GameMapDefinition Map, Point Place)? FindPlace(MonsterDefinition npc)
        => world.Configuration.Maps.Where(map => map.IsActive)
            .SelectMany(map => map.MonsterSpawns.Where(spawn => spawn.SpawnTrigger == SpawnTrigger.Automatic && Equals(spawn.MonsterDefinition, npc)).Select(spawn => (map, GetPlace(spawn))))
            .Cast<(GameMapDefinition, Point)?>()
            .FirstOrDefault();

    private static Point GetPlace(MonsterSpawnArea spawn) => new((byte)((spawn.X1 + spawn.X2) / 2), (byte)((spawn.Y1 + spawn.Y2) / 2));

    private async ValueTask PlayQuestAsync(BotTestParticipant participant, CancellationToken cancellationToken)
    {
        if (participant.Bot is not { } bot || this.FindQuest(participant, bot) is not var (npcDefinition, quest, map, npcPlace))
        {
            return;
        }

        using var pause = await PauseAsync(bot, cancellationToken).ConfigureAwait(false);
        if (pause is null)
        {
            return;
        }

        participant.TriedQuests.Add(quest.GetId());
        var name = $"{quest.Name}, {quest.Group}:{quest.Number}, {npcDefinition.Designation}";
        if (BotChaosMachineHandler.FindStandingPoint(new GameMapTerrain(map), npcPlace, TalkRange) is not { } place
            || !await GoToAsync(bot, map, place).ConfigureAwait(false))
        {
            world.PartLog.Fail(BotTestParts.Quests, bot, "Nobody can stand next to the NPC of a quest", name);
            return;
        }

        if (bot.CurrentMap!.GetNpcsInRange(npcPlace, TalkRange).FirstOrDefault(n => Equals(n.Definition, npcDefinition)) is not { } npc)
        {
            world.PartLog.Fail(BotTestParts.Quests, bot, "The NPC of a quest isn't where the game data says", name);
            return;
        }

        if (quest.RequiredStartMoney > bot.Money)
        {
            bot.TryAddMoney(quest.RequiredStartMoney - bot.Money);
        }

        var fault = await this.PlayQuestAtNpcAsync(bot, npc, quest).ConfigureAwait(false);
        if (fault is not null && bot.GetQuestState(quest.Group)?.ActiveQuest is { } active)
        {
            await this._questCancel.CancelQuestAsync(bot, active.Group, active.Number).ConfigureAwait(false);
        }

        if (bot.PlayerState.CurrentState == PlayerState.NpcDialogOpened)
        {
            await this._closeDialog.CloseNpcDialogAsync(bot).ConfigureAwait(false);
        }

        if (fault is null)
        {
            world.PartLog.Work(BotTestParts.Quests, bot.Name);
        }
        else if (fault != NotTried)
        {
            world.PartLog.Fail(BotTestParts.Quests, bot, fault, name);
        }
        else
        {
            // Another bot may have room for it.
        }
    }

    /// <summary>One quest from the start to the reward. What it asks for is given to the bot; only the steps are tried.</summary>
    /// <returns>The step which didn't work, or <c>null</c>; <see cref="NotTried"/> when the bot has no room.</returns>
    private async ValueTask<string?> PlayQuestAtNpcAsync(BotPlayer bot, NonPlayerCharacter npc, QuestDefinition quest)
    {
        await this._talk.TalkToNpcAsync(bot, npc).ConfigureAwait(false);
        if (!ReferenceEquals(bot.OpenedNpc, npc))
        {
            return "The NPC of a quest didn't open";
        }

        await this._questStart.StartQuestAsync(bot, quest.Group, quest.Number).ConfigureAwait(false);
        if (bot.GetQuestState(quest.Group) is not { ActiveQuest: { } activeQuest } state || !Equals(activeQuest, quest))
        {
            return "A quest which fits the bot didn't start";
        }

        var given = new List<Item>();
        foreach (var requirement in quest.RequiredItems.Where(r => r.Item is not null))
        {
            for (var i = 0; i < requirement.MinimumNumber; i++)
            {
                if (await this.TryGiveAsync(bot, requirement.Item!, requirement.GetRequiredItemLevel() ?? 0).ConfigureAwait(false) is not { } item)
                {
                    // A full bag is no fault of the quest.
                    foreach (var useless in given)
                    {
                        await bot.Inventory!.RemoveItemAsync(useless).ConfigureAwait(false);
                    }

                    await this._questCancel.CancelQuestAsync(bot, quest.Group, quest.Number).ConfigureAwait(false);
                    return NotTried;
                }

                given.Add(item);
            }
        }

        foreach (var requirement in quest.RequiredMonsterKills)
        {
            if (state.RequirementStates.FirstOrDefault(s => Equals(s.Requirement, requirement)) is not { } kills)
            {
                kills = bot.PersistenceContext.CreateNew<QuestMonsterKillRequirementState>();
                kills.Requirement = requirement;
                state.RequirementStates.Add(kills);
            }

            kills.KillCount = requirement.MinimumNumber;
        }

        this._questClient.ClientAction(bot, quest.Group, quest.Number);
        var classBefore = bot.SelectedCharacter!.CharacterClass;
        var moneyBefore = bot.Money;
        await this._questCompletion.CompleteQuestAsync(bot, quest.Group, quest.Number).ConfigureAwait(false);
        if (state.ActiveQuest is not null || !Equals(state.LastFinishedQuest, quest))
        {
            return "A quest with everything it asks for couldn't be handed in";
        }

        if (given.Any(item => bot.Inventory!.Items.Contains(item)))
        {
            return "A quest was handed in, but the items it asked for are still there";
        }

        var reward = quest.Rewards.Where(r => r.RewardType == QuestRewardType.Money).Sum(r => (long)r.Value);
        if (bot.Money != Math.Min(moneyBefore + reward, Math.Max(moneyBefore, world.Configuration.MaximumInventoryMoney)))
        {
            return "A quest didn't pay the zen it promises";
        }

        return quest.Rewards.Any(r => r.RewardType == QuestRewardType.CharacterEvolutionFirstToSecond) && Equals(classBefore, bot.SelectedCharacter.CharacterClass)
            ? "A quest which gives the second class didn't give it"
            : null;
    }

    private (MonsterDefinition Npc, QuestDefinition Quest, GameMapDefinition Map, Point Place)? FindQuest(BotTestParticipant participant, BotPlayer bot)
    {
        var level = bot.Level;
        foreach (var map in world.Configuration.Maps.Where(map => map.IsActive))
        {
            foreach (var spawn in map.MonsterSpawns.Where(s => s is { SpawnTrigger: SpawnTrigger.Automatic, MonsterDefinition: { IsActive: true, Quests.Count: > 0 } }))
            {
                var npc = spawn.MonsterDefinition!;
                var quest = npc.Quests
                    .Where(q => !participant.TriedQuests.Contains(q.GetId())
                        && (q.QualifiedCharacter is null || Equals(q.QualifiedCharacter, bot.SelectedCharacter?.CharacterClass))
                        && q.MinimumCharacterLevel <= level
                        && (q.MaximumCharacterLevel == 0 || q.MaximumCharacterLevel >= level)
                        && bot.GetQuestState(q.Group) is var state
                        && state?.ActiveQuest is null
                        && !state.HasFinishedForGood(q)
                        && !q.EvolvesIntoInactiveClass(bot)

                        // The third class comes with a new login, which the bots do by themselves (see BotMasterHandler).
                        && q.Rewards.All(r => r.RewardType is not (QuestRewardType.CharacterEvolutionSecondToThird or QuestRewardType.GensAttribution)
                            && r.ItemReward?.Definition is null or { IsActive: true }))
                    .OrderBy(q => q.Group)
                    .ThenBy(q => q.Number)
                    .FirstOrDefault();
                if (quest is not null)
                {
                    return (npc, quest, map, GetPlace(spawn));
                }
            }
        }

        return null;
    }

    private async ValueTask<Item?> TryGiveAsync(BotPlayer bot, ItemDefinition definition, byte level)
    {
        var item = bot.PersistenceContext.CreateNew<Item>();
        item.Definition = definition;
        item.Level = level;
        item.SetFullDurability();
        item.EnsureSerial();
        if (await bot.Inventory!.AddItemAsync(item).ConfigureAwait(false))
        {
            return item;
        }

        await bot.PersistenceContext.DeleteAsync(item).ConfigureAwait(false);
        return null;
    }

    private async ValueTask PlayEventAsync(CancellationToken cancellationToken)
    {
        if (this._event is { } running)
        {
            this.LookAtEvent(running);
            return;
        }

        foreach (var definition in world.Configuration.MiniGameDefinitions
            .Where(d => EventTypes.Contains(d.Type) && !this._triedEvents.Contains(d) && d.IsAvailable() && d.Entrance is not null)
            .OrderBy(d => this._triedEvents.Count(tried => tried.Type == d.Type))
            .ThenByDescending(d => d.GameLevel))
        {
            var needed = Math.Max(definition.MinimumPlayerCount, definition.Type == MiniGameType.ChaosCastle ? ChaosCastleContext.DefaultMinimumPlayerCount : 1);

            // At least half of the bots stay outside: an event lasts long, and the other parts need them.
            var guests = bots.Where(bot => IsFree(bot.Bot) && MayEnter(definition, bot.Bot!)).Take(Math.Min(Math.Min(MaximumEventGuests, definition.MaximumPlayerCount), Math.Max(needed, bots.Count / 2))).ToList();
            if (guests.Count < needed)
            {
                continue;
            }

            this._triedEvents.Add(definition);
            await this.EnterEventAsync(definition, guests, needed, cancellationToken).ConfigureAwait(false);
            return;
        }
    }

    private static bool MayEnter(MiniGameDefinition definition, BotPlayer bot)
    {
        var isSpecial = bot.SelectedCharacter!.IsSpecialCharacter();
        var minimum = isSpecial ? definition.MinimumSpecialCharacterLevel : definition.MinimumCharacterLevel;
        var maximum = isSpecial ? definition.MaximumSpecialCharacterLevel : definition.MaximumCharacterLevel;
        return bot.Level >= minimum && bot.Level <= maximum
            && (!definition.RequiresMasterClass || bot.SelectedCharacter!.CharacterClass?.IsMasterClass is true)
            && definition.Entrance?.Map?.TryGetRequirementError(bot, out _) is not true;
    }

    private async ValueTask EnterEventAsync(MiniGameDefinition definition, IReadOnlyList<BotTestParticipant> guests, int needed, CancellationToken cancellationToken)
    {
        var name = $"{definition.Name} {definition.GameLevel}";
        var inside = new List<BotTestParticipant>();
        foreach (var guest in guests)
        {
            if (guest.Bot is not { } bot)
            {
                continue;
            }

            using var pause = await PauseAsync(bot, cancellationToken).ConfigureAwait(false);
            if (pause is null
                || (definition.TicketItem is { } ticket && await this.TryGiveAsync(bot, ticket, (byte)definition.TicketItemLevel).ConfigureAwait(false) is null)
                || (definition.EntranceFee > bot.Money && !bot.TryAddMoney(definition.EntranceFee - bot.Money)))
            {
                continue;
            }

            await this._enterEvent.TryEnterMiniGameAsync(bot, definition.Type, definition.GameLevel, 0xFF).ConfigureAwait(false);
            if (bot.CurrentMiniGame is { } game && ReferenceEquals(bot.CurrentMap, game.Map))
            {
                inside.Add(guest);
            }
            else
            {
                world.PartLog.Fail(BotTestParts.Events, bot, "A bot with a ticket and the right level wasn't let in", name);
            }
        }

        if (inside.FirstOrDefault()?.Bot?.CurrentMiniGame is not { } context)
        {
            return;
        }

        var latestEnd = DateTime.UtcNow + definition.EnterDuration + definition.GameDuration + definition.ExitDuration + EventEndPatience;
        this._event = new RunningEvent(name, context, inside, latestEnd, inside.Count >= needed);
        if (inside.Count >= needed)
        {
            // Everybody is in. The wait for others is the only thing which is shorter than for players.
            context.SkipCurrentWait();
        }
    }

    private void LookAtEvent(RunningEvent running)
    {
        running.HasStarted |= running.Context.State is MiniGameState.Playing or MiniGameState.Ended;
        var hasEnded = running.Context.State == MiniGameState.Disposed || running.Context.IsDisposed;
        if (!hasEnded && DateTime.UtcNow < running.LatestEnd)
        {
            return;
        }

        var witness = running.Guests.Select(guest => guest.Bot).FirstOrDefault(bot => bot is not null);
        this._event = null;
        if (witness is null)
        {
            return;
        }

        if (!hasEnded)
        {
            world.PartLog.Fail(BotTestParts.Events, witness, "An event didn't end in its time", $"{running.Name}, {running.Context.State}");
            return;
        }

        if (!running.HasStarted)
        {
            if (running.HasEnoughGuests)
            {
                world.PartLog.Fail(BotTestParts.Events, witness, "An event closed without a game", running.Name);
            }

            return;
        }

        foreach (var guest in running.Guests)
        {
            if (guest.Bot is not { } bot)
            {
                continue;
            }

            if (ReferenceEquals(bot.CurrentMiniGame, running.Context) || ReferenceEquals(bot.CurrentMap, running.Context.Map))
            {
                world.PartLog.Fail(BotTestParts.Events, bot, "A bot is still inside after the end of an event", running.Name);
            }
            else
            {
                world.PartLog.Work(BotTestParts.Events, guest.CharacterName);
            }
        }
    }

    private sealed class Pause : IDisposable
    {
        private readonly BotPlayer _bot;

        public Pause(BotPlayer bot)
        {
            this._bot = bot;
            bot.IsPaused = true;
        }

        public void Dispose() => this._bot.IsPaused = false;
    }

    private sealed class RunningEvent(string name, MiniGameContext context, IReadOnlyList<BotTestParticipant> guests, DateTime latestEnd, bool hasEnoughGuests)
    {
        public string Name { get; } = name;

        public MiniGameContext Context { get; } = context;

        public IReadOnlyList<BotTestParticipant> Guests { get; } = guests;

        public DateTime LatestEnd { get; } = latestEnd;

        public bool HasEnoughGuests { get; } = hasEnoughGuests;

        public bool HasStarted { get; set; }
    }
}
