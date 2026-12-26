// <copyright file="BankTopUpPendingTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text.Json;
using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.PlugIns;
using HNMO.Persistence;
using HNMO.Persistence.InMemory;
using HNMO.Web.AdminPanel.Auth;
using HNMO.Web.AdminPanel.Pages;
using HNMO.Web.AdminPanel.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

/// <summary>
/// Players' top-ups by bank transfer with a transfer code: any bank, the settings of the first version, waiting
/// top-ups, and coins added once whoever confirms (the host's Received button, Casso, SePay).
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class BankTopUpPendingTests
{
    private const string Ticket = "0123456789abcdef0123456789abcdef";
    private DirectoryInfo _dir = null!;
    private BankTopUpPendingStore _store = null!;
    private InMemoryPersistenceContextProvider _database = null!;
    private CashShopCoinService _wallet = null!;
    private BankTopUpService _service = null!;
    private BankTopUpConfiguration _config = null!;

    /// <summary>A fresh state file, database with the accounts "buyer" and "other", and one Vietcombank account.</summary>
    /// <returns>The task.</returns>
    [SetUp]
    public async Task SetUpAsync()
    {
        this._dir = Directory.CreateTempSubdirectory();
        this._store = BankTopUpPendingStore.Open(Path.Combine(this._dir.FullName, HnmoStateStore.StateFileName));
        this._database = new InMemoryPersistenceContextProvider();
        var game = new GameConfiguration();
        using (var context = this._database.CreateNewPlayerContext(game))
        {
            foreach (var login in new[] { "buyer", "other" })
            {
                context.CreateNew<Account>().LoginName = login;
            }

            await context.SaveChangesAsync().ConfigureAwait(false);
        }

        var source = new Mock<IDataSource<GameConfiguration>>();
        source.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(game);
        this._wallet = new CashShopCoinService(this._database, source.Object);
        this._service = new BankTopUpService(this._wallet, NullLogger<BankTopUpService>.Instance, this._store);
        this._config = new BankTopUpConfiguration
        {
            AccountName = "NGUYEN VAN A",
            Accounts = [new BankTopUpAccount { Bin = "970436", Number = "0123456789" }, new BankTopUpAccount { Bin = "970422", Number = "999", Active = false }],
            VndPerCoin = 100,
            MinimumVnd = 10_000,
            TransferPrefix = "HNMO",
        };
    }

    /// <summary>Removes the state file.</summary>
    [TearDown]
    public void TearDown() => this._dir.Delete(recursive: true);

    /// <summary>Settings saved before the account list still offer their Techcombank and Vietcombank accounts.</summary>
    [Test]
    public void SettingsOfTheFirstVersionStillWork()
    {
        var old = JsonSerializer.Deserialize<BankTopUpConfiguration>("""{"AccountName":"NGUYEN VAN A","TechcombankAccount":" 1903 ","VietcombankAccount":"0071","VndPerCoin":50}""")!;
        Assert.That(old.UsableAccounts().Select(a => (a.Bin, a.Number)), Is.EqualTo(new[] { ("970407", "1903"), ("970436", "0071") }));
        old.MigrateLegacyAccounts();
        Assert.That(old.Accounts, Has.Count.EqualTo(2));
        Assert.That(old.TechcombankAccount + old.VietcombankAccount, Is.Empty);
        var again = JsonSerializer.Deserialize<BankTopUpConfiguration>(JsonSerializer.Serialize(old))!;
        Assert.That(again.UsableAccounts().Select(a => a.Number), Is.EqualTo(new[] { "1903", "0071" }));
        Assert.That(this._config.UsableAccounts().Select(a => a.Bin), Is.EqualTo(new[] { "970436" }), "a hidden account isn't offered");
        Assert.That(VietnameseBanks.All.Select(b => b.Bin).Distinct().Count(), Is.EqualTo(VietnameseBanks.All.Count));
    }

    /// <summary>The same choice gives the same code; 3 waiting per account; a code expires after 24 hours.</summary>
    [Test]
    public void WaitingTopUpsAreLimitedAndExpire()
    {
        var account = this._config.Accounts[0];
        var now = new DateTime(2026, 11, 28, 1, 0, 0, DateTimeKind.Utc);
        var (first, _) = this._store.Create("buyer", 50_000, 500, account, "HNMO", Ticket, now);
        var (same, _) = this._store.Create("BUYER", 50_000, 500, account, "HNMO", "ffffffffffffffffffffffffffffffff", now.AddMinutes(1));
        Assert.That(same!.Code, Is.EqualTo(first!.Code));
        Assert.That(first.Code, Does.Match("^HNMO[A-HJ-NP-Z2-9]{6}$"));
        Assert.That(this._store.Create("buyer", 60_000, 600, account, "HNMO", Ticket, now).TopUp, Is.Not.Null);
        Assert.That(this._store.Create("buyer", 70_000, 700, account, "HNMO", Ticket, now).TopUp, Is.Not.Null);
        Assert.That(this._store.Create("buyer", 80_000, 800, account, "HNMO", Ticket, now).Refusal, Is.EqualTo(BankTopUpPendingStore.CreateRefusal.TooManyForAccount));
        Assert.That(this._store.Create("other", 80_000, 800, account, "HNMO", Ticket, now).TopUp, Is.Not.Null);

        var later = now + BankTopUpPendingStore.Lifetime;
        Assert.That(this._store.Find(first.Id)!.IsOpen(later), Is.False);
        Assert.That(this._store.Create("buyer", 80_000, 800, account, "HNMO", Ticket, later).TopUp, Is.Not.Null, "expired ones don't count");
        Assert.That(this._store.ForTickets([Ticket]).Count, Is.EqualTo(5));
        Assert.That(this._store.ForTickets(["ffffffffffffffffffffffffffffffff"]).Single().Code, Is.EqualTo(first.Code));
        Assert.That(this._store.ForTickets(["short"]), Is.Empty);
        Assert.That(File.ReadAllText(Path.Combine(this._dir.FullName, HnmoStateStore.StateFileName)), Does.Not.Contain(Ticket), "only the ticket's hash is kept");
        Assert.That(this._store.All().Select(p => p.Code).Distinct().Count(), Is.EqualTo(this._store.All().Count));
    }

    /// <summary>The page refuses amounts outside the limits and accounts which aren't the host's, while unknown accounts stay non-enumerating.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task WrongAccountAmountOrBankAccountIsRefusedAsync()
    {
        var (nobodyRes, nobodyTopUp) = await this._service.CreatePendingAsync("nobody", 50_000, "970436", "0123456789", this._config, Ticket).ConfigureAwait(false);
        Assert.That(nobodyRes, Is.EqualTo(BankTopUpCreateResult.Created));
        Assert.That(nobodyTopUp, Is.Not.Null);
        Assert.That(await this._service.ConfirmPendingAsync(nobodyTopUp!.Id, this._config, "admin").ConfigureAwait(false), Is.EqualTo(BankTopUpResult.AccountNotFound));
        Assert.That((await this._service.CreatePendingAsync("buyer", 9_000, "970436", "0123456789", this._config, Ticket).ConfigureAwait(false)).Result, Is.EqualTo(BankTopUpCreateResult.BadAmount));
        var subOneCoinCfg = new BankTopUpConfiguration { Accounts = this._config.Accounts, VndPerCoin = 100_000, MinimumVnd = 10_000, TransferPrefix = "HNMO" };
        Assert.That((await this._service.CreatePendingAsync("buyer", 50_000, "970436", "0123456789", subOneCoinCfg, Ticket).ConfigureAwait(false)).Result, Is.EqualTo(BankTopUpCreateResult.BadAmount));
        Assert.That((await this._service.CreatePendingAsync("buyer", BankTopUpService.MaximumVnd + 1, "970436", "0123456789", this._config, Ticket).ConfigureAwait(false)).Result, Is.EqualTo(BankTopUpCreateResult.BadAmount));
        Assert.That((await this._service.CreatePendingAsync("buyer", 50_000, "970422", "999", this._config, Ticket).ConfigureAwait(false)).Result, Is.EqualTo(BankTopUpCreateResult.UnknownBankAccount));
        Assert.That((await this._service.CreatePendingAsync("buyer", 50_000, "970436", "0123456789", null, Ticket).ConfigureAwait(false)).Result, Is.EqualTo(BankTopUpCreateResult.Off));
        var (ok, topUp) = await this._service.CreatePendingAsync("BUYER", 50_000, "970436", "0123456789", this._config, Ticket).ConfigureAwait(false);
        Assert.That(ok, Is.EqualTo(BankTopUpCreateResult.Created));
        Assert.That(topUp!.Login, Is.EqualTo("buyer"));
        Assert.That(topUp.Coins, Is.EqualTo(500));
    }

    /// <summary>
    /// A transfer below the minimum waits for the host, once, with the account it belongs to; the host can give its coins.
    /// One which has its coins already isn't parked when it is reported again after the minimum was raised.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ATransferBelowTheMinimumIsParkedAsync()
    {
        var small = new BankTransfer("casso", "501", "FTSMALL1", 5_000, "HNMO buyer", "0123456789", "VND");
        Assert.That(await this._service.CreditAsync(small, this._config).ConfigureAwait(false), Is.EqualTo(BankTopUpResult.BelowMinimum));
        Assert.That(await this._service.CreditAsync(small, this._config).ConfigureAwait(false), Is.EqualTo(BankTopUpResult.BelowMinimum));
        var parked = this._store.Parked().Single();
        Assert.That((parked.AmountVnd, parked.SuggestedLogin, parked.Reason, parked.Status), Is.EqualTo((5_000L, "buyer", nameof(BankTopUpResult.BelowMinimum), BankTopUpParkedStatus.NeedsReview)));

        Assert.That(await this._service.ResolveParkedAsync(parked.Id, "buyer", this._config, "admin").ConfigureAwait(false), Is.EqualTo(BankTopUpResult.Credited));
        Assert.That(await this._service.CreditAsync(small, this._config).ConfigureAwait(false), Is.EqualTo(BankTopUpResult.AlreadyCredited));
        Assert.That((await this._wallet.GetSummaryAsync("buyer").ConfigureAwait(false))!.Grants.Select(g => g.Amount), Is.EqualTo(new[] { 50 }));

        var (_, topUp) = await this._service.CreatePendingAsync("other", 50_000, "970436", "0123456789", this._config, Ticket).ConfigureAwait(false);
        var part = new BankTransfer("casso", "502", "FTSMALL2", 5_000, topUp!.Code, "0123456789", "VND");
        Assert.That(await this._service.CreditAsync(part, this._config).ConfigureAwait(false), Is.EqualTo(BankTopUpResult.BelowMinimum));
        Assert.That(this._store.Parked().Single(p => p.ProviderId == "502").SuggestedLogin, Is.EqualTo("other"), "found by the code");
    }

    /// <summary>Two clicks on Received at once and a retry add the coins once.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ReceivedCreditsOnceUnderADoubleClickAndARetryAsync()
    {
        var (_, topUp) = await this._service.CreatePendingAsync("buyer", 50_000, "970436", "0123456789", this._config, Ticket).ConfigureAwait(false);
        var clicks = await Task.WhenAll(
            this._service.ConfirmPendingAsync(topUp!.Id, this._config, "admin").AsTask(),
            this._service.ConfirmPendingAsync(topUp.Id, this._config, "admin").AsTask()).ConfigureAwait(false);
        Assert.That(clicks, Is.EquivalentTo(new[] { BankTopUpResult.Credited, BankTopUpResult.AlreadyCredited }));
        Assert.That(await this._service.ConfirmPendingAsync(topUp.Id, this._config, "admin").ConfigureAwait(false), Is.EqualTo(BankTopUpResult.AlreadyCredited));
        var grants = (await this._wallet.GetSummaryAsync("buyer").ConfigureAwait(false))!.Grants;
        Assert.That(grants.Select(g => g.Amount), Is.EqualTo(new[] { 500 }));
        Assert.That(this._store.Find(topUp.Id)!.Status, Is.EqualTo(BankTopUpPendingStatus.Credited));
        Assert.That(this._store.Find(topUp.Id)!.DoneBy, Is.EqualTo("admin"));
        Assert.That(this._service.RejectPending(topUp.Id, "admin"), Is.EqualTo(BankTopUpResult.AlreadyCredited), "credited stays credited");
        Assert.That(await this._service.ConfirmPendingAsync("missing", this._config, "admin").ConfigureAwait(false), Is.EqualTo(BankTopUpResult.NotFound));
    }

    /// <summary>Casso, SePay and the host's button on the same transfer add the coins once; a short transfer adds none.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ServicesAndTheButtonOnOneTransferCreditOnceAsync()
    {
        var (_, topUp) = await this._service.CreatePendingAsync("buyer", 50_000, "970436", "0123456789", this._config, Ticket).ConfigureAwait(false);
        var message = $"MBVCB.3278.{topUp!.Code.ToLowerInvariant()}.CT tu 0123 NGUYEN VAN B";
        Assert.That(await this._service.CreditAsync(new BankTransfer("casso", "1", "FT1", 40_000, message), this._config).ConfigureAwait(false), Is.EqualTo(BankTopUpResult.BelowRequested));
        Assert.That((await this._wallet.GetSummaryAsync("buyer").ConfigureAwait(false))!.Grants, Is.Empty, "less than asked: the host decides");

        var results = await Task.WhenAll(
            this._service.CreditAsync(new BankTransfer("casso", "2", "FT2", 50_000, message), this._config).AsTask(),
            this._service.CreditAsync(new BankTransfer("sepay", "9", "FT2", 50_000, $"HNMO {topUp.Code[4..]}"), this._config).AsTask(),
            this._service.ConfirmPendingAsync(topUp.Id, this._config, "admin").AsTask()).ConfigureAwait(false);
        Assert.That(results.Count(r => r == BankTopUpResult.Credited), Is.EqualTo(1));
        Assert.That(results.Count(r => r == BankTopUpResult.AlreadyCredited), Is.EqualTo(2));
        Assert.That((await this._wallet.GetSummaryAsync("buyer").ConfigureAwait(false))!.Grants, Has.Count.EqualTo(1));

        // A transfer without a code still works the old way ("HNMO login").
        Assert.That(await this._service.CreditAsync(new BankTransfer("casso", "3", "FT3", 20_000, "HNMO other"), this._config).ConfigureAwait(false), Is.EqualTo(BankTopUpResult.Credited));
    }

    /// <summary>A rejected top-up whose money arrives later is still credited.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ALateTransferCreditsARejectedTopUpAsync()
    {
        var (_, topUp) = await this._service.CreatePendingAsync("buyer", 50_000, "970436", "0123456789", this._config, Ticket).ConfigureAwait(false);
        Assert.That(this._service.RejectPending(topUp!.Id, "admin"), Is.EqualTo(BankTopUpResult.Rejected));
        Assert.That(await this._service.CreditAsync(new BankTransfer("sepay", "5", "FT5", 50_000, topUp.Code), this._config).ConfigureAwait(false), Is.EqualTo(BankTopUpResult.Credited));
        Assert.That(this._store.Find(topUp.Id)!.Status, Is.EqualTo(BankTopUpPendingStatus.Credited));
    }

    /// <summary>
    /// The host changes the rate while a top-up waits: its amount still gives the coins the player was shown, by the bank
    /// and by hand. Another amount, or a second transfer with the same code, is counted with the new rate.
    /// </summary>
    /// <param name="newRate">The new VND per coin; with the highest one the amount buys less than one coin.</param>
    /// <returns>The task.</returns>
    [TestCase(50)]
    [TestCase(200)]
    [TestCase(100_000)]
    public async Task ARequestedAmountGivesTheCoinsWhichWereShownAsync(int newRate)
    {
        var (_, byBank) = await this._service.CreatePendingAsync("buyer", 50_000, "970436", "0123456789", this._config, Ticket).ConfigureAwait(false);
        var (_, byHand) = await this._service.CreatePendingAsync("other", 50_000, "970436", "0123456789", this._config, Ticket).ConfigureAwait(false);
        this._config.VndPerCoin = newRate;

        Assert.That(await this._service.CreditAsync(new BankTransfer("casso", "1", "FT1", 50_000, byBank!.Code), this._config).ConfigureAwait(false), Is.EqualTo(BankTopUpResult.Credited));
        Assert.That(await this._service.ConfirmPendingAsync(byHand!.Id, this._config, "admin").ConfigureAwait(false), Is.EqualTo(BankTopUpResult.Credited));
        Assert.That(await this.GrantsOfAsync("buyer").ConfigureAwait(false), Is.EqualTo(new[] { 500 }));
        Assert.That(await this.GrantsOfAsync("other").ConfigureAwait(false), Is.EqualTo(new[] { 500 }));

        // The same transfer from the other service adds nothing; a new one with the used code gets today's rate.
        Assert.That(await this._service.CreditAsync(new BankTransfer("sepay", "7", "FT1", 200_000, byBank.Code), this._config).ConfigureAwait(false), Is.EqualTo(BankTopUpResult.AlreadyCredited));
        Assert.That(await this._service.CreditAsync(new BankTransfer("casso", "2", "FT2", 200_000, byBank.Code), this._config).ConfigureAwait(false), Is.EqualTo(BankTopUpResult.Credited));
        Assert.That(await this.GrantsOfAsync("buyer").ConfigureAwait(false), Is.EquivalentTo(new[] { 500, 200_000 / newRate }));
    }

    /// <summary>A second transfer of the same amount with a used code doesn't keep the old rate, and neither does a larger first one.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task OtherTransfersAreCountedWithTodaysRateAsync()
    {
        var (_, topUp) = await this._service.CreatePendingAsync("buyer", 50_000, "970436", "0123456789", this._config, Ticket).ConfigureAwait(false);
        var (_, larger) = await this._service.CreatePendingAsync("other", 50_000, "970436", "0123456789", this._config, Ticket).ConfigureAwait(false);
        this._config.VndPerCoin = 200;
        Assert.That(await this._service.CreditAsync(new BankTransfer("casso", "1", "FT1", 50_000, topUp!.Code), this._config).ConfigureAwait(false), Is.EqualTo(BankTopUpResult.Credited));
        Assert.That(await this._service.CreditAsync(new BankTransfer("casso", "2", "FT2", 50_000, topUp.Code), this._config).ConfigureAwait(false), Is.EqualTo(BankTopUpResult.Credited));
        Assert.That(await this._service.CreditAsync(new BankTransfer("casso", "3", "FT3", 60_000, larger!.Code), this._config).ConfigureAwait(false), Is.EqualTo(BankTopUpResult.Credited));
        Assert.That(await this.GrantsOfAsync("buyer").ConfigureAwait(false), Is.EquivalentTo(new[] { 500, 250 }));
        Assert.That(await this.GrantsOfAsync("other").ConfigureAwait(false), Is.EqualTo(new[] { 300 }));
    }

    /// <summary>
    /// The shown number of coins counts for a day after the top-up ran out, for slow banks; a transfer which comes later is
    /// counted with today's rate. That the host refused the top-up in the meantime changes neither.
    /// </summary>
    /// <param name="hoursAgo">How long ago the top-up was asked for; it runs out after 24 hours.</param>
    /// <param name="refused">Whether the host refused it.</param>
    /// <param name="expected">The coins.</param>
    /// <returns>The task.</returns>
    [TestCase(47, false, 500)]
    [TestCase(47, true, 500)]
    [TestCase(49, false, 250)]
    [TestCase(49, true, 250)]
    [TestCase(24 * 30, false, 250)]
    public async Task AnOldRequestIsCountedWithTodaysRateAsync(int hoursAgo, bool refused, int expected)
    {
        var (topUp, _) = this._store.Create("buyer", 50_000, 500, this._config.Accounts.First(), this._config.TransferPrefix, Ticket, DateTime.UtcNow.AddHours(-hoursAgo));
        if (refused)
        {
            this._store.Finish(topUp!.Id, BankTopUpPendingStatus.Rejected, "admin", null, DateTime.UtcNow);
        }

        this._config.VndPerCoin = 200;
        Assert.That(await this._service.CreditAsync(new BankTransfer("casso", "1", "FT1", 50_000, topUp!.Code), this._config).ConfigureAwait(false), Is.EqualTo(BankTopUpResult.Credited));
        Assert.That(await this.GrantsOfAsync("buyer").ConfigureAwait(false), Is.EqualTo(new[] { expected }));
    }

    /// <summary>A requested amount which waits for the host, as the minimum was raised, gives the shown coins to its player only.</summary>
    /// <param name="login">The account the host chooses.</param>
    /// <param name="expected">The coins.</param>
    /// <returns>The task.</returns>
    [TestCase("buyer", 500)]
    [TestCase("other", 250)]
    public async Task AParkedRequestGivesTheCoinsWhichWereShownAsync(string login, int expected)
    {
        var (_, topUp) = await this._service.CreatePendingAsync("buyer", 50_000, "970436", "0123456789", this._config, Ticket).ConfigureAwait(false);
        this._config.VndPerCoin = 200;
        this._config.MinimumVnd = 100_000;
        Assert.That(await this._service.CreditAsync(new BankTransfer("casso", "1", "FT1", 50_000, topUp!.Code), this._config).ConfigureAwait(false), Is.EqualTo(BankTopUpResult.BelowMinimum));
        Assert.That(await this._service.ResolveParkedAsync(this._store.Parked().Single().Id, login, this._config, "admin").ConfigureAwait(false), Is.EqualTo(BankTopUpResult.Credited));
        Assert.That(await this.GrantsOfAsync(login).ConfigureAwait(false), Is.EqualTo(new[] { expected }));
    }

    /// <summary>The admin panel's QR preview is the same VietQR text as the web game's top-up page (CRC included).</summary>
    /// <param name="bin">The bank id.</param>
    /// <param name="account">The account number.</param>
    /// <param name="holder">The holder.</param>
    /// <param name="amount">The amount.</param>
    /// <param name="message">The message.</param>
    /// <param name="expected">The payload the web page's vietqr.ts makes.</param>
    [TestCase("970436", "0123456789", "NGUYEN VAN A", 50000, "HNMO7K3QX2", "00020101021238540010A00000072701240006970436011001234567890208QRIBFTTA53037045405500005802VN5912NGUYEN VAN A62140810HNMO7K3QX26304839A")]
    [TestCase("970407", "19033334444", "Trần Thị Bé", 200000, "HNMOABC234", "00020101021238550010A000000727012500069704070111190333344440208QRIBFTTA530370454062000005802VN5911Tran Thi Be62140810HNMOABC23463040221")]
    [TestCase("970422", "0909123456", "", 0, "", "00020101021138540010A00000072701240006970422011009091234560208QRIBFTTA53037045802VN6304BB5E")]
    [TestCase("963388", "9021000123", "LÊ ĐỨC", 1000000, "HNMOZZ9988", "00020101021238540010A00000072701240006963388011090210001230208QRIBFTTA5303704540710000005802VN5906LE DUC62140810HNMOZZ998863044170")]
    public void PreviewMatchesTheTopUpPage(string bin, string account, string holder, long amount, string message, string expected)
    {
        Assert.That(BankTopUps.VietQrPayload(bin, account, holder, amount, message), Is.EqualTo(expected));
    }

    /// <summary>PR #766 review #7: <see cref="BankTopUpService.ResolveParkedAsync"/> refuses automatic <c>VndPerCoin</c> conversion for non-VND parked transfers.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ResolveParkedAsync_RefusesNonVndCurrencyAsync()
    {
        var creditResult = await this._service.CreditAsync(
            new BankTransfer("casso", "usd-1", "FTUSD1", 100, "HNMO buyer", "0123456789", Currency: "USD"),
            this._config).ConfigureAwait(false);
        Assert.That(creditResult, Is.EqualTo(BankTopUpResult.WrongRecipientOrCurrency));

        var parked = this._store.Parked().Single();
        Assert.That(parked.Currency, Is.EqualTo("USD"));

        var resolveResult = await this._service.ResolveParkedAsync(parked.Id, "buyer", this._config, "admin").ConfigureAwait(false);
        Assert.That(resolveResult, Is.EqualTo(BankTopUpResult.WrongRecipientOrCurrency));
        Assert.That((await this._wallet.GetSummaryAsync("buyer").ConfigureAwait(false))!.Grants, Is.Empty);
        Assert.That(this._store.FindParked(parked.Id)!.Status, Is.EqualTo(BankTopUpParkedStatus.NeedsReview));
    }

    /// <summary>Every reason why a waiting top-up isn't credited has its own text; a used reference isn't a missing account.</summary>
    /// <param name="culture">The language of the page.</param>
    /// <param name="conflict">A part of the text for a used reference.</param>
    /// <param name="account">A part of the text for a missing account.</param>
    /// <param name="topUp">A part of the text for a missing top-up.</param>
    [TestCase("en", "already used for a different credit", "account no longer exists", "top-up no longer exists")]
    [TestCase("vi", "đã dùng cho một lần cộng coin khác", "tài khoản không còn", "lệnh nạp này không còn")]
    public void ConfirmSaysWhyNothingWasCredited(string culture, string conflict, string account, string topUp)
    {
        var previous = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(culture);
            BankTopUpResult[] results = [BankTopUpResult.ReferenceConflict, BankTopUpResult.AccountNotFound, BankTopUpResult.NotFound, BankTopUpResult.BelowMinimum];
            var texts = results.Select(BankTopUps.ConfirmFailureText).ToList();
            Assert.That(texts, Is.Unique);
            Assert.That(texts[0], Does.Contain(conflict));
            Assert.That(texts[1], Does.Contain(account));
            Assert.That(texts[2], Does.Contain(topUp));
        }
        finally
        {
            CultureInfo.CurrentUICulture = previous;
        }
    }

    /// <summary>The page needs the cash shop policy; saving the settings checks the Administrator policy again.</summary>
    [Test]
    public void ThePageNeedsTheCashShopPolicy()
    {
        Assert.That(typeof(BankTopUps).GetCustomAttributes<AuthorizeAttribute>().Select(a => a.Policy), Does.Contain(AdminPolicies.CashShop));
    }

    private async Task<IEnumerable<int>> GrantsOfAsync(string login)
        => (await this._wallet.GetSummaryAsync(login).ConfigureAwait(false))!.Grants.Select(g => g.Amount);
}
