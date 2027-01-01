// <copyright file="Batch62ActivityLogEventsTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using System.IO;
using System.Text.Json;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.ActivityLog;
using HNMO.GameLogic.AntiDupe;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlayerActions.ItemConsumeActions;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.AntiCheat;
using HNMO.GameLogic.PlugIns.ChatCommands;
using HNMO.GameLogic.PlugIns.ItemMarket;
using HNMO.GameLogic.Tests.Actions;
using HNMO.GameLogic.Tests.Bridge;
using HNMO.GameLogic.Tests.NPC;
using HNMO.GameLogic.Tests.Players;
using HNMO.Pathfinding;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Verifies Batch #62 live activity log emitters and failure isolation across market, admin, anti-cheat, loot, and consumption paths.</summary>
[TestFixture]
internal sealed class Batch62ActivityLogEventsTests : ActionTestBase
{
    /// <summary>Assigns a login name and generous limits for Batch #62 emitter tests.</summary>
    [SetUp]
    public void SetUpBatch62()
    {
        this.Player.Account!.LoginName = "acct-a";
        this.World.Configuration.MaximumInventoryMoney = 100_000_000;
        this.World.Configuration.ItemDropDuration = TimeSpan.FromSeconds(60);
    }

    /// <summary>Market listing creation and cancellation emit <see cref="ActivityEventKind.MarketEvent"/> and survive throwing/full activity log stores.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task MarketEventEmitsAndSurvivesFailingLogAsync()
    {
        var def = this.Kind();
        def.Group = 14;
        def.Number = 13;
        def.Name = "Jewel of Bless";
        def.Durability = 1;
        def.IsActive = true;
        this.World.Configuration.Items.Add(def);

        var marketStore = new MemoryStateStore();
        var market = new MarketPlugIn
        {
            Configuration = new MarketConfiguration
            {
                FileName = $"b62-{Guid.NewGuid():N}.json",
                SafeZoneOnly = false,
                ListingZenFee = 0,
                AccessFee = 0,
                BuyerAccessFee = 0,
            },
            StateStore = marketStore,
        };

        await this.AddAsync(Bag, def, 1).ConfigureAwait(false);
        var (listed, listErr) = await market.CreateListingAtSlotAsync(this.Player, Bag, "Zen", 500).ConfigureAwait(false);
        Assert.That((listed, listErr), Is.EqualTo((true, string.Empty)));

        var events = this.World.ActivityLog.Query(new ActivityLogQuery { Kind = ActivityEventKind.MarketEvent });
        Assert.That(events, Has.Count.EqualTo(1));
        Assert.That(events[0].Details, Does.Contain("CreateListingAtSlot"));

        // Failing persistence + full queue must never block or undo listing creation.
        this.World.ActivityLog.ConfigurePersistence(new ThrowingActivityLogPersistence());
        FillQueue(this.World.ActivityLog);
        await this.AddAsync(Bag, def, 1).ConfigureAwait(false);
        var (listed2, err2) = await market.CreateListingAtSlotAsync(this.Player, Bag, "Zen", 600).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That((listed2, err2), Is.EqualTo((true, string.Empty)));
            Assert.That(this.Player.Inventory!.GetItem(Bag), Is.Null);
            Assert.That(this.World.ActivityLog.FlushBatch(), Is.EqualTo(0));
        });
        this.World.Logger.Errors.Clear();
    }

    /// <summary>Moderation commands emit <see cref="ActivityEventKind.AdminNotice"/> without leaking secrets.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task AdminNoticeEmitsForMuteCommandAsync()
    {
        this.Player.SelectedCharacter!.CharacterStatus = CharacterStatus.GameMaster;
        var (target, _) = await this.EnterAsync("Victim").ConfigureAwait(false);
        target.Account!.LoginName = "acct-victim";
        target.Account!.PasswordHash = "secret-hash-must-not-appear";
        target.Account!.Characters.Add(target.SelectedCharacter!);
        this.World.Players.AddRange([this.Player, target]);
        await using var _ = target.ConfigureAwait(false);

        var mute = new MuteChatCommandPlugIn();
        await mute.HandleCommandAsync(this.Player, "/mute Victim 10").ConfigureAwait(false);

        Assert.That(
            () => this.World.ActivityLog.Query(new ActivityLogQuery { Kind = ActivityEventKind.AdminNotice }).Count,
            Is.EqualTo(1).After(2000, 10));

        var notice = this.World.ActivityLog.Query(new ActivityLogQuery { Kind = ActivityEventKind.AdminNotice }).Single();
        Assert.Multiple(() =>
        {
            Assert.That(notice.Account, Is.EqualTo("acct-a"));
            Assert.That(notice.PartnerAccount, Is.EqualTo("acct-victim"));
            Assert.That(notice.PartnerCharacter, Is.EqualTo("Victim"));
            Assert.That(notice.ItemSummary, Is.EqualTo("/mute"));
            Assert.That(notice.Details, Is.EqualTo("DurationMinutes=10"));
            Assert.That(notice.Details, Does.Not.Contain("secret-hash"));
        });
    }

    /// <summary>Anti-cheat safe-zone checks and duplicate-item freezes emit <see cref="ActivityEventKind.AntiCheatStrike"/>.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task AntiCheatAndFrozenDuplicateEmitStrikesAsync()
    {
        var antiCheat = new AntiCheatPlugIn
        {
            Configuration = new AntiCheatConfiguration { Enabled = true, LogSafeZoneAttempts = true, FileName = string.Empty },
            StateStore = new MemoryStateStore(),
        };
        antiCheat.RecordSafeZoneAttempt(this.Player, null);

        var originSerial = Guid.NewGuid();
        var item = await this.AddAsync(Bag, this.Kind(), 1).ConfigureAwait(false);
        item.Serial = originSerial;
        var dupStore = new MemoryStateStore();
        dupStore.Update<DuplicateItemState>(null, DuplicateItemDetector.SectionKey, _ => new DuplicateItemState
        {
            FrozenOriginIds = [originSerial],
        });
        var detector = new DuplicateItemDetector(dupStore, new DuplicateItemDetectorOptions { FreezeDuplicates = true });
        Assert.That(detector.ReloadState(), Is.True);
        DuplicateItemDetector.ConfigureForContext(this.World, detector);

        Assert.That(await DuplicateItemDetector.RefuseIfFrozenAsync(this.Player, item).ConfigureAwait(false), Is.True);

        var strikes = this.World.ActivityLog.Query(new ActivityLogQuery { Kind = ActivityEventKind.AntiCheatStrike });
        Assert.That(strikes, Has.Count.EqualTo(2));
        Assert.Multiple(() =>
        {
            Assert.That(strikes.Any(s => s.ItemSummary.Contains("SafeZoneAttack", StringComparison.Ordinal)), Is.True);
            Assert.That(strikes.Any(s => s.ItemSummary.Contains("FrozenDuplicate", StringComparison.Ordinal) && s.OriginSerials.Contains(originSerial)), Is.True);
        });
    }

    /// <summary>Monster loot drops emit <see cref="ActivityEventKind.Loot"/> and survive throwing/full activity log stores.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task LootEmitsAndSurvivesFailingLogAsync()
    {
        var def = this.Kind();
        def.Group = 14;
        def.Number = 13;
        def.Name = "Event Gem";
        def.Durability = 1;
        def.DropsFromMonsters = true;
        def.IsActive = true;
        this.World.Configuration.Items.Add(def);
        var dropGroup = new Model.DropItemGroup
        {
            Id = Guid.NewGuid(),
            Chance = 1.0,
            ItemType = SpecialItemType.None,
            MinimumMonsterLevel = 0,
            MaximumMonsterLevel = 255,
        };
        dropGroup.PossibleItems.Add(def);
        this.World.FirstMap.Definition.DropItemGroups.Add(dropGroup);
        this.World.RefreshDrops();

        var monsterDef = MonsterAttributeTests.CreateDefinition((Stats.MaximumHealth, 100), (Stats.Level, 10));
        monsterDef.Number = 42;
        monsterDef.NumberOfMaximumItemDrops = 1;
        var area = new Model.MonsterSpawnArea { X1 = 100, X2 = 100, Y1 = 100, Y2 = 100, Quantity = 1 };
        var monster = new Monster(area, monsterDef, this.World.FirstMap, RealmKind.SeasonSix, clock: this.World.Clock);
        var death = new DeathInformation(this.Player, new HitInfo(100, 0, default), [new DamageDealt<ICombatant>(this.Player, null, 100)], new Point(100, 100));

        await new KillDrops(this.World).DropAsync(monster, death, []).ConfigureAwait(false);
        var loot = this.World.ActivityLog.Query(new ActivityLogQuery { Kind = ActivityEventKind.Loot });
        Assert.That(loot, Has.Count.EqualTo(1));
        Assert.Multiple(() =>
        {
            Assert.That(loot[0].ItemSummary, Is.EqualTo("Event Gem"));
            Assert.That(loot[0].Details, Is.EqualTo("Monster=42"));
        });

        // Failing persistence + full queue must never block or undo loot drops.
        this.World.ActivityLog.ConfigurePersistence(new ThrowingActivityLogPersistence());
        FillQueue(this.World.ActivityLog);
        var monster2 = new Monster(area, monsterDef, this.World.FirstMap, RealmKind.SeasonSix, clock: this.World.Clock);
        await new KillDrops(this.World).DropAsync(monster2, death, []).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(this.World.FirstMap.GetObjects().OfType<DroppedItem>().Count(), Is.EqualTo(2));
            Assert.That(this.World.ActivityLog.FlushBatch(), Is.EqualTo(0));
        });
        this.World.Logger.Errors.Clear();
    }

    /// <summary>Consumable item usage emits <see cref="ActivityEventKind.ItemConsumption"/> (distinct from upgrades) and survives failing/full log stores.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ItemConsumptionEmitsAndSurvivesFailingLogAsync()
    {
        var def = this.Kind();
        def.Group = 14;
        def.Number = 3;
        def.Name = "Large Healing Potion";
        def.Durability = 3;
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IItemConsumeHandlerPlugIn>(new TestConsumableHandler());
        var item = await this.AddAsync(Bag, def, 3).ConfigureAwait(false);

        await new ItemConsumeAction().HandleConsumeRequestAsync(this.Player, Bag, 0xFF, FruitUsage.Undefined).ConfigureAwait(false);
        var consumed = this.World.ActivityLog.Query(new ActivityLogQuery { Kind = ActivityEventKind.ItemConsumption });
        Assert.Multiple(() =>
        {
            Assert.That(item.Durability, Is.EqualTo(2));
            Assert.That(consumed, Has.Count.EqualTo(1));
            Assert.That(consumed[0].ItemSummary, Is.EqualTo("Large Healing Potion"));
            Assert.That(this.World.ActivityLog.Query(new ActivityLogQuery { Kind = ActivityEventKind.ItemUpgrade }), Is.Empty);
        });

        // Failing persistence + full queue must never block or undo consumption.
        this.World.ActivityLog.ConfigurePersistence(new ThrowingActivityLogPersistence());
        FillQueue(this.World.ActivityLog);
        await new ItemConsumeAction().HandleConsumeRequestAsync(this.Player, Bag, 0xFF, FruitUsage.Undefined).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(item.Durability, Is.EqualTo(1));
            Assert.That(this.World.ActivityLog.FlushBatch(), Is.EqualTo(0));
        });
        this.World.Logger.Errors.Clear();
    }

    private static void FillQueue(ActivityLogService log)
    {
        for (var i = 0; i < ActivityLogService.QueueCapacity; i++)
        {
            log.Enqueue(new ActivityLogEntry
            {
                Kind = ActivityEventKind.Grant,
                Account = "filler",
                ItemSummary = "filler",
            });
        }
    }

    [System.Runtime.InteropServices.Guid("7B2E4C91-3D5A-4F80-9E21-6C4A8D3B5E10")]
    private sealed class TestConsumableHandler : IItemConsumeHandlerPlugIn
    {
        public ItemIdentifier Key => new(3, 14);

        public ValueTask<bool> ConsumeItemAsync(Player player, Item item, Item? targetItem, FruitUsage fruitUsage)
            => new(true);
    }

    private sealed class MemoryStateStore : IHnmoStateStore
    {
        private readonly Dictionary<string, string> _sections = new(StringComparer.OrdinalIgnoreCase);

        public T? Read<T>(string? fileName, string sectionKey)
            where T : class
            => this._sections.TryGetValue(sectionKey, out var json) ? JsonSerializer.Deserialize<T>(json) : null;

        public T Update<T>(string? fileName, string sectionKey, Func<T?, T> update)
            where T : class
        {
            var next = update(this.Read<T>(fileName, sectionKey));
            this._sections[sectionKey] = JsonSerializer.Serialize(next);
            return next;
        }
    }

    private sealed class ThrowingActivityLogPersistence : IActivityLogPersistence
    {
        public void AppendRows(string storageKey, IReadOnlyList<ActivityLogEntry> rows)
            => throw new IOException("Simulated activity log write failure.");

        public IReadOnlyList<ActivityLogEntry> ReadRows(string storageKey, out int corruptRowsSkipped)
        {
            corruptRowsSkipped = 0;
            return [];
        }

        public int ArchiveExpired(string storageKey, string archiveKey, DateTime nowUtc, DateTime retentionCutoffUtc)
            => throw new IOException("Simulated activity log archive failure.");
    }
}
