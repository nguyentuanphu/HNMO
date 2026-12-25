// <copyright file="SharedHostBankTopUpTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System.IO;
using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.ActivityLog;
using HNMO.GameLogic.PlugIns.Escrow;
using HNMO.GameLogic.PlugIns.TopUpMilestones;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.InMemory;
using HNMO.Web.AdminPanel.API;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.AdminPanel.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

/// <summary>
/// The coins are shared, so the Shared Host keeps the top-ups of all seasons (i301): one is found and confirmed also when
/// its season is off, is never paid twice, and its season counts it for the milestones when it is on again.
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class SharedHostBankTopUpTests
{
    private const string Ticket = "0123456789abcdef0123456789abcdef";
    private readonly BankTopUpConfiguration _config = new()
    {
        AccountName = "NGUYEN VAN A",
        Accounts = [new BankTopUpAccount { Bin = "970436", Number = "0123456789" }],
        VndPerCoin = 100,
        MinimumVnd = 10_000,
        TransferPrefix = "HNMO",
    };

    private string? _previousHostMode;
    private string? _previousSplit;
    private DirectoryInfo _dir = null!;
    private string _shared = null!;
    private CashShopCoinService _coins = null!;
    private InMemoryPersistenceContextProvider _database = null!;

    /// <summary>A save folder, the shared accounts, and this program as the Shared Host.</summary>
    /// <returns>The task.</returns>
    [SetUp]
    public async Task SetUpAsync()
    {
        this._previousHostMode = Environment.GetEnvironmentVariable(HnmoHostModeParser.EnvironmentVariableName);
        this._previousSplit = Environment.GetEnvironmentVariable(HnmoSeasonInstance.SplitSeasonSixDatabaseEnvVar);
        SetProgram("shared");
        this._dir = Directory.CreateTempSubdirectory("hnmo-shared-topups-");
        this._shared = Path.Combine(this._dir.FullName, HnmoStateStore.StateFileName);
        this._database = new InMemoryPersistenceContextProvider();
        var game = new GameConfiguration();
        using (var context = this._database.CreateNewPlayerContext(game))
        {
            context.CreateNew<Account>().LoginName = "buyer";
            await context.SaveChangesAsync().ConfigureAwait(false);
        }

        var source = new Mock<IDataSource<GameConfiguration>>();
        source.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(game);
        this._coins = new CashShopCoinService(this._database, source.Object);
    }

    /// <summary>Puts the environment back.</summary>
    [TearDown]
    public void TearDown()
    {
        Environment.SetEnvironmentVariable(HnmoHostModeParser.EnvironmentVariableName, this._previousHostMode);
        Environment.SetEnvironmentVariable(HnmoSeasonInstance.SplitSeasonSixDatabaseEnvVar, this._previousSplit);
        this._dir.Delete(recursive: true);
    }

    /// <summary>Two confirmations at once, a report of the payment service and one more after a restart add the coins once.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task TopUpOfASeasonWhichIsOffIsPaidExactlyOnceAsync()
    {
        var service = this.Service();
        var (_, topUp) = await service.CreatePendingAsync("buyer", 50_000, "970436", "0123456789", this._config, Ticket, default, HnmoSeasonInstance.SeasonNine).ConfigureAwait(false);
        Assert.That(topUp!.Season, Is.EqualTo(HnmoSeasonInstance.SeasonNine));

        var results = await Task.WhenAll(
            Enumerable.Range(0, 6).Select(i => Task.Run(async () => i % 2 == 0
                ? await service.ConfirmPendingAsync(topUp.Id, this._config, "host").ConfigureAwait(false)
                : await service.CreditAsync(new BankTransfer("sepay", "77", "FT77", 50_000, topUp.Code, "0123456789", "VND"), this._config).ConfigureAwait(false)))).ConfigureAwait(false);
        var afterRestart = await this.Service().ConfirmPendingAsync(topUp.Id, this._config, "host").ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(results.Count(r => r == BankTopUpResult.Credited), Is.EqualTo(1));
            Assert.That(results.Where(r => r != BankTopUpResult.Credited), Is.All.EqualTo(BankTopUpResult.AlreadyCredited));
            Assert.That(afterRestart, Is.EqualTo(BankTopUpResult.AlreadyCredited));
        });
        Assert.That(await this.GrantedCoinsAsync().ConfigureAwait(false), Is.EqualTo(500));
    }

    /// <summary>What a season kept itself before is taken over once, and its old copy can't be paid a second time.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task OpenTopUpsOfTheSeasonsAreTakenOverOnceAsync()
    {
        SetProgram(null);
        var seasonFile = Path.Combine(this._dir.FullName, "s9", HnmoStateStore.StateFileName);
        Directory.CreateDirectory(Path.GetDirectoryName(seasonFile)!);
        var ofSeason = BankTopUpPendingStore.Open(seasonFile);
        var (old, _) = ofSeason.Create("buyer", 30_000, 300, this._config.Accounts[0], "HNMO", Ticket, DateTime.UtcNow);

        SetProgram("shared");
        Assert.That(BankTopUpPendingStore.TakeOverFromSeasons(this._shared), Is.EqualTo(1));
        var service = this.Service();
        Assert.That(service.Pending.All().Single().Season, Is.EqualTo(HnmoSeasonInstance.SeasonNine));
        Assert.That(await service.ConfirmPendingAsync(old!.Id, this._config, "host").ConfigureAwait(false), Is.EqualTo(BankTopUpResult.Credited));
        Assert.That(BankTopUpPendingStore.TakeOverFromSeasons(this._shared), Is.Zero, "the next start");
        Assert.That(service.Pending.Find(old.Id)!.Status, Is.EqualTo(BankTopUpPendingStatus.Credited));

        SetProgram(null);
        var oldCopy = new BankTopUpService(this._coins, NullLogger<BankTopUpService>.Instance, ofSeason, this._database);
        Assert.That(ofSeason.Find(old.Id)!.Status, Is.EqualTo(BankTopUpPendingStatus.Pending));
        Assert.That(await oldCopy.ConfirmPendingAsync(old.Id, this._config, "host").ConfigureAwait(false), Is.EqualTo(BankTopUpResult.AlreadyCredited));
        Assert.That(await this.GrantedCoinsAsync().ConfigureAwait(false), Is.EqualTo(300));
    }

    /// <summary>
    /// Two seasons have used the same id and code. Both top-ups stay, each is paid once by its own payment, also when the
    /// other one was paid already before the move, and whichever season comes first.
    /// </summary>
    /// <param name="paidBefore">Which one is paid before the move.</param>
    /// <returns>The task.</returns>
    [TestCase("")]
    [TestCase("s9")]
    [TestCase("arena")]
    public async Task SameIdInTwoSeasonsStaysTwoTopUpsAsync(string paidBefore)
    {
        SetProgram(null);
        var bank = this._config.Accounts[0];
        this.SeasonStore("s9").Create("buyer", 30_000, 300, bank, "HNMO", Ticket, DateTime.UtcNow);
        this.SeasonStore("arena").Create("buyer", 40_000, 400, bank, "HNMO", Ticket, DateTime.UtcNow);
        SetIdAndCode(this.SeasonFile("s9"), "same", "HNMOABCDEF");
        SetIdAndCode(this.SeasonFile("arena"), "same", "HNMOABCDEF");
        if (paidBefore.Length > 0)
        {
            var own = new BankTopUpService(this._coins, NullLogger<BankTopUpService>.Instance, this.SeasonStore(paidBefore));
            Assert.That(await own.ConfirmPendingAsync("same", this._config, "host").ConfigureAwait(false), Is.EqualTo(BankTopUpResult.Credited));
        }

        SetProgram("shared");
        Assert.That(BankTopUpPendingStore.TakeOverFromSeasons(this._shared), Is.GreaterThanOrEqualTo(2));
        Assert.That(BankTopUpPendingStore.TakeOverFromSeasons(this._shared), Is.Zero);
        var service = this.Service();
        var all = service.Pending.All();
        Assert.That(all.Select(t => (t.Season, t.AmountVnd)), Is.EquivalentTo(new[] { ("s9", 30_000L), ("arena", 40_000L) }));
        Assert.That(all.Select(t => t.Reference).Distinct().Count(), Is.EqualTo(2));
        Assert.That(all.Where(t => t.Status == BankTopUpPendingStatus.Credited).Select(t => t.Season), Is.EqualTo(paidBefore.Length > 0 ? new[] { paidBefore } : []));

        // The service reports the payment for the shared code: the host decides whose it is.
        var open = all.First(t => t.Status == BankTopUpPendingStatus.Pending);
        var transfer = new BankTransfer("sepay", "5", "FT5", open.AmountVnd, "HNMOABCDEF", "0123456789", "VND");
        Assert.That(await service.CreditAsync(transfer, this._config).ConfigureAwait(false), Is.EqualTo(BankTopUpResult.CodeUsedTwice));
        var parked = service.Pending.Parked().Single();
        Assert.That(await service.ResolveParkedAsync(parked.Id, "buyer", this._config, "host", season: open.Season).ConfigureAwait(false), Is.EqualTo(BankTopUpResult.Credited));
        Assert.That(await service.CreditAsync(transfer, this._config).ConfigureAwait(false), Is.EqualTo(BankTopUpResult.AlreadyCredited), "reported again");
        foreach (var topUp in all)
        {
            var again = await service.ConfirmPendingAsync(topUp.Id, this._config, "host").ConfigureAwait(false);
            Assert.That(again, Is.EqualTo(topUp.Season == open.Season || topUp.Season == paidBefore ? BankTopUpResult.AlreadyCredited : BankTopUpResult.Credited), topUp.Season);
        }

        Assert.That(await this.GrantedCoinsAsync().ConfigureAwait(false), Is.EqualTo(700));

        // After the way back the seasons' own old copies are gone, so none can be confirmed a second time.
        SetProgram(null);
        foreach (var season in new[] { "s9", "arena" })
        {
            Assert.That(BankTopUpPendingStore.ForgetTakenOver(season, this._shared), Is.EqualTo(1), season);
        }
    }

    /// <summary>After the way back a season drops its old copies, and keeps what it got since.</summary>
    [Test]
    public void SeasonForgetsWhatWasTakenOver()
    {
        SetProgram(null);
        var own = this.SeasonStore("s9");
        own.Create("buyer", 30_000, 300, this._config.Accounts[0], "HNMO", Ticket, DateTime.UtcNow);
        SetProgram("shared");
        BankTopUpPendingStore.TakeOverFromSeasons(this._shared);
        SetProgram(null);
        own.Create("buyer", 60_000, 600, this._config.Accounts[0], "HNMO", Ticket, DateTime.UtcNow);
        Assert.That(BankTopUpPendingStore.ForgetTakenOver("s9", this._shared), Is.EqualTo(1));
        Assert.That(own.All().Select(t => t.AmountVnd), Is.EqualTo(new[] { 60_000L }));
        Assert.That(BankTopUpPendingStore.Open(this._shared).All().Select(t => t.AmountVnd), Is.EqualTo(new[] { 30_000L }));
    }

    /// <summary>
    /// A transfer with the account's name but no code counts for Season 6.3 only while that is on; otherwise the host
    /// picks the season, and without a pick nothing is paid.
    /// </summary>
    /// <param name="seasonSix">Whether Season 6.3 is on.</param>
    /// <returns>The task.</returns>
    [TestCase(true)]
    [TestCase(false)]
    public async Task TransferWithoutACodeNeedsASeasonWhenSeasonSixIsOffAsync(bool seasonSix)
    {
        var service = this.Service(new HostSettings { SeasonSixEnabled = seasonSix, SeasonNineEnabled = true, ArenaEnabled = true, ClassicEnabled = false });
        var transfer = new BankTransfer("casso", "9", "FT9", 50_000, "HNMO buyer", "0123456789", "VND");
        var result = await service.CreditAsync(transfer, this._config).ConfigureAwait(false);
        if (!seasonSix)
        {
            Assert.That(result, Is.EqualTo(BankTopUpResult.SeasonRequired));
            var parked = service.Pending.Parked().Single();
            Assert.That(parked.SuggestedLogin, Is.EqualTo("buyer"));
            Assert.That(await service.ResolveParkedAsync(parked.Id, "buyer", this._config, "host").ConfigureAwait(false), Is.EqualTo(BankTopUpResult.SeasonRequired));
            Assert.That(await this.GrantedCoinsAsync().ConfigureAwait(false), Is.Zero);
            result = await service.ResolveParkedAsync(parked.Id, "buyer", this._config, "host", season: "arena").ConfigureAwait(false);
        }

        Assert.That(result, Is.EqualTo(BankTopUpResult.Credited));
        Assert.That(await this.GrantedCoinsAsync().ConfigureAwait(false), Is.EqualTo(500));
        Assert.That(BankTopUpOutbox.For(HnmoStateOwnership.PaidTopUpsSection, seasonSix ? "s6" : "arena", this._shared).Select(p => p.AmountVnd), Is.EqualTo(new[] { 50_000L }));
    }

    /// <summary>A transfer without a code is paid at once when only one season is on; the activity log says who chose it.</summary>
    /// <param name="seasonNine">Whether Season 9 is the only one, or Classic.</param>
    /// <param name="parked">Whether the transfer waited for the host first, because of an unknown name.</param>
    /// <returns>The task.</returns>
    [TestCase(true, false)]
    [TestCase(false, false)]
    [TestCase(true, true)]
    [TestCase(false, true)]
    public async Task TransferWithoutACodeCountsForTheOnlySeasonAsync(bool seasonNine, bool parked)
    {
        var start = DateTime.UtcNow;
        var service = this.Service(new HostSettings { SeasonSixEnabled = false, SeasonNineEnabled = seasonNine, ArenaEnabled = false, ClassicEnabled = !seasonNine });
        var transfer = new BankTransfer("casso", "9", "FT9", 50_000, parked ? "HNMO nobody" : "HNMO buyer", "0123456789", "VND");
        var result = await service.CreditAsync(transfer, this._config).ConfigureAwait(false);
        if (parked)
        {
            Assert.That(result, Is.EqualTo(BankTopUpResult.AccountNotFound));
            result = await service.ResolveParkedAsync(service.Pending.Parked().Single().Id, "buyer", this._config, "host").ConfigureAwait(false);
        }

        var season = seasonNine ? "s9" : "classic";
        Assert.That(result, Is.EqualTo(BankTopUpResult.Credited));
        Assert.That(await this.GrantedCoinsAsync().ConfigureAwait(false), Is.EqualTo(500));
        Assert.That(
            ActivityLogStore.Open().QueryRecent(start, 50).Where(e => e.Account == "buyer").Select(e => e.Details),
            Has.One.Contains($"HNMO chose {season} by itself"));
        Assert.That(await service.CreditAsync(transfer with { Message = "HNMO buyer" }, this._config).ConfigureAwait(false), Is.EqualTo(BankTopUpResult.AlreadyCredited));
        Assert.That(await this.GrantedCoinsAsync().ConfigureAwait(false), Is.EqualTo(500));
        Assert.That(BankTopUpOutbox.For(HnmoStateOwnership.PaidTopUpsSection, season, this._shared).Select(p => p.AmountVnd), Is.EqualTo(new[] { 50_000L }));
        Assert.That(BankTopUpOutbox.For(HnmoStateOwnership.PaidTopUpsSection, "s6", this._shared), Is.Empty);
    }

    /// <summary>A page which names no season: the only one which is on, else the host picks it.</summary>
    /// <param name="arena">Whether the Arena is on next to Season 9.</param>
    /// <returns>The task.</returns>
    [TestCase(false)]
    [TestCase(true)]
    public async Task TopUpWithoutASeasonAsync(bool arena)
    {
        var service = this.Service(new HostSettings { SeasonSixEnabled = false, SeasonNineEnabled = true, ArenaEnabled = arena, ClassicEnabled = false });
        var (_, topUp) = await service.CreatePendingAsync("buyer", 50_000, "970436", "0123456789", this._config, Ticket).ConfigureAwait(false);
        Assert.That(topUp!.Season, Is.EqualTo(arena ? BankTopUpOutbox.UnknownSeason : "s9"));
        var transfer = new BankTransfer("sepay", "5", "FT5", 50_000, topUp.Code, "0123456789", "VND");
        var result = await service.CreditAsync(transfer, this._config).ConfigureAwait(false);
        if (arena)
        {
            Assert.That(result, Is.EqualTo(BankTopUpResult.SeasonRequired));
            Assert.That(await service.ConfirmPendingAsync(topUp.Id, this._config, "host").ConfigureAwait(false), Is.EqualTo(BankTopUpResult.SeasonRequired));
            var parked = service.Pending.Parked().Single();
            result = await service.ResolveParkedAsync(parked.Id, "buyer", this._config, "host", season: "s9").ConfigureAwait(false);
            Assert.That(await service.ConfirmPendingAsync(topUp.Id, this._config, "host", season: "arena").ConfigureAwait(false), Is.EqualTo(BankTopUpResult.AlreadyCredited));
        }

        Assert.That(result, Is.EqualTo(BankTopUpResult.Credited));
        Assert.That(await this.GrantedCoinsAsync().ConfigureAwait(false), Is.EqualTo(500));
        Assert.That(BankTopUpOutbox.For(HnmoStateOwnership.PaidTopUpsSection, "s9", this._shared), Has.Count.EqualTo(1));
    }

    /// <summary>A season reads the list next to a Shared Host, but never writes it; its web address asks the service to come again.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task SeasonReadsTheListButNeverWritesItAsync()
    {
        var (_, topUp) = await this.Service().CreatePendingAsync("buyer", 50_000, "970436", "0123456789", this._config, Ticket).ConfigureAwait(false);
        SetProgram("realm", splitSeasonSix: true);
        var service = this.Service();
        Assert.That(service.Pending.All().Select(t => t.Id), Is.EqualTo(new[] { topUp!.Id }), "the Shared Host's file, not save/s6");
        Assert.That(
            async () => await service.CreatePendingAsync("buyer", 60_000, "970436", "0123456789", this._config, Ticket).ConfigureAwait(false),
            Throws.TypeOf<HnmoStateOwnershipException>().With.Message.Contains("Shared Host"));

        var controller = new TopUpController(this._database, service, NullLogger<TopUpController>.Instance);
        var answer = await controller.SepayAsync(default).ConfigureAwait(false);
        Assert.That((answer as ObjectResult)?.StatusCode, Is.EqualTo(503));
    }

    /// <summary>A payment counts for the milestones of its season only, and once.</summary>
    [Test]
    public void PaymentCountsOnceInItsSeason()
    {
        Pay("one", HnmoSeasonInstance.SeasonNine, 50_000);
        Pay("one", HnmoSeasonInstance.SeasonNine, 50_000);
        Pay("two", string.Empty, 20_000);

        SetProgram("realm");
        foreach (var (season, total) in new[] { (HnmoSeasonInstance.SeasonNine, 50_000L), (HnmoSeasonInstance.SeasonSix, 20_000L), (HnmoSeasonInstance.Arena, 0L), (HnmoSeasonInstance.Classic, 0L) })
        {
            var engine = new TopUpMilestoneEngine(new TopUpMilestonesConfiguration(), new TopUpMilestoneStore());
            for (var i = 0; i < 2; i++)
            {
                engine.CountPaid(BankTopUpOutbox.For(HnmoStateOwnership.PaidTopUpsSection, season, this._shared));
            }

            Assert.That(engine.SnapshotFor("buyer").TotalVnd, Is.EqualTo(total), season);
        }

        void Pay(string reference, string season, long amount) => BankTopUpOutbox.Add(
            HnmoStateOwnership.PaidTopUpsSection,
            new BankPaidEntry { Reference = reference, Season = season, Login = "buyer", AmountVnd = amount, PaidUtc = DateTime.UtcNow },
            this._shared);
    }

    /// <summary>A payment for an escrow contract goes to the season which has it, and is carried out once.</summary>
    /// <param name="season">The season.</param>
    /// <param name="cancelled">Whether the contract ends while the payment is on its way.</param>
    [TestCase("s6", false)]
    [TestCase("s9", false)]
    [TestCase("s9", true)]
    public void EscrowPaymentReachesTheSeasonOfTheContract(string season, bool cancelled)
    {
        SetProgram("realm", splitSeasonSix: season == "s6");
        var file = Path.Combine(this._dir.FullName, season, HnmoStateStore.StateFileName);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        var store = EscrowStore.Open(file);
        store.Mutate(data =>
        {
            data.Contracts.Add(new EscrowContract
            {
                ContractId = "C1",
                Status = EscrowContractStatus.ReservedForPayment,
                SellerLogin = "seller",
                AcceptedByLogin = "buyer",
                PriceAmount = 90_000,
                HostVnd = new EscrowHostVndDetails { PaymentReference = "HNMO-ABCD2345" },
            });
            return (true, true);
        });

        SetProgram("shared");
        Assert.That(EscrowHostVndEngine.ExtractHnmoReference("CT HNMO-ABCD2345 tu A"), Is.EqualTo("HNMO-ABCD2345"));
        Assert.That(EscrowHostPayments.TryHandOver("CT HNMO-ZZZZ2345 tu A", 90_000, "sepay:2", DateTime.UtcNow, this._shared), Is.False, "nobody waits for it");
        Assert.That(EscrowHostPayments.TryHandOver("CT HNMO-ABCD2345 tu A", 90_000, "sepay:3", DateTime.UtcNow, this._shared), Is.True);
        Assert.That(EscrowHostPayments.TryHandOver("CT HNMO-ABCD2345 tu A", 90_000, "sepay:3", DateTime.UtcNow, this._shared), Is.True, "reported again");

        SetProgram("realm", splitSeasonSix: season == "s6");
        if (cancelled)
        {
            store.Mutate(data =>
            {
                data.Contracts[0].Status = EscrowContractStatus.Cancelled;
                return (true, true);
            });
        }

        var paid = BankTopUpOutbox.For(HnmoStateOwnership.PaidEscrowSection, season, this._shared);
        var off = new EscrowHostVndEngine(new EscrowConfiguration(), store);
        Assert.That(EscrowHostPayments.CarryOut(off, store, paid, DateTime.UtcNow), Is.Empty, "it waits while escrow is off");
        var engine = new EscrowHostVndEngine(new EscrowConfiguration { Enabled = true, HostVndEnabled = true, HostVndComplianceAcknowledged = true }, store);
        var first = EscrowHostPayments.CarryOut(engine, store, paid, DateTime.UtcNow);
        var second = EscrowHostPayments.CarryOut(engine, store, paid, DateTime.UtcNow);
        var contract = store.Read(static data => data.Contracts[0]);
        Assert.Multiple(() =>
        {
            Assert.That(first, Has.Count.EqualTo(1));
            Assert.That(second, Is.Empty);
            Assert.That(contract.Status, Is.EqualTo(cancelled ? EscrowContractStatus.Cancelled : EscrowContractStatus.Completed));
            Assert.That(contract.LatePayments.Select(p => (p.PaymentReference, p.AmountVnd, p.TxId)), Is.EqualTo(cancelled ? new[] { ("HNMO-ABCD2345", 90_000L, "sepay:3") } : []), "owed back, once");
        });
    }

    /// <summary>
    /// Money which doesn't pay an open contract (too little, or with the code of a buyer whose time ran out) is owed back.
    /// The contract stays open and unpaid, so its buyer can still pay.
    /// </summary>
    /// <param name="code">The code of the transfer.</param>
    /// <param name="amount">The amount of the transfer.</param>
    [TestCase("HNMO-ABCD2345", 80_000)]
    [TestCase("HNMO-WXYZ2345", 80_000)]
    [TestCase("HNMO-WXYZ2345", 90_000)]
    public void EscrowPaymentWhichDoesntFitLeavesTheContractOpen(string code, long amount)
    {
        SetProgram("realm");
        var file = this.SeasonFile("s9");
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        var store = EscrowStore.Open(file);
        store.Mutate(data =>
        {
            data.Contracts.Add(new EscrowContract
            {
                ContractId = "C1",
                Status = EscrowContractStatus.ReservedForPayment,
                SellerLogin = "seller",
                AcceptedByLogin = "buyer",
                PriceAmount = 90_000,
                HostVnd = new EscrowHostVndDetails { PaymentReference = "HNMO-ABCD2345", SupersededPaymentReferences = ["HNMO-WXYZ2345"] },
            });
            return (true, true);
        });
        var payoutBefore = store.Read(static data => data.Contracts[0].HostVnd!.PayoutStatus);

        SetProgram("shared");
        Assert.That(EscrowHostPayments.TryHandOver($"CT {code} tu A", amount, "sepay:1", DateTime.UtcNow, this._shared), Is.True);

        SetProgram("realm");
        var engine = new EscrowHostVndEngine(new EscrowConfiguration { Enabled = true, HostVndEnabled = true, HostVndComplianceAcknowledged = true }, store);
        for (var i = 0; i < 2; i++)
        {
            EscrowHostPayments.CarryOut(engine, store, BankTopUpOutbox.For(HnmoStateOwnership.PaidEscrowSection, "s9", this._shared), DateTime.UtcNow);
        }

        var contract = store.Read(static data => data.Contracts[0]);
        Assert.Multiple(() =>
        {
            Assert.That(contract.LatePayments.Select(p => (p.PaymentReference, p.AmountVnd, p.TxId)), Is.EqualTo(new[] { (code, amount, "sepay:1") }));
            Assert.That(contract.Status, Is.EqualTo(EscrowContractStatus.ReservedForPayment));
            Assert.That(contract.HostVnd!.PaidAtUtc, Is.Null);
            Assert.That(contract.HostVnd.PaymentTxId, Is.Null.Or.Empty);
            Assert.That(contract.HostVnd.PayoutStatus, Is.EqualTo(payoutBefore));
        });

        // The buyer pays the full price: the sale is completed.
        SetProgram("shared");
        Assert.That(EscrowHostPayments.TryHandOver("CT HNMO-ABCD2345 tu A", 90_000, "sepay:9", DateTime.UtcNow, this._shared), Is.True);
        SetProgram("realm");
        EscrowHostPayments.CarryOut(engine, store, BankTopUpOutbox.For(HnmoStateOwnership.PaidEscrowSection, "s9", this._shared), DateTime.UtcNow);
        Assert.That(store.Read(static data => data.Contracts[0].Status), Is.EqualTo(EscrowContractStatus.Completed));
    }

    private static void SetProgram(string? hostMode, bool splitSeasonSix = false)
    {
        Environment.SetEnvironmentVariable(HnmoHostModeParser.EnvironmentVariableName, hostMode);
        Environment.SetEnvironmentVariable(HnmoSeasonInstance.SplitSeasonSixDatabaseEnvVar, splitSeasonSix ? "1" : null);
    }

    private BankTopUpService Service(HostSettings? settings = null)
        => new(this._coins, NullLogger<BankTopUpService>.Instance, BankTopUpPendingStore.Open(this._shared), this._database, hostSettings: () => settings ?? new HostSettings { SeasonSixEnabled = true });

    private BankTopUpPendingStore SeasonStore(string season)
    {
        var file = this.SeasonFile(season);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        return BankTopUpPendingStore.Open(file);
    }

    private string SeasonFile(string season) => Path.Combine(this._dir.FullName, season, HnmoStateStore.StateFileName);

    /// <summary>Gives the only top-up of a file the id and code of another season's one.</summary>
    private static void SetIdAndCode(string file, string id, string code)
        => HnmoStateStore.Open(file)!.WriteSection(
            "bankTopUps",
            BankTopUpPendingStore.Open(file).All().Select(t =>
            {
                t.Id = id;
                t.Code = code;
                return t;
            }).ToList(),
            System.Text.Json.JsonSerializerOptions.Default);

    private async Task<int> GrantedCoinsAsync()
    {
        using var context = this._database.CreateNewContext();
        return (await context.GetAsync<CashShopCoinGrant>().ConfigureAwait(false)).Sum(static g => g.Amount);
    }
}
