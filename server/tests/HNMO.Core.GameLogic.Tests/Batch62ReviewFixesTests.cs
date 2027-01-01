// <copyright file="Batch62ReviewFixesTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using System.Text.Json;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.ActivityLog;
using HNMO.GameLogic.Limits;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.AntiCheat;
using HNMO.GameLogic.PlugIns.ChatCommands;
using HNMO.GameLogic.PlugIns.ItemMarket;
using HNMO.GameLogic.Tests.Actions;
using HNMO.Interfaces;

/// <summary>Regression tests for the 4 Batch #62 review items.</summary>
[TestFixture]
internal sealed class Batch62ReviewFixesTests : ActionTestBase
{
    /// <summary>Assigns an account login name so activity log entries are recorded.</summary>
    [SetUp]
    public void SetUpLogin()
    {
        this.Player.Account!.LoginName = "acct-rev";
    }

    /// <summary>The "only valuable" filter must also cover monster loot entries.</summary>
    [Test]
    public void OnlyValuableFilterCoversMonsterLoot()
    {
        this.World.ActivityLog.Settings.OnlyValuableFloorDropsAndPickups = true;
        this.World.ActivityLog.Settings.MinValuableUpgradeLevel = 7;

        var common = new ActivityLogEntry
        {
            Kind = ActivityEventKind.Loot,
            Account = "acct-rev",
            ItemSummary = "Plain Axe",
            AfterItems = [new ActivityItemSnapshot { Group = 1, Number = 1, Level = 0, Description = "Plain Axe" }],
        };
        var valuable = new ActivityLogEntry
        {
            Kind = ActivityEventKind.Loot,
            Account = "acct-rev",
            ItemSummary = "Dragon Sword +9",
            AfterItems = [new ActivityItemSnapshot { Group = 0, Number = 14, Level = 9, Description = "Dragon Sword +9" }],
        };

        Assert.Multiple(() =>
        {
            Assert.That(this.World.ActivityLog.Enqueue(common), Is.False);
            Assert.That(this.World.ActivityLog.Enqueue(valuable), Is.True);
        });
    }

    /// <summary>Blocked attacks inside a safe zone emit at most one entry per player per cooldown.</summary>
    [Test]
    public void SafeZoneBlockedAttackLogIsThrottledPerPlayerAndCooldown()
    {
        var plugin = new AntiCheatPlugIn
        {
            StateStore = new MemoryStateStore(),
            Configuration = new AntiCheatConfiguration
            {
                Enabled = true,
                LogSafeZoneAttempts = true,
                SafeZoneLogCooldownSeconds = 30,
            },
        };

        plugin.RecordSafeZoneAttempt(this.Player, null);
        plugin.RecordSafeZoneAttempt(this.Player, null);
        this.World.Clock.Advance(10_000);
        plugin.RecordSafeZoneAttempt(this.Player, null);
        Assert.That(this.World.ActivityLog.Query(new ActivityLogQuery { Kind = ActivityEventKind.AntiCheatStrike }), Has.Count.EqualTo(1));

        this.World.Clock.Advance(25_000);
        plugin.RecordSafeZoneAttempt(this.Player, null);
        Assert.That(this.World.ActivityLog.Query(new ActivityLogQuery { Kind = ActivityEventKind.AntiCheatStrike }), Has.Count.EqualTo(2));
    }

