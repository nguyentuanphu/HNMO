// <copyright file="EscrowTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using HNMO.GameLogic;
using HNMO.GameLogic.PlayerActions.Trade;
using HNMO.GameLogic.PlugIns.Escrow;
using HNMO.GameLogic.Views;
using HNMO.PlugIns;
using Moq;
using BasicModel = HNMO.Persistence.BasicModel;

/// <summary>
/// Unit and concurrency tests for <see cref="EscrowEngine"/> and <see cref="EscrowStore"/> (ROADMAP 16.1 + 16.3).
/// </summary>
[TestFixture]
public class EscrowTests
{
    private string _tempFile = string.Empty;

    /// <summary>Creates an isolated escrow store file per test.</summary>
    [SetUp]
    public void SetUp()
    {
        this._tempFile = Path.Combine(Path.GetTempPath(), $"hnmo-escrow-test-{Guid.NewGuid():N}.json");
    }

    /// <summary>Cleans up the isolated temporary store file.</summary>
    [TearDown]
    public void TearDown()
    {
        if (File.Exists(this._tempFile))
        {
            File.Delete(this._tempFile);
        }
    }

    /// <summary>Verifies fee calculation across Seller, Buyer, and Split payers with min/max caps.</summary>
    [Test]
    public void FeeBreakdown_CoversSellerBuyerAndSplitWithMinMaxCaps()
    {
        var cfg = new EscrowConfiguration { FeePercent = 10, MinFee = 5, MaxFee = 50, FeePayer = EscrowFeePayer.Seller };
        var sellerLow = EscrowEngine.ComputeFee(cfg, 20);
        Assert.That(sellerLow.TotalFee, Is.EqualTo(5)); // MinFee applies (20 * 10% = 2 < 5)
        Assert.That(sellerLow.BuyerTotalDebit, Is.EqualTo(20));
        Assert.That(sellerLow.NetSellerProceeds, Is.EqualTo(15));

        cfg.FeePayer = EscrowFeePayer.Buyer;
        var buyerCap = EscrowEngine.ComputeFee(cfg, 1000);
        Assert.That(buyerCap.TotalFee, Is.EqualTo(50)); // MaxFee applies
        Assert.That(buyerCap.BuyerTotalDebit, Is.EqualTo(1050));
        Assert.That(buyerCap.NetSellerProceeds, Is.EqualTo(1000));

        cfg.FeePayer = EscrowFeePayer.Split;
        cfg.MaxFee = 0;
        var split = EscrowEngine.ComputeFee(cfg, 101); // 10.1 -> 10 total fee -> 5 buyer, 5 seller
        Assert.That(split.TotalFee, Is.EqualTo(10));
        Assert.That(split.BuyerFeePaid, Is.EqualTo(5));
        Assert.That(split.SellerFeePaid, Is.EqualTo(5));
        Assert.That(split.BuyerTotalDebit, Is.EqualTo(106));
        Assert.That(split.NetSellerProceeds, Is.EqualTo(96));
    }

    /// <summary>Verifies banned item, minimum account age, high-value confirmation, and self-target guards.</summary>
    [Test]
    public void Validation_RejectsBannedItems_AccountAge_HighValue_And_SelfTarget()
    {
        var cfg = new EscrowConfiguration
        {
            MinAccountAgeDays = 3,
            HighValueThresholdCoins = 500,
            BannedItems = ["13:20", "Forbidden Blade"],
        };
        var engine = new EscrowEngine(cfg, EscrowStore.Open(this._tempFile));
        var now = new DateTime(2026, 11, 18, 12, 0, 0, DateTimeKind.Utc);

        Assert.That(EscrowEngine.MeetsAccountAgeRequirement(cfg, now.AddDays(-1), now), Is.False);
        Assert.That(EscrowEngine.MeetsAccountAgeRequirement(cfg, now.AddDays(-4), now), Is.True);

        var banned = engine.CreateContract(
            "seller1",
            "CharA",
            string.Empty,
            [new EscrowItemSnapshot { Group = 13, Number = 20, Level = 0, NameEn = "Ring of Wizardry" }],
            0,
            null,
            EscrowCurrency.WCoinC,
            100,
            24,
            confirmHighValue: true,
            now);
        Assert.That(banned.Error, Is.EqualTo("BannedItem"));

        var hvRejected = engine.CreateContract(
            "seller1",
            "CharA",
            string.Empty,
            [new EscrowItemSnapshot { Group = 0, Number = 1, Level = 9, NameEn = "Short Sword" }],
            0,
            null,
            EscrowCurrency.WCoinC,
            600,
            24,
            confirmHighValue: false,
            now);
        Assert.That(hvRejected.Error, Is.EqualTo("NeedsHighValueConfirmation"));

        var selfRejected = engine.CreateContract(
            "seller1",
            "CharA",
            "CharA",
            [new EscrowItemSnapshot { Group = 0, Number = 1, Level = 9, NameEn = "Short Sword" }],
            0,
            null,
            EscrowCurrency.WCoinC,
            100,
            24,
            confirmHighValue: false,
            now);
        Assert.That(selfRejected.Error, Is.EqualTo("SelfTargetNotAllowed"));
    }

