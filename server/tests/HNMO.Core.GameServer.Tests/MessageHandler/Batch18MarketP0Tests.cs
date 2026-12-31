// <copyright file="Batch18MarketP0Tests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.Tests.MessageHandler;

using System.Text;
using System.Text.Json;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Tests.Bridge;
using HNMO.GameLogic.PlugIns.ItemMarket;
using HNMO.GameLogic.PlugIns.JewelBank;
using HNMO.GameServer.MessageHandler.Originals;
using HNMO.GameServer.RemoteView;
using HNMO.GameServer.Tests.RemoteView;
using HNMO.Network.Packets.ClientToServer;
using Model = HNMO.Persistence.BasicModel;

/// <summary>P0 tests for Market exact-slot selection, full item preservation, coin-currency payout/fees, SavesDisabled, and live inventory/money packets.</summary>
[TestFixture]
internal sealed class Batch18MarketP0Tests : ViewTestBase
{
    private InMemoryStateStore _store = null!;
    private Model.ItemDefinition _swordDef = null!;
    private Model.IncreasableItemOption _excOpt = null!;
    private Model.IncreasableItemOption _luckOpt = null!;

    [SetUp]
    public void SetUpMarketFixture()
    {
        this._store = new InMemoryStateStore();
        this._swordDef = new Model.ItemDefinition
        {
            Id = Guid.NewGuid(),
            Group = 0,
            Number = 1,
            Name = "Short Sword",
            Width = 1,
            Height = 2,
            Durability = 20,
            IsActive = true,
        };
        this._excOpt = new Model.IncreasableItemOption { Id = Guid.NewGuid(), OptionType = ItemOptionTypes.Excellent, Number = 1 };
        this._luckOpt = new Model.IncreasableItemOption { Id = Guid.NewGuid(), OptionType = ItemOptionTypes.Luck, Number = 0 };
        var optDef = new Model.ItemOptionDefinition { Id = Guid.NewGuid() };
        optDef.PossibleOptions.Add(this._excOpt);
        optDef.PossibleOptions.Add(this._luckOpt);
        this._swordDef.PossibleItemOptions.Add(optDef);
        this.World.Configuration.Items.Add(this._swordDef);
    }

