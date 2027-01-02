// <copyright file="Batch113HonestSaveUnderLoadTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Reflection;
using System.Threading;
using HNMO.AttributeSystem;
using HNMO.DataModel;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.PlayerActions.Items;
using HNMO.GameLogic.PlayerActions.Trade;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Tests.Bridge;
using HNMO.GameLogic.Tests.Players;
using HNMO.GameLogic.Views.Trade;
using HNMO.Persistence;
using HNMO.Persistence.InMemory;
using Model = HNMO.Persistence.BasicModel;

/// <summary>
/// Batch 113 — Honest copy-on-save / copy-on-load verification of save-under-load across 200 players
/// and 20 concurrent hard-stop rounds with mid-save and mid-trade-commit gates.
/// </summary>
[TestFixture]
internal sealed class Batch113HonestSaveUnderLoadTests
{
    private const int PlayerCount = 200;
    private const int StopIterations = 20;
    private const int TradePairCount = 10;
    private const byte FirstInventorySlot = 12;
    private const byte LastInventorySlot = 75;
    private const int MaximumMoney = 2_000_000_000;
    private static readonly TimeSpan WaitTimeout = TimeSpan.FromSeconds(10);

    /// <summary>
    /// Red-check: mutating a player's Money, LevelUpPoints, and Inventory item without saving must be
    /// completely lost when reloading from <see cref="CopyOnSaveStore"/>, proving the store never shares
    /// live entity instances between contexts.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task UnsavedChangeIsLostOnCopyOnSaveStoreAsync()
    {
        var store = new CopyOnSaveStore();
        var itemDefinition = CreateItemDefinition();

        var seedWorld = CreateWorld(store.Provider);
        seedWorld.Configuration.Items.Add(itemDefinition);
        var characterIds = SeedCharacters(seedWorld, store, itemDefinition, 1);
        var characterId = characterIds[0];

        var baseline = store.GetCommittedSnapshot(characterId);
        Assert.That(baseline, Is.Not.Null, "Seeded character snapshot must be committed.");

        // Load into a live world and mutate without calling SaveChangesAsync / SaveProgressAsync.
        var liveWorld = CreateWorld(store.Provider);
        liveWorld.Configuration.Items.Add(itemDefinition);
        var liveCharacter = store.LoadCharacter(characterId, liveWorld.Configuration);
        var (player, _) = await liveWorld.EnterAsync(liveCharacter).ConfigureAwait(false);
        store.WatchPlayer(player);

        var unsavedMoneyDelta = 777;
        var unsavedPointsDelta = 15;
        Assert.That(player.TryAddMoney(unsavedMoneyDelta), Is.True);
        player.SelectedCharacter!.LevelUpPoints += unsavedPointsDelta;

        var unsavedSlot = GetFreeSlot(player);
        Assert.That(unsavedSlot, Is.Not.Null, "Expected a free slot for unsaved item mutation.");
        var unsavedItem = new Model.Item
        {
            Id = Guid.NewGuid(),
            Definition = itemDefinition,
            ItemSlot = unsavedSlot!.Value,
            Durability = 1,
        };
        var unsavedSerial = unsavedItem.EnsureSerial();
        Assert.That(await player.Inventory!.AddItemAsync(unsavedSlot.Value, unsavedItem).ConfigureAwait(false), Is.True);

        // Simulate hard stop without saving.
        await player.DisconnectWithoutSaveAsync().ConfigureAwait(false);
        await player.DisposeAsync().ConfigureAwait(false);
        store.ClearWatched();

        // Reload into a brand-new world and verify every unsaved mutation was lost.
        var restartWorld = CreateWorld(store.Provider);
        restartWorld.Configuration.Items.Add(itemDefinition);
        var reloaded = store.LoadCharacter(characterId, restartWorld.Configuration);

        Assert.That(reloaded, Is.Not.SameAs(liveCharacter), "Reload must construct a new Character instance.");
        Assert.That(reloaded.Inventory, Is.Not.SameAs(liveCharacter.Inventory), "Reload must construct a new ItemStorage instance.");
        Assert.That(reloaded.Inventory!.Money, Is.EqualTo(baseline!.Money), "Unsaved Zen gain must be lost on reload.");
        Assert.That(reloaded.LevelUpPoints, Is.EqualTo(baseline.LevelUpPoints), "Unsaved LevelUpPoints gain must be lost on reload.");

        var reloadedSerials = GetSerials(reloaded);
        Assert.That(reloadedSerials.Contains(unsavedSerial), Is.False, "Unsaved inventory item must be lost on reload.");
        Assert.That(reloadedSerials.SetEquals(baseline.Items.Select(i => i.Serial!.Value)), Is.True, "Only committed items may survive reload.");

        foreach (var reloadedItem in reloaded.Inventory.Items)
        {
            var reloadedItemId = ((Model.Item)reloadedItem).Id;
            var matchingLiveItem = liveCharacter.Inventory!.Items.FirstOrDefault(i => ((Model.Item)i).Id == reloadedItemId);
            if (matchingLiveItem is not null)
            {
                Assert.That(reloadedItem, Is.Not.SameAs(matchingLiveItem), "Reload must construct new Item instances.");
            }
        }
    }

