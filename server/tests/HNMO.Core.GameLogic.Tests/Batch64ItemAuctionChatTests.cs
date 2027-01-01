// <copyright file="Batch64ItemAuctionChatTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using System.Globalization;
using System.Text.Json;
using System.Threading;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.ChatCommands;
using HNMO.GameLogic.PlugIns.ItemAuction;
using HNMO.GameLogic.PlugIns.ItemMarket;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Tests.Bridge;
using HNMO.GameLogic.Tests.Players;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests for Batch #64 Point 1: <c>/auction</c> chat command sub-actions, EN/VI localization, closing-mode participant filtering, max 10 lines, hints, and all 4 seasons.</summary>
[TestFixture]
internal sealed class Batch64ItemAuctionChatTests
{
    [TearDown]
    public void ResetCulture() => PlayerMessage.Culture = null;

    /// <summary>Disabled state, unrecognized sub-action, malformed arguments, and empty list emit expected EN and VI notices.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task DisabledUsageHintsUnrecognizedAndEmptyListWorkInEnAndViAsync()
    {
        var world = new PlayerWorld();
        var def = MakeWeaponDef();
        world.Configuration.Items.Add(def);
        var (player, views) = await EnterPlayerAsync(world, "p1", "Hero", money: 50_000).ConfigureAwait(false);
        var cmd = new AuctionChatCommandPlugIn();

        try
        {
            // No service bound -> disabled notice (EN & VI).
            PlayerMessage.Culture = CultureInfo.InvariantCulture;
            views.TakeLog();
            await cmd.HandleCommandAsync(player, "/auction list").ConfigureAwait(false);
            Assert.That(views.TakeLog().Single(), Does.Contain("currently disabled"));

            PlayerMessage.Culture = CultureInfo.GetCultureInfo("vi-VN");
            await cmd.HandleCommandAsync(player, "/auction list").ConfigureAwait(false);
            Assert.That(views.TakeLog().Single(), Does.Contain("đang tắt"));

            // Bind enabled service.
            var store = new JsonStateStore();
            var cfg = new ItemAuctionConfiguration { Enabled = true, SafeZoneOnly = false, FileName = HnmoSaveFolder.DefaultStateFileName };
            var service = new ItemAuctionService(store, cfg);
            ItemAuctionService.ConfigureForContext(world, service);

            // Empty list (EN & VI).
            PlayerMessage.Culture = CultureInfo.InvariantCulture;
            await cmd.HandleCommandAsync(player, "/auction list").ConfigureAwait(false);
            Assert.That(views.TakeLog().Single(), Does.Contain("no active auctions"));

            PlayerMessage.Culture = CultureInfo.GetCultureInfo("vi-VN");
            await cmd.HandleCommandAsync(player, "/auction list").ConfigureAwait(false);
            Assert.That(views.TakeLog().Single(), Does.Contain("không có phiên đấu giá"));

            // Unrecognized sub-action & bare command list all 5 supported actions.
            PlayerMessage.Culture = CultureInfo.InvariantCulture;
            await cmd.HandleCommandAsync(player, "/auction bogus").ConfigureAwait(false);
            var supported = views.TakeLog().Single();
            Assert.Multiple(() =>
            {
                Assert.That(supported, Does.Contain("list"));
                Assert.That(supported, Does.Contain("sell"));
                Assert.That(supported, Does.Contain("bid"));
                Assert.That(supported, Does.Contain("cancel"));
                Assert.That(supported, Does.Contain("claim"));
            });

            await cmd.HandleCommandAsync(player, "/auction").ConfigureAwait(false);
            Assert.That(views.TakeLog().Single(), Does.Contain("list, sell, bid, cancel, claim"));

            // Malformed arguments emit one-line usage hints.
            await cmd.HandleCommandAsync(player, "/auction list extra").ConfigureAwait(false);
            Assert.That(views.TakeLog().Single(), Does.Contain("Usage: /auction list"));

            await cmd.HandleCommandAsync(player, "/auction sell 12").ConfigureAwait(false);
            Assert.That(views.TakeLog().Single(), Does.Contain("Usage: /auction sell"));

            await cmd.HandleCommandAsync(player, "/auction sell 12 InvalidCoin 100").ConfigureAwait(false);
            Assert.That(views.TakeLog().Single(), Does.Contain("Usage: /auction sell"));

            await cmd.HandleCommandAsync(player, "/auction sell 12 Zen 100 0").ConfigureAwait(false);
            Assert.That(views.TakeLog().Single(), Does.Contain("Usage: /auction sell"));

            await cmd.HandleCommandAsync(player, "/auction bid abc").ConfigureAwait(false);
            Assert.That(views.TakeLog().Single(), Does.Contain("Usage: /auction bid"));

            await cmd.HandleCommandAsync(player, "/auction cancel").ConfigureAwait(false);
            Assert.That(views.TakeLog().Single(), Does.Contain("Usage: /auction cancel"));

            await cmd.HandleCommandAsync(player, "/auction claim extra").ConfigureAwait(false);
            Assert.That(views.TakeLog().Single(), Does.Contain("Usage: /auction claim"));

            PlayerMessage.Culture = CultureInfo.GetCultureInfo("vi-VN");
            await cmd.HandleCommandAsync(player, "/auction sell bad").ConfigureAwait(false);
            Assert.That(views.TakeLog().Single(), Does.Contain("Cú pháp: /auction sell"));
        }
        finally
        {
            await player.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>Full chat flow: sell, list (max 10 lines, soonest first), bid, cancel, settle, claim, and closing-mode participant filtering.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task FullChatFlowMaxTenLinesAndClosingModeParticipantFilterAsync()
    {
        var world = new PlayerWorld();
        var def = MakeWeaponDef();
        world.Configuration.Items.Add(def);
        var store = new JsonStateStore();
        var cfg = new ItemAuctionConfiguration { Enabled = true, SafeZoneOnly = false, MaxActiveAuctionsPerAccount = 20, FileName = HnmoSaveFolder.DefaultStateFileName };
        var service = new ItemAuctionService(store, cfg);
        ItemAuctionService.ConfigureForContext(world, service);
        var cmd = new AuctionChatCommandPlugIn();

        var (seller, sellerViews) = await EnterPlayerAsync(world, "seller", "Seller", money: 500_000).ConfigureAwait(false);
        var (bidder, bidderViews) = await EnterPlayerAsync(world, "bidder", "Bidder", money: 500_000).ConfigureAwait(false);
        var (bystander, bystanderViews) = await EnterPlayerAsync(world, "other", "Other", money: 500_000).ConfigureAwait(false);
        try
        {
            // Seed 12 active auctions to verify chat list caps at 10 ordered soonest-ending first.
            var now = world.Clock.UtcNow;
            store.Update<ItemAuctionState>(cfg.FileName, ItemAuctionService.SectionKey, _ => new ItemAuctionState
            {
                Auctions = Enumerable.Range(1, 12).Select(i => new ItemAuctionRecord
                {
                    Id = $"seed-{i:D2}",
                    SellerLogin = "seedSeller",
                    Group = def.Group,
                    Number = def.Number,
                    Level = (byte)i,
                    ItemSnapshot = MarketItemSnapshot.Capture(MakeItem(def, (byte)i)),
                    Currency = "Zen",
                    StartingPrice = 1_000 + i,
                    CreatedAtUtc = now,
                    EndsAtUtc = now.AddMinutes(30 + (12 - i)),
                    Status = ItemAuctionStatus.Active,
                }).ToList(),
            });

            PlayerMessage.Culture = CultureInfo.InvariantCulture;
            sellerViews.TakeLog();
            await cmd.HandleCommandAsync(seller, "/auction list").ConfigureAwait(false);
            var lines = sellerViews.TakeLog();
            Assert.Multiple(() =>
            {
                Assert.That(lines, Has.Length.EqualTo(10));
                Assert.That(lines[0], Does.Contain("[seed-12]"));
                Assert.That(lines[0], Does.Contain("Dragon Sword"));
                Assert.That(lines[0], Does.Contain("min 1012"));
                Assert.That(lines[0], Does.Contain("30m left"));
            });

            // Sell via chat command.
            var sword = MakeItem(def, 9);
            await seller.Inventory!.AddItemAsync(12, sword).ConfigureAwait(false);
            await cmd.HandleCommandAsync(seller, "/auction sell 12 Zen 2000 1").ConfigureAwait(false);
            var createdId = store.Read<ItemAuctionState>(cfg.FileName, ItemAuctionService.SectionKey)!.Auctions.Single(a => a.SellerLogin == "seller").Id;

            // Sell and cancel a second zero-bid auction via chat.
            await seller.Inventory.AddItemAsync(13, MakeItem(def, 7)).ConfigureAwait(false);
            await cmd.HandleCommandAsync(seller, "/auction sell 13 Zen 1500").ConfigureAwait(false);
            var cancelId = store.Read<ItemAuctionState>(cfg.FileName, ItemAuctionService.SectionKey)!.Auctions.Single(a => a.SellerLogin == "seller" && a.Id != createdId).Id;
            await cmd.HandleCommandAsync(seller, $"/auction cancel {cancelId}").ConfigureAwait(false);
            Assert.That(store.Read<ItemAuctionState>(cfg.FileName, ItemAuctionService.SectionKey)!.Auctions.Single(a => a.Id == cancelId).Status, Is.EqualTo(ItemAuctionStatus.Cancelled));

            // Bid via chat.
            await cmd.HandleCommandAsync(bidder, $"/auction bid {createdId} 2000").ConfigureAwait(false);
            Assert.That(store.Read<ItemAuctionState>(cfg.FileName, ItemAuctionService.SectionKey)!.Auctions.Single(a => a.Id == createdId).HighestBidderLogin, Is.EqualTo("bidder"));

            // Closing mode: bystander sees disabled notice; seller & bidder see only their own active auction; sell/bid refused; claim works.
            cfg.IsClosing = true;
            bystanderViews.TakeLog();
            await cmd.HandleCommandAsync(bystander, "/auction list").ConfigureAwait(false);
            Assert.That(bystanderViews.TakeLog().Single(), Does.Contain("currently disabled"));

            bidderViews.TakeLog();
            await cmd.HandleCommandAsync(bidder, "/auction list").ConfigureAwait(false);
            var bidderLines = bidderViews.TakeLog();
            Assert.Multiple(() =>
            {
                Assert.That(bidderLines, Has.Length.EqualTo(1));
                Assert.That(bidderLines[0], Does.Contain($"[{createdId}]"));
            });

            world.Clock.Advance(TimeSpan.FromHours(2).TotalMilliseconds);
            Assert.That(service.SettleEndedAuctions(world.Clock.UtcNow), Is.EqualTo(13));

            bidderViews.TakeLog();
            await cmd.HandleCommandAsync(bidder, "/auction claim").ConfigureAwait(false);
            Assert.That(bidderViews.TakeLog(), Has.Some.Contains("Claimed 1 item(s)"));

            sellerViews.TakeLog();
            await cmd.HandleCommandAsync(seller, "/auction claim").ConfigureAwait(false);
            Assert.That(sellerViews.TakeLog(), Has.Some.Contains("1900 Zen"));

            // Nothing left to claim.
            sellerViews.TakeLog();
            await cmd.HandleCommandAsync(seller, "/auction claim").ConfigureAwait(false);
            Assert.That(sellerViews.TakeLog().Single(), Does.Contain("No auction items or payouts"));
        }
        finally
        {
            await seller.DisposeAsync().ConfigureAwait(false);
            await bidder.DisposeAsync().ConfigureAwait(false);
            await bystander.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>Chat command responds cleanly across all 4 seasons.</summary>
    /// <param name="realm">The realm kind.</param>
    /// <returns>The task.</returns>
    [TestCase(RealmKind.SeasonSix)]
    [TestCase(RealmKind.SeasonNine)]
    [TestCase(RealmKind.Arena)]
    [TestCase(RealmKind.Classic)]
    public async Task ChatCommandWorksAcrossAllFourSeasonsAsync(RealmKind realm)
    {
        var world = new PlayerWorld { Realm = realm };
        var store = new JsonStateStore();
        var cfg = new ItemAuctionConfiguration { Enabled = true, SafeZoneOnly = false, FileName = HnmoSaveFolder.DefaultStateFileName };
        ItemAuctionService.ConfigureForContext(world, new ItemAuctionService(store, cfg));
        var (player, views) = await EnterPlayerAsync(world, $"u-{realm}", "Player", money: 50_000).ConfigureAwait(false);
        try
        {
            PlayerMessage.Culture = CultureInfo.InvariantCulture;
            views.TakeLog();
            await new AuctionChatCommandPlugIn().HandleCommandAsync(player, "/auction list").ConfigureAwait(false);
            Assert.That(views.TakeLog().Single(), Does.Contain("no active auctions"));
        }
        finally
        {
            await player.DisposeAsync().ConfigureAwait(false);
        }
    }

    private static Model.ItemDefinition MakeWeaponDef()
        => new() { Id = Guid.NewGuid(), Group = 0, Number = 14, Width = 1, Height = 1, Name = "Dragon Sword", Durability = 50, IsTradable = true };

    private static Item MakeItem(Model.ItemDefinition def, byte level)
    {
        var item = ModelBuilder.Item(def);
        item.Level = level;
        item.Durability = def.Durability;
        return item;
    }

    private static async Task<(Player Player, PlayerViews Views)> EnterPlayerAsync(PlayerWorld world, string login, string name, int money = 0)
    {
        world.Configuration.MaximumInventoryMoney = 2_000_000_000;
        var character = world.Character();
        character.Name = name;
        character.Inventory!.Money = money;
        var (player, views) = await world.EnterAsync(character).ConfigureAwait(false);
        player.Account!.LoginName = login;
        world.Players.Add(player);
        return (player, views);
    }

    private sealed class JsonStateStore : IHnmoStateStore
    {
        private static readonly JsonSerializerOptions Options = new()
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            PropertyNameCaseInsensitive = true,
        };

        private readonly Lock _lock = new();
        private readonly Dictionary<(string File, string Section), string> _raw = [];

        public T? Read<T>(string? fileName, string sectionKey)
            where T : class
        {
            lock (this._lock)
            {
                var key = (fileName ?? string.Empty, sectionKey);
                return this._raw.TryGetValue(key, out var json) ? JsonSerializer.Deserialize<T>(json, Options) : null;
            }
        }

        public T Update<T>(string? fileName, string sectionKey, Func<T?, T> mutator)
            where T : class
        {
            lock (this._lock)
            {
                var key = (fileName ?? string.Empty, sectionKey);
                var existing = this._raw.TryGetValue(key, out var json) ? JsonSerializer.Deserialize<T>(json, Options) : null;
                var next = mutator(existing);
                this._raw[key] = JsonSerializer.Serialize(next, Options);
                return next;
            }
        }
    }
}