    /// <summary>Listing strictly selects the requested slot, rejects worn/empty slots, and preserves every option/skill/durability across cancel and purchase.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ExactSlotSelectionAndFullItemPreservationWorkAsync()
    {
        var market = new MarketPlugIn
        {
            Configuration = new MarketConfiguration { SafeZoneOnly = false, ListingZenFee = 10, FeePercent = 10, AccessFee = 0, BuyerAccessFee = 0, AllowWCoinC = true, AllowWCoinP = false },
            StateStore = this._store,
            SavePlayer = _ => true,
        };
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IFeaturePlugIn>(market);
        await this.EnterAsync(Extended).ConfigureAwait(false);
        this.Player.Account!.LoginName = "seller";
        this.Player.TryAddMoney(500);

        // Slot 12: Excellent + Luck + Skill + Level 9 + Durability 20 + SocketCount 2 + Pentagram data.
        var rareSerial = Guid.NewGuid();
        var rare = this.CreateSword(12, level: 9, durability: 20, skill: true, exc: true, luck: true, serial: rareSerial, sockets: 2);
        rare.PentagramElement = 2;
        rare.PentagramErrtels = "e1";
        Assert.That(await this.Player.Inventory!.AddItemAsync(rare).ConfigureAwait(false), Is.True);

        // Slot 13: plain sword.
        var plain = this.CreateSword(13, level: 0, durability: 12, skill: false, exc: false, luck: false, serial: Guid.NewGuid(), sockets: 0);
        Assert.That(await this.Player.Inventory.AddItemAsync(plain).ConfigureAwait(false), Is.True);

        var handler = new HnmoMarketCommandHandlerPlugIn();

        // Equipment slot (< 12) and empty slot (20) are strictly refused.
        _ = this.Connection.TakePackets();
        await handler.HandlePacketAsync(this.Player, BuildMarket(HnmoMarketCommand.HnmoMarketActionType.List, 1, 0, 100, string.Empty)).ConfigureAwait(false);
        Assert.That(this.DecodeJson(0x39), Does.Contain("equipmentSlot"));

        _ = this.Connection.TakePackets();
        await handler.HandlePacketAsync(this.Player, BuildMarket(HnmoMarketCommand.HnmoMarketActionType.List, 20, 0, 100, string.Empty)).ConfigureAwait(false);
        Assert.That(this.DecodeJson(0x39), Does.Contain("itemNotFound"));

        // Request slot 13 -> lists slot 13 ONLY, leaving rare sword in slot 12 completely untouched!
        _ = this.Connection.TakePackets();
        await handler.HandlePacketAsync(this.Player, BuildMarket(HnmoMarketCommand.HnmoMarketActionType.List, 13, 0, 100, string.Empty)).ConfigureAwait(false);
        var listPackets = this.Connection.TakePackets();
        Assert.That(DecodeJsonFrom(listPackets, 0x39), Does.Contain("\"ok\":true"));
        Assert.That(listPackets.Any(p => CodeOf(p) == "28"), Is.True, "Expected live item-removed packet.");
        Assert.That(listPackets.Any(p => CodeOf(p) == "22"), Is.True, "Expected live money packet after fee.");
        Assert.That(this.Player.Inventory.GetItem(12), Is.SameAs(rare));
        Assert.That(this.Player.Inventory.GetItem(13), Is.Null);

        // Now list rare sword in slot 12 for 100 WCoinC, then cancel and confirm full fidelity restoration.
        _ = this.Connection.TakePackets();
        await handler.HandlePacketAsync(this.Player, BuildMarket(HnmoMarketCommand.HnmoMarketActionType.List, 12, 1, 100, string.Empty)).ConfigureAwait(false);
        Assert.That(this.DecodeJson(0x39), Does.Contain("\"ok\":true"));
        Assert.That(this.Player.Inventory.GetItem(12), Is.Null);

        var listings = this._store.Read<MarketPlugIn.MarketState>(market.Configuration.FileName, MarketPlugIn.SectionKey)!.Listings;
        var rareListingId = listings.Single(l => l.Serial == rareSerial).Id;

        _ = this.Connection.TakePackets();
        await handler.HandlePacketAsync(this.Player, BuildMarket(HnmoMarketCommand.HnmoMarketActionType.Cancel, 0, 0, 0, rareListingId)).ConfigureAwait(false);
        var cancelPackets = this.Connection.TakePackets();
        Assert.That(DecodeJsonFrom(cancelPackets, 0x39), Does.Contain("\"ok\":true"));
        Assert.That(cancelPackets.Any(p => CodeOf(p) == "22"), Is.True, "Expected live item-appear packet.");

        var restored = this.Player.Inventory.Items.Single();
        AssertRareSwordPreserved(restored, rareSerial);

        // Re-list rare sword for 100 WCoinC and have a second player buy it -> exact currency & full preservation!
        await handler.HandlePacketAsync(this.Player, BuildMarket(HnmoMarketCommand.HnmoMarketActionType.List, restored.ItemSlot, 1, 100, string.Empty)).ConfigureAwait(false);
        var buyListingId = this._store.Read<MarketPlugIn.MarketState>(market.Configuration.FileName, MarketPlugIn.SectionKey)!
            .Listings.Single(l => l.Serial == rareSerial).Id;

        var buyerConn = new TestConnection();
        var buyerChar = this.World.Character(101, 111);
        var buyerLevel = new Model.StatAttribute(ModelBuilder.Stored(Stats.Level), 1) { Id = Guid.NewGuid() };
        buyerChar.Attributes.Add(buyerLevel);
        var buyerAcc = new Model.Account { Id = Guid.NewGuid(), LoginName = "buyer", WCoinC = 200 };
        buyerAcc.Characters.Add(buyerChar);
        var buyer = new RemotePlayer(this.World, buyerConn, Extended, this.World.Random) { Account = buyerAcc };
        try
        {
            foreach (var s in new[] { PlayerState.LoginScreen, PlayerState.Authenticated, PlayerState.CharacterSelection })
            {
                await buyer.PlayerState.TryAdvanceToAsync(s).ConfigureAwait(false);
            }

            Assert.That(await buyer.EnterWorldAsync(buyerChar).ConfigureAwait(false), Is.True);
            _ = buyerConn.TakePackets();

            await handler.HandlePacketAsync(buyer, BuildMarket(HnmoMarketCommand.HnmoMarketActionType.Buy, 0, 0, 0, buyListingId)).ConfigureAwait(false);
            var buyerPackets = buyerConn.TakePackets();
            Assert.That(DecodeJsonFrom(buyerPackets, 0x39), Does.Contain("\"ok\":true"));
            Assert.That(buyerAcc.WCoinC, Is.EqualTo(100));
            AssertRareSwordPreserved(buyer.Inventory!.Items.Single(), rareSerial);

            // Seller receives 90 WCoinC (10% fee) in pending coins (NOT Zen!) and claims it cleanly.
            var afterSale = this._store.Read<MarketPlugIn.MarketState>(market.Configuration.FileName, MarketPlugIn.SectionKey)!;
            Assert.That(afterSale.PendingZenByAccount.GetValueOrDefault("seller"), Is.Zero);
            Assert.That(afterSale.PendingCoinsByAccount["seller"].WCoinC, Is.EqualTo(90));

            _ = this.Connection.TakePackets();
            await handler.HandlePacketAsync(this.Player, BuildMarket(HnmoMarketCommand.HnmoMarketActionType.Claim, 0, 0, 0, string.Empty)).ConfigureAwait(false);
            Assert.That(this.DecodeJson(0x39), Does.Contain("\"ok\":true").And.Contain("\"wCoinC\":90"));
            Assert.That(this.Player.Account.WCoinC, Is.EqualTo(90));
        }
        finally
        {
            await buyer.PlayerState.TryAdvanceToAsync(PlayerState.LoginScreen).ConfigureAwait(false);
            await buyer.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>WCoinP is blocked when disabled, access fees charge atomically, and SavesDisabled blocks both Market and JewelBank mutations.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task CurrencyFeesSavesDisabledAndJewelBankLivePacketsWorkAsync()
    {
        var market = new MarketPlugIn
        {
            Configuration = new MarketConfiguration { SafeZoneOnly = false, ListingZenFee = 0, AllowWCoinP = false, AccessFee = 50, BuyerAccessFee = 25, AccessFeeCoinType = CashShopCoinType.WCoinC },
            StateStore = this._store,
            SavePlayer = _ => true,
        };
        var bank = new JewelBankPlugIn
        {
            Configuration = new JewelBankConfiguration { SafeZoneOnly = false, DepositZenFee = 10, WithdrawZenFee = 10 },
            StateStore = this._store,
            SavePlayer = _ => true,
        };
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IFeaturePlugIn>(market);
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IFeaturePlugIn>(bank);

        var blessDef = new Model.ItemDefinition { Id = Guid.NewGuid(), Group = 14, Number = 13, Name = "Bless", Width = 1, Height = 1, Durability = 10, IsActive = true };
        this.World.Configuration.Items.Add(blessDef);

        await this.EnterAsync(Extended).ConfigureAwait(false);
        this.Player.Account!.LoginName = "p0user";
        this.Player.Account.WCoinC = 60;
        this.Player.TryAddMoney(500);

        var sword = this.CreateSword(12, 0, 20, false, false, false, Guid.NewGuid(), 0);
        Assert.That(await this.Player.Inventory!.AddItemAsync(sword).ConfigureAwait(false), Is.True);
        var jewel = this.Player.PersistenceContext.CreateNew<Item>();
        jewel.Definition = blessDef;
        jewel.Durability = 1;
        jewel.ItemSlot = 14;
        Assert.That(await this.Player.Inventory.AddItemAsync(jewel).ConfigureAwait(false), Is.True);

        // WCoinP refused when AllowWCoinP == false.
        var (currOk, currErr) = await market.CreateListingAtSlotAsync(this.Player, 12, "WCoinP", 100).ConfigureAwait(false);
        Assert.That(currOk, Is.False);
        Assert.That(currErr, Is.EqualTo("currencyDisabled"));

        // PayAccess succeeds once, grants both seller & buyer access, and is idempotent.
        var handler = new HnmoMarketCommandHandlerPlugIn();
        _ = this.Connection.TakePackets();
        await handler.HandlePacketAsync(this.Player, BuildMarket(HnmoMarketCommand.HnmoMarketActionType.PayAccess, 0, 0, 0, string.Empty)).ConfigureAwait(false);
        Assert.That(this.DecodeJson(0x39), Does.Contain("\"ok\":true"));
        Assert.That(this.Player.Account.WCoinC, Is.EqualTo(10));

        Assert.That((await market.PayAccessAsync(this.Player, isBuyer: false).ConfigureAwait(false)).Success, Is.True);
        Assert.That(this.Player.Account.WCoinC, Is.EqualTo(10));

        // Seller fee already grants buyer access without charging BuyerAccessFee again.
        Assert.That((await market.PayAccessAsync(this.Player, isBuyer: true).ConfigureAwait(false)).Success, Is.True);
        Assert.That(this.Player.Account.WCoinC, Is.EqualTo(10));

        // An unpaid buyer account with insufficient coins fails cleanly.
        var savedLogin = this.Player.Account.LoginName;
        this.Player.Account.LoginName = "unpaidbuyer";
        try
        {
            var (feeOk, feeErr) = await market.PayAccessAsync(this.Player, isBuyer: true).ConfigureAwait(false);
            Assert.That(feeOk, Is.False);
            Assert.That(feeErr, Is.EqualTo("notEnoughCoins"));
            Assert.That(this.Player.Account.WCoinC, Is.EqualTo(10));
        }
        finally
        {
            this.Player.Account.LoginName = savedLogin;
        }

        // SavesDisabled blocks all mutating calls cleanly without touching state.
        SetSavesDisabled(this.Player, true);
        try
        {
            var (sd1Ok, sd1) = await market.CreateListingAtSlotAsync(this.Player, 12, "Zen", 100).ConfigureAwait(false);
            Assert.That(sd1Ok, Is.False);
            Assert.That(sd1, Is.EqualTo("savesDisabled"));
            var (sd2Ok, sd2) = await bank.DepositAsync(this.Player, "bless", 1, false).ConfigureAwait(false);
            Assert.That(sd2Ok, Is.False);
            Assert.That(sd2, Is.EqualTo("savesDisabled"));
            var (sd3Ok, sd3) = await bank.WithdrawAsync(this.Player, "bless", 1, false).ConfigureAwait(false);
            Assert.That(sd3Ok, Is.False);
            Assert.That(sd3, Is.EqualTo("savesDisabled"));
        }
        finally
        {
            SetSavesDisabled(this.Player, false);
        }

        // JewelBank deposit and withdraw emit live bag & money packets.
        _ = this.Connection.TakePackets();
        Assert.That((await bank.DepositAsync(this.Player, "bless", 1, false).ConfigureAwait(false)).Success, Is.True);
        var depPackets = this.Connection.TakePackets();
        Assert.That(depPackets.Any(p => CodeOf(p) == "28"), Is.True, "Expected live item-removed packet on JewelBank deposit.");
        Assert.That(depPackets.Any(p => CodeOf(p) == "22"), Is.True, "Expected live money packet on JewelBank deposit fee.");

        _ = this.Connection.TakePackets();
        Assert.That((await bank.WithdrawAsync(this.Player, "bless", 1, false).ConfigureAwait(false)).Success, Is.True);
        var wdPackets = this.Connection.TakePackets();
        Assert.That(wdPackets.Any(p => CodeOf(p) == "22"), Is.True, "Expected live item-appear/money packets on JewelBank withdraw.");
    }

    private static void SetSavesDisabled(Player player, bool disabled)
    {
        var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        var persistence = typeof(Player).GetField("_persistence", flags)!.GetValue(player)!;
        persistence.GetType().GetField("_isBlocked", flags)!.SetValue(persistence, disabled ? 1 : 0);
    }

    private static void AssertRareSwordPreserved(Item item, Guid expectedSerial)
    {
        Assert.Multiple(() =>
        {
            Assert.That(item.Level, Is.EqualTo(9));
            Assert.That(item.Durability, Is.EqualTo(20));
            Assert.That(item.HasSkill, Is.True);
            Assert.That(item.SocketCount, Is.EqualTo(2));
            Assert.That(item.Serial, Is.EqualTo(expectedSerial));
            Assert.That(item.PentagramElement, Is.EqualTo(2));
            Assert.That(item.PentagramErrtels, Is.EqualTo("e1"));
            Assert.That(item.ItemOptions.Any(o => o.ItemOption?.OptionType == ItemOptionTypes.Excellent), Is.True);
            Assert.That(item.ItemOptions.Any(o => o.ItemOption?.OptionType == ItemOptionTypes.Luck), Is.True);
        });
    }

    private static byte[] BuildMarket(HnmoMarketCommand.HnmoMarketActionType action, byte slot, byte currency, uint price, string listingId)
    {
        var buf = new byte[HnmoMarketCommandRef.Length];
        _ = new HnmoMarketCommandRef(buf, true) { Action = action, Slot = slot, Currency = currency, Price = price, ListingId = listingId };
        return buf;
    }

    private static string DecodeJsonFrom(IReadOnlyList<byte[]> packets, byte expectedSubCode)
    {
        var pkt = packets.FirstOrDefault(p => p.Length >= 5 && p[0] == 0xC2 && p[3] == 0xF5 && p[4] == expectedSubCode);
        Assert.That(pkt, Is.Not.Null, $"Expected F5:{expectedSubCode:X2} response packet.");
        return Encoding.UTF8.GetString(pkt!, 5, pkt!.Length - 5).TrimEnd('\0');
    }

    private Item CreateSword(byte slot, byte level, double durability, bool skill, bool exc, bool luck, Guid serial, int sockets)
    {
        var item = this.Player.PersistenceContext.CreateNew<Item>();
        item.Definition = this._swordDef;
        item.ItemSlot = slot;
        item.Level = level;
        item.Durability = durability;
        item.HasSkill = skill;
        item.Serial = serial;
        item.SocketCount = sockets;
        if (exc)
        {
            var link = this.Player.PersistenceContext.CreateNew<ItemOptionLink>();
            link.ItemOption = this._excOpt;
            item.ItemOptions.Add(link);
        }

        if (luck)
        {
            var link = this.Player.PersistenceContext.CreateNew<ItemOptionLink>();
            link.ItemOption = this._luckOpt;
            item.ItemOptions.Add(link);
        }

        return item;
    }

    private string DecodeJson(byte expectedSubCode) => DecodeJsonFrom(this.Connection.TakePackets(), expectedSubCode);

    private sealed class InMemoryStateStore : IHnmoStateStore
    {
        private readonly Dictionary<string, string> _data = new(StringComparer.OrdinalIgnoreCase);

        public T? Read<T>(string? fileName, string sectionKey)
            where T : class
            => this._data.TryGetValue($"{fileName}::{sectionKey}", out var json)
                ? JsonSerializer.Deserialize<T>(json)
                : null;

        public T Update<T>(string? fileName, string sectionKey, Func<T?, T> mutator)
            where T : class
        {
            var current = this.Read<T>(fileName, sectionKey);
            var next = mutator(current);
            this._data[$"{fileName}::{sectionKey}"] = JsonSerializer.Serialize(next);
            return next;
        }
    }
}