    /// <summary>
    /// Red-check: verifies that a deliberately skipped save, too-high Zen, and too-high LevelUpPoints
    /// all cause <see cref="AssertCharacterBaseline"/> to throw <see cref="AssertionException"/>,
    /// and that doubled money fails exact trade money sum conservation.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task SkippedSaveAndDoubledMoneyFailAssertionsAsync()
    {
        var store = new CopyOnSaveStore();
        var itemDefinition = CreateItemDefinition();

        var seedWorld = CreateWorld(store.Provider);
        seedWorld.Configuration.Items.Add(itemDefinition);
        var characterIds = SeedCharacters(seedWorld, store, itemDefinition, 2);
        var idA = characterIds[0];
        var idB = characterIds[1];

        var committedA = ToBaseline(store.GetCommittedSnapshot(idA)!);
        var committedB = ToBaseline(store.GetCommittedSnapshot(idB)!);

        // Mutate A in a live world and deliberately skip saving before hard stop.
        var liveWorld = CreateWorld(store.Provider);
        liveWorld.Configuration.Items.Add(itemDefinition);
        var liveA = store.LoadCharacter(idA, liveWorld.Configuration);
        var (playerA, _) = await liveWorld.EnterAsync(liveA).ConfigureAwait(false);
        store.WatchPlayer(playerA);

        var expectedGain = ComputeGrantZen(0, 0);
        var expectedPointsGain = ComputeGrantPoints(0, 0);
        await ApplyProgressGrantAsync(playerA, itemDefinition, 0, 0).ConfigureAwait(false);
        var expectedSavedBaseline = new CharacterBaseline(
            committedA.Money + expectedGain,
            committedA.LevelUpPoints + expectedPointsGain,
            committedA.ItemSerials);

        await playerA.DisconnectWithoutSaveAsync().ConfigureAwait(false);
        await playerA.DisposeAsync().ConfigureAwait(false);
        store.ClearWatched();

        var restartWorld = CreateWorld(store.Provider);
        restartWorld.Configuration.Items.Add(itemDefinition);
        var reloadedA = store.LoadCharacter(idA, restartWorld.Configuration);
        var reloadedB = store.LoadCharacter(idB, restartWorld.Configuration);

        // Skipped save must fail the committed baseline / money assertion.
        Assert.Throws<AssertionException>(() =>
            AssertCharacterBaseline(reloadedA, expectedSavedBaseline, maxMoneyGain: 0, maxPointsGain: 0, checkInventoryAndMoney: true, iteration: 0));

        // Deliberately too-high Zen must fail the upper-bound baseline assertion.
        var originalMoney = reloadedA.Inventory!.Money;
        reloadedA.Inventory.Money = committedA.Money + expectedGain + 1;
        Assert.Throws<AssertionException>(() =>
            AssertCharacterBaseline(reloadedA, committedA, maxMoneyGain: expectedGain, maxPointsGain: expectedPointsGain, checkInventoryAndMoney: true, iteration: 0));
        reloadedA.Inventory.Money = originalMoney;

        // Deliberately too-high LevelUpPoints must fail the upper-bound baseline assertion.
        var originalPoints = reloadedA.LevelUpPoints;
        reloadedA.LevelUpPoints = committedA.LevelUpPoints + expectedPointsGain + 1;
        Assert.Throws<AssertionException>(() =>
            AssertCharacterBaseline(reloadedA, committedA, maxMoneyGain: expectedGain, maxPointsGain: expectedPointsGain, checkInventoryAndMoney: true, iteration: 0));
        reloadedA.LevelUpPoints = originalPoints;

        // Doubled money on a trade pair must fail exact money sum conservation.
        var trade = new TradeExpectation(
            idA,
            idB,
            committedA.ItemSerials.Single(),
            committedB.ItemSerials.Single(),
            OfferMoneyA: 25,
            OfferMoneyB: 10,
            committedA.Money,
            committedB.Money,
            PostTradeGrantZen: 0);
        reloadedA.Inventory!.Money *= 2;
        Assert.Throws<AssertionException>(() =>
            AssertTradeMoneyConserved(reloadedA, reloadedB, trade, tradeCompleted: false, iteration: 0));
    }