    /// <summary>Verifies 8 parallel buyers racing to accept one contract yields exactly one winner and zero duplication.</summary>
    [Test]
    public async Task Concurrency_ParallelBuyers_OnlyOneWins_NoDuplicationOrLoss()
    {
        var cfg = new EscrowConfiguration { FeePercent = 5, MinFee = 1, PostEscrowTradeCooldownHours = 24 };
        var engine = new EscrowEngine(cfg, EscrowStore.Open(this._tempFile));
        var now = new DateTime(2026, 11, 18, 12, 0, 0, DateTimeKind.Utc);

        var created = engine.CreateContract(
            "seller1",
            "SellerChar",
            string.Empty,
            [new EscrowItemSnapshot { Group = 0, Number = 22, Level = 13, NameEn = "Bone Blade", OriginSummary = "Boss drop" }],
            500_000,
            [new EscrowJewelLine { JewelKey = "JewelBless", Quantity = 10 }],
            EscrowCurrency.WCoinC,
            200,
            24,
            confirmHighValue: false,
            now);
        Assert.That(created.Error, Is.EqualTo("Ok"));
        var id = created.Contract!.ContractId;

        var tasks = Enumerable.Range(1, 8).Select(i => Task.Run(() =>
            engine.AcceptContractAtomic($"buyer{i}", $"BuyerChar{i}", id, confirmHighValue: true, now, _ => true)));
        var results = await Task.WhenAll(tasks).ConfigureAwait(false);

        Assert.That(results.Count(r => r.Error == "Ok"), Is.EqualTo(1));
        Assert.That(results.Count(r => r.Error == "AlreadyClosed"), Is.EqualTo(7));

        var winner = results.Single(r => r.Error == "Ok").Contract!;
        Assert.That(engine.GetItemTradeLockUntil(winner.AcceptedByLogin, 0, 22, 13, now.AddHours(1)), Is.Not.Null);
        Assert.That(engine.GetItemTradeLockUntil(winner.AcceptedByLogin, 0, 22, 13, now.AddHours(25)), Is.Null);

        var ledgerCount = engine.Store.Read(d => d.FeeLedger.Count);
        Assert.That(ledgerCount, Is.EqualTo(1));
    }

    /// <summary>Verifies accept vs cancel and accept vs expiry are strictly mutually exclusive.</summary>
    [Test]
    public async Task Concurrency_AcceptVsCancel_And_AcceptVsExpiry_AreMutuallyExclusive()
    {
        var cfg = new EscrowConfiguration { FeePercent = 2, MinFee = 1 };
        var engine = new EscrowEngine(cfg, EscrowStore.Open(this._tempFile));
        var now = new DateTime(2026, 11, 18, 12, 0, 0, DateTimeKind.Utc);

        var c1 = engine.CreateContract(
            "seller1",
            "SellerChar",
            string.Empty,
            [new EscrowItemSnapshot { Group = 7, Number = 1, Level = 9, NameEn = "Dragon Helm" }],
            0,
            null,
            EscrowCurrency.Zen,
            1_000,
            12,
            confirmHighValue: false,
            now).Contract!;

        var acceptTask = Task.Run(() => engine.AcceptContractAtomic("buyer1", "Buyer", c1.ContractId, true, now, _ => true));
        var cancelTask = Task.Run(() => engine.CancelContract("seller1", c1.ContractId, false, "Changed mind", now));
        var (acceptRes, cancelRes) = (await acceptTask.ConfigureAwait(false), await cancelTask.ConfigureAwait(false));
        Assert.That((acceptRes.Error == "Ok") ^ (cancelRes.Error == "Ok"), Is.True);

        var c2 = engine.CreateContract(
            "seller2",
            "SellerChar2",
            string.Empty,
            [new EscrowItemSnapshot { Group = 8, Number = 1, Level = 9, NameEn = "Dragon Armor" }],
            0,
            null,
            EscrowCurrency.Zen,
            1_000,
            1,
            confirmHighValue: false,
            now).Contract!;

        var expiredRes = engine.AcceptContractAtomic("buyer2", "Buyer2", c2.ContractId, true, now.AddHours(2), _ => true);
        Assert.That(expiredRes.Error, Is.EqualTo("Expired"));
        Assert.That(engine.PeekOwedDeliveries("seller2"), Has.Count.EqualTo(1));
    }