    /// <summary>Market entries carry the item serial and purchases carry price and currency.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task MarketEntriesCarrySerialAndPurchasePriceCurrencyAsync()
    {
        var def = this.Kind();
        def.Group = 14;
        def.Number = 13;
        def.Name = "Jewel of Bless";
        def.Durability = 1;
        def.IsActive = true;
        this.World.Configuration.Items.Add(def);

        var market = new MarketPlugIn
        {
            StateStore = new MemoryStateStore(),
            Configuration = new MarketConfiguration
            {
                FileName = HnmoSaveFolder.DefaultStateFileName,
                SafeZoneOnly = false,
                AccessFee = 0,
                BuyerAccessFee = 0,
                ListingZenFee = 0,
                FeePercent = 0,
            },
        };
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IFeaturePlugIn>(market);

        var (buyer, _) = await this.EnterAsync("Buyer").ConfigureAwait(false);
        buyer.Account!.LoginName = "acct-buyer";
        await using var _ = buyer.ConfigureAwait(false);
        buyer.Inventory!.ItemStorage.Money = 10_000;

        var serial = Guid.NewGuid();
        var item = await this.AddAsync(Bag, def, 1).ConfigureAwait(false);
        item.Serial = serial;

        var (listed, listErr) = await market.CreateListingAtSlotAsync(this.Player, Bag, "Zen", 1_500).ConfigureAwait(false);
        Assert.That((listed, listErr), Is.EqualTo((true, string.Empty)));

        var listingId = market.StateStore.Read<MarketPlugIn.MarketState>(HnmoSaveFolder.DefaultStateFileName, MarketPlugIn.SectionKey)!.Listings[0].Id;
        var (bought, buyErr) = await market.BuyListingAsync(buyer, listingId).ConfigureAwait(false);
        Assert.That((bought, buyErr), Is.EqualTo((true, string.Empty)));

        var events = this.World.ActivityLog.Query(new ActivityLogQuery { Kind = ActivityEventKind.MarketEvent });
        var listEvt = events.First(e => e.Details?.Contains("CreateListingAtSlot", StringComparison.Ordinal) == true);
        var buyEvt = events.First(e => e.Details?.Contains("BuyListing", StringComparison.Ordinal) == true);

        Assert.Multiple(() =>
        {
            Assert.That(listEvt.OriginSerials, Does.Contain(serial));
            Assert.That(buyEvt.OriginSerials, Does.Contain(serial));
            Assert.That(buyEvt.Details, Does.Contain("Price=1500").And.Contain("Currency=Zen"));
            Assert.That(buyEvt.ZenChange, Is.EqualTo(-1_500));
        });
    }

    /// <summary>Partial unban writes <c>BanRemains</c> naming the remaining ban instead of <c>UnbanAccount</c>.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task PartialUnbanNamesRemainingBanInsteadOfUnbanAccountAsync()
    {
        var blocks = new AccountBlocks();
        this.World.AccountBlocks = blocks;
        this.Player.SelectedCharacter!.CharacterStatus = CharacterStatus.GameMaster;

        var now = this.World.Clock.UtcNow;
        var activeBlock = new AccountBlock("still active", "còn hiệu lực", "staff", now.AddHours(5))
        {
            Kind = BlockKind.Account,
            IssuedAtUtc = now,
        };
        await blocks.AddAsync("targetacc", activeBlock, now).ConfigureAwait(false);

        using (var ctx = this.World.PersistenceContextProvider.CreateNewPlayerContext(this.World.Configuration))
        {
            var acc = ctx.CreateNew<Account>();
            acc.LoginName = "targetacc";
            acc.State = AccountState.Banned;
            await ctx.SaveChangesAsync().ConfigureAwait(false);
        }

        await new UnBanAccChatCommandPlugIn().HandleCommandAsync(this.Player, "/unbanacc targetacc").ConfigureAwait(false);

        var notices = this.World.ActivityLog.Query(new ActivityLogQuery { Kind = ActivityEventKind.AdminNotice });
        Assert.Multiple(() =>
        {
            Assert.That(notices, Has.Count.EqualTo(1));
            Assert.That(notices[0].ItemSummary, Is.EqualTo("BanRemains"));
            Assert.That(notices[0].Details, Does.Contain("RemainingBan=Account"));
            Assert.That(notices[0].Details, Does.Not.Contain("UnbanAccount"));
        });
    }

    private sealed class MemoryStateStore : IHnmoStateStore
    {
        private readonly Dictionary<string, string> _sections = new(StringComparer.Ordinal);

        public T? Read<T>(string? fileName, string sectionKey)
            where T : class
            => this._sections.TryGetValue($"{fileName}|{sectionKey}", out var json)
                ? JsonSerializer.Deserialize<T>(json)
                : default;

        public T Update<T>(string? fileName, string sectionKey, Func<T?, T> mutator)
            where T : class
        {
            var key = $"{fileName}|{sectionKey}";
            var current = this.Read<T>(fileName, sectionKey);
            var next = mutator(current);
            this._sections[key] = JsonSerializer.Serialize(next);
            return next;
        }
    }
}