    /// <summary>
    /// Runs 200 persisted players with grants, <see cref="PeriodicSaveProgressPlugIn.UpdatePlayerAsync"/>,
    /// and multi-stage trades concurrently across 20 hard-stop rounds, using gates inside
    /// <see cref="CopyOnSaveStore"/> to stop mid-save and mid-trade-commit. Verifies completed saves and
    /// trades occurred, zero loss beyond last completed save, zero duplicate serials, and zero half-trades.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ConcurrentSaveTradeAndHardStopStayAtomicAsync()
    {
        var store = new CopyOnSaveStore();
        var itemDefinition = CreateItemDefinition();

        var seedWorld = CreateWorld(store.Provider);
        seedWorld.Configuration.Items.Add(itemDefinition);
        var characterIds = SeedCharacters(seedWorld, store, itemDefinition, PlayerCount);
        Assert.That(characterIds, Has.Count.EqualTo(PlayerCount));

        // Baseline snapshot after initial seed commit.
        var lastSaved = new Dictionary<Guid, CharacterBaseline>(PlayerCount);
        foreach (var id in characterIds)
        {
            lastSaved[id] = ToBaseline(store.GetCommittedSnapshot(id)!);
        }

        var periodicSave = new PeriodicSaveProgressPlugIn
        {
            Configuration = new PeriodicSaveProgressPlugInConfiguration { Interval = TimeSpan.FromSeconds(1) },
        };

        var random = new Random(113);
        var tradeRequest = new TradeRequestAction();
        var tradeAccept = new TradeAcceptAction();
        var moveItem = new MoveItemAction();
        var tradeMoney = new TradeMoneyAction();
        var tradeButton = new TradeButtonAction();

        var totalMidSaveStops = 0;
        var totalMidTradeStops = 0;

        for (var iteration = 0; iteration < StopIterations; iteration++)
        {
            var world = CreateWorld(store.Provider);
            world.Configuration.Items.Add(itemDefinition);

            var activePlayers = new List<Player>(PlayerCount);

            // Reload all 200 characters as fresh entity graphs from committed snapshots.
            foreach (var id in characterIds)
            {
                var character = store.LoadCharacter(id, world.Configuration);
                var (player, _) = await world.EnterAsync(character).ConfigureAwait(false);
                activePlayers.Add(player);
                store.WatchPlayer(player);

                // Prime periodic save timer for this player.
                await periodicSave.UpdatePlayerAsync(player).ConfigureAwait(false);
            }

            // Advance the clock past the periodic save interval so saves trigger immediately when invoked.
            world.Clock.Advance(2000);

            // Arm one mid-save gate and one mid-trade-commit gate for this round.
            var saveGate = store.ArmNextSaveGate();
            var tradeGate = store.ArmNextTradeGate();

            // Partition players so no two tasks touch the same Player instance while all work runs concurrently.
            var pairOffset = (iteration * 3) % (PlayerCount - (TradePairCount * 2));
            var tradingIndices = new HashSet<int>();
            var tradePlans = new List<(Player A, Player B, int StopStage, int PairIndex)>(TradePairCount);
            for (var p = 0; p < TradePairCount; p++)
            {
                var idxA = pairOffset + (p * 2);
                var idxB = idxA + 1;
                tradingIndices.Add(idxA);
                tradingIndices.Add(idxB);

                // Ensure pair 0 commits (stage 5) every round so the mid-trade-commit gate always fires.
                var stopStage = p == 0 ? 5 : (iteration + p) % 7;
                tradePlans.Add((activePlayers[idxA], activePlayers[idxB], stopStage, p));
            }

            var inFlightTrades = new ConcurrentBag<TradeExpectation>();
            var allowedGainsById = new Dictionary<Guid, (int MaxMoneyGain, int MaxPointsGain)>(PlayerCount);
            var workTasks = new List<Task>(PlayerCount);

            for (var i = 0; i < activePlayers.Count; i++)
            {
                if (tradingIndices.Contains(i))
                {
                    continue;
                }

                var player = activePlayers[i];
                var playerIndex = i;
                var shouldSave = (playerIndex % 2 == 0) || (iteration % 4 == 0);
                var currentIteration = iteration;
                allowedGainsById[player.SelectedCharacter!.Id] = (ComputeGrantZen(iteration, playerIndex), ComputeGrantPoints(iteration, playerIndex));

                workTasks.Add(Task.Run(async () =>
                {
                    await ApplyProgressGrantAsync(player, itemDefinition, currentIteration, playerIndex).ConfigureAwait(false);
                    if (shouldSave)
                    {
                        await periodicSave.UpdatePlayerAsync(player).ConfigureAwait(false);
                    }
                }));
            }

            foreach (var plan in tradePlans)
            {
                var captured = plan;
                var currentIteration = iteration;
                allowedGainsById[captured.A.SelectedCharacter!.Id] = captured.StopStage == 6
                    ? (ComputeGrantZen(iteration, captured.PairIndex), ComputeGrantPoints(iteration, captured.PairIndex))
                    : (0, 0);
                allowedGainsById[captured.B.SelectedCharacter!.Id] = (0, 0);
                workTasks.Add(Task.Run(async () =>
                {
                    var a = captured.A;
                    var b = captured.B;

                    var itemA = a.Inventory!.Items.OrderBy(x => x.ItemSlot).FirstOrDefault();
                    var itemB = b.Inventory!.Items.OrderBy(x => x.ItemSlot).FirstOrDefault();
                    if (itemA is null || itemB is null)
                    {
                        return;
                    }

                    var serialA = itemA.Serial ?? itemA.EnsureSerial();
                    var serialB = itemB.Serial ?? itemB.EnsureSerial();
                    var slotA = itemA.ItemSlot;
                    var slotB = itemB.ItemSlot;
                    var offerMoneyA = (uint)Math.Min(a.Money, 25 + captured.PairIndex);
                    var offerMoneyB = (uint)Math.Min(b.Money, 10 + captured.PairIndex);
                    var preMoneyA = a.Money;
                    var preMoneyB = b.Money;

                    var requested = await tradeRequest.RequestTradeAsync(a, b).ConfigureAwait(false);
                    Assert.That(requested, Is.True, $"Iteration {currentIteration}, pair {captured.PairIndex}: trade request should succeed.");

                    inFlightTrades.Add(new TradeExpectation(
                        a.SelectedCharacter!.Id,
                        b.SelectedCharacter!.Id,
                        serialA,
                        serialB,
                        offerMoneyA,
                        offerMoneyB,
                        preMoneyA,
                        preMoneyB,
                        captured.StopStage == 6 ? ComputeGrantZen(currentIteration, captured.PairIndex) : 0));

                    if (captured.StopStage >= 1)
                    {
                        await tradeAccept.HandleTradeAcceptAsync(b, true).ConfigureAwait(false);
                    }

                    if (captured.StopStage >= 2)
                    {
                        await moveItem.MoveItemAsync(a, slotA, Storages.Inventory, 0, Storages.Trade).ConfigureAwait(false);
                        await moveItem.MoveItemAsync(b, slotB, Storages.Inventory, 0, Storages.Trade).ConfigureAwait(false);
                    }

                    if (captured.StopStage >= 3)
                    {
                        await tradeMoney.TradeMoneyAsync(a, offerMoneyA).ConfigureAwait(false);
                        await tradeMoney.TradeMoneyAsync(b, offerMoneyB).ConfigureAwait(false);
                    }

                    if (captured.StopStage >= 4)
                    {
                        await tradeButton.TradeButtonChangedAsync(a, TradeButtonState.Checked).ConfigureAwait(false);
                    }

                    if (captured.StopStage >= 5)
                    {
                        // Commit the trade atomically on both sides through CopyOnSaveStore.
                        await tradeButton.TradeButtonChangedAsync(b, TradeButtonState.Checked).ConfigureAwait(false);
                    }

                    if (captured.StopStage == 6)
                    {
                        await ApplyProgressGrantAsync(a, itemDefinition, currentIteration, captured.PairIndex).ConfigureAwait(false);
                        await a.SaveProgressAsync().ConfigureAwait(false);
                    }
                }));
            }

            // Wait until both a save AND a trade commit are actively held inside CopyOnSaveStore.
            await WaitForTaskWithTimeoutAsync(
                saveGate.Entered.Task,
                WaitTimeout,
                $"Iteration {iteration}: timed out waiting for a periodic save to enter CopyOnSaveStore gate.").ConfigureAwait(false);
            totalMidSaveStops++;

            await WaitForTaskWithTimeoutAsync(
                tradeGate.Entered.Task,
                WaitTimeout,
                $"Iteration {iteration}: timed out waiting for a trade commit to enter CopyOnSaveStore gate.").ConfigureAwait(false);
            totalMidTradeStops++;

            var heldSaveIds = saveGate.HeldCharacterIds.ToHashSet();
            var heldTradeIds = tradeGate.HeldCharacterIds.ToHashSet();
            Assert.That(heldSaveIds, Is.Not.Empty, $"Iteration {iteration}: mid-save gate must hold at least one character.");
            Assert.That(heldTradeIds, Is.Not.Empty, $"Iteration {iteration}: mid-trade gate must hold both trade partners.");

            // Keep both gates CLOSED until DisconnectWithoutSaveAsync has genuinely collided with every held player.
            var stopOrder = activePlayers.OrderBy(_ => random.Next()).ToList();
            var collidedSaveIds = new HashSet<Guid>();
            var collidedTradeIds = new HashSet<Guid>();
            var stopTask = Task.Run(async () =>
            {
                try
                {
                    var pendingHeldDisconnects = new List<Task>();
                    foreach (var player in stopOrder)
                    {
                        var charId = player.SelectedCharacter!.Id;
                        var isHeldSave = heldSaveIds.Contains(charId);
                        var isHeldTrade = heldTradeIds.Contains(charId);

                        if (isHeldSave || isHeldTrade)
                        {
                            var disconnectCall = player.DisconnectWithoutSaveAsync().AsTask();
                            // Wait briefly while gates stay closed so disconnect either finishes mid-gate
                            // or actively blocks on the same lock before releasing the gates.
                            await Task.WhenAny(disconnectCall, Task.Delay(50)).ConfigureAwait(false);
                            pendingHeldDisconnects.Add(disconnectCall);

                            if (isHeldSave)
                            {
                                collidedSaveIds.Add(charId);
                                if (collidedSaveIds.Count == heldSaveIds.Count)
                                {
                                    saveGate.DisconnectCollided.TrySetResult(true);
                                    saveGate.Release.TrySetResult(true);
                                }
                            }

                            if (isHeldTrade)
                            {
                                collidedTradeIds.Add(charId);
                                if (collidedTradeIds.Count == heldTradeIds.Count)
                                {
                                    tradeGate.DisconnectCollided.TrySetResult(true);
                                    tradeGate.Release.TrySetResult(true);
                                }
                            }
                        }
                        else
                        {
                            await player.DisconnectWithoutSaveAsync().ConfigureAwait(false);
                        }
                    }

                    await Task.WhenAll(pendingHeldDisconnects).ConfigureAwait(false);
                }
                finally
                {
                    saveGate.Release.TrySetResult(true);
                    tradeGate.Release.TrySetResult(true);
                }
            });

            var allRoundTasks = Task.WhenAll(workTasks.Append(stopTask));
            await WaitForTaskWithTimeoutAsync(
                allRoundTasks,
                WaitTimeout,
                $"Iteration {iteration}: timed out waiting for concurrent work and hard stop to finish.").ConfigureAwait(false);

            Assert.That(saveGate.DisconnectCollided.Task.IsCompletedSuccessfully, Is.True, $"Iteration {iteration}: disconnect never collided with held save gate.");
            Assert.That(tradeGate.DisconnectCollided.Task.IsCompletedSuccessfully, Is.True, $"Iteration {iteration}: disconnect never collided with held trade gate.");

            // Wait with an explicit timeout assertion for all partner trade-cancel notifications to settle.
            var tradesSettled = await WaitUntilAsync(
                () => activePlayers.All(p => p.TradeSession is null),
                WaitTimeout).ConfigureAwait(false);
            Assert.That(tradesSettled, Is.True, $"Iteration {iteration}: timed out waiting for in-flight trade sessions to clear after hard stop.");

            foreach (var player in activePlayers)
            {
                await player.DisposeAsync().ConfigureAwait(false);
            }

            store.ClearWatched();

            // Simulate restart: brand-new world reloading fresh instances from committed snapshots only.
            var restartWorld = CreateWorld(store.Provider);
            restartWorld.Configuration.Items.Add(itemDefinition);
            var reloaded = characterIds.Select(id => store.LoadCharacter(id, restartWorld.Configuration)).ToList();
            var reloadedById = reloaded.ToDictionary(c => c.Id);

            // Invariant 1: zero duplicate item serials across all 200 inventories combined.
            var seenSerials = new HashSet<Guid>();
            foreach (var character in reloaded)
            {
                Assert.That(character.Inventory, Is.Not.Null, $"Iteration {iteration}: character {character.Name} lost its inventory.");
                foreach (var item in character.Inventory!.Items)
                {
                    Assert.That(item.Serial, Is.Not.Null.And.Not.EqualTo(Guid.Empty), $"Iteration {iteration}: item on {character.Name} missing serial.");
                    Assert.That(
                        seenSerials.Add(item.Serial!.Value),
                        Is.True,
                        $"Iteration {iteration}: duplicate item serial {item.Serial} found on {character.Name}.");
                }
            }

            // Invariant 2: every in-flight trade is all-or-nothing on BOTH sides (zero half-trades).
            var completedTradeIds = new HashSet<Guid>();
            foreach (var trade in inFlightTrades)
            {
                var charA = reloadedById[trade.PlayerAId];
                var charB = reloadedById[trade.PlayerBId];
                var serialsA = GetSerials(charA);
                var serialsB = GetSerials(charB);

                var completeA = serialsA.Contains(trade.SerialFromB) && !serialsA.Contains(trade.SerialFromA);
                var completeB = serialsB.Contains(trade.SerialFromA) && !serialsB.Contains(trade.SerialFromB);
                var untouchedA = serialsA.Contains(trade.SerialFromA) && !serialsA.Contains(trade.SerialFromB);
                var untouchedB = serialsB.Contains(trade.SerialFromB) && !serialsB.Contains(trade.SerialFromA);

                Assert.That(
                    (completeA && completeB) || (untouchedA && untouchedB),
                    Is.True,
                    $"Iteration {iteration}: half-trade detected between {charA.Name} and {charB.Name} " +
                    $"(completeA={completeA}, completeB={completeB}, untouchedA={untouchedA}, untouchedB={untouchedB}).");

                var tradeCompleted = completeA && completeB;
                if (tradeCompleted)
                {
                    completedTradeIds.Add(trade.PlayerAId);
                    completedTradeIds.Add(trade.PlayerBId);
                }

                AssertTradeMoneyConserved(charA, charB, trade, tradeCompleted, iteration);
            }

            // Invariant 3: zero loss and zero impossible gain beyond last completed save for every player.
            foreach (var character in reloaded)
            {
                var baseline = lastSaved[character.Id];
                var (maxMoneyGain, maxPointsGain) = allowedGainsById.GetValueOrDefault(character.Id);
                AssertCharacterBaseline(character, baseline, maxMoneyGain, maxPointsGain, !completedTradeIds.Contains(character.Id), iteration);
            }

            // Advance baselines to the verified committed state for the next round.
            foreach (var id in characterIds)
            {
                lastSaved[id] = ToBaseline(store.GetCommittedSnapshot(id)!);
            }
        }

        Assert.That(totalMidSaveStops, Is.EqualTo(StopIterations), "Expected every stop round to hit the mid-save gate.");
        Assert.That(totalMidTradeStops, Is.EqualTo(StopIterations), "Expected every stop round to hit the mid-trade-commit gate.");
        Assert.That(store.CompletedSaves, Is.GreaterThanOrEqualTo(StopIterations), "Expected at least one completed periodic save per stop round.");
        Assert.That(store.CompletedTrades, Is.GreaterThanOrEqualTo(StopIterations / 2), "Expected at least half of stop rounds to commit a trade atomically.");
    }

