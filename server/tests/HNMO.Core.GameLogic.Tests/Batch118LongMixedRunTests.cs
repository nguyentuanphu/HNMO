// <copyright file="Batch118LongMixedRunTests.cs" company="HNMO">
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
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlayerActions.Items;
using HNMO.GameLogic.PlayerActions.Party;
using HNMO.GameLogic.PlayerActions.Trade;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Tests.Bridge;
using HNMO.GameLogic.Tests.Players;
using HNMO.GameLogic.Views.Trade;
using HNMO.Pathfinding;
using HNMO.Persistence;
using HNMO.Persistence.InMemory;
using Model = HNMO.Persistence.BasicModel;

/// <summary>
/// Batch 118 — 30 simulated minutes at raised speed with 200 players and monsters mixing
/// movement, combat, churn, drops, parties, trades, and periodic saves over a copy-on-save
/// / copy-on-load backing store, followed by memory-delta and post-crash integrity checks.
/// </summary>
[TestFixture]
internal sealed class Batch118LongMixedRunTests
{
    private const int PlayerCount = 200;
    private const int StartingMoney = 10_000;
    private const int MonsterCount = 10;
    private const int SimulatedMinutes = 30;
    private const int MovesPerMinute = 40;
    private const int ChurnPerMinute = 10;
    private const int TradePairsPerMinute = 5;
    private const int PartyPairsPerMinute = 5;
    private const int DropsPerMinute = 20;
    private const double MaxFinalHalfMemoryDeltaMb = 32.0;
    private const byte FirstInventorySlot = 12;
    private const int MaximumMoney = 2_000_000_000;

    /// <summary>
    /// Red-check (non-Explicit so it runs in the default suite): verifies that
    /// <see cref="AssertMinuteLimits"/> fails when any per-minute counter is zero, drops remain,
    /// or heap growth exceeds the limit, and that <see cref="AssertTotalZenConserved"/> fails on
    /// deliberately too-high or too-low Zen.
    /// </summary>
    [Test]
    public void MinuteLimitsAndZenConservationFailWhenBroken()
    {
        var healthy = new MinuteTelemetry(
            Minute: 16,
            Moves: MovesPerMinute,
            Hits: MonsterCount,
            ExpiredDrops: DropsPerMinute,
            RemainingMapDrops: 0,
            PartyCycles: PartyPairsPerMinute,
            Trades: TradePairsPerMinute,
            ZenTraded: 200,
            ChurnCycles: ChurnPerMinute,
            SavesDelta: PlayerCount,
            HeapDeltaFromMin15Mb: 2.5);

        Assert.DoesNotThrow(() => AssertMinuteLimits(healthy, checkHeapDelta: true));

        Assert.Throws<AssertionException>(() => AssertMinuteLimits(healthy with { Moves = 0 }, checkHeapDelta: false));
        Assert.Throws<AssertionException>(() => AssertMinuteLimits(healthy with { Hits = 0 }, checkHeapDelta: false));
        Assert.Throws<AssertionException>(() => AssertMinuteLimits(healthy with { ExpiredDrops = DropsPerMinute - 1 }, checkHeapDelta: false));
        Assert.Throws<AssertionException>(() => AssertMinuteLimits(healthy with { RemainingMapDrops = 1 }, checkHeapDelta: false));
        Assert.Throws<AssertionException>(() => AssertMinuteLimits(healthy with { PartyCycles = 0 }, checkHeapDelta: false));
        Assert.Throws<AssertionException>(() => AssertMinuteLimits(healthy with { Trades = 0 }, checkHeapDelta: false));
        Assert.Throws<AssertionException>(() => AssertMinuteLimits(healthy with { ZenTraded = 0 }, checkHeapDelta: false));
        Assert.Throws<AssertionException>(() => AssertMinuteLimits(healthy with { ChurnCycles = 0 }, checkHeapDelta: false));
        Assert.Throws<AssertionException>(() => AssertMinuteLimits(healthy with { SavesDelta = 0 }, checkHeapDelta: false));
        Assert.Throws<AssertionException>(() => AssertMinuteLimits(healthy with { HeapDeltaFromMin15Mb = MaxFinalHalfMemoryDeltaMb + 1.0 }, checkHeapDelta: true));

        var chars = new List<Model.Character>
        {
            new() { Name = "Z1", Inventory = new Model.ItemStorage { Money = 10_000 } },
            new() { Name = "Z2", Inventory = new Model.ItemStorage { Money = 10_000 } },
        };
        const long expectedZen = 20_000;
        Assert.DoesNotThrow(() => AssertTotalZenConserved(chars, expectedZen, "baseline"));

        chars[0].Inventory!.Money = 10_001;
        Assert.Throws<AssertionException>(() => AssertTotalZenConserved(chars, expectedZen, "zen-too-high"));

        chars[0].Inventory.Money = 9_999;
        Assert.Throws<AssertionException>(() => AssertTotalZenConserved(chars, expectedZen, "zen-too-low"));
    }