    /// <summary>Verifies payment failure, mid-swap exception/crash rollback, and admin freeze enforcement.</summary>
    [Test]
    public void CrashMidSwap_PaymentFailureOrException_RollsBackCleanly()
    {
        var cfg = new EscrowConfiguration { FeePercent = 5, MinFee = 1 };
        var engine = new EscrowEngine(cfg, EscrowStore.Open(this._tempFile));
        var now = new DateTime(2026, 11, 18, 12, 0, 0, DateTimeKind.Utc);

        var created = engine.CreateContract(
            "seller1",
            "SellerChar",
            string.Empty,
            [new EscrowItemSnapshot { Group = 0, Number = 5, Level = 11, NameEn = "Blade" }],
            0,
            null,
            EscrowCurrency.WCoinC,
            100,
            24,
            confirmHighValue: false,
            now).Contract!;

        var insufficient = engine.AcceptContractAtomic("buyer1", "Buyer", created.ContractId, true, now, _ => false);
        Assert.That(insufficient.Error, Is.EqualTo("PaymentFailed"));

        Assert.Throws<InvalidOperationException>(() =>
            engine.AcceptContractAtomic("buyer1", "Buyer", created.ContractId, true, now, _ => throw new InvalidOperationException("Simulated crash mid-swap")));

        var stored = engine.Store.Read(d => d.Contracts.Single(c => c.ContractId == created.ContractId));
        Assert.That(stored.Status, Is.EqualTo(EscrowContractStatus.Open));
        Assert.That(engine.PeekOwedDeliveries("buyer1"), Is.Empty);
        Assert.That(engine.PeekOwedDeliveries("seller1"), Is.Empty);
        Assert.That(engine.Store.Read(d => d.FeeLedger), Is.Empty);

        // Freeze prevents acceptance until unfrozen.
        Assert.That(engine.SetFrozen(created.ContractId, true, "Audit"), Is.True);
        Assert.That(engine.AcceptContractAtomic("buyer1", "Buyer", created.ContractId, true, now, _ => true).Error, Is.EqualTo("Frozen"));
        Assert.That(engine.SetFrozen(created.ContractId, false, "Cleared"), Is.True);
        Assert.That(engine.AcceptContractAtomic("buyer1", "Buyer", created.ContractId, true, now, _ => true).Error, Is.EqualTo("Ok"));
    }