    private static Model.ItemDefinition CreateItemDefinition() => new()
    {
        Id = Guid.NewGuid(),
        Group = 14,
        Number = 13,
        Width = 1,
        Height = 1,
        Durability = 1,
        Name = "Jewel of Bless",
    };

    private static PlayerWorld CreateWorld(IPersistenceContextProvider provider)
    {
        var world = new PlayerWorld
        {
            PersistenceContextProvider = provider,
            FreePlaces = PlayerCount + 50,
        };
        world.Configuration.MaximumInventoryMoney = MaximumMoney;
        world.ServerConfiguration.MaximumPlayers = PlayerCount + 50;
        return world;
    }

    private static List<Guid> SeedCharacters(PlayerWorld seedWorld, CopyOnSaveStore store, Model.ItemDefinition itemDefinition, int count)
    {
        var ids = new List<Guid>(count);
        for (var i = 0; i < count; i++)
        {
            var character = new Model.Character
            {
                Id = Guid.NewGuid(),
                Name = $"B113_{i}",
                CharacterClass = seedWorld.Class,
                CurrentMap = seedWorld.FirstMap.Definition,
                PositionX = (byte)(100 + (i % 20)),
                PositionY = (byte)(100 + (i / 20)),
                Inventory = new Model.ItemStorage
                {
                    Id = Guid.NewGuid(),
                    Money = 1_000,
                },
                LevelUpPoints = 0,
            };

            foreach (var (attribute, value) in new[]
            {
                (Stats.CurrentHealth, 50f),
                (Stats.MovementSpeed, 12f),
                (Stats.MovementSpeedFactor, 1f),
                (Stats.IsFrozen, 0f),
                (Stats.IsStunned, 0f),
                (Stats.IsAsleep, 0f),
            })
            {
                character.Attributes.Add(new Model.StatAttribute(ModelBuilder.Stored(attribute), value) { Id = Guid.NewGuid() });
            }

            var starterItem = new Model.Item
            {
                Id = Guid.NewGuid(),
                Definition = itemDefinition,
                ItemSlot = FirstInventorySlot,
                Durability = 1,
            };
            starterItem.EnsureSerial();
            character.Inventory.Items.Add(starterItem);

            store.SeedCharacter(character);
            ids.Add(character.Id);
        }

        return ids;
    }