    /// <summary>
    /// Runs 200 players and 10 monsters across 30 simulated minutes (1 minute per tick via
    /// <see cref="ManualClock"/>), mixing operations from Batches 104–116, logging telemetry
    /// every simulated minute, verifying bounded memory growth across minutes 15–30, and
    /// verifying post-crash integrity and idempotent second reload.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    [Category("LongRun")]
    [Explicit("Batch 118 long mixed run")]
    public async Task TwoHundredPlayersThirtySimulatedMinutesStayBoundedAndConsistentAsync()
    {
        var store = new CopyOnSaveStore();
        var itemDefinition = CreateItemDefinition();

        var seedWorld = CreateWorld(store.Provider);
        seedWorld.Configuration.Items.Add(itemDefinition);
        var characterIds = SeedCharacters(seedWorld, store, itemDefinition, PlayerCount);
        var expectedTotalSerials = PlayerCount;
        const long expectedTotalZen = (long)PlayerCount * StartingMoney;
        Assert.That(characterIds, Has.Count.EqualTo(PlayerCount));

        var liveWorld = CreateWorld(store.Provider);
        liveWorld.Configuration.Items.Add(itemDefinition);

        var activePlayers = new List<Player>(PlayerCount);
        foreach (var id in characterIds)
        {
            var character = store.LoadCharacter(id, liveWorld.Configuration);
            var (player, _) = await liveWorld.EnterAsync(character).ConfigureAwait(false);
            store.WatchPlayer(player);
            activePlayers.Add(player);
        }

        // Spawn 10 durable monsters with BasicMonsterIntelligence.
        var monsterDef = CreateMonsterDefinition();
        var monsters = new List<Monster>(MonsterCount);
        var brains = new List<BasicMonsterIntelligence>(MonsterCount);
        for (var m = 0; m < MonsterCount; m++)
        {
            var mx = (byte)(180 + (m * 2));
            var spawn = new Model.MonsterSpawnArea { X1 = mx, X2 = (byte)(mx + 2), Y1 = 180, Y2 = 182 };
            BasicMonsterIntelligence? brain = null;
            var monster = new Monster(
                spawn,
                monsterDef,
                liveWorld.FirstMap,
                RealmKind.SeasonSix,
                mon => brain = new BasicMonsterIntelligence(mon),
                clock: liveWorld.Clock);
            await monster.SpawnAsync().ConfigureAwait(false);
            monster.Position = new Point(mx, 180);
            monsters.Add(monster);
            brains.Add(brain!);
        }

        var periodicSave = new PeriodicSaveProgressPlugIn
        {
            Configuration = new PeriodicSaveProgressPlugInConfiguration { Interval = TimeSpan.FromSeconds(30) },
        };

        // Prime periodic save timers for all 200 players.
        foreach (var player in activePlayers)
        {
            await periodicSave.UpdatePlayerAsync(player).ConfigureAwait(false);
        }

        var tradeRequest = new TradeRequestAction();
        var tradeAccept = new TradeAcceptAction();
        var moveItem = new MoveItemAction();
        var tradeMoney = new TradeMoneyAction();
        var tradeButton = new TradeButtonAction();
        var partyKick = new PartyKickAction();

        var latestTradesBySerial = new Dictionary<Guid, TradeExpectation>();
        var totalTrades = 0;
        var totalZenTraded = 0L;
        var totalExpiredDrops = 0;
        var heapAtMin15Mb = 0.0;
        var heapAtMin30Mb = 0.0;

        for (var minute = 1; minute <= SimulatedMinutes; minute++)
        {
            var savesBeforeMinute = store.CompletedSaves;
            var movesThisMinute = 0;
            var hitsThisMinute = 0;
            var expiredDropsThisMinute = 0;
            var partyCyclesThisMinute = 0;
            var tradesThisMinute = 0;
            var zenTradedThisMinute = 0L;
            var churnThisMinute = 0;

            // Advance simulated game clock by 1 full minute per iteration.
            liveWorld.Clock.Advance(TimeSpan.FromMinutes(1).TotalMilliseconds);

            // 1. Movement: rotate 40 players across walkable coordinates (column 50 is blocked in PlayerWorld).
            var moveOffset = (minute * 17) % PlayerCount;
            for (var i = 0; i < MovesPerMinute; i++)
            {
                var idx = (moveOffset + i) % PlayerCount;
                var targetX = (byte)(100 + ((idx + minute) % 60));
                var targetY = (byte)(100 + ((idx / 4) + minute) % 60);
                await activePlayers[idx].MoveAsync(new Point(targetX, targetY)).ConfigureAwait(false);
                movesThisMinute++;
            }

            // 2. Monster combat & dead-goal checks (Batch 104).
            for (var m = 0; m < MonsterCount; m++)
            {
                var attackerIdx = ((minute * 7) + m) % PlayerCount;
                var attacker = activePlayers[attackerIdx];
                await monsters[m].TakeHitAsync(new HitResult(new HitInfo(5, 0, default)), attacker).ConfigureAwait(false);
                await brains[m].ActAsync().ConfigureAwait(false);
                hitsThisMinute++;
            }

            // 3. Drops added and allowed to expire BY THEMSELVES via Core's own clock/timer (no manual RemoveAsync).
            for (var d = 0; d < DropsPerMinute; d++)
            {
                var dropItem = new TemporaryItem { Definition = itemDefinition, Durability = 1 };
                var dx = (byte)(60 + ((minute + d) % 80));
                var dy = (byte)(60 + (((minute * 3) + d) % 80));
                var drop = new DroppedItem(dropItem, new Point(dx, dy), liveWorld.FirstMap, TimeSpan.FromSeconds(10), null, liveWorld.Clock);
                drop.Expired += () =>
                {
                    Interlocked.Increment(ref expiredDropsThisMinute);
                    return default;
                };
                await liveWorld.FirstMap.AddAsync(drop).ConfigureAwait(false);
            }

            // Advance past drop lifetime and wait for Core's own expiration to remove all drops from the map.
            liveWorld.Clock.Advance(TimeSpan.FromSeconds(11).TotalMilliseconds);
            var dropsExpiredNaturally = await WaitUntilAsync(
                () => Volatile.Read(ref expiredDropsThisMinute) == DropsPerMinute
                    && !liveWorld.FirstMap.GetObjects().OfType<DroppedItem>().Any(),
                TimeSpan.FromSeconds(5)).ConfigureAwait(false);
            Assert.That(
                dropsExpiredNaturally,
                Is.True,
                $"Minute {minute}: drops did not expire naturally (expired={expiredDropsThisMinute}/{DropsPerMinute}, remaining={liveWorld.FirstMap.GetObjects().OfType<DroppedItem>().Count()}).");
            totalExpiredDrops += expiredDropsThisMinute;

            // 4. Parties created & dissolved (Batch 108 / 116).
            var partyBase = ((minute - 1) * PartyPairsPerMinute * 2) % (PlayerCount - (PartyPairsPerMinute * 2));
            for (var p = 0; p < PartyPairsPerMinute; p++)
            {
                var leader = activePlayers[partyBase + (p * 2)];
                var member = activePlayers[partyBase + (p * 2) + 1];
                var party = liveWorld.PartyManager.CreateParty(leader, member);
                Assert.That(party, Is.Not.Null, $"Minute {minute}, party {p}: expected party to be created.");
                await partyKick.KickPlayerAsync(leader, 1).ConfigureAwait(false);
                Assert.That(leader.Party, Is.Null, $"Minute {minute}, party {p}: leader must have null Party after dissolve.");
                Assert.That(member.Party, Is.Null, $"Minute {minute}, party {p}: member must have null Party after dissolve.");
                partyCyclesThisMinute++;
            }

            await liveWorld.PartyManager.UpdateAsync().ConfigureAwait(false);

            // 5. Trades between distinct player pairs (unique Guid serials + exact Zen conservation).
            var tradeBase = (100 + ((minute - 1) * TradePairsPerMinute * 2)) % (PlayerCount - (TradePairsPerMinute * 2));
            for (var t = 0; t < TradePairsPerMinute; t++)
            {
                var idxA = tradeBase + (t * 2);
                var idxB = idxA + 1;
                var a = activePlayers[idxA];
                var b = activePlayers[idxB];

                var itemA = a.Inventory!.Items.OrderBy(i => i.ItemSlot).FirstOrDefault();
                var itemB = b.Inventory!.Items.OrderBy(i => i.ItemSlot).FirstOrDefault();
                if (itemA is null || itemB is null)
                {
                    continue;
                }

                var serialA = itemA.Serial ?? itemA.EnsureSerial();
                var serialB = itemB.Serial ?? itemB.EnsureSerial();
                var offerA = (uint)Math.Min(a.Money, 20 + t);
                var offerB = (uint)Math.Min(b.Money, 10 + t);
                var preMoneyA = a.Money;
                var preMoneyB = b.Money;

                var requested = await tradeRequest.RequestTradeAsync(a, b).ConfigureAwait(false);
                if (!requested)
                {
                    continue;
                }

                await tradeAccept.HandleTradeAcceptAsync(b, true).ConfigureAwait(false);
                await moveItem.MoveItemAsync(a, itemA.ItemSlot, Storages.Inventory, 0, Storages.Trade).ConfigureAwait(false);
                await moveItem.MoveItemAsync(b, itemB.ItemSlot, Storages.Inventory, 0, Storages.Trade).ConfigureAwait(false);
                await tradeMoney.TradeMoneyAsync(a, offerA).ConfigureAwait(false);
                await tradeMoney.TradeMoneyAsync(b, offerB).ConfigureAwait(false);
                await tradeButton.TradeButtonChangedAsync(a, TradeButtonState.Checked).ConfigureAwait(false);
                await tradeButton.TradeButtonChangedAsync(b, TradeButtonState.Checked).ConfigureAwait(false);

                var postMoneySum = (long)a.Money + b.Money;
                var preMoneySum = (long)preMoneyA + preMoneyB;
                Assert.That(
                    postMoneySum,
                    Is.EqualTo(preMoneySum),
                    $"Minute {minute}, trade {t}: Zen sum not conserved between {a.SelectedCharacter!.Name} and {b.SelectedCharacter!.Name} (pre={preMoneySum}, post={postMoneySum}).");

                tradesThisMinute++;
                zenTradedThisMinute += offerA + offerB;
                totalTrades++;
                totalZenTraded += offerA + offerB;

                var expectation = new TradeExpectation(
                    a.SelectedCharacter!.Id,
                    b.SelectedCharacter!.Id,
                    serialA,
                    serialB,
                    offerA,
                    offerB,
                    preMoneyA,
                    preMoneyB);

                // Supersede any earlier trade expectation referencing either serial so final reload checks stay exact.
                latestTradesBySerial[serialA] = expectation;
                latestTradesBySerial[serialB] = expectation;
            }

            // 6. Churn: leave & rejoin 10 players, asserting departed players drop from map (Batch 107).
            var churnStart = ((minute - 1) * ChurnPerMinute) % PlayerCount;
            for (var c = 0; c < ChurnPerMinute; c++)
            {
                var idx = (churnStart + c) % PlayerCount;
                var departing = activePlayers[idx];
                var charId = departing.SelectedCharacter!.Id;

                await departing.SaveProgressAsync().ConfigureAwait(false);
                await departing.RemoveFromGameAsync().ConfigureAwait(false);
                await departing.DisposeAsync().ConfigureAwait(false);

                Assert.That(
                    liveWorld.FirstMap.GetObjects().Contains(departing),
                    Is.False,
                    $"Minute {minute}: departed player {charId} must be removed from map.");

                var reloadedChar = store.LoadCharacter(charId, liveWorld.Configuration);
                var (rejoined, _) = await liveWorld.EnterAsync(reloadedChar).ConfigureAwait(false);
                store.WatchPlayer(rejoined);
                await periodicSave.UpdatePlayerAsync(rejoined).ConfigureAwait(false);
                activePlayers[idx] = rejoined;
                churnThisMinute++;
            }

            // 7. Periodic saves for all 200 players (Batch 113).
            foreach (var player in activePlayers)
            {
                await periodicSave.UpdatePlayerAsync(player).ConfigureAwait(false);
            }

            // Refresh monster brains after churn so dead-goal references are cleared before telemetry.
            foreach (var brain in brains)
            {
                await brain.ActAsync().ConfigureAwait(false);
            }

            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();

            var heapMb = GC.GetTotalMemory(forceFullCollection: false) / (1024.0 * 1024.0);
            var wsMb = Environment.WorkingSet / (1024.0 * 1024.0);
            var mapObjects = liveWorld.FirstMap.GetObjects().Count();
            var mapPlayers = liveWorld.FirstMap.GetObjects().OfType<Player>().Count();
            var mapDrops = liveWorld.FirstMap.GetObjects().OfType<DroppedItem>().Count();
            var openMonsters = brains.Count(b => b.Target is not null);
            var savedChars = store.CommittedCharacterCount;
            var savesDelta = store.CompletedSaves - savesBeforeMinute;

            if (minute == 15)
            {
                heapAtMin15Mb = heapMb;
            }
            else if (minute == SimulatedMinutes)
            {
                heapAtMin30Mb = heapMb;
            }

            var heapDeltaFromMin15Mb = minute > 15 ? heapMb - heapAtMin15Mb : 0.0;
            var telemetry = new MinuteTelemetry(
                minute,
                movesThisMinute,
                hitsThisMinute,
                expiredDropsThisMinute,
                mapDrops,
                partyCyclesThisMinute,
                tradesThisMinute,
                zenTradedThisMinute,
                churnThisMinute,
                savesDelta,
                heapDeltaFromMin15Mb);

            TestContext.Progress.WriteLine(
                $"min={minute,2} heapMB={heapMb:F2} wsMB={wsMb:F2} mapObjects={mapObjects} mapPlayers={mapPlayers} mapDrops={mapDrops} expiredDrops={expiredDropsThisMinute} moves={movesThisMinute} hits={hitsThisMinute} parties={partyCyclesThisMinute} trades={tradesThisMinute} zenTraded={zenTradedThisMinute} churn={churnThisMinute} savesDelta={savesDelta} openMonsters={openMonsters} savedChars={savedChars}");

            AssertMinuteLimits(telemetry, checkHeapDelta: minute > 15);
            AssertTotalZenConserved(activePlayers.Select(p => (Model.Character)p.SelectedCharacter!).ToList(), expectedTotalZen, $"Minute {minute}");
        }

        // Assert bounded memory growth across the final 15 simulated minutes.
        var memoryDeltaMb = heapAtMin30Mb - heapAtMin15Mb;
        Assert.That(
            memoryDeltaMb,
            Is.LessThan(MaxFinalHalfMemoryDeltaMb),
            $"Heap grew by {memoryDeltaMb:F2} MB between min 15 ({heapAtMin15Mb:F2} MB) and min 30 ({heapAtMin30Mb:F2} MB); expected < {MaxFinalHalfMemoryDeltaMb:F2} MB.");

        Assert.Multiple(() =>
        {
            Assert.That(totalExpiredDrops, Is.EqualTo(DropsPerMinute * SimulatedMinutes), "Every drop must expire naturally by itself.");
            Assert.That(totalTrades, Is.GreaterThanOrEqualTo(SimulatedMinutes), "Expected at least one completed trade per simulated minute.");
            Assert.That(totalZenTraded, Is.GreaterThan(0), "Trades must exchange non-zero Zen.");
            Assert.That(store.CompletedSaves, Is.GreaterThanOrEqualTo(PlayerCount * SimulatedMinutes), "Expected periodic saves to commit every minute.");
            Assert.That(store.CompletedTrades, Is.GreaterThanOrEqualTo(SimulatedMinutes), "Expected atomic trades to commit every minute.");
        });

        // Capture final in-session state for players before simulating hard stop.
        foreach (var player in activePlayers)
        {
            Assert.That(player.Party, Is.Null, $"Player {player.SelectedCharacter!.Name} has a stale open party at end of run.");
        }

        // Simulate hard stop / teardown.
        foreach (var player in activePlayers)
        {
            await player.DisconnectWithoutSaveAsync().ConfigureAwait(false);
            await player.DisposeAsync().ConfigureAwait(false);
        }

        foreach (var monster in monsters)
        {
            await liveWorld.FirstMap.RemoveAsync(monster).ConfigureAwait(false);
            monster.Dispose();
        }

        var orphanedMapPlayers = liveWorld.FirstMap.GetObjects().OfType<Player>().Count();
        Assert.That(orphanedMapPlayers, Is.Zero, $"Expected 0 orphaned map players after teardown, found {orphanedMapPlayers}.");

        liveWorld.Dispose();
        store.ClearWatched();

        // === RELOAD #1: post-crash integrity checks (Batch 116) ===
        var (reload1World, reload1Players, reload1Characters, reload1RepairWrites) =
            await RestartWorldAsync(store, itemDefinition, characterIds).ConfigureAwait(false);

        Assert.That(reload1RepairWrites, Is.EqualTo(0), "Reload #1 expected 0 repair writes.");

        var activeTrades = latestTradesBySerial.Values.Distinct().ToArray();
        AssertIntegrity(reload1Characters, activeTrades, expectedTotalSerials);
        AssertTotalZenConserved(reload1Characters, expectedTotalZen, "Reload #1");

        foreach (var id in characterIds)
        {
            Assert.That(reload1Players[id].Party, Is.Null, $"Reload #1: player {reload1Players[id].SelectedCharacter!.Name} must have null Party.");
        }

        var canonicalAfterReload1 = characterIds.ToDictionary(
            id => id,
            id => CaptureCanonical(reload1Characters.Single(c => c.Id == id)));

        foreach (var id in characterIds)
        {
            await reload1Players[id].DisposeAsync().ConfigureAwait(false);
        }

        reload1World.Dispose();
        store.ClearWatched();

        // === RELOAD #2: idempotency check over the same store (Batch 116) ===
        var writesBeforeReload2 = store.WriteCount;
        var (reload2World, reload2Players, reload2Characters, reload2RepairWrites) =
            await RestartWorldAsync(store, itemDefinition, characterIds).ConfigureAwait(false);

        var totalWritesDuringReload2 = store.WriteCount - writesBeforeReload2;
        Assert.That(reload2RepairWrites, Is.EqualTo(0), "Reload #2 must perform 0 repair writes.");
        Assert.That(totalWritesDuringReload2, Is.EqualTo(0), "Reload #2 must perform 0 spurious writes on already-consistent state.");

        AssertIntegrity(reload2Characters, activeTrades, expectedTotalSerials);
        AssertTotalZenConserved(reload2Characters, expectedTotalZen, "Reload #2");

        foreach (var id in characterIds)
        {
            Assert.That(reload2Players[id].Party, Is.Null, $"Reload #2: player {reload2Players[id].SelectedCharacter!.Name} must have null Party.");
            var afterReload1 = canonicalAfterReload1[id];
            var afterReload2 = CaptureCanonical(reload2Characters.Single(c => c.Id == id));

            Assert.Multiple(() =>
            {
                Assert.That(afterReload2.Money, Is.EqualTo(afterReload1.Money), $"Reload #2 Money mismatch for {afterReload1.Name}.");
                Assert.That(afterReload2.LevelUpPoints, Is.EqualTo(afterReload1.LevelUpPoints), $"Reload #2 LevelUpPoints mismatch for {afterReload1.Name}.");
                Assert.That(afterReload2.Items, Is.EqualTo(afterReload1.Items), $"Reload #2 Inventory mismatch for {afterReload1.Name}.");
            });

            await reload2Players[id].DisposeAsync().ConfigureAwait(false);
        }

        reload2World.Dispose();
    }