    /// <summary>
    /// ESC-01: verifies Escrow refuses mutating commands and ClaimOwed while a player has a trade/chaos backup inventory
    /// or is not cleanly in EnteredWorld + Alive + outside NPC dialog/duel, preventing P2P Trade Zen/item duplication.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task TradeOpenedAndBusyStatesBlockEscrowMutationsAndClaimAsync()
    {
        var cfg = new EscrowConfiguration
        {
            Enabled = true,
            FileName = this._tempFile,
            RequireSecondPassword = false,
            MinAccountAgeDays = 0,
        };
        var plugInCfg = new PlugInConfiguration
        {
            TypeId = typeof(EscrowContractsPlugIn).GUID,
            IsActive = true,
            CustomConfiguration = JsonSerializer.Serialize(cfg),
        };
        var context = GameContextTestHelper.CreateGameContext([plugInCfg]);
        var escrow = EscrowContractsPlugIn.Get(context)!;

        var seller = await PlayerTestHelper.CreatePlayerAsync(context).ConfigureAwait(false);
        seller.Account = new BasicModel.Account { Id = Guid.NewGuid(), LoginName = "esc_dupe_s", RegistrationDate = DateTime.UtcNow.AddYears(-1) };
        seller.SelectedCharacter!.Name = "EscDupeS";
        seller.Money = 10_000_000;

        var partner = await PlayerTestHelper.CreatePlayerAsync(context).ConfigureAwait(false);
        partner.Account = new BasicModel.Account { Id = Guid.NewGuid(), LoginName = "esc_dupe_p", RegistrationDate = DateTime.UtcNow.AddYears(-1) };
        partner.SelectedCharacter!.Name = "EscDupeP";

        // 1) Open P2P Trade between seller and partner -> snapshots BackupInventory with 10,000,000 Zen
        var session = new TradeSession(seller, partner);
        seller.TradeSession = session;
        partner.TradeSession = session;
        seller.TradingPartner = partner;
        partner.TradingPartner = seller;
        await seller.PlayerState.TryAdvanceToAsync(PlayerState.TradeRequested).ConfigureAwait(false);
        await partner.PlayerState.TryAdvanceToAsync(PlayerState.TradeRequested).ConfigureAwait(false);
        var tradeAccept = new TradeAcceptAction();
        await tradeAccept.HandleTradeAcceptAsync(partner, accept: true).ConfigureAwait(false);
        Assert.That(seller.BackupInventory, Is.Not.Null);

        // Attempt CreateContract escrowing 5,000,000 Zen while TradeOpened / BackupInventory != null, then cancel trade
        var createPayload = JsonSerializer.Serialize(new
        {
            escrowedZen = 5_000_000,
            priceCurrency = "WCoinC",
            priceAmount = 100,
            confirmHighValue = true,
        });
        await escrow.HandlePacketAsync(seller, 1, createPayload).ConfigureAwait(false);
        await new TradeCancelAction().CancelTradeAsync(seller).ConfigureAwait(false);

        Assert.That(escrow.GetEngine().Store.Read(d => d.Contracts), Is.Empty, "ESC-01: contract must NOT be created during TradeOpened / BackupInventory != null");
        Assert.That(seller.Money, Is.EqualTo(10_000_000), "Zen must remain exact without escrowed duplicate");

        // 2) CloseNpcDialog race: PlayerState returned to EnteredWorld while BackupInventory is still non-null -> PlayerStateChangedAsync / ClaimOwed must NOT deliver owed Zen!
        var legitContract = escrow.GetEngine().CreateContract("other", "Other", string.Empty, null, 2_000_000, null, EscrowCurrency.WCoinC, 10, 24, confirmHighValue: false, DateTime.UtcNow).Contract!;
        escrow.GetEngine().CancelContract("other", legitContract.ContractId, isAdmin: false, "return", DateTime.UtcNow);
        seller.Account.LoginName = "other";
        seller.BackupInventory = new BackupItemStorage(seller.Inventory!.ItemStorage);
        await escrow.PlayerStateChangedAsync(seller, PlayerState.NpcDialogOpened, PlayerState.EnteredWorld).ConfigureAwait(false);
        Assert.That(escrow.GetEngine().PeekOwedDeliveries("other"), Has.Count.EqualTo(1), "ClaimOwed via PlayerStateChangedAsync must wait until BackupInventory is cleared");

        // 3) NpcDialogOpened and Dead states must also block HandlePacketAsync action 4 (ClaimOwed)
        seller.BackupInventory = null;
        await seller.PlayerState.TryAdvanceToAsync(PlayerState.NpcDialogOpened).ConfigureAwait(false);
        await escrow.HandlePacketAsync(seller, 4, null).ConfigureAwait(false);
        Assert.That(escrow.GetEngine().PeekOwedDeliveries("other"), Has.Count.EqualTo(1), "NpcDialogOpened must block ClaimOwed");

        seller.IsAlive = false;
        await seller.PlayerState.TryAdvanceToAsync(PlayerState.EnteredWorld).ConfigureAwait(false);
        await escrow.HandlePacketAsync(seller, 4, null).ConfigureAwait(false);
        Assert.That(escrow.GetEngine().PeekOwedDeliveries("other"), Has.Count.EqualTo(1), "Dead state must block ClaimOwed");

        // Positive control: once Alive in EnteredWorld without BackupInventory, ClaimOwed succeeds cleanly.
        seller.IsAlive = true;
        await escrow.HandlePacketAsync(seller, 4, null).ConfigureAwait(false);
        Assert.That(escrow.GetEngine().PeekOwedDeliveries("other"), Is.Empty, "Clean EnteredWorld + Alive state must claim owed delivery");
    }

