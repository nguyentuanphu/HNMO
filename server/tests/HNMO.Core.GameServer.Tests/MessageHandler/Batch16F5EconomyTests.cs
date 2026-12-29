// <copyright file="Batch16F5EconomyTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.Tests.MessageHandler;

using System.IO;
using System.Text;
using System.Text.Json;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.AccountSafety;
using HNMO.GameLogic.PlugIns.Escrow;
using HNMO.GameLogic.PlugIns.ItemMarket;
using HNMO.GameLogic.PlugIns.JewelBank;
using HNMO.GameLogic.PlugIns.LuckyNumber;
using HNMO.GameServer.MessageHandler.Originals;
using HNMO.GameServer.Tests.RemoteView;
using HNMO.Network.Packets.ClientToServer;
using Model = HNMO.Persistence.BasicModel;

/// <summary>End-to-end execution tests for Batch #16 F5 economy and player-property action handlers.</summary>
[TestFixture]
internal sealed class Batch16F5EconomyTests : ViewTestBase
{
    private InMemoryStateStore _store = null!;
    private string _tempDir = null!;

    [SetUp]
    public void SetUpStore()
    {
        this._store = new InMemoryStateStore();
        this._tempDir = Path.Combine(Path.GetTempPath(), $"hnmo-b16-{Guid.NewGuid():N}");
        Directory.CreateDirectory(this._tempDir);
    }

    [TearDown]
    public void TearDownStore()
    {
        if (Directory.Exists(this._tempDir))
        {
            Directory.Delete(this._tempDir, recursive: true);
        }
    }

    /// <summary>Jewel Bank deposit and withdraw actions mutate real inventory and bank balances and emit state responses.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task JewelBankDepositAndWithdrawWorkAsync()
    {
        var blessDef = new Model.ItemDefinition { Id = Guid.NewGuid(), Group = 14, Number = 13, Name = "Jewel of Bless", Width = 1, Height = 1, Durability = 10, IsActive = true };
        this.World.Configuration.Items.Add(blessDef);

        var bank = new JewelBankPlugIn
        {
            Configuration = new JewelBankConfiguration { SafeZoneOnly = false, DepositZenFee = 0, WithdrawZenFee = 0 },
            StateStore = this._store,
            SavePlayer = _ => true,
        };
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IFeaturePlugIn>(bank);
        await this.EnterAsync(Extended).ConfigureAwait(false);

        var jewel = this.Player.PersistenceContext.CreateNew<Item>();
        jewel.Definition = blessDef;
        jewel.Durability = 1;
        jewel.ItemSlot = 12;
        Assert.That(await this.Player.Inventory!.AddItemAsync(jewel).ConfigureAwait(false), Is.True);

        var handler = new HnmoJewelBankCommandHandlerPlugIn();

        // Deposit 1 bless.
        _ = this.Connection.TakePackets();
        await handler.HandlePacketAsync(this.Player, BuildJewelBank(2, 12, 1, "bless")).ConfigureAwait(false);
        Assert.That(this.DecodeJson(0x3B), Does.Contain("\"ok\":true"));
        Assert.That(bank.GetBalance(this.Player.Account!.LoginName, "bless"), Is.EqualTo(1));
        Assert.That(this.Player.Inventory.Items, Is.Empty);

        // Withdraw 1 bless back to inventory (action 4).
        _ = this.Connection.TakePackets();
        await handler.HandlePacketAsync(this.Player, BuildJewelBank(4, 0, 1, "bless")).ConfigureAwait(false);
        Assert.That(this.DecodeJson(0x3B), Does.Contain("\"ok\":true"));
        Assert.That(bank.GetBalance(this.Player.Account.LoginName, "bless"), Is.Zero);
        Assert.That(this.Player.Inventory.Items.Count(), Is.EqualTo(1));

        // Over-withdraw refuses and still emits state response (action 4).
        _ = this.Connection.TakePackets();
        await handler.HandlePacketAsync(this.Player, BuildJewelBank(4, 0, 5, "bless")).ConfigureAwait(false);
        Assert.That(this.DecodeJson(0x3B), Does.Contain("notEnoughBalance"));
    }