    private static int ComputeGrantZen(int iteration, int index) => 50 + (iteration * 7) + (index % 19);

    private static int ComputeGrantPoints(int iteration, int index) => 1 + ((iteration + index) % 5);

    private static void AssertTradeMoneyConserved(
        Model.Character charA,
        Model.Character charB,
        TradeExpectation trade,
        bool tradeCompleted,
        int iteration)
    {
        var expectedSum = (long)trade.PreMoneyA + trade.PreMoneyB;
        var actualSum = (long)charA.Inventory!.Money + charB.Inventory!.Money;
        var expectedMoneyA = tradeCompleted
            ? trade.PreMoneyA - (int)trade.OfferMoneyA + (int)trade.OfferMoneyB
            : trade.PreMoneyA;
        var expectedMoneyB = tradeCompleted
            ? trade.PreMoneyB - (int)trade.OfferMoneyB + (int)trade.OfferMoneyA
            : trade.PreMoneyB;
        var stateLabel = tradeCompleted ? "completed" : "aborted";

        if (trade.PostTradeGrantZen == 0)
        {
            Assert.That(
                actualSum,
                Is.EqualTo(expectedSum),
                $"Iteration {iteration}: money sum not conserved across {stateLabel} trade between {charA.Name} and {charB.Name}.");
            Assert.That(
                charA.Inventory.Money,
                Is.EqualTo(expectedMoneyA),
                $"Iteration {iteration}: {charA.Name} money mismatch after {stateLabel} trade.");
        }
        else
        {
            var expectedSumWithGrant = expectedSum + trade.PostTradeGrantZen;
            Assert.That(
                actualSum == expectedSum || actualSum == expectedSumWithGrant,
                Is.True,
                $"Iteration {iteration}: money sum not conserved across {stateLabel} trade with post-trade grant between {charA.Name} and {charB.Name} (actual={actualSum}, expected={expectedSum} or {expectedSumWithGrant}).");
            Assert.That(
                charA.Inventory.Money == expectedMoneyA || charA.Inventory.Money == expectedMoneyA + trade.PostTradeGrantZen,
                Is.True,
                $"Iteration {iteration}: {charA.Name} money mismatch after {stateLabel} trade with post-trade grant (actual={charA.Inventory.Money}, expected={expectedMoneyA} or {expectedMoneyA + trade.PostTradeGrantZen}).");
        }

        Assert.That(
            charB.Inventory.Money,
            Is.EqualTo(expectedMoneyB),
            $"Iteration {iteration}: {charB.Name} money mismatch after {stateLabel} trade.");
    }