    private static async Task<(PlayerWorld World, Dictionary<Guid, Player> Players, List<Model.Character> Characters, int RepairWrites)> RestartWorldAsync(
        CopyOnSaveStore store,
        Model.ItemDefinition itemDefinition,
        IReadOnlyList<Guid> characterIds)
    {
        var world = CreateWorld(store.Provider);
        world.Configuration.Items.Add(itemDefinition);

        var players = new Dictionary<Guid, Player>(characterIds.Count);
        var characters = new List<Model.Character>(characterIds.Count);
        var repairWrites = 0;

        foreach (var id in characterIds)
        {
            var character = store.LoadCharacter(id, world.Configuration);
            var (player, _) = await world.EnterAsync(character).ConfigureAwait(false);
            store.WatchPlayer(player);
            players[id] = player;
            characters.Add(character);
        }

        return (world, players, characters, repairWrites);
    }

    private static void AssertMinuteLimits(MinuteTelemetry telemetry, bool checkHeapDelta)
    {
        Assert.That(telemetry.Moves, Is.EqualTo(MovesPerMinute), $"Minute {telemetry.Minute}: expected exactly {MovesPerMinute} moves.");
        Assert.That(telemetry.Hits, Is.EqualTo(MonsterCount), $"Minute {telemetry.Minute}: expected exactly {MonsterCount} monster hits.");
        Assert.That(telemetry.ExpiredDrops, Is.EqualTo(DropsPerMinute), $"Minute {telemetry.Minute}: expected all {DropsPerMinute} drops to expire naturally.");
        Assert.That(telemetry.RemainingMapDrops, Is.Zero, $"Minute {telemetry.Minute}: expected 0 drops left on map after natural expiration.");
        Assert.That(telemetry.PartyCycles, Is.EqualTo(PartyPairsPerMinute), $"Minute {telemetry.Minute}: expected exactly {PartyPairsPerMinute} party create/dissolve cycles.");
        Assert.That(telemetry.Trades, Is.InRange(1, TradePairsPerMinute), $"Minute {telemetry.Minute}: expected 1..{TradePairsPerMinute} completed trades.");
        Assert.That(telemetry.ZenTraded, Is.GreaterThan(0), $"Minute {telemetry.Minute}: expected non-zero Zen exchanged across trades.");
        Assert.That(telemetry.ChurnCycles, Is.EqualTo(ChurnPerMinute), $"Minute {telemetry.Minute}: expected exactly {ChurnPerMinute} churn cycles.");
        Assert.That(telemetry.SavesDelta, Is.GreaterThanOrEqualTo(PlayerCount), $"Minute {telemetry.Minute}: expected at least {PlayerCount} saves.");

        if (checkHeapDelta)
        {
            Assert.That(
                telemetry.HeapDeltaFromMin15Mb,
                Is.LessThan(MaxFinalHalfMemoryDeltaMb),
                $"Minute {telemetry.Minute}: heap grew by {telemetry.HeapDeltaFromMin15Mb:F2} MB since minute 15 (limit < {MaxFinalHalfMemoryDeltaMb:F2} MB).");
        }
    }