    /// <summary>Market list, cancel, buy, and claim actions execute against real inventory and balances.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task MarketListCancelBuyAndClaimWorkAsync()
    {
        var swordDef = new Model.ItemDefinition { Id = Guid.NewGuid(), Group = 0, Number = 1, Name = "Short Sword", Width = 1, Height = 2, Durability = 20, IsActive = true };
        this.World.Configuration.Items.Add(swordDef);

        var market = new MarketPlugIn
        {
            Configuration = new MarketConfiguration { SafeZoneOnly = false, ListingZenFee = 0, FeePercent = 0 },
            StateStore = this._store,
            SavePlayer = _ => true,
        };
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IFeaturePlugIn>(market);
        await this.EnterAsync(Extended).ConfigureAwait(false);

        var sword = this.Player.PersistenceContext.CreateNew<Item>();
        sword.Definition = swordDef;
        sword.Durability = 20;
        sword.ItemSlot = 12;
        Assert.That(await this.Player.Inventory!.AddItemAsync(sword).ConfigureAwait(false), Is.True);

        var handler = new HnmoMarketCommandHandlerPlugIn();

        // List sword.
        _ = this.Connection.TakePackets();
        await handler.HandlePacketAsync(this.Player, BuildMarket(HnmoMarketCommand.HnmoMarketActionType.List, 12, 0, 100, string.Empty)).ConfigureAwait(false);
        Assert.That(this.DecodeJson(0x39), Does.Contain("\"ok\":true"));
        var state = this._store.Read<MarketPlugIn.MarketState>(market.Configuration.FileName, MarketPlugIn.SectionKey)!;
        var listingId = state.Listings.Single().Id;

        // Cancel own listing returns item.
        _ = this.Connection.TakePackets();
        await handler.HandlePacketAsync(this.Player, BuildMarket(HnmoMarketCommand.HnmoMarketActionType.Cancel, 0, 0, 0, listingId)).ConfigureAwait(false);
        Assert.That(this.DecodeJson(0x39), Does.Contain("\"ok\":true"));
        Assert.That(this.Player.Inventory.Items.Count(), Is.EqualTo(1));

        // Seed another seller's listing + pending Zen and execute Buy + Claim.
        this._store.Update<MarketPlugIn.MarketState>(market.Configuration.FileName, MarketPlugIn.SectionKey, cur =>
        {
            var next = cur ?? new MarketPlugIn.MarketState();
            next.Listings.Add(new MarketPlugIn.MarketListing
            {
                Id = "other123",
                SellerLogin = "seller2",
                SellerName = "Seller2",
                Currency = "Zen",
                Price = 50,
                ListedAtUtc = this.World.Clock.UtcNow,
                ExpiresAtUtc = this.World.Clock.UtcNow.AddHours(24),
                Group = 0,
                Number = 1,
                Level = 0,
            });
            next.PendingZenByAccount[this.Player.Account!.LoginName] = 250;
            return next;
        });

        this.Player.TryAddMoney(500);
        _ = this.Connection.TakePackets();
        await handler.HandlePacketAsync(this.Player, BuildMarket(HnmoMarketCommand.HnmoMarketActionType.Buy, 0, 0, 0, "other123")).ConfigureAwait(false);
        Assert.That(this.DecodeJson(0x39), Does.Contain("\"ok\":true"));
        Assert.That(this.Player.Money, Is.EqualTo(450));

        _ = this.Connection.TakePackets();
        await handler.HandlePacketAsync(this.Player, BuildMarket(HnmoMarketCommand.HnmoMarketActionType.Claim, 0, 0, 0, string.Empty)).ConfigureAwait(false);
        Assert.That(this.DecodeJson(0x39), Does.Contain("\"claimedZen\":250"));
        Assert.That(this.Player.Money, Is.EqualTo(700));
    }