    private static void AssertCharacterBaseline(
        Model.Character character,
        CharacterBaseline baseline,
        int maxMoneyGain,
        int maxPointsGain,
        bool checkInventoryAndMoney,
        int iteration)
    {
        var currentSerials = GetSerials(character);

        if (checkInventoryAndMoney)
        {
            Assert.That(
                character.Inventory!.Money,
                Is.GreaterThanOrEqualTo(baseline.Money),
                $"Iteration {iteration}: {character.Name} regressed money below last committed save ({baseline.Money}).");
            Assert.That(
                character.Inventory.Money,
                Is.LessThanOrEqualTo(baseline.Money + maxMoneyGain),
                $"Iteration {iteration}: {character.Name} exceeded maximum allowed money ({baseline.Money + maxMoneyGain}, got {character.Inventory.Money}).");
        }

        Assert.That(
            character.LevelUpPoints,
            Is.GreaterThanOrEqualTo(baseline.LevelUpPoints),
            $"Iteration {iteration}: {character.Name} regressed LevelUpPoints below last committed save ({baseline.LevelUpPoints}).");
        Assert.That(
            character.LevelUpPoints,
            Is.LessThanOrEqualTo(baseline.LevelUpPoints + maxPointsGain),
            $"Iteration {iteration}: {character.Name} exceeded maximum allowed LevelUpPoints ({baseline.LevelUpPoints + maxPointsGain}, got {character.LevelUpPoints}).");

        if (checkInventoryAndMoney)
        {
            foreach (var serial in baseline.ItemSerials)
            {
                Assert.That(
                    currentSerials.Contains(serial),
                    Is.True,
                    $"Iteration {iteration}: {character.Name} lost committed item serial {serial}.");
            }
        }
    }

    private static async Task ApplyProgressGrantAsync(Player player, Model.ItemDefinition itemDefinition, int iteration, int index)
    {
        var zenGain = ComputeGrantZen(iteration, index);
        var pointsGain = ComputeGrantPoints(iteration, index);

        // If disconnect collided before this post-trade grant, player.TryAddMoney legitimately returns false;
        // abort the grant cleanly so neither Zen nor LevelUpPoints nor item is partially applied.
        if (!player.TryAddMoney(zenGain))
        {
            return;
        }
        player.SelectedCharacter!.LevelUpPoints += pointsGain;

        if (GetFreeSlot(player) is { } slot)
        {
            var item = new Model.Item
            {
                Id = Guid.NewGuid(),
                Definition = itemDefinition,
                ItemSlot = slot,
                Durability = 1,
            };
            item.EnsureSerial();
            Assert.That(await player.Inventory!.AddItemAsync(slot, item).ConfigureAwait(false), Is.True);
        }
    }

    private static byte? GetFreeSlot(Player player)
    {
        var inventory = player.Inventory!;
        for (byte slot = FirstInventorySlot; slot <= LastInventorySlot; slot++)
        {
            if (inventory.GetItem(slot) is null)
            {
                return slot;
            }
        }

        return null;
    }

    private static HashSet<Guid> GetSerials(Model.Character character)
        => character.Inventory?.Items.Where(i => i.Serial.HasValue).Select(i => i.Serial!.Value).ToHashSet() ?? [];

    private static CharacterBaseline ToBaseline(CharacterSnapshot snapshot)
        => new(snapshot.Money, snapshot.LevelUpPoints, snapshot.Items.Where(i => i.Serial.HasValue).Select(i => i.Serial!.Value).ToHashSet());

    private static async Task WaitForTaskWithTimeoutAsync(Task task, TimeSpan timeout, string message)
    {
        var finished = await Task.WhenAny(task, Task.Delay(timeout)).ConfigureAwait(false);
        Assert.That(finished, Is.SameAs(task), message);
        await task.ConfigureAwait(false);
    }

    private static async Task<bool> WaitUntilAsync(Func<bool> condition, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (!condition())
        {
            if (DateTime.UtcNow >= deadline)
            {
                return false;
            }

            await Task.Delay(5).ConfigureAwait(false);
        }

        return true;
    }

    private sealed record CharacterBaseline(int Money, int LevelUpPoints, HashSet<Guid> ItemSerials);

    private sealed record ItemSnapshot(
        Guid Id,
        Guid? Serial,
        byte ItemSlot,
        double Durability,
        Guid DefinitionId,
        ItemDefinition Definition);

    private sealed record AttributeSnapshot(AttributeDefinition Definition, float Value);

    private sealed record CharacterSnapshot(
        Guid Id,
        string Name,
        CharacterClass CharacterClass,
        GameMapDefinition CurrentMap,
        byte PositionX,
        byte PositionY,
        Guid InventoryId,
        int Money,
        int LevelUpPoints,
        ImmutableArray<ItemSnapshot> Items,
        ImmutableArray<AttributeSnapshot> Attributes);

    private sealed record TradeExpectation(
        Guid PlayerAId,
        Guid PlayerBId,
        Guid SerialFromA,
        Guid SerialFromB,
        uint OfferMoneyA,
        uint OfferMoneyB,
        int PreMoneyA,
        int PreMoneyB,
        int PostTradeGrantZen);

