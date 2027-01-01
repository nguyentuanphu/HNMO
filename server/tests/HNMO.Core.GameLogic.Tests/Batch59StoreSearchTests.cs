// <copyright file="Batch59StoreSearchTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using System.Text.Json;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Administration;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlayerActions;
using HNMO.GameLogic.PlayerShopCurrencies;
using HNMO.GameLogic.StoreSearch;
using HNMO.GameLogic.Tests.Players;
using HNMO.GameLogic.Tests.World;
using HNMO.GameLogic.Views;
using HNMO.Persistence;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests in-game personal store search rules, EN/VI matching, ordering, cooldown, caps, exclusions, bound-check laziness, and bulletin board NPC open.</summary>
[TestFixture]
internal sealed class Batch59StoreSearchTests : GameContextTestBase
{
    /// <summary>Searches match EN or VI item names, format upgraded names, order by name/currency/lowest price, and work across all 4 realms.</summary>
    /// <param name="realm">The realm kind to test.</param>
    /// <returns>The task.</returns>
    [TestCase(RealmKind.SeasonSix)]
    [TestCase(RealmKind.SeasonNine)]
    [TestCase(RealmKind.Arena)]
    [TestCase(RealmKind.Classic)]
    public async Task SearchMatchesEnViOrdersResultsAndRespectsAllRealmsAsync(RealmKind realm)
    {
        await using var context = this.CreateContext(realm);
        var swordDef = new Model.ItemDefinition { Id = Guid.NewGuid(), Group = 0, Number = 1, Name = "Short Sword||vi=Kiếm Ngắn", Width = 1, Height = 1, Durability = 20, IsActive = true };
        context.Configuration.Items.Add(swordDef);

        var buyer = await this.EnterPlayerAsync(context, "Buyer", "en").ConfigureAwait(false);
        var sellerA = await this.EnterOpenSellerAsync(context, "SellerA", "A's Shop").ConfigureAwait(false);
        var sellerB = await this.EnterOpenSellerAsync(context, "SellerB", "B's Shop").ConfigureAwait(false);

        await AddPricedStoreItemAsync(sellerA, swordDef, level: 9, price: 500, coinType: null).ConfigureAwait(false);
        await AddPricedStoreItemAsync(sellerB, swordDef, level: 9, price: 250, coinType: null).ConfigureAwait(false);
        await AddPricedStoreItemAsync(sellerA, swordDef, level: 9, price: 10, coinType: CashShopCoinType.WCoinC).ConfigureAwait(false);

        var service = new PersonalStoreSearchService();

        // Search using Vietnamese name while requester uses English.
        var res = await service.SearchAsync(buyer, "  Kiếm Ngắn  ").ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(res.Ok, Is.True);
            Assert.That(res.Query, Is.EqualTo("Kiếm Ngắn"));
            Assert.That(res.Total, Is.EqualTo(3));
            Assert.That(res.Partial, Is.False);
            Assert.That(res.Truncated, Is.False);
            Assert.That(res.Entries.Select(e => (e.Name, e.Currency, e.Price)), Is.EqualTo(new[]
            {
                ("Short Sword +9", "WCoinC", 10),
                ("Short Sword +9", "Zen", 250),
                ("Short Sword +9", "Zen", 500),
            }));
            Assert.That(res.Entries[1].Seller, Is.EqualTo("SellerB"));
            Assert.That(res.Entries[1].SellerId, Is.EqualTo(sellerB.Id));
            Assert.That(res.Entries[1].StoreName, Is.EqualTo("B's Shop"));
            Assert.That(res.Entries[1].Group, Is.EqualTo(0));
            Assert.That(res.Entries[1].Number, Is.EqualTo(1));
            Assert.That(res.Entries[1].Level, Is.EqualTo(9));
            Assert.That(res.Entries[1].Durability, Is.EqualTo(20));
            Assert.That(res.Entries[1].Excellent, Is.False);
        });
    }

    /// <summary>Queries under 2 chars return localized EN/VI errors without scanning or consuming cooldown; queries over 40 chars are truncated to 40 and accepted; 2s cooldown blocks rapid repeats via ManualClock.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task SearchEnforcesQueryLengthAndTwoSecondCooldownAsync()
    {
        var clock = new ManualClock();
        await using var context = this.CreateContext(RealmKind.SeasonSix, clock);
        var buyer = await this.EnterPlayerAsync(context, "CooldownUser", "vi").ConfigureAwait(false);
        var service = new PersonalStoreSearchService();

        var tooShort = await service.SearchAsync(buyer, "a").ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(tooShort.Ok, Is.False);
            Assert.That(tooShort.Error, Is.EqualTo("queryLength"));
            Assert.That(tooShort.Message, Does.Contain("2"));
        });

        // Invalid too-short query must NOT have consumed cooldown -> valid search immediately succeeds.
        var first = await service.SearchAsync(buyer, "Sword").ConfigureAwait(false);
        Assert.That(first.Ok, Is.True);

        // 1 second later -> cooldown error in Vietnamese.
        clock.Advance(1000);
        var second = await service.SearchAsync(buyer, "Sword").ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(second.Ok, Is.False);
            Assert.That(second.Error, Is.EqualTo("cooldown"));
            Assert.That(second.Message, Does.Contain("chờ"));
        });

        // 2 seconds total elapsed -> query longer than 40 chars is truncated to 40 and succeeds.
        clock.Advance(1000);
        var truncatedQuery = await service.SearchAsync(buyer, "  " + new string('x', 45) + "  ").ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(truncatedQuery.Ok, Is.True);
            Assert.That(truncatedQuery.Query, Is.EqualTo(new string('x', PersonalStoreSearchService.MaxQueryLength)));
            Assert.That(truncatedQuery.Query, Has.Length.EqualTo(40));
        });
    }

    /// <summary>Excludes closed stores, disconnected players, battle zones, mini-game entrance maps, unpriced items, and bound items, calling bound check only after name match.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task SearchExcludesRestrictedAndInvalidItemsAndChecksBoundOnlyAfterNameMatchAsync()
    {
        await using var context = this.CreateContext(RealmKind.SeasonSix);
        var swordDef = new Model.ItemDefinition { Id = Guid.NewGuid(), Group = 0, Number = 1, Name = "Dragon Blade", Width = 1, Height = 1, Durability = 25, IsActive = true };
        var helmDef = new Model.ItemDefinition { Id = Guid.NewGuid(), Group = 7, Number = 1, Name = "Leather Helm", Width = 1, Height = 1, Durability = 15, IsActive = true };
        context.Configuration.Items.Add(swordDef);
        context.Configuration.Items.Add(helmDef);

        var buyer = await this.EnterPlayerAsync(context, "FilterBuyer", "en").ConfigureAwait(false);

        // Good seller with 1 matching unbound, 1 matching bound, 1 matching unpriced, and 1 non-matching item.
        var goodSeller = await this.EnterOpenSellerAsync(context, "GoodSeller", "Good").ConfigureAwait(false);
        var goodItem = await AddPricedStoreItemAsync(goodSeller, swordDef, level: 7, price: 300, coinType: null).ConfigureAwait(false);
        var boundItem = await AddPricedStoreItemAsync(goodSeller, swordDef, level: 7, price: 100, coinType: null).ConfigureAwait(false);
        GiftItemRegistry.Instance.Bind(boundItem);
        var unpriced = goodSeller.PersistenceContext.CreateNew<Model.Item>();
        unpriced.Definition = swordDef;
        unpriced.Durability = 20;
        await goodSeller.ShopStorage!.AddItemAsync(unpriced).ConfigureAwait(false);
        await AddPricedStoreItemAsync(goodSeller, helmDef, level: 0, price: 50, coinType: null).ConfigureAwait(false);

        // Closed store seller.
        var closedSeller = await this.EnterOpenSellerAsync(context, "ClosedSeller", "Closed").ConfigureAwait(false);
        await AddPricedStoreItemAsync(closedSeller, swordDef, level: 0, price: 10, coinType: null).ConfigureAwait(false);
        closedSeller.ShopStorage!.StoreOpen = false;

        // Disconnected seller.
        var dcSeller = await this.EnterOpenSellerAsync(context, "DcSeller", "DC").ConfigureAwait(false);
        await AddPricedStoreItemAsync(dcSeller, swordDef, level: 0, price: 10, coinType: null).ConfigureAwait(false);
        await dcSeller.DisconnectAsync().ConfigureAwait(false);

        // Battle zone seller.
        var battleMapDef = new Model.GameMapDefinition { Number = 99, Name = "Vulcanus", BattleZone = new Model.BattleZoneDefinition() };
        var battleSeller = await this.EnterOpenSellerAsync(context, "BattleSeller", "BZ", battleMapDef).ConfigureAwait(false);
        await AddPricedStoreItemAsync(battleSeller, swordDef, level: 0, price: 10, coinType: null).ConfigureAwait(false);

        // Mini-game entrance map seller.
        var mgMapDef = new Model.GameMapDefinition { Number = 98, Name = "Event Entry" };
        context.Configuration.MiniGameDefinitions.Add(new Model.MiniGameDefinition { Entrance = new Model.ExitGate { Map = mgMapDef } });
        var mgSeller = await this.EnterOpenSellerAsync(context, "MgSeller", "MG", mgMapDef).ConfigureAwait(false);
        await AddPricedStoreItemAsync(mgSeller, swordDef, level: 0, price: 10, coinType: null).ConfigureAwait(false);

        var boundChecks = new List<Guid>();
        var service = new PersonalStoreSearchService();
        var result = await service.SearchAsync(buyer, "Dragon", item =>
        {
            boundChecks.Add(((IIdentifiable)item).Id);
            return GiftItemRegistry.Instance.IsBound(item);
        }).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(result.Ok, Is.True);
            Assert.That(result.Total, Is.EqualTo(1));
            Assert.That(result.Entries[0].Seller, Is.EqualTo("GoodSeller"));
            Assert.That(result.Entries[0].Price, Is.EqualTo(300));
            Assert.That(boundChecks, Is.EquivalentTo(new[] { goodItem.Id, boundItem.Id }), "Bound check must run ONLY on name-matched priced items.");
        });
    }

    /// <summary>Result cap returns at most 50 entries with full total, and scan cap stops at 5,000 inspected items with partial = true and localized hint.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task SearchCapsResultsAt50AndStopsScanningAt5000ItemsAsync()
    {
        var clock = new ManualClock();
        await using var context = this.CreateContext(RealmKind.SeasonSix, clock);
        var gemDef = new Model.ItemDefinition { Id = Guid.NewGuid(), Group = 14, Number = 13, Name = "Jewel of Bless", Width = 1, Height = 1, Durability = 1, IsActive = true };
        var noiseDef = new Model.ItemDefinition { Id = Guid.NewGuid(), Group = 14, Number = 14, Name = "Noise Potion", Width = 1, Height = 1, Durability = 1, IsActive = true };
        context.Configuration.Items.Add(gemDef);
        context.Configuration.Items.Add(noiseDef);

        var buyer = await this.EnterPlayerAsync(context, "CapBuyer", "en").ConfigureAwait(false);

        // 1) 60 matching items across 3 sellers (20 each) -> Total = 60, Entries = 50, Truncated = true, Partial = false.
        for (var s = 0; s < 3; s++)
        {
            var matchSeller = await this.EnterOpenSellerAsync(context, $"MatchSeller{s}", $"Gems{s}").ConfigureAwait(false);
            for (var i = 0; i < 20; i++)
            {
                await AddPricedStoreItemAsync(matchSeller, gemDef, level: 0, price: 100 + (s * 20) + i, coinType: null).ConfigureAwait(false);
            }
        }

        var service = new PersonalStoreSearchService();
        var capped = await service.SearchAsync(buyer, "Bless").ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(capped.Ok, Is.True);
            Assert.That(capped.Total, Is.EqualTo(60));
            Assert.That(capped.Entries, Has.Count.EqualTo(50));
            Assert.That(capped.Truncated, Is.True);
            Assert.That(capped.Partial, Is.False);
        });

        // 2) Add > 5,000 noise items across 160 sellers (32 each) -> scan stops at 5,000 with Partial = true and localized hint.
        for (var s = 0; s < 160; s++)
        {
            var noiseSeller = await this.EnterOpenSellerAsync(context, $"NoiseSeller{s}", $"Noise{s}").ConfigureAwait(false);
            for (var i = 0; i < 32; i++)
            {
                await AddPricedStoreItemAsync(noiseSeller, noiseDef, level: 0, price: 1, coinType: null).ConfigureAwait(false);
            }
        }

        clock.Advance(3000);
        var partial = await service.SearchAsync(buyer, "NonExistentItem").ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(partial.Ok, Is.True);
            Assert.That(partial.Partial, Is.True);
            Assert.That(partial.Message, Does.Contain("5,000"));
        });
    }

    /// <summary>Talking to the market bulletin board NPC (#547) sends an empty successful search result via ShowStoreSearchResultAsync.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task TalkingToBulletinBoardNpcOpensEmptySuccessfulStoreSearchResultAsync()
    {
        await using var context = this.CreateContext(RealmKind.SeasonSix);
        var views = new CapturingPlayerViews();
        var player = new Player(context, views);
        views.Inner.Player = player;
        await this.EnterAsyncIntoContext(context, player, "BoardVisitor").ConfigureAwait(false);

        var npcDef = new Model.MonsterDefinition { Number = PersonalStoreSearchService.DefaultBulletinNpcNumber, Designation = "Market Board", ObjectKind = NpcObjectKind.PassiveNpc };
        var area = new Model.MonsterSpawnArea { X1 = player.Position.X, X2 = player.Position.X, Y1 = player.Position.Y, Y2 = player.Position.Y };
        var npc = new NonPlayerCharacter(area, npcDef, player.CurrentMap!) { Position = player.Position };

        await new TalkNpcAction().TalkToNpcAsync(player, npc).ConfigureAwait(false);

        Assert.That(views.LastStoreSearchJson, Is.Not.Null);
        using var doc = JsonDocument.Parse(views.LastStoreSearchJson!);
        Assert.Multiple(() =>
        {
            Assert.That(doc.RootElement.GetProperty("ok").GetBoolean(), Is.True);
            Assert.That(doc.RootElement.GetProperty("total").GetInt32(), Is.Zero);
            Assert.That(doc.RootElement.GetProperty("partial").GetBoolean(), Is.False);
            Assert.That(doc.RootElement.GetProperty("truncated").GetBoolean(), Is.False);
            Assert.That(doc.RootElement.GetProperty("entries").GetArrayLength(), Is.Zero);
        });
    }

    /// <summary>Season 9 defaults its market bulletin board NPC to #651 (while other realms default to #547), and per-realm overrides resolve through cached FeaturePlugIns.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task SeasonNineBulletinBoardNpcDefaultsTo651AndOpensEmptyResultAsync()
    {
        Assert.Multiple(() =>
        {
            Assert.That(PersonalStoreSearchService.GetBulletinBoardNpcNumber(RealmKind.SeasonNine), Is.EqualTo(651));
            Assert.That(PersonalStoreSearchService.GetBulletinBoardNpcNumber(RealmKind.SeasonSix), Is.EqualTo(547));
            Assert.That(PersonalStoreSearchService.GetBulletinBoardNpcNumber(RealmKind.Arena), Is.EqualTo(547));
            Assert.That(PersonalStoreSearchService.GetBulletinBoardNpcNumber(RealmKind.Classic), Is.EqualTo(547));
        });

        await using var context = this.CreateContext(RealmKind.SeasonNine);
        var views = new CapturingPlayerViews();
        var player = new Player(context, views);
        views.Inner.Player = player;
        await this.EnterAsyncIntoContext(context, player, "S9BoardVisitor").ConfigureAwait(false);

        // #547 is NOT the Season 9 default bulletin board NPC.
        var s6BoardDef = new Model.MonsterDefinition { Number = PersonalStoreSearchService.DefaultBulletinNpcNumber, Designation = "S6 Board", ObjectKind = NpcObjectKind.PassiveNpc };
        var s6Area = new Model.MonsterSpawnArea { X1 = player.Position.X, X2 = player.Position.X, Y1 = player.Position.Y, Y2 = player.Position.Y };
        var s6BoardNpc = new NonPlayerCharacter(s6Area, s6BoardDef, player.CurrentMap!) { Position = player.Position };
        await new TalkNpcAction().TalkToNpcAsync(player, s6BoardNpc).ConfigureAwait(false);
        Assert.That(views.LastStoreSearchJson, Is.Null);

        // #651 opens the empty successful search result on Season 9.
        var s9BoardDef = new Model.MonsterDefinition { Number = PersonalStoreSearchService.DefaultSeasonNineBulletinNpcNumber, Designation = "S9 Market Board", ObjectKind = NpcObjectKind.PassiveNpc };
        var s9Area = new Model.MonsterSpawnArea { X1 = player.Position.X, X2 = player.Position.X, Y1 = player.Position.Y, Y2 = player.Position.Y };
        var s9BoardNpc = new NonPlayerCharacter(s9Area, s9BoardDef, player.CurrentMap!) { Position = player.Position };
        await new TalkNpcAction().TalkToNpcAsync(player, s9BoardNpc).ConfigureAwait(false);

        Assert.That(views.LastStoreSearchJson, Is.Not.Null);
        using var doc = JsonDocument.Parse(views.LastStoreSearchJson!);
        Assert.Multiple(() =>
        {
            Assert.That(doc.RootElement.GetProperty("ok").GetBoolean(), Is.True);
            Assert.That(doc.RootElement.GetProperty("total").GetInt32(), Is.Zero);
            Assert.That(doc.RootElement.GetProperty("partial").GetBoolean(), Is.False);
            Assert.That(doc.RootElement.GetProperty("truncated").GetBoolean(), Is.False);
            Assert.That(doc.RootElement.GetProperty("entries").GetArrayLength(), Is.Zero);
        });
    }

    private static async ValueTask<Model.Item> AddPricedStoreItemAsync(Player seller, Model.ItemDefinition def, byte level, int price, CashShopCoinType? coinType)
    {
        var item = seller.PersistenceContext.CreateNew<Model.Item>();
        item.Definition = def;
        item.Level = level;
        item.Durability = def.Durability;
        ShopPrice.Set(item, new ShopPrice(price, null, coinType));
        Assert.That(await seller.ShopStorage!.AddItemAsync(item).ConfigureAwait(false), Is.True);
        return item;
    }

    private GameContext CreateContext(RealmKind realm, IClock? clock = null)
        => new(this.World.Configuration, this.World.PersistenceContextProvider, this.World.PlugInManager, this.World, realm, clock ?? this.World.Clock);

    private async ValueTask EnterAsyncIntoContext(GameContext context, Player player, string name)
    {
        Assert.That(context.TryAddPlayer(player), Is.True);
        foreach (var state in new[] { PlayerState.LoginScreen, PlayerState.Authenticated, PlayerState.CharacterSelection })
        {
            await player.PlayerState.TryAdvanceToAsync(state).ConfigureAwait(false);
        }

        player.Account = new Model.Account { Id = Guid.NewGuid(), LoginName = name };
        var character = this.World.Character();
        character.Name = name;
        Assert.That(await player.EnterWorldAsync(character).ConfigureAwait(false), Is.True);
    }

    private async ValueTask<Player> EnterPlayerAsync(GameContext context, string name, string lang)
    {
        var views = new PlayerViews();
        var player = new Player(context, views);
        views.Player = player;
        await this.EnterAsyncIntoContext(context, player, name).ConfigureAwait(false);
        var acc = player.Account!;
        acc.LanguageIsoCode = lang;
        player.Account = acc;
        return player;
    }

    private async ValueTask<Player> EnterOpenSellerAsync(GameContext context, string name, string storeName, Model.GameMapDefinition? mapOverride = null)
    {
        var seller = await this.EnterPlayerAsync(context, name, "en").ConfigureAwait(false);
        seller.SelectedCharacter!.StoreName = storeName;
        seller.ShopStorage!.StoreOpen = true;
        if (mapOverride is not null)
        {
            var map = context.MapInitializer.CreateMap(mapOverride);
            this.World.AddMap(map);
            await seller.WarpToAsync(new ExitGate { Map = mapOverride, X1 = 10, X2 = 10, Y1 = 10, Y2 = 10 }).ConfigureAwait(false);
        }

        return seller;
    }

    private sealed class CapturingPlayerViews : ICustomPlugInContainer<HNMO.Core.PlugIns.IViewPlugIn>, IHnmoS9ServerFeaturesViewPlugIn
    {
        public PlayerViews Inner { get; } = new();

        public string? LastStoreSearchJson { get; private set; }

        public T? GetPlugIn<T>()
            where T : class, HNMO.Core.PlugIns.IViewPlugIn
            => this as T ?? this.Inner.GetPlugIn<T>();

        public ValueTask ShowGremoryCaseListAsync(string json) => default;

        public ValueTask ShowGremoryCaseClaimResultAsync(string json) => default;

        public ValueTask ShowGremoryCaseNoticeAsync(string json) => default;

        public ValueTask ShowMatchingStateAsync(string json) => default;

        public ValueTask ShowMatchingNoticeAsync(string json) => default;

        public ValueTask ShowStoreSearchResultAsync(string json)
        {
            this.LastStoreSearchJson = json;
            return default;
        }

        public ValueTask ShowMuRummyStateAsync(string json) => default;
    }
}