    /// <summary>Escrow handler transitions contracts for participants and refuses non-participants.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task EscrowActionsEnforceParticipationAndTransitionAsync()
    {
        var escrow = new EscrowContractsPlugIn
        {
            Configuration = new EscrowConfiguration { Enabled = true },
            StateStore = this._store,
        };
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IFeaturePlugIn>(escrow);
        await this.EnterAsync(Extended).ConfigureAwait(false);

        this._store.Update<EscrowContractsPlugIn.EscrowState>(escrow.Configuration.FileName, EscrowContractsPlugIn.SectionKey, cur =>
        {
            var next = cur ?? new EscrowContractsPlugIn.EscrowState();
            next.OpenContracts.Add(new EscrowContractsPlugIn.EscrowContract
            {
                Id = "c1",
                SellerLogin = this.Player.Account!.LoginName,
                BuyerLogin = "buyer1",
                Price = 100,
                CreatedUtc = this.World.Clock.UtcNow,
                DeadlineUtc = this.World.Clock.UtcNow.AddHours(1),
            });
            next.OpenContracts.Add(new EscrowContractsPlugIn.EscrowContract
            {
                Id = "c2",
                SellerLogin = "stranger1",
                BuyerLogin = "stranger2",
                Price = 100,
                CreatedUtc = this.World.Clock.UtcNow,
                DeadlineUtc = this.World.Clock.UtcNow.AddHours(1),
            });
            return next;
        });

        var handler = new HnmoEscrowCommandHandlerPlugIn();

        // Seller cannot buy own contract; buyer pays c1 (action 2), then claim/release (action 4).
        _ = this.Connection.TakePackets();
        await handler.HandlePacketAsync(this.Player, BuildEscrow(2, "c1")).ConfigureAwait(false);
        Assert.That(this.DecodeJson(0x4D), Does.Contain("\"isError\":true"));

        // Unpaid contract cannot be released (action 4).
        _ = this.Connection.TakePackets();
        await handler.HandlePacketAsync(this.Player, BuildEscrow(4, "c1")).ConfigureAwait(false);
        Assert.That(this.DecodeJson(0x4D), Does.Contain("\"isError\":true"));

        // Mark c1 Paid directly to verify release transition succeeds once paid.
        escrow.MarkPaid("c1", this.World.Clock.UtcNow);
        _ = this.Connection.TakePackets();
        await handler.HandlePacketAsync(this.Player, BuildEscrow(4, "c1")).ConfigureAwait(false);
        Assert.That(this.DecodeJson(0x4D), Does.Contain("released"));

        _ = this.Connection.TakePackets();
        await handler.HandlePacketAsync(this.Player, BuildEscrow(4, "c2")).ConfigureAwait(false);
        Assert.That(this.DecodeJson(0x4D), Does.Contain("\"isError\":true"));
    }