    private sealed class CommitGate
    {
        private ImmutableArray<Guid> _heldCharacterIds = [];

        public TaskCompletionSource<bool> Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource<bool> DisconnectCollided { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource<bool> Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public ImmutableArray<Guid> HeldCharacterIds => this._heldCharacterIds;

        public void SetHeldCharacterIds(IEnumerable<Guid> characterIds)
            => this._heldCharacterIds = characterIds.Distinct().ToImmutableArray();
    }

    private sealed class CopyOnSaveStore
    {
        private readonly object _sync = new();
        private readonly Dictionary<Guid, CharacterSnapshot> _committedSnapshots = [];
        private readonly ConcurrentDictionary<IPlayerContext, ContextState> _contextStates = new();
        private CommitGate? _nextSaveGate;
        private CommitGate? _nextTradeGate;
        private int _completedSaves;
        private int _completedTrades;

        public CopyOnSaveStore()
        {
            this.Provider = ProxyFactory.Create<IPersistenceContextProvider>((method, args) =>
            {
                if (method.Name == nameof(IPersistenceContextProvider.CreateNewPlayerContext))
                {
                    var configuration = args is [GameConfiguration gc] ? gc : null;
                    return this.CreateIsolatedContextProxy(configuration);
                }

                // Fallback for non-player contexts.
                var fallback = new InMemoryPersistenceContextProvider();
                return method.Invoke(fallback, args);
            });
        }

        public IPersistenceContextProvider Provider { get; }

        public int CompletedSaves => Volatile.Read(ref this._completedSaves);

        public int CompletedTrades => Volatile.Read(ref this._completedTrades);

        public CommitGate ArmNextSaveGate()
        {
            var gate = new CommitGate();
            Interlocked.Exchange(ref this._nextSaveGate, gate);
            return gate;
        }

        public CommitGate ArmNextTradeGate()
        {
            var gate = new CommitGate();
            Interlocked.Exchange(ref this._nextTradeGate, gate);
            return gate;
        }

        public void SeedCharacter(Model.Character character)
        {
            lock (this._sync)
            {
                this._committedSnapshots[character.Id] = CaptureSnapshot(character);
            }
        }

        public CharacterSnapshot? GetCommittedSnapshot(Guid characterId)
        {
            lock (this._sync)
            {
                return this._committedSnapshots.TryGetValue(characterId, out var snapshot) ? snapshot : null;
            }
        }

        public Model.Character LoadCharacter(Guid characterId, Model.GameConfiguration configuration)
        {
            CharacterSnapshot snapshot;
            lock (this._sync)
            {
                if (!this._committedSnapshots.TryGetValue(characterId, out snapshot!))
                {
                    throw new InvalidOperationException($"Character {characterId} does not exist in CopyOnSaveStore.");
                }
            }

            return MaterializeCharacter(snapshot, configuration);
        }

        public void WatchPlayer(Player player)
        {
            if (GetPersistenceContext(player) is not { } ctx || player.SelectedCharacter is not Model.Character character)
            {
                return;
            }

            if (this._contextStates.TryGetValue(ctx, out var state))
            {
                state.Track(character);
            }
        }

        public void ClearWatched()
        {
            this._contextStates.Clear();
        }

        private static CharacterSnapshot CaptureSnapshot(Model.Character character)
        {
            var inventory = character.Inventory ?? throw new InvalidOperationException($"Character {character.Name} has no inventory.");
            var items = inventory.Items
                .Select(i =>
                {
                    var modelItem = (Model.Item)i;
                    var definition = modelItem.Definition ?? throw new InvalidOperationException($"Item {modelItem.Id} has no definition.");
                    var definitionId = (definition as Model.ItemDefinition)?.Id ?? Guid.Empty;
                    return new ItemSnapshot(
                        modelItem.Id,
                        modelItem.Serial,
                        modelItem.ItemSlot,
                        modelItem.Durability,
                        definitionId,
                        definition);
                })
                .ToImmutableArray();

            var attributes = character.Attributes
                .Where(a => a.Definition is not null)
                .Select(a => new AttributeSnapshot(a.Definition!, a.Value))
                .ToImmutableArray();

            return new CharacterSnapshot(
                character.Id,
                character.Name,
                character.CharacterClass!,
                character.CurrentMap!,
                character.PositionX,
                character.PositionY,
                ((Model.ItemStorage)inventory).Id,
                inventory.Money,
                character.LevelUpPoints,
                items,
                attributes);
        }

        private static Model.Character MaterializeCharacter(CharacterSnapshot snapshot, GameConfiguration? configuration)
        {
            var inventory = new Model.ItemStorage
            {
                Id = snapshot.InventoryId,
                Money = snapshot.Money,
            };

            foreach (var itemSnapshot in snapshot.Items)
            {
                var definition = configuration?.Items.FirstOrDefault(d => (d as Model.ItemDefinition)?.Id == itemSnapshot.DefinitionId)
                    ?? itemSnapshot.Definition;

                inventory.Items.Add(new Model.Item
                {
                    Id = itemSnapshot.Id,
                    Serial = itemSnapshot.Serial,
                    ItemSlot = itemSnapshot.ItemSlot,
                    Durability = itemSnapshot.Durability,
                    Definition = definition,
                });
            }

            var character = new Model.Character
            {
                Id = snapshot.Id,
                Name = snapshot.Name,
                CharacterClass = snapshot.CharacterClass,
                CurrentMap = snapshot.CurrentMap,
                PositionX = snapshot.PositionX,
                PositionY = snapshot.PositionY,
                Inventory = inventory,
                LevelUpPoints = snapshot.LevelUpPoints,
            };

            foreach (var attributeSnapshot in snapshot.Attributes)
            {
                character.Attributes.Add(new Model.StatAttribute(attributeSnapshot.Definition, attributeSnapshot.Value)
                {
                    Id = Guid.NewGuid(),
                });
            }

            return character;
        }