    /// <summary>Verifies <c>/contract</c> sets <c>openWindow: true</c> while direct state requests keep <c>openWindow: false</c>.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ContractChatCommandSetsOpenWindowFlagWhileRequestStateDoesNotAsync()
    {
        var cfg = new EscrowConfiguration
        {
            Enabled = true,
            FileName = this._tempFile,
            RequireSecondPassword = false,
            MinAccountAgeDays = 0,
        };
        var plugInCfg = new PlugInConfiguration
        {
            TypeId = typeof(EscrowContractsPlugIn).GUID,
            IsActive = true,
            CustomConfiguration = JsonSerializer.Serialize(cfg),
        };
        var context = GameContextTestHelper.CreateGameContext([plugInCfg]);
        var escrow = EscrowContractsPlugIn.Get(context)!;
        var player = await PlayerTestHelper.CreatePlayerAsync(context).ConfigureAwait(false);
        player.Account = new BasicModel.Account { Id = Guid.NewGuid(), LoginName = "cmd_buyer", RegistrationDate = DateTime.UtcNow.AddYears(-1) };
        player.SelectedCharacter!.Name = "CmdBuyer";

        var payloads = new System.Collections.Generic.List<(string Json, bool Requested)>();
        Mock.Get(player.ViewPlugIns.GetPlugIn<IHnmoEscrowViewPlugIn>()!)
            .Setup(v => v.ShowEscrowAsync(It.IsAny<string>(), It.IsAny<bool>()))
            .Callback<string, bool>((json, req) => payloads.Add((json, req)))
            .Returns(ValueTask.CompletedTask);

        await escrow.HandlePacketAsync(player, 0, null).ConfigureAwait(false);
        await new ContractChatCommandPlugIn().HandleCommandAsync(player, "/contract TargetHero").ConfigureAwait(false);

        Assert.That(payloads, Has.Count.EqualTo(2));
        using (var first = JsonDocument.Parse(payloads[0].Json))
        {
            Assert.That(first.RootElement.GetProperty("openWindow").GetBoolean(), Is.False);
        }

        using (var second = JsonDocument.Parse(payloads[1].Json))
        {
            Assert.That(second.RootElement.GetProperty("openWindow").GetBoolean(), Is.True);
            Assert.That(second.RootElement.GetProperty("prefillTarget").GetString(), Is.EqualTo("TargetHero"));
        }
    }

    /// <summary>
    /// The desktop window's tests read this answer: an own contract, another's with every kind of goods, one paid in VND, a
    /// closed one, goods waiting to be taken and a bag.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task TheDesktopGameReadsThisAnswerAsync()
    {
        var now = new DateTime(2026, 12, 25, 1, 0, 0, DateTimeKind.Utc);
        var (escrow, player, answers) = await this.CreateDesktopPlayerAsync(requirePin: true).ConfigureAwait(false);
        var engine = escrow.GetEngine();
        var sword = new EscrowItemSnapshot { Group = 0, Number = 3, NameEn = "Katana", NameVi = "Kiếm Katana", Level = 7, Durability = 20, Skill = true, Luck = true, OptionLevel = 3, ExcellentOptions = 4 };
        var other = engine.CreateContract("seller1", "Knight", string.Empty, [sword], 5000, [new EscrowJewelLine { JewelKey = "bless", Quantity = 2 }], EscrowCurrency.WCoinC, 1200, 24, confirmHighValue: true, now).Contract!;
        var own = engine.CreateContract("buyer1", "Elf", "Knight", null, 7000, null, EscrowCurrency.Zen, 1000, 24, confirmHighValue: true, now).Contract!;
        var closed = engine.CreateContract("buyer1", "Elf", string.Empty, null, 9750, null, EscrowCurrency.JewelSoul, 3, 24, confirmHighValue: true, now).Contract!;
        engine.CancelContract("buyer1", closed.ContractId, isAdmin: false, "return", now);
        engine.Store.Mutate(data =>
        {
            data.Contracts.Add(new EscrowContract
            {
                ContractId = "C-VND",
                Mode = "DirectVnd",
                SellerLogin = "seller1",
                SellerCharacter = "Knight",
                Items = [sword],
                PriceAmount = 50_000,
                CreatedAtUtc = now,
                ExpiresAtUtc = now.AddHours(24),
                ExpiresAtSydney = "2026-12-26 12:00:00",
                DirectVnd = new EscrowDirectVndDetails(),
            });
            return (true, true);
        });

        await escrow.SendStateAsync(player, requested: true, "Contract created.", "Đã tạo hợp đồng.").ConfigureAwait(false);

        var owed = engine.PeekOwedDeliveries("buyer1").Single();
        DesktopAnswerFiles.Check("escrow", answers.Single(), other.ContractId, own.ContractId, closed.ContractId, owed.DeliveryId);
    }

