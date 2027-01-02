// <copyright file="Batch109SaveUnderLoadTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using System.Collections.Concurrent;
using System.Reflection;
using System.Threading;
using HNMO.DataModel;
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
/// Batch 109 — Verifies saving under load across 200 players and 20 hard-stop restarts
/// preserves completed saves, avoids item serial duplication, and keeps trades atomic.
/// </summary>
[TestFixture]
internal sealed class Batch109SaveUnderLoadTests
{
    private const int PlayerCount = 200;
    private const int StopIterations = 20;
    private const int TradePairCount = 10;
    private const byte FirstInventorySlot = 12;
    private const byte LastInventorySlot = 75;
    private const int MaximumMoney = 2_000_000_000;

    /// <summary>
    /// Simulates 200 persisted players gaining items with unique serials, Zen, and level-up points
    /// while periodic saves and multi-stage trades run, hard-stopping 20 times and verifying full
    /// consistency after reloading all characters from the shared <see cref="InMemoryPersistenceContextProvider"/>.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task SaveUnderLoadAcrossTwentyStopsIsConsistentAsync()
    {
        var sharedStore = new InMemoryPersistenceContextProvider();
        var tracking = new TrackingPersistenceProvider(sharedStore);

        var seedWorld = CreateWorld(tracking.Provider);
        var itemDefinition = new Model.ItemDefinition
        {
            Id = Guid.NewGuid(),
            Group = 14,
            Number = 13,
            Width = 1,
            Height = 1,
            Durability = 1,
            Name = "Jewel of Bless",
        };
        seedWorld.Configuration.Items.Add(itemDefinition);

        var characterIds = SeedCharacters(seedWorld, sharedStore, itemDefinition);
        Assert.That(characterIds, Has.Count.EqualTo(PlayerCount));

        // Baseline snapshot after initial seed save.
        var lastSaved = new Dictionary<Guid, CharacterSnapshot>(PlayerCount);
        var initialLoaded = await LoadAllCharactersAsync(sharedStore, seedWorld.Configuration, characterIds).ConfigureAwait(false);
        foreach (var character in initialLoaded)
        {
            lastSaved[character.Id] = CaptureSnapshot(character);
        }

        var periodicSave = new PeriodicSaveProgressPlugIn
        {
            Configuration = new PeriodicSaveProgressPlugInConfiguration { Interval = TimeSpan.FromSeconds(1) },
        };

        var random = new Random(109);
        var tradeRequest = new TradeRequestAction();
        var tradeAccept = new TradeAcceptAction();
        var moveItem = new MoveItemAction();
        var tradeMoney = new TradeMoneyAction();
        var tradeButton = new TradeButtonAction();

        for (var iteration = 0; iteration < StopIterations; iteration++)
        {
            var world = CreateWorld(tracking.Provider);
            world.Configuration.Items.Add(itemDefinition);

            var playersById = new Dictionary<Guid, Player>(PlayerCount);
            var activePlayers = new List<Player>(PlayerCount);

            // Reload all 200 persisted characters into the fresh world.
            var characters = await LoadAllCharactersAsync(sharedStore, world.Configuration, characterIds).ConfigureAwait(false);
            foreach (var character in characters)
            {
                var (player, _) = await world.EnterAsync(character).ConfigureAwait(false);
                playersById[character.Id] = player;
                activePlayers.Add(player);
                tracking.WatchPlayer(character.Id, player);

                // Initialize periodic save timer for this player.
                await periodicSave.UpdatePlayerAsync(player).ConfigureAwait(false);
            }

            // Grant progress (Zen, LevelUpPoints, and a uniquely serialized item) across the roster.
            for (var i = 0; i < activePlayers.Count; i++)
            {
                var player = activePlayers[i];
                var character = player.SelectedCharacter!;
                var zenGain = 50 + (iteration * 7) + (i % 19);
                var pointsGain = 1 + ((iteration + i) % 5);

                Assert.That(player.TryAddMoney(zenGain), Is.True);
                character.LevelUpPoints += pointsGain;

                // Keep inventories bounded so Trade always has free slots while still adding unique serials each stop.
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

            // Advance clock so periodic saves run for a rotating subset of players (and all players on periodic-save stops).
            world.Clock.Advance(2000);
            var saveModulo = iteration % 4 == 0 ? 1 : 2;
            for (var i = 0; i < activePlayers.Count; i++)
            {
                if (i % saveModulo == 0)
                {
                    await periodicSave.UpdatePlayerAsync(activePlayers[i]).ConfigureAwait(false);
                }
            }

            // Record baseline snapshots for all players whose saves completed up to this point.
            UpdateCompletedSnapshots(tracking, playersById, lastSaved);

            // Start trades across distinct pairs and stop at varied stages (0..6).
            var pairOffset = (iteration * 3) % (PlayerCount - (TradePairCount * 2));
            var inFlightTrades = new List<TradeExpectation>(TradePairCount);
            for (var p = 0; p < TradePairCount; p++)
            {
                var a = activePlayers[pairOffset + (p * 2)];
                var b = activePlayers[pairOffset + (p * 2) + 1];
                var stopStage = (iteration + p) % 7;

                var itemA = a.Inventory!.Items.OrderBy(x => x.ItemSlot).FirstOrDefault();
                var itemB = b.Inventory!.Items.OrderBy(x => x.ItemSlot).FirstOrDefault();
                if (itemA is null || itemB is null)
                {
                    continue;
                }

                var serialA = itemA.Serial ?? itemA.EnsureSerial();
                var serialB = itemB.Serial ?? itemB.EnsureSerial();
                var slotA = itemA.ItemSlot;
                var slotB = itemB.ItemSlot;
                var offerMoneyA = (uint)Math.Min(a.Money, 25 + p);
                var offerMoneyB = (uint)Math.Min(b.Money, 10 + p);
                var preMoneyA = a.Money;
                var preMoneyB = b.Money;

                // Ensure any pre-trade state is captured in the baseline.
                var expectation = new TradeExpectation(
                    a.SelectedCharacter!.Id,
                    b.SelectedCharacter!.Id,
                    serialA,
                    serialB,
                    offerMoneyA,
                    offerMoneyB,
                    preMoneyA,
                    preMoneyB);

                var requested = await tradeRequest.RequestTradeAsync(a, b).ConfigureAwait(false);
                Assert.That(requested, Is.True, $"Iteration {iteration}, pair {p}: trade request should succeed.");
                inFlightTrades.Add(expectation);

                if (stopStage >= 1)
                {
                    await tradeAccept.HandleTradeAcceptAsync(b, true).ConfigureAwait(false);
                }

                if (stopStage >= 2)
                {
                    await moveItem.MoveItemAsync(a, slotA, Storages.Inventory, 0, Storages.Trade).ConfigureAwait(false);
                    await moveItem.MoveItemAsync(b, slotB, Storages.Inventory, 0, Storages.Trade).ConfigureAwait(false);
                }

                if (stopStage >= 3)
                {
                    await tradeMoney.TradeMoneyAsync(a, offerMoneyA).ConfigureAwait(false);
                    await tradeMoney.TradeMoneyAsync(b, offerMoneyB).ConfigureAwait(false);
                }

                if (stopStage >= 4)
                {
                    await tradeButton.TradeButtonChangedAsync(a, TradeButtonState.Checked).ConfigureAwait(false);
                }

                if (stopStage >= 5)
                {
                    // Commit the trade atomically on both sides.
                    await tradeButton.TradeButtonChangedAsync(b, TradeButtonState.Checked).ConfigureAwait(false);
                }

                if (stopStage == 6)
                {
                    // Mid-save pressure: trigger saves for non-trading neighbors right alongside the trade stop.
                    var neighborIdx = (pairOffset + (TradePairCount * 2) + p) % PlayerCount;
                    var neighbor = activePlayers[neighborIdx];
                    if (neighbor.TradeSession is null)
                    {
                        neighbor.TryAddMoney(15);
                        neighbor.SelectedCharacter!.LevelUpPoints += 1;
                        await neighbor.SaveProgressAsync().ConfigureAwait(false);
                    }
                }
            }

            // Capture any saves that finished before the hard stop (including atomic trade pair commits).
            UpdateCompletedSnapshots(tracking, playersById, lastSaved);

            // Simulate a hard stop across the roster: disconnect without issuing a final graceful save.
            // Open trades unwind via disconnect without leaving detached items behind.
            var stopOrder = activePlayers.OrderBy(_ => random.Next()).ToList();
            foreach (var player in stopOrder)
            {
                await player.DisconnectWithoutSaveAsync().ConfigureAwait(false);
            }

            // Allow any asynchronous partner trade-cancel notifications to finish cleanly.
            for (var wait = 0; wait < 200 && activePlayers.Any(p => p.TradeSession is not null); wait++)
            {
                await Task.Delay(5).ConfigureAwait(false);
            }

            foreach (var player in activePlayers)
            {
                await player.DisposeAsync().ConfigureAwait(false);
            }

            tracking.ClearWatched();

            // Simulate restart: brand-new PlayerWorld over the same InMemoryPersistenceContextProvider.
            var restartedWorld = CreateWorld(sharedStore);
            var reloaded = await LoadAllCharactersAsync(sharedStore, restartedWorld.Configuration, characterIds).ConfigureAwait(false);
            var reloadedById = reloaded.ToDictionary(c => c.Id);

            // Invariant 2: zero duplicate item serials across all 200 inventories combined.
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

            // Invariant 3: every trade in flight at the stop is either complete on BOTH sides or NOT applied on either side.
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

                if (completeA && completeB)
                {
                    completedTradeIds.Add(trade.PlayerAId);
                    completedTradeIds.Add(trade.PlayerBId);

                    var expectedMoneyA = trade.PreMoneyA - (int)trade.OfferMoneyA + (int)trade.OfferMoneyB;
                    var expectedMoneyB = trade.PreMoneyB - (int)trade.OfferMoneyB + (int)trade.OfferMoneyA;
                    Assert.That(charA.Inventory!.Money, Is.GreaterThanOrEqualTo(expectedMoneyA), $"Iteration {iteration}: {charA.Name} lost Zen from completed trade.");
                    Assert.That(charB.Inventory!.Money, Is.GreaterThanOrEqualTo(expectedMoneyB), $"Iteration {iteration}: {charB.Name} lost Zen from completed trade.");
                }
                else
                {
                    Assert.That(charA.Inventory!.Money, Is.GreaterThanOrEqualTo(trade.PreMoneyA), $"Iteration {iteration}: {charA.Name} lost Zen from aborted trade.");
                    Assert.That(charB.Inventory!.Money, Is.GreaterThanOrEqualTo(trade.PreMoneyB), $"Iteration {iteration}: {charB.Name} lost Zen from aborted trade.");
                }
            }

            // Invariant 1: every player has at least the money, level-up points, and items from the last completed save.
            foreach (var character in reloaded)
            {
                var baseline = lastSaved[character.Id];
                var currentSerials = GetSerials(character);

                if (!completedTradeIds.Contains(character.Id))
                {
                    Assert.That(
                        character.Inventory!.Money,
                        Is.GreaterThanOrEqualTo(baseline.Money),
                        $"Iteration {iteration}: {character.Name} regressed money below last saved value ({baseline.Money}).");
                }

                Assert.That(
                    character.LevelUpPoints,
                    Is.GreaterThanOrEqualTo(baseline.LevelUpPoints),
                    $"Iteration {iteration}: {character.Name} regressed LevelUpPoints below last saved value ({baseline.LevelUpPoints}).");

                if (!completedTradeIds.Contains(character.Id))
                {
                    foreach (var serial in baseline.ItemSerials)
                    {
                        Assert.That(
                            currentSerials.Contains(serial),
                            Is.True,
                            $"Iteration {iteration}: {character.Name} lost saved item serial {serial}.");
                    }
                }
            }

            // Refresh baseline for the next iteration to the persisted state verified after restart.
            foreach (var character in reloaded)
            {
                lastSaved[character.Id] = CaptureSnapshot(character);
            }
        }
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

    private static List<Guid> SeedCharacters(PlayerWorld seedWorld, InMemoryPersistenceContextProvider sharedStore, Model.ItemDefinition itemDefinition)
    {
        var ids = new List<Guid>(PlayerCount);
        using var context = sharedStore.CreateNewPlayerContext(seedWorld.Configuration);

        for (var i = 0; i < PlayerCount; i++)
        {
            var account = context.CreateNew<Model.Account>();
            account.LoginName = $"batch109_user_{i}";

            var character = context.CreateNew<Model.Character>();
            character.Name = $"B109_{i}";
            character.CharacterClass = seedWorld.Class;
            character.CurrentMap = seedWorld.FirstMap.Definition;
            character.PositionX = (byte)(100 + (i % 20));
            character.PositionY = (byte)(100 + (i / 20));
            character.Inventory = context.CreateNew<Model.ItemStorage>();
            character.Inventory.Money = 1_000;
            character.LevelUpPoints = 0;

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

            account.Characters.Add(character);
            ids.Add(character.Id);
        }

        Assert.That(context.SaveChangesAsync().AsTask().GetAwaiter().GetResult(), Is.True);
        return ids;
    }

    private static async Task<List<Model.Character>> LoadAllCharactersAsync(
        InMemoryPersistenceContextProvider sharedStore,
        Model.GameConfiguration configuration,
        IReadOnlyList<Guid> characterIds)
    {
        using var context = sharedStore.CreateNewPlayerContext(configuration);
        var result = new List<Model.Character>(characterIds.Count);
        foreach (var id in characterIds)
        {
            var character = await context.GetByIdAsync<Model.Character>(id).ConfigureAwait(false);
            Assert.That(character, Is.Not.Null, $"Persisted character {id} missing from shared store.");
            result.Add(character!);
        }

        return result;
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

    private static CharacterSnapshot CaptureSnapshot(Model.Character character)
        => new(character.Inventory?.Money ?? 0, character.LevelUpPoints, GetSerials(character));

    private static void UpdateCompletedSnapshots(
        TrackingPersistenceProvider tracking,
        IReadOnlyDictionary<Guid, Player> playersById,
        Dictionary<Guid, CharacterSnapshot> lastSaved)
    {
        foreach (var characterId in tracking.DrainSavedCharacterIds())
        {
            if (playersById.TryGetValue(characterId, out var player) && player.SelectedCharacter is { } character)
            {
                lastSaved[characterId] = CaptureSnapshot((Model.Character)character);
            }
        }
    }

    private readonly record struct CharacterSnapshot(int Money, int LevelUpPoints, HashSet<Guid> ItemSerials);

    private readonly record struct TradeExpectation(
        Guid PlayerAId,
        Guid PlayerBId,
        Guid SerialFromA,
        Guid SerialFromB,
        uint OfferMoneyA,
        uint OfferMoneyB,
        int PreMoneyA,
        int PreMoneyB);

    private sealed class TrackingPersistenceProvider
    {
        private readonly InMemoryPersistenceContextProvider _inner;
        private readonly ConcurrentQueue<Guid> _savedCharacterIds = new();
        private readonly ConcurrentDictionary<Guid, Player> _watched = new();
        private readonly ConcurrentDictionary<IPlayerContext, Guid> _contextOwners = new();
        private readonly ConcurrentDictionary<IPlayerContext, IPlayerContext> _proxyToInner = new();

        public TrackingPersistenceProvider(InMemoryPersistenceContextProvider inner)
        {
            this._inner = inner;
            this.Provider = ProxyFactory.Create<IPersistenceContextProvider>((method, args) =>
            {
                if (method.Name == nameof(IPersistenceContextProvider.CreateNewPlayerContext))
                {
                    var innerCtx = (IPlayerContext)method.Invoke(this._inner, args)!;
                    IPlayerContext? proxy = null;
                    proxy = ProxyFactory.Create<IPlayerContext>((m, a) =>
                    {
                        if (m.Name == nameof(IContext.SavePairAtomicallyAsync) && a is [IContext other, CancellationToken ct])
                        {
                            var unwrappedOther = other is IPlayerContext otherProxy && this._proxyToInner.TryGetValue(otherProxy, out var otherInner)
                                ? otherInner
                                : other;
                            var pairTask = innerCtx.SavePairAtomicallyAsync(unwrappedOther, ct);
                            return this.TrackPairSaveAsync(proxy!, unwrappedOther, pairTask);
                        }

                        var result = m.Invoke(innerCtx, a);
                        if (m.Name == nameof(IContext.SaveChangesAsync) && result is ValueTask<bool> vt)
                        {
                            return this.TrackSaveAsync(proxy!, vt);
                        }

                        return result;
                    });
                    this._proxyToInner[proxy] = innerCtx;
                    return proxy;
                }

                return method.Invoke(this._inner, args);
            });
        }

        public IPersistenceContextProvider Provider { get; }

        public void WatchPlayer(Guid characterId, Player player)
        {
            this._watched[characterId] = player;
            if (GetPersistenceContext(player) is { } ctx)
            {
                this._contextOwners[ctx] = characterId;
                if (this._proxyToInner.TryGetValue(ctx, out var inner))
                {
                    this._contextOwners[inner] = characterId;
                }
            }
        }

        public void ClearWatched()
        {
            this._watched.Clear();
            this._contextOwners.Clear();
            this._proxyToInner.Clear();
            while (this._savedCharacterIds.TryDequeue(out _))
            {
            }
        }

        public List<Guid> DrainSavedCharacterIds()
        {
            var list = new List<Guid>();
            while (this._savedCharacterIds.TryDequeue(out var id))
            {
                list.Add(id);
            }

            return list;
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

        private async ValueTask<bool> TrackSaveAsync(IPlayerContext context, ValueTask<bool> innerSave)
        {
            var saved = await innerSave.ConfigureAwait(false);
            if (saved && this._contextOwners.TryGetValue(context, out var ownerId))
            {
                this._savedCharacterIds.Enqueue(ownerId);
            }

            return saved;
        }

        private async ValueTask<bool> TrackPairSaveAsync(IPlayerContext first, IContext second, ValueTask<bool> innerSave)
        {
            var saved = await innerSave.ConfigureAwait(false);
            if (saved)
            {
                if (this._contextOwners.TryGetValue(first, out var firstId))
                {
                    this._savedCharacterIds.Enqueue(firstId);
                }

                if (second is IPlayerContext secondPlayer && this._contextOwners.TryGetValue(secondPlayer, out var secondId))
                {
                    this._savedCharacterIds.Enqueue(secondId);
                }
            }

            return saved;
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