        private static IPlayerContext? GetPersistenceContext(Player player)
        {
            var persistenceField = typeof(Player).GetField("_persistence", BindingFlags.Instance | BindingFlags.NonPublic);
            if (persistenceField?.GetValue(player) is not { } persistence)
            {
                return null;
            }

            var contextProp = persistence.GetType().GetProperty("Context", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
            return contextProp?.GetValue(persistence) as IPlayerContext;
        }

        private IPlayerContext CreateIsolatedContextProxy(GameConfiguration? configuration)
        {
            // Give every player context its own isolated InMemory store so contexts never share live objects.
            var isolatedProvider = new InMemoryPersistenceContextProvider();
            var innerCtx = isolatedProvider.CreateNewPlayerContext(configuration ?? new Model.GameConfiguration { Id = Guid.NewGuid() });
            var state = new ContextState(configuration);

            IPlayerContext? proxy = null;
            proxy = ProxyFactory.Create<IPlayerContext>((m, a) =>
            {
                if (m.Name == nameof(IContext.Attach) && a is [object item])
                {
                    if (item is Model.Character attachedCharacter)
                    {
                        state.Track(attachedCharacter);
                    }

                    return m.Invoke(innerCtx, a);
                }

                if (m.Name == nameof(IContext.SaveChangesAsync) && a is [CancellationToken saveCt])
                {
                    return this.SaveSingleAsync(state, innerCtx, saveCt);
                }

                if (m.Name == nameof(IContext.SavePairAtomicallyAsync) && a is [IContext other, CancellationToken pairCt])
                {
                    return this.SavePairAsync(state, other, pairCt);
                }

                if (m.Name == nameof(IContext.GetByIdAsync)
                    && m.IsGenericMethod
                    && m.GetGenericArguments()[0] == typeof(Model.Character)
                    && a is [Guid id, CancellationToken _])
                {
                    return this.GetCharacterByIdAsync(state, id);
                }

                return m.Invoke(innerCtx, a);
            });

            this._contextStates[proxy] = state;
            return proxy;
        }

        private ValueTask<Model.Character?> GetCharacterByIdAsync(ContextState state, Guid id)
        {
            CharacterSnapshot? snapshot;
            lock (this._sync)
            {
                this._committedSnapshots.TryGetValue(id, out snapshot);
            }

            if (snapshot is null)
            {
                return ValueTask.FromResult<Model.Character?>(null);
            }

            var materialized = MaterializeCharacter(snapshot, state.Configuration);
            state.Track(materialized);
            return ValueTask.FromResult<Model.Character?>(materialized);
        }

        private async ValueTask<bool> SaveSingleAsync(ContextState state, IPlayerContext innerCtx, CancellationToken cancellationToken)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                return false;
            }

            var tracked = state.SnapshotTracked();
            var gate = Interlocked.Exchange(ref this._nextSaveGate, null);
            if (gate is not null)
            {
                gate.SetHeldCharacterIds(tracked.Select(c => c.Id));
                gate.Entered.TrySetResult(true);
                await Task.WhenAny(gate.Release.Task, Task.Delay(WaitTimeout)).ConfigureAwait(false);
            }

            if (cancellationToken.IsCancellationRequested)
            {
                return false;
            }

            if (tracked.Count == 0)
            {
                return await innerCtx.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            }

            lock (this._sync)
            {
                foreach (var character in tracked)
                {
                    this._committedSnapshots[character.Id] = CaptureSnapshot(character);
                }
            }

            Interlocked.Increment(ref this._completedSaves);
            return true;
        }

        private async ValueTask<bool> SavePairAsync(ContextState firstState, IContext other, CancellationToken cancellationToken)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                return false;
            }

            var firstTracked = firstState.SnapshotTracked();
            var secondTracked = other is IPlayerContext otherPlayer && this._contextStates.TryGetValue(otherPlayer, out var secondState)
                ? secondState.SnapshotTracked()
                : [];

            var gate = Interlocked.Exchange(ref this._nextTradeGate, null);
            if (gate is not null)
            {
                gate.SetHeldCharacterIds(firstTracked.Concat(secondTracked).Select(c => c.Id));
                gate.Entered.TrySetResult(true);
                await Task.WhenAny(gate.Release.Task, Task.Delay(WaitTimeout)).ConfigureAwait(false);
            }

            if (cancellationToken.IsCancellationRequested)
            {
                return false;
            }

            // Capture and commit BOTH sides under a single lock so a pair save is strictly all-or-nothing.
            lock (this._sync)
            {
                var staged = new List<CharacterSnapshot>(firstTracked.Count + secondTracked.Count);
                foreach (var character in firstTracked)
                {
                    staged.Add(CaptureSnapshot(character));
                }

                foreach (var character in secondTracked)
                {
                    staged.Add(CaptureSnapshot(character));
                }

                foreach (var snapshot in staged)
                {
                    this._committedSnapshots[snapshot.Id] = snapshot;
                }
            }

            Interlocked.Increment(ref this._completedTrades);
            return true;
        }

        private sealed class ContextState(GameConfiguration? configuration)
        {
            private readonly ConcurrentDictionary<Guid, Model.Character> _tracked = new();

            public GameConfiguration? Configuration { get; } = configuration;

            public void Track(Model.Character character) => this._tracked[character.Id] = character;

            public List<Model.Character> SnapshotTracked() => this._tracked.Values.ToList();
        }
    }

    private class ProxyFactory : DispatchProxy
    {
        private Func<MethodInfo, object?[]?, object?> _handler = null!;

        public static T Create<T>(Func<MethodInfo, object?[]?, object?> handler)
            where T : class
        {
            var proxy = DispatchProxy.Create<T, ProxyFactory>();
            ((ProxyFactory)(object)proxy)._handler = handler;
            return proxy;
        }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
            => targetMethod is null ? null : this._handler(targetMethod, args);
    }
}