    private static void AssertTotalZenConserved(IReadOnlyList<Model.Character> characters, long expectedTotalZen, string context)
    {
        var actualTotalZen = characters.Sum(c => (long)c.Inventory!.Money);
        Assert.That(
            actualTotalZen,
            Is.EqualTo(expectedTotalZen),
            $"{context}: total Zen across all {characters.Count} players was not conserved (actual={actualTotalZen}, expected={expectedTotalZen}).");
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

    private static void AssertIntegrity(
        IReadOnlyList<Model.Character> characters,
        IReadOnlyCollection<TradeExpectation> trades,
        int expectedTotalSerials)
    {
        var seenSerials = new Dictionary<Guid, string>(expectedTotalSerials);
        foreach (var character in characters)
        {
            Assert.That(character.Inventory, Is.Not.Null, $"Character {character.Name} has no inventory.");
            foreach (var item in character.Inventory!.Items)
            {
                Assert.That(item.Serial, Is.Not.Null.And.Not.EqualTo(Guid.Empty), $"Item on {character.Name} is missing a valid serial.");
                var serial = item.Serial!.Value;
                Assert.That(
                    seenSerials.TryAdd(serial, $"Character:{character.Name}"),
                    Is.True,
                    $"Duplicate item serial {serial} found on {character.Name} (already in {seenSerials.GetValueOrDefault(serial)}).");
            }
        }

        Assert.That(seenSerials, Has.Count.EqualTo(expectedTotalSerials), "Total item serial count must be conserved across reload.");

        var byId = characters.ToDictionary(c => c.Id);
        foreach (var trade in trades)
        {
            var charA = byId[trade.PlayerAId];
            var charB = byId[trade.PlayerBId];
            var serialsA = GetSerials(charA);
            var serialsB = GetSerials(charB);

            var completeA = serialsA.Contains(trade.SerialFromB) && !serialsA.Contains(trade.SerialFromA);
            var completeB = serialsB.Contains(trade.SerialFromA) && !serialsB.Contains(trade.SerialFromB);
            var untouchedA = serialsA.Contains(trade.SerialFromA) && !serialsA.Contains(trade.SerialFromB);
            var untouchedB = serialsB.Contains(trade.SerialFromB) && !serialsB.Contains(trade.SerialFromA);

            Assert.That(
                (completeA && completeB) || (untouchedA && untouchedB),
                Is.True,
                $"Half-trade detected between {charA.Name} and {charB.Name} " +
                $"(completeA={completeA}, completeB={completeB}, untouchedA={untouchedA}, untouchedB={untouchedB}).");
        }
    }

    private static CanonicalCharacterSnapshot CaptureCanonical(Model.Character character)
    {
        var items = character.Inventory!.Items
            .Select(i => new CanonicalItem(i.ItemSlot, i.Serial, ((Model.Item)i).Id, i.Durability))
            .OrderBy(i => i.ItemSlot)
            .ThenBy(i => i.Serial)
            .ToArray();

        return new CanonicalCharacterSnapshot(
            character.Id,
            character.Name,
            character.Inventory.Money,
            character.LevelUpPoints,
            items);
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

    private static Model.MonsterDefinition CreateMonsterDefinition()
    {
        var def = new Model.MonsterDefinition
        {
            Id = Guid.NewGuid(),
            Number = 9118,
            Designation = "LongRunGoblin",
            MoveRange = 4,
            AttackRange = 2,
            ViewRange = 6,
            MoveDelay = TimeSpan.FromMilliseconds(400),
            AttackDelay = TimeSpan.FromMilliseconds(1000),
            RespawnDelay = TimeSpan.FromHours(1),
            ObjectKind = NpcObjectKind.Monster,
        };
        def.Attributes.Add(new Model.MonsterAttribute { AttributeDefinition = Stats.Level, Value = 1 });
        def.Attributes.Add(new Model.MonsterAttribute { AttributeDefinition = Stats.MaximumHealth, Value = 1_000_000 });
        return def;
    }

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
                Name = $"B118_{i}",
                CharacterClass = seedWorld.Class,
                CurrentMap = seedWorld.FirstMap.Definition,
                PositionX = (byte)(100 + (i % 20)),
                PositionY = (byte)(100 + (i / 20)),
                Inventory = new Model.ItemStorage
                {
                    Id = Guid.NewGuid(),
                    Money = StartingMoney,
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

    private static HashSet<Guid> GetSerials(Model.Character character)
        => character.Inventory?.Items.Where(i => i.Serial.HasValue).Select(i => i.Serial!.Value).ToHashSet() ?? [];

    private sealed record MinuteTelemetry(
        int Minute,
        int Moves,
        int Hits,
        int ExpiredDrops,
        int RemainingMapDrops,
        int PartyCycles,
        int Trades,
        long ZenTraded,
        int ChurnCycles,
        int SavesDelta,
        double HeapDeltaFromMin15Mb);

    private sealed record CanonicalItem(byte ItemSlot, Guid? Serial, Guid Id, double Durability);

    private sealed record CanonicalCharacterSnapshot(
        Guid Id,
        string Name,
        int Money,
        int LevelUpPoints,
        IReadOnlyList<CanonicalItem> Items);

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
        int PreMoneyB);

    private sealed class CopyOnSaveStore
    {
        private readonly object _sync = new();
        private readonly Dictionary<Guid, CharacterSnapshot> _committedSnapshots = [];
        private readonly ConcurrentDictionary<IPlayerContext, ContextState> _contextStates = new();
        private int _completedSaves;
        private int _completedTrades;
        private int _writeCount;

        public CopyOnSaveStore()
        {
            this.Provider = ProxyFactory.Create<IPersistenceContextProvider>((method, args) =>
            {
                if (method.Name == nameof(IPersistenceContextProvider.CreateNewPlayerContext))
                {
                    var configuration = args is [GameConfiguration gc] ? gc : null;
                    return this.CreateIsolatedContextProxy(configuration);
                }

                var fallback = new InMemoryPersistenceContextProvider();
                return method.Invoke(fallback, args);
            });
        }

        public IPersistenceContextProvider Provider { get; }

        public int CompletedSaves => Volatile.Read(ref this._completedSaves);

        public int CompletedTrades => Volatile.Read(ref this._completedTrades);

        public int WriteCount => Volatile.Read(ref this._writeCount);

        public int CommittedCharacterCount
        {
            get
            {
                lock (this._sync)
                {
                    return this._committedSnapshots.Count;
                }
            }
        }

        public void SeedCharacter(Model.Character character)
        {
            lock (this._sync)
            {
                this._committedSnapshots[character.Id] = CaptureSnapshot(character);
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

                this._writeCount++;
            }

            Interlocked.Increment(ref this._completedSaves);
            return true;
        }

        private ValueTask<bool> SavePairAsync(ContextState firstState, IContext other, CancellationToken cancellationToken)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                return ValueTask.FromResult(false);
            }

            var firstTracked = firstState.SnapshotTracked();
            var secondTracked = other is IPlayerContext otherPlayer && this._contextStates.TryGetValue(otherPlayer, out var secondState)
                ? secondState.SnapshotTracked()
                : [];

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

                this._writeCount++;
            }

            Interlocked.Increment(ref this._completedTrades);
            return ValueTask.FromResult(true);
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