    /// <summary>
    /// The commands as the desktop window writes them (test_hnmo_money_windows.cpp holds the same texts): the goods leave
    /// the bag once, a repeated command makes no second contract, and taking it back returns exactly what was locked.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task TheDesktopGamesCommandsLockAndReturnTheGoodsOnceAsync()
    {
        const string Create = """{"clientRequestId":"0123456789abcdef","confirmHighValue":true,"deadlineHours":24,"escrowedZen":5000,"priceAmount":1000,"priceCurrency":"WCoinC","targetBuyer":"Knight"}""";
        var (escrow, player, answers) = await this.CreateDesktopPlayerAsync(requirePin: false).ConfigureAwait(false);
        player.GameContext.Configuration.MaximumInventoryMoney = int.MaxValue;
        player.Money = 20_000;

        await escrow.HandlePacketAsync(player, 1, Create).ConfigureAwait(false);
        await escrow.HandlePacketAsync(player, 1, Create).ConfigureAwait(false);

        var contract = escrow.GetEngine().Store.Read(d => d.Contracts.Single());
        Assert.That(contract, Has.Property(nameof(contract.TargetBuyer)).EqualTo("Knight").And.Property(nameof(contract.PriceAmount)).EqualTo(1000), string.Join(" | ", answers));
        Assert.That(player.Money, Is.EqualTo(15_000));

        var cancel = $$"""{"contractId":"{{contract.ContractId}}"}""";
        await escrow.HandlePacketAsync(player, 3, cancel).ConfigureAwait(false);
        await escrow.HandlePacketAsync(player, 3, cancel).ConfigureAwait(false);
        await escrow.HandlePacketAsync(player, 4, "{}").ConfigureAwait(false);
        await escrow.HandlePacketAsync(player, 4, "{}").ConfigureAwait(false);
        Assert.That(player.Money, Is.EqualTo(20_000), string.Join(" | ", answers));
        Assert.That(escrow.GetEngine().PeekOwedDeliveries("buyer1"), Is.Empty);
    }