    /// <summary>Gift code action, extended redeem, lucky number, item stacks, missions, guilds, marriage, custom ranks, and account safety execute cleanly.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task RemainingF5EconomyActionsExecuteAndRespondAsync()
    {
        var stateFile = Path.Combine(this._tempDir, "hnmo-state.json");
        var giftCodes = new GiftCodesPlugIn { Configuration = new GiftCodesConfiguration { FileName = stateFile } };
        giftCodes.UpsertCode(new GiftCodesPlugIn.GiftCodeDefinition { Code = "WELCOME1", Enabled = true, Zen = 500, MaxClaimsPerAccount = 1 });

        var lucky = new LuckyNumberPlugIn { Configuration = new LuckyNumberConfiguration { MinNumber = 1, MaxNumber = 99, EntryCostZen = 0, MaxPicksPerAccountPerDay = 2 }, StateStore = this._store };
        var stacks = new ItemStacksPlugIn
        {
            Configuration = new ItemStacksConfiguration
            {
                FileName = stateFile,
                Enabled = true,
                UnlockCoinType = CashShopCoinType.WCoinC,
                Kinds = [new ItemStackKind { Key = "jewels", NameEn = "Jewels", NameVi = "Ngoc", Free = false, Limit = 50, UnlockPrice = 10, Items = ["14:13"] }],
            },
        };
        var missions = new MissionsPlugIn { Configuration = new MissionsConfiguration { FileName = stateFile } };
        var guilds = new GuildsPlugIn { Configuration = new GuildsConfiguration { FileName = stateFile } };
        var marriage = new MarriagePlugIn { Configuration = new MarriageConfiguration { FileName = stateFile } };
        var ranks = new CustomRanksPlugIn
        {
            Configuration = new CustomRanksConfiguration
            {
                FileName = stateFile,
                Enabled = true,
                Tiers = [new CustomRankTierConfiguration { Id = "rookie", Enabled = true, TitleEn = "Rookie", TitleVi = "Tân Binh", MinLevel = 1 }],
            },
        };
        var safety = new AccountSafetyPlugIn { Configuration = new AccountSafetyConfiguration(), StateStore = this._store };

        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IFeaturePlugIn>(giftCodes);
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IPlayerStateChangedPlugIn>(lucky);
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IFeaturePlugIn>(stacks);
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IFeaturePlugIn>(missions);
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IFeaturePlugIn>(guilds);
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IFeaturePlugIn>(marriage);
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IFeaturePlugIn>(ranks);
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IFeaturePlugIn>(safety);

        await this.EnterAsync(Extended).ConfigureAwait(false);
        this.Player.Account!.LoginName = "b16user";
        this.Player.Account!.WCoinC = 100;

        // GiftCodes Action (Redeem) + Extended Redeem (duplicate refused).
        _ = this.Connection.TakePackets();
        await new HnmoGiftCodesActionHandlerPlugIn().HandlePacketAsync(this.Player, BuildGiftCodeAction(HnmoGiftCodesAction.HnmoGiftCodesActionType.Redeem, "WELCOME1")).ConfigureAwait(false);
        Assert.That(this.DecodeJson(0x1B), Does.Contain("\"result\":\"ok\""));
        Assert.That(this.Player.Money, Is.EqualTo(500));

        _ = this.Connection.TakePackets();
        await new HnmoGiftCodeRedeemExtendedHandlerPlugIn().HandlePacketAsync(this.Player, BuildGiftCodeExt("WELCOME1", "dev-1")).ConfigureAwait(false);
        Assert.That(this.DecodeJson(0x1B), Does.Contain("\"result\":\"error\""));

        // LuckyNumber Pick.
        _ = this.Connection.TakePackets();
        await new HnmoLuckyNumberCommandHandlerPlugIn().HandlePacketAsync(this.Player, BuildLucky(HnmoLuckyNumberCommand.HnmoLuckyNumberActionType.Pick, 42)).ConfigureAwait(false);
        Assert.That(this.DecodeJson(0x35), Does.Contain("\"picked\""));

        // ItemStacks Unlock (action 2).
        _ = this.Connection.TakePackets();
        await new HnmoItemStackCommandHandlerPlugIn().HandlePacketAsync(this.Player, BuildItemStack(2, 0, 0, 0, "jewels")).ConfigureAwait(false);
        Assert.That(this.DecodeJson(0x51), Does.Contain("\"success\":true"));

        // Missions unknown claim responds with failure.
        _ = this.Connection.TakePackets();
        await new HnmoMissionsActionHandlerPlugIn().HandlePacketAsync(this.Player, BuildMissions(HnmoMissionsAction.HnmoMissionsActionType.ClaimMission, "missing")).ConfigureAwait(false);
        Assert.That(this.DecodeJson(0x09), Does.Contain("\"result\":\"error\""));

        // Guilds ClaimRewards responds with state.
        _ = this.Connection.TakePackets();
        await new HnmoGuildsActionHandlerPlugIn().HandlePacketAsync(this.Player, BuildGuilds(HnmoGuildsAction.HnmoGuildsActionType.ClaimRewards, string.Empty)).ConfigureAwait(false);
        Assert.That(this.DecodeJson(0x12), Is.Not.Empty);

        // Marriage SetTitle responds with refusal when unmarried.
        _ = this.Connection.TakePackets();
        await new HnmoMarriageCommandHandlerPlugIn().HandlePacketAsync(this.Player, BuildMarriage(HnmoMarriageCommand.HnmoMarriageActionType.SetTitle, "Love")).ConfigureAwait(false);
        Assert.That(this.DecodeJson(0x37), Does.Contain("\"result\":\"error\""));

        // CustomRanks Select unlocked tier (action 1).
        _ = this.Connection.TakePackets();
        await new HnmoCustomRanksCommandHandlerPlugIn().HandlePacketAsync(this.Player, BuildCustomRanks(1, "rookie")).ConfigureAwait(false);
        Assert.That(this.DecodeJson(0x49), Does.Contain("\"selectedRankId\":\"rookie\"").And.Contain("\"resolvedRankId\":\"rookie\""));

        // AccountSafety unknown action emits refusal response instead of silent drop.
        var badSafety = new byte[HnmoAccountSafetyActionRef.Length];
        _ = new HnmoAccountSafetyActionRef(badSafety, true) { Action = (HnmoAccountSafetyAction.HnmoAccountSafetyActionType)99 };
        _ = this.Connection.TakePackets();
        await new HnmoAccountSafetyActionHandlerPlugIn().HandlePacketAsync(this.Player, badSafety).ConfigureAwait(false);
        Assert.That(this.DecodeJson(0x21), Does.Contain("\"ok\":false"));
    }

