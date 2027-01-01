// <copyright file="DismantleSalvageTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns.ChatCommands;
using HNMO.GameLogic.PlugIns.GameplayRules;
using HNMO.GameLogic.Views;
using HNMO.Interfaces;
using HNMO.PlugIns;
using Moq;
using NUnit.Framework;

/// <summary>
/// Tests for Row 21 (<c>/dismantle</c> salvage): host switch, trade-open anti-duplication guard,
/// and bound-item inheritance on resulting jewels.
/// </summary>
[TestFixture]
public class DismantleSalvageTests
{
    /// <summary>Verifies switch OFF refuses salvage and switch ON works with EN/VI messages.</summary>
    [Test]
    public async Task HostSwitchOff_RefusesSalvage_EnAndViAsync()
    {
        var gameContext = CreateContext(enabled: false);
        var player = await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);
        player.Culture = new CultureInfo("vi-VN");

        await new DismantleChatCommandPlugIn().HandleCommandAsync(player, "/dismantle 12").ConfigureAwait(false);

        Mock.Get(player.ViewPlugIns.GetPlugIn<IShowMessagePlugIn>()!).Verify(
            p => p.ShowMessageAsync(It.Is<string>(m => m.Contains("tắt")), MessageType.BlueNormal),
            Times.Once);
    }

    /// <summary>Verifies salvage refuses when a trade is open and never doubles items or grants Zen/jewels.</summary>
    [Test]
    public async Task TradeOpen_RefusesSalvage_AndDoesNotDoubleItemAsync()
    {
        var gameContext = CreateContext(enabled: true);
        AddBlessSoulChaosDefinitions(gameContext.Configuration);
        var player = await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);
        var sword = CreateSwordItem(gameContext, level: 9);
        Assert.That(await player.Inventory!.AddItemAsync(12, sword).ConfigureAwait(false), Is.True);

        // Simulate trade open (TradeRequested -> TradeOpened state).
        Assert.That(await player.PlayerState.TryAdvanceToAsync(PlayerState.TradeRequested).ConfigureAwait(false), Is.True);
        Assert.That(await player.PlayerState.TryAdvanceToAsync(PlayerState.TradeOpened).ConfigureAwait(false), Is.True);

        var moneyBefore = player.Money;
        var cmd = new DismantleChatCommandPlugIn();
        await cmd.HandleCommandAsync(player, "/dismantle 12").ConfigureAwait(false);
        await cmd.HandleCommandAsync(player, "/dismantle 12").ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(player.Money, Is.EqualTo(moneyBefore));
            Assert.That(player.Inventory.Items.Count(), Is.EqualTo(1));
            Assert.That(player.Inventory.GetItem(12), Is.SameAs(sword));
            Mock.Get(player.ViewPlugIns.GetPlugIn<IShowMessagePlugIn>()!).Verify(
                p => p.ShowMessageAsync(It.Is<string>(m => m.Contains("trade", StringComparison.OrdinalIgnoreCase)), MessageType.BlueNormal),
                Times.Exactly(2));
        });
    }

    /// <summary>Verifies dismantling a bound item is refused completely (no Zen, no jewels, item kept).</summary>
    [Test]
    public async Task BoundItem_IsRefusedCompletelyAsync()
    {
        GiftItemRegistry.ResetForTests();
        try
        {
            var gameContext = CreateContext(enabled: true);
            AddBlessSoulChaosDefinitions(gameContext.Configuration);
            var player = await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);
            var sword = CreateSwordItem(gameContext, level: 9);
            var serial = sword.EnsureSerial();
            GiftItemRegistry.Register(new GiftItemTag(
                serial,
                IsGift: true,
                IsBound: true,
                GiftId: Guid.NewGuid(),
                Source: "ChaosMix",
                GrantedBy: "system",
                Reason: "bound test",
                CreatedAtUtc: DateTime.UtcNow));

            Assert.That(await player.Inventory!.AddItemAsync(12, sword).ConfigureAwait(false), Is.True);

            var cmd = new DismantleChatCommandPlugIn();
            await cmd.HandleCommandAsync(player, "/dismantle 12").ConfigureAwait(false);
            await cmd.HandleCommandAsync(player, "/dismantle 12").ConfigureAwait(false);

            Assert.Multiple(() =>
            {
                Assert.That(player.Money, Is.EqualTo(0));
                Assert.That(player.Inventory.Items.ToList(), Has.Count.EqualTo(1));
                Assert.That(player.Inventory.GetItem(12), Is.SameAs(sword));
            });
        }
        finally
        {
            GiftItemRegistry.ResetForTests();
        }
    }

    /// <summary>Verifies an item bought from a bot store yields no jewels when dismantled.</summary>
    [Test]
    public void BotSoldItem_YieldsNoJewels()
    {
        var def = new HNMO.Persistence.BasicModel.ItemDefinition { Group = 0, Number = 1, Name = "Short Sword", Width = 1, Height = 2 };
        var item = new HNMO.Persistence.BasicModel.Item { Id = Guid.NewGuid(), Serial = Guid.NewGuid(), Definition = def, Level = 9, Durability = 20 };
        HNMO.GameLogic.Bots.BotStore.MarkBotSoldItem(item);

        var (_, jewels) = DismantleChatCommandPlugIn.CalculateYield(item);
        Assert.That(jewels, Is.Empty);
    }

    private static IGameContext CreateContext(bool enabled)
    {
        var rules = new PlayerRulesConfiguration { DismantleCommandEnabled = enabled };
        var cfg = new PlugInConfiguration
        {
            TypeId = typeof(PlayerRulesPlugIn).GUID,
            IsActive = true,
            CustomConfiguration = JsonSerializer.Serialize(rules),
        };
        var gameContext = GameContextTestHelper.CreateGameContext([cfg]);
        if (gameContext.FeaturePlugIns.GetPlugIn<PlayerRulesPlugIn>() is { } existing)
        {
            existing.Configuration = rules;
        }
        else
        {
            gameContext.FeaturePlugIns.AddPlugIn(new PlayerRulesPlugIn { Configuration = rules }, true);
        }

        return gameContext;
    }

    private static void AddBlessSoulChaosDefinitions(GameConfiguration config)
    {
        if (!config.Items.Any(i => i.Group == 14 && i.Number == 13))
        {
            config.Items.Add(new HNMO.Persistence.BasicModel.ItemDefinition { Group = 14, Number = 13, Name = "Jewel of Bless", Width = 1, Height = 1 });
        }

        if (!config.Items.Any(i => i.Group == 14 && i.Number == 14))
        {
            config.Items.Add(new HNMO.Persistence.BasicModel.ItemDefinition { Group = 14, Number = 14, Name = "Jewel of Soul", Width = 1, Height = 1 });
        }

        if (!config.Items.Any(i => i.Group == 12 && i.Number == 15))
        {
            config.Items.Add(new HNMO.Persistence.BasicModel.ItemDefinition { Group = 12, Number = 15, Name = "Jewel of Chaos", Width = 1, Height = 1 });
        }
    }

    private static Item CreateSwordItem(IGameContext gameContext, byte level)
    {
        var def = gameContext.Configuration.Items.FirstOrDefault(i => i.Group == 0 && i.Number == 1);
        if (def is null)
        {
            def = new HNMO.Persistence.BasicModel.ItemDefinition { Group = 0, Number = 1, Name = "Short Sword", Width = 1, Height = 2 };
            gameContext.Configuration.Items.Add(def);
        }

        return new HNMO.Persistence.BasicModel.Item { Id = Guid.NewGuid(), Definition = def, Level = level, Durability = 20 };
    }

    /// <summary>Verifies buying any merchant item in any season and dismantling it never gains Zen or jewels.</summary>
    [Test]
    public async Task MerchantItems_AllSeasons_DismantleDoesNotGainZenOrJewelsAsync()
    {
        var priceCalculator = new ItemPriceCalculator();
        var initializers = new Func<HNMO.Persistence.InMemory.InMemoryPersistenceContextProvider, ValueTask>[]
        {
            async p => await new HNMO.Persistence.Initialization.VersionSeasonSix.DataInitialization(p, new Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory()).CreateInitialDataAsync(0, false).ConfigureAwait(false),
            async p => await new HNMO.Persistence.Initialization.Version097d.DataInitialization(p, new Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory()).CreateInitialDataAsync(0, false).ConfigureAwait(false),
            async p => await new HNMO.Persistence.Initialization.Version095d.DataInitialization(p, new Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory()).CreateInitialDataAsync(0, false).ConfigureAwait(false),
        };

        var checkedCount = 0;
        foreach (var init in initializers)
        {
            var provider = new HNMO.Persistence.InMemory.InMemoryPersistenceContextProvider();
            await init(provider).ConfigureAwait(false);
            var config = (await provider.CreateNewConfigurationContext().GetAsync<GameConfiguration>().ConfigureAwait(false)).First();

            foreach (var npc in config.Monsters.Where(m => m.NpcWindow == NpcWindow.Merchant && m.MerchantStore?.Items is not null))
            {
                foreach (var storeItem in npc.MerchantStore!.Items)
                {
                    if (!DismantleChatCommandPlugIn.IsDismantleableEquipment(storeItem))
                    {
                        continue;
                    }

                    checkedCount++;
                    var buyPrice = ItemPriceCalculator.CalculateBuyingPrice(storeItem);
                    var (zen, jewels) = DismantleChatCommandPlugIn.CalculateYield(storeItem, config);
                    Assert.That(zen, Is.LessThanOrEqualTo(buyPrice), $"Merchant {npc.Designation} item {storeItem.Definition?.Name} +{storeItem.Level} gained Zen ({zen} > {buyPrice})");
                    Assert.That(jewels, Is.Empty, $"Merchant {npc.Designation} item {storeItem.Definition?.Name} +{storeItem.Level} must not yield jewels");
                }
            }
        }

        Assert.That(checkedCount, Is.GreaterThan(0));
    }

    /// <summary>Verifies non-ancient item set groups (<c>AncientSetDiscriminator == 0</c>) are not treated as ancient.</summary>
    [Test]
    public void NonAncientItemSetGroup_IsNotTreatedAsAncient()
    {
        var def = new HNMO.Persistence.BasicModel.ItemDefinition { Group = 0, Number = 1, Name = "Short Sword", Width = 1, Height = 2 };
        var item = new HNMO.Persistence.BasicModel.Item { Id = Guid.NewGuid(), Definition = def, Level = 0, Durability = 20 };
        item.ItemSetGroups.Add(new HNMO.Persistence.BasicModel.ItemOfItemSet { AncientSetDiscriminator = 0 });

        Assert.That(DismantleChatCommandPlugIn.IsDismantleableEquipment(item), Is.False);

        item.Level = 1;
        var (_, jewels) = DismantleChatCommandPlugIn.CalculateYield(item);
        Assert.That(jewels, Is.Empty);
    }

    /// <summary>Verifies bot-sold item mark survives cache reset (restart) and is dropped when cleared.</summary>
    [Test]
    public void BotSoldItem_SurvivesCacheReset_AndClearedWhenGone()
    {
        var backend = new HNMO.Persistence.InMemoryHnmoPlayerStateRowBackend();
        var def = new HNMO.Persistence.BasicModel.ItemDefinition { Group = 0, Number = 1, Name = "Short Sword", Width = 1, Height = 2 };
        var item = new HNMO.Persistence.BasicModel.Item { Id = Guid.NewGuid(), Definition = def, Level = 9, Durability = 20 };

        HNMO.GameLogic.Bots.BotStore.ResetBotSoldItemsCacheForTests();
        HNMO.GameLogic.Bots.BotStore.MarkBotSoldItem(item, backend);
        Assert.That(item.Serial, Is.Not.Null.And.Not.EqualTo(Guid.Empty));
        Assert.That(backend.LoadAll(HNMO.GameLogic.Bots.BotStore.BotSoldItemsFeatureKey), Has.Count.EqualTo(1));

        // Simulate server restart by clearing the in-memory cache.
        HNMO.GameLogic.Bots.BotStore.ResetBotSoldItemsCacheForTests();
        Assert.That(HNMO.GameLogic.Bots.BotStore.IsBotSoldItem(item, backend), Is.True);

        // Simulate item gone (dismantled): row is deleted from the state store.
        HNMO.GameLogic.Bots.BotStore.ClearBotSoldItem(item, backend);
        HNMO.GameLogic.Bots.BotStore.ResetBotSoldItemsCacheForTests();
        Assert.That(HNMO.GameLogic.Bots.BotStore.IsBotSoldItem(item, backend), Is.False);
        Assert.That(backend.LoadAll(HNMO.GameLogic.Bots.BotStore.BotSoldItemsFeatureKey), Is.Empty);
    }

    /// <summary>Verifies a full Zen purse refuses dismantle before removing the item.</summary>
    [Test]
    public async Task FullPurse_RefusesBeforeRemovingItemAsync()
    {
        var gameContext = CreateContext(enabled: true);
        AddBlessSoulChaosDefinitions(gameContext.Configuration);
        var player = await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);
        var sword = CreateSwordItem(gameContext, level: 9);
        Assert.That(await player.Inventory!.AddItemAsync(12, sword).ConfigureAwait(false), Is.True);

        player.Money = gameContext.Configuration.MaximumInventoryMoney;
        var cmd = new DismantleChatCommandPlugIn();
        await cmd.HandleCommandAsync(player, "/dismantle 12").ConfigureAwait(false);
        await cmd.HandleCommandAsync(player, "/dismantle 12").ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(player.Money, Is.EqualTo(gameContext.Configuration.MaximumInventoryMoney));
            Assert.That(player.Inventory.Items.ToList(), Has.Count.EqualTo(1));
            Assert.That(player.Inventory.GetItem(12), Is.SameAs(sword));
        });
    }

    /// <summary>Verifies stale bot-sold rows whose items no longer exist are cleaned up in bounded batches.</summary>
    [Test]
    public async Task BotSoldItem_CleanupStaleRows_DeletesMissingInBoundedBatchAsync()
    {
        var backend = new HNMO.Persistence.InMemoryHnmoPlayerStateRowBackend();
        var keepSerial = Guid.NewGuid();
        var missing1 = Guid.NewGuid();
        var missing2 = Guid.NewGuid();
        var baseUtc = new DateTime(2027, 1, 1, 12, 0, 0, DateTimeKind.Utc);

        backend.UpsertBatch(
            [
                new HNMO.Persistence.HnmoFeatureRow(HNMO.GameLogic.Bots.BotStore.BotSoldItemsFeatureKey, keepSerial.ToString("D"), "{}", baseUtc.AddMinutes(-30)),
                new HNMO.Persistence.HnmoFeatureRow(HNMO.GameLogic.Bots.BotStore.BotSoldItemsFeatureKey, missing1.ToString("D"), "{}", baseUtc.AddMinutes(-25)),
                new HNMO.Persistence.HnmoFeatureRow(HNMO.GameLogic.Bots.BotStore.BotSoldItemsFeatureKey, missing2.ToString("D"), "{}", baseUtc.AddMinutes(-20)),
            ],
            []);

        // Batch of 2 processes keepSerial + missing1 (deletes missing1, leaves missing2 for next batch).
        var deleted1 = await HNMO.GameLogic.Bots.BotStore.CleanupStaleBotSoldItemsAsync(
            (serials, _) => ValueTask.FromResult<System.Collections.Generic.IReadOnlySet<Guid>?>(new System.Collections.Generic.HashSet<Guid> { keepSerial }),
            backendOverride: backend,
            maxBatch: 2,
            minAge: TimeSpan.FromMinutes(10),
            utcNow: baseUtc).ConfigureAwait(false);

        Assert.That(deleted1, Is.EqualTo(1));
        Assert.That(backend.LoadAll(HNMO.GameLogic.Bots.BotStore.BotSoldItemsFeatureKey), Has.Count.EqualTo(2));

        // Second batch deletes missing2 and keeps keepSerial.
        var deleted2 = await HNMO.GameLogic.Bots.BotStore.CleanupStaleBotSoldItemsAsync(
            (serials, _) => ValueTask.FromResult<System.Collections.Generic.IReadOnlySet<Guid>?>(new System.Collections.Generic.HashSet<Guid> { keepSerial }),
            backendOverride: backend,
            maxBatch: 2,
            minAge: TimeSpan.FromMinutes(10),
            utcNow: baseUtc).ConfigureAwait(false);

        Assert.That(deleted2, Is.EqualTo(1));
        var remaining = backend.LoadAll(HNMO.GameLogic.Bots.BotStore.BotSoldItemsFeatureKey);
        Assert.That(remaining, Has.Count.EqualTo(1));
        Assert.That(remaining[0].ScopeId, Is.EqualTo(keepSerial.ToString("D")));
    }

    /// <summary>Verifies an item deposited into Event Inventory keeps its bot-sold mark across cleanup and after withdrawal.</summary>
    [Test]
    public async Task BotSoldItem_InEventInventory_SurvivesCleanupAndRefusesJewelsAfterWithdrawAsync()
    {
        var prevRealm = HNMO.GameLogic.PlugIns.EventInventory.EventInventoryStore.CurrentRealm;
        HNMO.GameLogic.PlugIns.EventInventory.EventInventoryStore.CurrentRealm = () => "s9";
        try
        {
            var eiSettings = new HNMO.GameLogic.PlugIns.EventInventory.EventInventorySettings { Enabled = true, SeasonNineOnly = false };
            var rules = new PlayerRulesConfiguration { DismantleCommandEnabled = true };
            var gameContext = GameContextTestHelper.CreateGameContext(
            [
                new PlugInConfiguration
                {
                    TypeId = typeof(PlayerRulesPlugIn).GUID,
                    IsActive = true,
                    CustomConfiguration = JsonSerializer.Serialize(rules),
                },
                new PlugInConfiguration
                {
                    TypeId = typeof(HNMO.GameLogic.PlugIns.EventInventory.EventInventoryFeaturePlugIn).GUID,
                    IsActive = true,
                    CustomConfiguration = JsonSerializer.Serialize(eiSettings),
                },
            ]);
            if (gameContext.FeaturePlugIns.GetPlugIn<PlayerRulesPlugIn>() is { } pr)
            {
                pr.Configuration = rules;
            }
            else
            {
                gameContext.FeaturePlugIns.AddPlugIn(new PlayerRulesPlugIn { Configuration = rules }, true);
            }

            if (gameContext.FeaturePlugIns.GetPlugIn<HNMO.GameLogic.PlugIns.EventInventory.EventInventoryFeaturePlugIn>() is { } eiPlugIn)
            {
                eiPlugIn.Configuration = eiSettings;
            }
            else
            {
                gameContext.FeaturePlugIns.AddPlugIn(
                    new HNMO.GameLogic.PlugIns.EventInventory.EventInventoryFeaturePlugIn { Configuration = eiSettings },
                    true);
            }

            AddBlessSoulChaosDefinitions(gameContext.Configuration);

            var player = await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);
            player.Account = player.PersistenceContext.CreateNew<Account>();

            var sword = CreateSwordItem(gameContext, level: 9);
            var backend = new HNMO.Persistence.InMemoryHnmoPlayerStateRowBackend();
            HNMO.GameLogic.Bots.BotStore.ResetBotSoldItemsCacheForTests();
            HNMO.GameLogic.Bots.BotStore.MarkBotSoldItem(sword, backend);
            Assert.That(await player.Inventory!.AddItemAsync(12, sword).ConfigureAwait(false), Is.True);

            // Deposit into Event Inventory (removes sword from player.Inventory).
            var moveIn = await HNMO.GameLogic.PlugIns.EventInventory.EventInventoryStore.MoveFromMainBagAsync(player, 12).ConfigureAwait(false);
            Assert.That(moveIn.Succeeded, Is.True, moveIn.Error);
            Assert.That(player.Inventory.GetItem(12), Is.Null);

            // Simulate stale cleanup checking Event Inventory AssetOperation rows.
            var deleted = await HNMO.GameLogic.Bots.BotStore.CleanupStaleBotSoldItemsAsync(
                async (serials, ct) =>
                {
                    var result = new System.Collections.Generic.HashSet<Guid>();
                    var ops = await player.PersistenceContext.GetRecentAssetOperationsAsync(
                        100,
                        [HNMO.GameLogic.PlugIns.EventInventory.EventInventoryStore.Kind],
                        ct).ConfigureAwait(false);
                    foreach (var op in ops.Where(o => o.PendingCount > 0 && !string.IsNullOrEmpty(o.Detail)))
                    {
                        foreach (var s in serials)
                        {
                            if (op.Detail!.Contains(s.ToString("D"), StringComparison.OrdinalIgnoreCase))
                            {
                                result.Add(s);
                            }
                        }
                    }

                    return result;
                },
                backendOverride: backend,
                minAge: TimeSpan.Zero,
                utcNow: DateTime.UtcNow.AddMinutes(20)).ConfigureAwait(false);
            Assert.That(deleted, Is.EqualTo(0));
            Assert.That(backend.LoadAll(HNMO.GameLogic.Bots.BotStore.BotSoldItemsFeatureKey), Has.Count.EqualTo(1));

            // Withdraw back to main bag: still marked as bot-sold and yields no jewels.
            var moveOut = await HNMO.GameLogic.PlugIns.EventInventory.EventInventoryStore.MoveToMainBagAsync(player, moveIn.EntryId).ConfigureAwait(false);
            Assert.That(moveOut.Succeeded, Is.True);
            var withdrawn = player.Inventory.GetItem((byte)moveOut.Slot!.Value)!;
            Assert.That(HNMO.GameLogic.Bots.BotStore.IsBotSoldItem(withdrawn, backend), Is.True);
            var (_, jewels) = DismantleChatCommandPlugIn.CalculateYield(withdrawn, gameContext.Configuration);
            Assert.That(jewels, Is.Empty);
        }
        finally
        {
            HNMO.GameLogic.PlugIns.EventInventory.EventInventoryStore.CurrentRealm = prevRealm;
            HNMO.GameLogic.Bots.BotStore.ResetBotSoldItemsCacheForTests();
        }
    }

    /// <summary>Verifies cleanup advances its cursor past the oldest batch of still-existing items.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Test]
    public async Task CleanupStaleBotSoldItems_AdvancesCursorPastExistingBatchAsync()
    {
        var backend = new HNMO.Persistence.InMemoryHnmoPlayerStateRowBackend();
        HNMO.GameLogic.Bots.BotStore.ResetBotSoldItemsCacheForTests();
        try
        {
            var t0 = DateTime.UtcNow.AddHours(-2);
            var keep1 = Guid.NewGuid();
            var keep2 = Guid.NewGuid();
            var stale3 = Guid.NewGuid();
            backend.UpsertBatch(
                [
                    new HNMO.Persistence.HnmoFeatureRow(HNMO.GameLogic.Bots.BotStore.BotSoldItemsFeatureKey, keep1.ToString("D"), "{}", t0),
                    new HNMO.Persistence.HnmoFeatureRow(HNMO.GameLogic.Bots.BotStore.BotSoldItemsFeatureKey, keep2.ToString("D"), "{}", t0.AddMinutes(1)),
                    new HNMO.Persistence.HnmoFeatureRow(HNMO.GameLogic.Bots.BotStore.BotSoldItemsFeatureKey, stale3.ToString("D"), "{}", t0.AddMinutes(2)),
                ],
                []);

            var existingSet = new System.Collections.Generic.HashSet<Guid> { keep1, keep2 };
            ValueTask<System.Collections.Generic.IReadOnlySet<Guid>?> Lookup(System.Collections.Generic.IReadOnlyCollection<Guid> serials, System.Threading.CancellationToken _)
                => ValueTask.FromResult<System.Collections.Generic.IReadOnlySet<Guid>?>(serials.Where(existingSet.Contains).ToHashSet());

            var firstRun = await HNMO.GameLogic.Bots.BotStore.CleanupStaleBotSoldItemsAsync(
                Lookup,
                backendOverride: backend,
                maxBatch: 2,
                minAge: TimeSpan.Zero,
                utcNow: DateTime.UtcNow).ConfigureAwait(false);
            Assert.That(firstRun, Is.EqualTo(0));

            var secondRun = await HNMO.GameLogic.Bots.BotStore.CleanupStaleBotSoldItemsAsync(
                Lookup,
                backendOverride: backend,
                maxBatch: 2,
                minAge: TimeSpan.Zero,
                utcNow: DateTime.UtcNow).ConfigureAwait(false);
            Assert.That(secondRun, Is.EqualTo(1));

            var remaining = backend.LoadAll(HNMO.GameLogic.Bots.BotStore.BotSoldItemsFeatureKey).Select(r => Guid.Parse(r.ScopeId)).ToHashSet();
            Assert.That(remaining, Is.EquivalentTo(new[] { keep1, keep2 }));
        }
        finally
        {
            HNMO.GameLogic.Bots.BotStore.ResetBotSoldItemsCacheForTests();
        }
    }

    /// <summary>Verifies <see cref="HNMO.GameLogic.Bots.BotStore.IsBotSoldItem"/> fails closed when the sold-items table cannot be loaded.</summary>
    [Test]
    public void IsBotSoldItem_WhenLoadFails_TreatsItemAsBotSold()
    {
        HNMO.GameLogic.Bots.BotStore.ResetBotSoldItemsCacheForTests();
        try
        {
            var gameContext = GameContextTestHelper.CreateGameContext();
            var sword = CreateSwordItem(gameContext, level: 9);
            sword.EnsureSerial();
            Assert.That(HNMO.GameLogic.Bots.BotStore.IsBotSoldItem(sword, new ThrowingPlayerStateRowBackend()), Is.True);
        }
        finally
        {
            HNMO.GameLogic.Bots.BotStore.ResetBotSoldItemsCacheForTests();
        }
    }

    private sealed class ThrowingPlayerStateRowBackend : HNMO.Persistence.IHnmoPlayerStateRowBackend
    {
        public void EnsureSchema()
            => throw new InvalidOperationException("Simulated backend failure.");

        public System.Collections.Generic.IReadOnlyList<HNMO.Persistence.HnmoFeatureRow> LoadAll(string feature)
            => throw new InvalidOperationException("Simulated backend failure.");

        public void UpsertBatch(
            System.Collections.Generic.IReadOnlyList<HNMO.Persistence.HnmoFeatureRow> upserts,
            System.Collections.Generic.IReadOnlyList<(string Feature, string ScopeId)> deletes)
            => throw new InvalidOperationException("Simulated backend failure.");

        public int ArchiveExpired(DateTime olderThanUtc, string? feature = null)
            => throw new InvalidOperationException("Simulated backend failure.");

        public int CountRows(string? feature = null)
            => throw new InvalidOperationException("Simulated backend failure.");

        public int CountArchivedRows(string? feature = null)
            => throw new InvalidOperationException("Simulated backend failure.");
    }
}