    /// <summary>
    /// Verifies compact desktop JSON commands for Direct VND, Host VND, and Trade Credit (with omitted preset bankName)
    /// resolve full bank names via <see cref="VietnameseBanks"/> and execute cleanly within the 249-byte C1 payload cap.
    /// </summary>
    /// <returns>Async task.</returns>
    [Test]
    public async Task TheDesktopGamesRealVndAndTradeCreditCommandsWorkWithinPacketSizeAsync()
    {
        var (escrow, seller, answers) = await this.CreateDesktopPlayerAsync(requirePin: false).ConfigureAwait(false);
        seller.Account!.WCoinC = 100;
        escrow.Configuration!.DirectVndEnabled = true;
        escrow.Configuration.DirectVndComplianceAcknowledged = true;
        escrow.Configuration.HostVndEnabled = true;
        escrow.Configuration.HostVndComplianceAcknowledged = true;
        escrow.Configuration.HostVndBankBin = "970436";
        escrow.Configuration.HostVndBankName = "Vietcombank";
        escrow.Configuration.HostVndBankAccountNumber = "999888777";
        escrow.Configuration.HostVndBankAccountName = "CHU SERVER";
        escrow.Configuration.TradeCreditEnabled = true;
        escrow.Configuration.TradeCreditComplianceAcknowledged = true;

        // Compact DirectVnd create omits bankName when preset BIN is 970407 -> resolved to Techcombank.
        const string CreateDirect = """{"bankAccountName":"NGUYEN VAN A","bankAccountNumber":"190333444555","bankBin":"970407","clientRequestId":"0123456789abcdef","confirmHighValue":true,"deadlineHours":24,"priceAmount":500000,"slots":[12]}""";
        Assert.That(System.Text.Encoding.UTF8.GetByteCount(CreateDirect), Is.LessThanOrEqualTo(249));
        await escrow.HandlePacketAsync(seller, 5, CreateDirect).ConfigureAwait(false);

        const string CreateHost = """{"bankAccountName":"NGUYEN VAN A","bankAccountNumber":"190333444555","bankBin":"970436","clientRequestId":"fedcba9876543210","confirmHighValue":true,"deadlineHours":24,"priceAmount":300000,"slots":[30]}""";
        Assert.That(System.Text.Encoding.UTF8.GetByteCount(CreateHost), Is.LessThanOrEqualTo(249));
        await escrow.HandlePacketAsync(seller, 11, CreateHost).ConfigureAwait(false);

        var contracts = escrow.GetEngine().Store.Read(d => d.Contracts.ToList());
        var dv = contracts.Single(c => c.Mode == EscrowDirectVndEngine.ModeName);
        var hv = contracts.Single(c => c.Mode == EscrowHostVndEngine.ModeName);
        Assert.That(dv.DirectVnd!.BankName, Is.EqualTo("Techcombank"));
        Assert.That(hv.HostVnd!.SellerBankName, Is.EqualTo("Vietcombank"));

        const string RegisterBank = """{"bankAccountName":"NGUYEN VAN A","bankAccountNumber":"190333444555","bankBin":"970422"}""";
        Assert.That(System.Text.Encoding.UTF8.GetByteCount(RegisterBank), Is.LessThanOrEqualTo(249));
        await escrow.HandlePacketAsync(seller, 13, RegisterBank).ConfigureAwait(false);
        var tcAcct = escrow.GetTradeCreditEngine().GetAccount("buyer1");
        Assert.That(tcAcct.BankLocked, Is.True);
        Assert.That(tcAcct.VerifiedBankName, Is.EqualTo("MB Bank"), string.Join(" | ", answers));
    }

    private async Task<(EscrowContractsPlugIn Escrow, Player Player, System.Collections.Generic.List<string> Answers)> CreateDesktopPlayerAsync(bool requirePin)
    {
        var answers = new System.Collections.Generic.List<string>();
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        player.Account = new BasicModel.Account { Id = Guid.NewGuid(), LoginName = "buyer1", VaultPassword = "test", RegistrationDate = DateTime.UtcNow.AddYears(-1) };
        player.SelectedCharacter!.Name = "Elf";
        Mock.Get(player.ViewPlugIns.GetPlugIn<IHnmoEscrowViewPlugIn>()!)
            .Setup(v => v.ShowEscrowAsync(It.IsAny<string>(), It.IsAny<bool>()))
            .Callback<string, bool>((json, _) => answers.Add(json))
            .Returns(ValueTask.CompletedTask);
        foreach (var (slot, name, level) in new[] { ((byte)12, "Bronze Helm", (byte)3), ((byte)30, "Short Bow", (byte)0) })
        {
            var item = new BasicModel.Item { Id = Guid.NewGuid(), Level = level, Durability = 20, Definition = new BasicModel.ItemDefinition { Name = name, Width = 1, Height = 1, Durability = 20, ItemSlot = new BasicModel.ItemSlotType() } };
            Assert.That(await player.Inventory!.AddItemAsync(slot, item).ConfigureAwait(false), Is.True);
        }

        var escrow = new EscrowContractsPlugIn
        {
            Configuration = new EscrowConfiguration
            {
                Enabled = true,
                FileName = this._tempFile,
                MinAccountAgeDays = 0,
                RequireSecondPassword = requirePin,
                FeePayer = EscrowFeePayer.Split,
                AllowedCurrencies = [EscrowCurrency.Zen, EscrowCurrency.WCoinC, EscrowCurrency.JewelSoul],
            },
        };
        return (escrow, player, answers);
    }
}