    private static byte[] BuildJewelBank(byte action, byte slot, uint amount, string key)
    {
        var buf = new byte[HnmoJewelBankCommandRef.GetRequiredSize(key)];
        _ = new HnmoJewelBankCommandRef(buf, true) { Action = action, Slot = slot, Amount = amount, Key = key };
        return buf;
    }

    private static byte[] BuildMarket(HnmoMarketCommand.HnmoMarketActionType action, byte slot, byte currency, uint price, string listingId)
    {
        var buf = new byte[HnmoMarketCommandRef.Length];
        _ = new HnmoMarketCommandRef(buf, true) { Action = action, Slot = slot, Currency = currency, Price = price, ListingId = listingId };
        return buf;
    }

    private static byte[] BuildEscrow(byte action, string payload)
    {
        var buf = new byte[HnmoEscrowCommandRef.GetRequiredSize(payload)];
        _ = new HnmoEscrowCommandRef(buf, true) { Action = action, Payload = payload };
        return buf;
    }

    private static byte[] BuildGiftCodeAction(HnmoGiftCodesAction.HnmoGiftCodesActionType action, string arg)
    {
        var buf = new byte[HnmoGiftCodesActionRef.GetRequiredSize(arg)];
        _ = new HnmoGiftCodesActionRef(buf, true) { Action = action, Argument = arg };
        return buf;
    }

    private static byte[] BuildGiftCodeExt(string code, string deviceId)
    {
        var buf = new byte[HnmoGiftCodeRedeemExtendedRef.Length];
        _ = new HnmoGiftCodeRedeemExtendedRef(buf, true) { GiftCode = code, DeviceId = deviceId };
        return buf;
    }

    private static byte[] BuildLucky(HnmoLuckyNumberCommand.HnmoLuckyNumberActionType action, uint number)
    {
        var buf = new byte[HnmoLuckyNumberCommandRef.Length];
        _ = new HnmoLuckyNumberCommandRef(buf, true) { Action = action, Number = number };
        return buf;
    }

    private static byte[] BuildItemStack(byte action, byte storage, byte slot, byte count, string kind)
    {
        var buf = new byte[HnmoItemStackCommandRef.GetRequiredSize(kind)];
        _ = new HnmoItemStackCommandRef(buf, true) { Action = action, Storage = storage, Slot = slot, Count = count, Kind = kind };
        return buf;
    }

    private static byte[] BuildMissions(HnmoMissionsAction.HnmoMissionsActionType action, string arg)
    {
        var buf = new byte[HnmoMissionsActionRef.GetRequiredSize(arg)];
        _ = new HnmoMissionsActionRef(buf, true) { Action = action, Argument = arg };
        return buf;
    }

    private static byte[] BuildGuilds(HnmoGuildsAction.HnmoGuildsActionType action, string arg)
    {
        var buf = new byte[HnmoGuildsActionRef.GetRequiredSize(arg)];
        _ = new HnmoGuildsActionRef(buf, true) { Action = action, Argument = arg };
        return buf;
    }

    private static byte[] BuildMarriage(HnmoMarriageCommand.HnmoMarriageActionType action, string arg)
    {
        var buf = new byte[HnmoMarriageCommandRef.Length];
        _ = new HnmoMarriageCommandRef(buf, true) { Action = action, Argument = arg };
        return buf;
    }

    private static byte[] BuildCustomRanks(byte action, string rankId)
    {
        var buf = new byte[HnmoCustomRanksCommandRef.GetRequiredSize(rankId)];
        _ = new HnmoCustomRanksCommandRef(buf, true) { Action = action, RankId = rankId };
        return buf;
    }

    private string DecodeJson(byte expectedSubCode)
    {
        var packets = this.Connection.TakePackets();
        var pkt = packets.FirstOrDefault(p => p.Length >= 5 && p[0] == 0xC2 && p[3] == 0xF5 && p[4] == expectedSubCode);
        Assert.That(pkt, Is.Not.Null, $"Expected F5:{expectedSubCode:X2} response packet.");
        return Encoding.UTF8.GetString(pkt!, 5, pkt!.Length - 5).TrimEnd('\0');
    }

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
