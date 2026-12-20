// <copyright file="MoneyAuditReproTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System.IO;
using System.Text.Json;
using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.Escrow;
using HNMO.GameLogic.PlugIns.TopUpMilestones;
using HNMO.Persistence;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;
using HNMO.Web.AdminPanel.API;
using HNMO.Web.AdminPanel.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

/// <summary>
/// Audit reproductions for the real-money paths (bank top-up webhooks). Fake data only, in memory.
/// Each test states the CORRECT behaviour; a failing test confirms a defect of release 1.0.2.
/// </summary>
[TestFixture]
[NonParallelizable]
[Category("MoneyAudit")]
public sealed class MoneyAuditReproTests
{
    private const string CassoToken = "fake-casso-token-for-tests";
    private DirectoryInfo _dir = null!;
    private BankTopUpPendingStore _store = null!;
    private InMemoryPersistenceContextProvider _database = null!;
    private CashShopCoinService _wallet = null!;
    private BankTopUpService _service = null!;
    private BankTopUpConfiguration _config = null!;

    /// <summary>A fresh state file and database with the accounts "buyer" and "other".</summary>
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
            Accounts = [new BankTopUpAccount { Bin = "970436", Number = "0123456789" }],
            VndPerCoin = 100,
            MinimumVnd = 10_000,
            TransferPrefix = "HNMO",
            CassoSecureToken = CassoToken,
        };
    }

    /// <summary>Removes the state file.</summary>
    [TearDown]
    public void TearDown() => this._dir.Delete(recursive: true);

    /// <summary>(1) Transfers without any id are parked for manual review instead of inventing a random GUID reference.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task TwoTransfersWithoutIdsAreParkedForReviewAsync()
    {
        var first = await this._service.CreditAsync(new BankTransfer("casso", string.Empty, null, 50_000, "HNMO buyer"), this._config).ConfigureAwait(false);
        var second = await this._service.CreditAsync(new BankTransfer("casso", string.Empty, null, 70_000, "HNMO other"), this._config).ConfigureAwait(false);
        Assert.That(first, Is.EqualTo(BankTopUpResult.MissingTransferId));
        Assert.That(second, Is.EqualTo(BankTopUpResult.MissingTransferId));
        Assert.That((await this._wallet.GetSummaryAsync("buyer").ConfigureAwait(false))!.Grants, Is.Empty);
        Assert.That((await this._wallet.GetSummaryAsync("other").ConfigureAwait(false))!.Grants, Is.Empty);
    }

    /// <summary>(1) A second, different bank transaction with the same transfer code is a second payment: it must not vanish as "already credited".</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task SecondDistinctTransferWithTheSameCodeIsNotSilentlyDroppedAsync()
    {
        var (_, topUp) = await this._service.CreatePendingAsync("buyer", 50_000, "970436", "0123456789", this._config, "0123456789abcdef0123456789abcdef").ConfigureAwait(false);
        var a = await this._service.CreditAsync(new BankTransfer("casso", "1", "FT1", 50_000, topUp!.Code), this._config).ConfigureAwait(false);
        var b = await this._service.CreditAsync(new BankTransfer("casso", "2", "FT2", 50_000, topUp.Code), this._config).ConfigureAwait(false);
        Assert.That(a, Is.EqualTo(BankTopUpResult.Credited));
        var grants = (await this._wallet.GetSummaryAsync("buyer").ConfigureAwait(false))!.Grants.Count;
        Assert.That(b == BankTopUpResult.AlreadyCredited && grants == 1, Is.False, "FT2 is a different bank transaction (50,000 VND): it was swallowed as AlreadyCredited and left no durable record");
    }

    /// <summary>(1) Crash between grant and milestone: a retry of the same transfer must repair the milestone (it only records on first creation).</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task RetryAfterGrantWithoutMilestoneRepairsTheMilestoneAsync()
    {
        var login = "ms" + Guid.NewGuid().ToString("N")[..6];
        using (var context = this._database.CreateNewPlayerContext(new GameConfiguration()))
        {
            context.CreateNew<Account>().LoginName = login;
            await context.SaveChangesAsync().ConfigureAwait(false);
        }

        var transfer = new BankTransfer("casso", "77", "FTCRASH1", 50_000, $"HNMO {login}");

        // The state after a crash right after the DB grant and before the milestone was written.
        var (status, _) = await this._wallet.GrantAsync(login, this._config.CoinType, 500, "pre-crash", BankTopUpService.ReferenceOf(transfer), "casso").ConfigureAwait(false);
        Assert.That(status, Is.EqualTo(CashShopCoinGrantStatus.Created));

        var retry = await this._service.CreditAsync(transfer, this._config).ConfigureAwait(false);
        Assert.That(retry, Is.EqualTo(BankTopUpResult.AlreadyCredited));

        var milestones = TopUpMilestoneStore.Open(TopUpMilestonesConfiguration.DefaultFileName);
        var engine = new TopUpMilestoneEngine(new TopUpMilestonesConfiguration(), milestones, enabled: true);
        var recorded = engine.RecordTopUp(login, 50_000, BankTopUpService.ReferenceOf(transfer), "probe", DateTime.UtcNow);
        Assert.That(recorded.Recorded, Is.False, "the retry should already have recorded the milestone (RecordTopUp is idempotent by reference), but it was never called on AlreadyGranted");
    }

    /// <summary>(1) A transfer carries no receiving account and no currency: the host cannot check where the money went.</summary>
    [Test]
    public void TransferCarriesTheReceivingAccount()
    {
        var names = typeof(BankTransfer).GetProperties().Select(p => p.Name).ToList();
        Assert.That(names.Any(n => n.Contains("Account", StringComparison.OrdinalIgnoreCase) || n.Contains("Recipient", StringComparison.OrdinalIgnoreCase)), Is.True, "BankTransfer has: " + string.Join(",", names));
    }

    /// <summary>(1) An uncredited receipt (unknown account) is durably parked in <see cref="BankTopUpPendingStore"/> before returning final provider ack.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task WebhookDoesNotAcknowledgeAnUncreditedReceiptAsync()
    {
        var controller = this.CreateController(active: true, this._config);
        var body = JsonDocument.Parse("""{"error":0,"data":[{"id":9001,"tid":"FTX1","description":"HNMO nobody1","amount":50000}]}""").RootElement;
        var result = await controller.CassoAsync(body).ConfigureAwait(false) as OkObjectResult;
        Assert.That((await this._wallet.GetSummaryAsync("nobody1").ConfigureAwait(false)), Is.Null);
        Assert.That(result?.StatusCode, Is.EqualTo(200));
        var parked = this._store.Parked().Single(p => p.TransactionReference == "topup:bank:FTX1");
        Assert.That(parked.Reason, Is.EqualTo(nameof(BankTopUpResult.AccountNotFound)));
        Assert.That(parked.AmountVnd, Is.EqualTo(50_000));
        Assert.That(parked.Status, Is.EqualTo(BankTopUpParkedStatus.NeedsReview));
    }

    /// <summary>(4) Plug-in off (IsActive=false): the webhook is inert (401), even with a correct token in the stored settings.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task DisabledPlugInIsInertAsync()
    {
        var controller = this.CreateController(active: false, this._config);
        var body = JsonDocument.Parse("""{"data":[{"id":1,"tid":"FT1","description":"HNMO buyer","amount":50000}]}""").RootElement;
        var result = await controller.CassoAsync(body).ConfigureAwait(false);
        Assert.That(result, Is.TypeOf<UnauthorizedObjectResult>());
        Assert.That((await this._wallet.GetSummaryAsync("buyer").ConfigureAwait(false))!.Grants, Is.Empty);
    }

    /// <summary>(4) Plug-in on but without secrets: still 401 for every request (no unauthenticated path).</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task EnabledWithoutSecretsRejectsEverythingAsync()
    {
        var cfg = new BankTopUpConfiguration { Accounts = this._config.Accounts };
        var controller = this.CreateController(active: true, cfg, token: string.Empty);
        var body = JsonDocument.Parse("""{"data":[{"id":1,"tid":"FT1","description":"HNMO buyer","amount":50000}]}""").RootElement;
        Assert.That(await controller.CassoAsync(body).ConfigureAwait(false), Is.TypeOf<UnauthorizedObjectResult>());
        var sepay = this.CreateController(active: true, cfg, token: string.Empty);
        Assert.That(await sepay.SepayAsync(JsonDocument.Parse("""{"id":1,"transferType":"in","transferAmount":50000,"content":"HNMO buyer"}""").RootElement).ConfigureAwait(false), Is.TypeOf<UnauthorizedObjectResult>());
        Assert.That((await this._wallet.GetSummaryAsync("buyer").ConfigureAwait(false))!.Grants, Is.Empty);
    }

    /// <summary>(2/4) Escrow plug-in deactivated (IsActive=false) but its stored settings say Enabled: a webhook receipt must not move escrow contracts.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task DeactivatedEscrowPlugInDoesNotConsumeReceiptsAsync()
    {
        var file = Path.Combine(this._dir.FullName, "escrow.json");
        var escrowCfg = new EscrowConfiguration
        {
            Enabled = true,
            HostVndEnabled = true,
            HostVndComplianceAcknowledged = true,
            HostVndBankAccountNumber = "8888",
            FileName = file,
            HostVndFeePercent = 0,
        };
        var host = new EscrowHostVndEngine(escrowCfg, EscrowStore.Open(file));
        var now = DateTime.UtcNow;
        var created = host.CreateHostVndContract("seller1", "CharS", string.Empty, [new EscrowItemSnapshot { Group = 7, Number = 22, Level = 1, NameEn = "Helm" }], 0, null, 50_000, "970407", "Tcb", "1909001122", "SELLER", 24, true, now).Contract!;
        var reserved = host.ReserveForHostPayment("buyer1", "CharB", created.ContractId, now).Contract!;

        var controller = this.CreateController(active: true, this._config, escrow: (false, escrowCfg));
        var body = JsonDocument.Parse($$"""{"data":[{"id":5,"tid":"FTE1","description":"{{reserved.HostVnd!.PaymentReference}}","amount":50000}]}""").RootElement;
        await controller.CassoAsync(body).ConfigureAwait(false);
        var status = EscrowStore.Open(file).Read(d => d.Contracts.First(c => c.ContractId == created.ContractId).Status);
        Assert.That(status, Is.Not.EqualTo(EscrowContractStatus.Completed), "escrow settled although EscrowContractsPlugIn.IsActive == false");
    }

    /// <summary>Admin confirm followed by webhook for the same pending top-up must credit once (unified reference).</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task AdminThenWebhookCreditsOnceAsync()
    {
        var (_, topUp) = await this._service.CreatePendingAsync("buyer", 50_000, "970436", "0123456789", this._config, "0123456789abcdef0123456789abcdef").ConfigureAwait(false);
        var admin = await this._service.ConfirmPendingAsync(topUp!.Id, this._config, "admin").ConfigureAwait(false);
        var hook = await this._service.CreditAsync(new BankTransfer("casso", "10", "FTADMIN1", 50_000, topUp.Code, "0123456789", "VND"), this._config).ConfigureAwait(false);
        Assert.That(admin, Is.EqualTo(BankTopUpResult.Credited));
        Assert.That(hook, Is.EqualTo(BankTopUpResult.AlreadyCredited));
        Assert.That((await this._wallet.GetSummaryAsync("buyer").ConfigureAwait(false))!.Grants, Has.Count.EqualTo(1));
    }

    /// <summary>Webhook followed by admin confirm for the same pending top-up must credit once.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task WebhookThenAdminCreditsOnceAsync()
    {
        var (_, topUp) = await this._service.CreatePendingAsync("buyer", 50_000, "970436", "0123456789", this._config, "0123456789abcdef0123456789abcdef").ConfigureAwait(false);
        var hook = await this._service.CreditAsync(new BankTransfer("sepay", "11", "FTHOOK1", 50_000, topUp!.Code, "0123456789", "VND"), this._config).ConfigureAwait(false);
        var admin = await this._service.ConfirmPendingAsync(topUp.Id, this._config, "admin").ConfigureAwait(false);
        Assert.That(hook, Is.EqualTo(BankTopUpResult.Credited));
        Assert.That(admin, Is.EqualTo(BankTopUpResult.AlreadyCredited));
        Assert.That((await this._wallet.GetSummaryAsync("buyer").ConfigureAwait(false))!.Grants, Has.Count.EqualTo(1));
    }

    /// <summary>Transfers with a wrong receiving account or non-VND currency are rejected before crediting.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task WrongRecipientOrCurrencyIsRejectedAsync()
    {
        var wrongBank = await this._service.CreditAsync(new BankTransfer("casso", "12", "FTWRONGBANK", 50_000, "HNMO buyer", "9999999999", "VND"), this._config).ConfigureAwait(false);
        var wrongCurrency = await this._service.CreditAsync(new BankTransfer("casso", "13", "FTWRONGCUR", 50_000, "HNMO buyer", "0123456789", "USD"), this._config).ConfigureAwait(false);
        Assert.That(wrongBank, Is.EqualTo(BankTopUpResult.WrongRecipientOrCurrency));
        Assert.That(wrongCurrency, Is.EqualTo(BankTopUpResult.WrongRecipientOrCurrency));
        Assert.That((await this._wallet.GetSummaryAsync("buyer").ConfigureAwait(false))!.Grants, Is.Empty);
    }

    /// <summary>If a pending grant reference already belongs to another account, the pending record must stay uncredited.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ReferenceUsedByOtherAccountDoesNotMarkPendingCreditedAsync()
    {
        var (_, topUp) = await this._service.CreatePendingAsync("buyer", 50_000, "970436", "0123456789", this._config, "0123456789abcdef0123456789abcdef").ConfigureAwait(false);
        await this._wallet.GrantAsync("other", this._config.CoinType, 100, "pre-existing", topUp!.Reference, "test").ConfigureAwait(false);
        var res = await this._service.ConfirmPendingAsync(topUp.Id, this._config, "admin").ConfigureAwait(false);
        Assert.That(res, Is.EqualTo(BankTopUpResult.ReferenceConflict));
        Assert.That(this._store.Find(topUp.Id)!.Status, Is.EqualTo(BankTopUpPendingStatus.Pending));
    }

    /// <summary>A batch with one valid and one uncreditable transfer parks the uncreditable one durably, returns 200, and retries never double-credit.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task PartialBatchRetryDoesNotDoubleCreditAsync()
    {
        var controller = this.CreateController(active: true, this._config);
        var firstBatch = JsonDocument.Parse("""{"error":0,"data":[{"id":501,"tid":"FTB1","description":"HNMO buyer","amount":50000,"accountNumber":"0123456789"},{"id":502,"tid":"FTB2","description":"HNMO missing","amount":50000,"accountNumber":"0123456789"}]}""").RootElement;
        var firstResult = await controller.CassoAsync(firstBatch).ConfigureAwait(false) as OkObjectResult;
        Assert.That(firstResult?.StatusCode, Is.EqualTo(200));
        Assert.That((await this._wallet.GetSummaryAsync("buyer").ConfigureAwait(false))!.Grants, Has.Count.EqualTo(1));
        Assert.That(this._store.Parked().Count(p => p.TransactionReference == "topup:bank:FTB2"), Is.EqualTo(1));

        var retryBatch = JsonDocument.Parse("""{"error":0,"data":[{"id":501,"tid":"FTB1","description":"HNMO buyer","amount":50000,"accountNumber":"0123456789"},{"id":502,"tid":"FTB2","description":"HNMO missing","amount":50000,"accountNumber":"0123456789"}]}""").RootElement;
        var retryResult = await controller.CassoAsync(retryBatch).ConfigureAwait(false) as OkObjectResult;
        Assert.That(retryResult?.StatusCode, Is.EqualTo(200));
        Assert.That((await this._wallet.GetSummaryAsync("buyer").ConfigureAwait(false))!.Grants, Has.Count.EqualTo(1));
        Assert.That(this._store.Parked().Count(p => p.TransactionReference == "topup:bank:FTB2"), Is.EqualTo(1));
    }

    /// <summary>M1: pending code followed by direct transfer (and reverse) with same bank ref yields exactly one grant.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task PendingVsDirectWithSameBankReferenceCreditsOnceAsync()
    {
        var (_, p1) = await this._service.CreatePendingAsync("buyer", 50_000, "970436", "0123456789", this._config, "0123456789abcdef0123456789abcdef").ConfigureAwait(false);
        Assert.That(await this._service.CreditAsync(new BankTransfer("casso", "1", "FTPEND1", 50_000, p1!.Code, "0123456789", "VND"), this._config).ConfigureAwait(false), Is.EqualTo(BankTopUpResult.Credited));
        Assert.That(await this._service.CreditAsync(new BankTransfer("sepay", "2", "FTPEND1", 50_000, "HNMO buyer", "0123456789", "VND"), this._config).ConfigureAwait(false), Is.EqualTo(BankTopUpResult.AlreadyCredited));

        var (_, p2) = await this._service.CreatePendingAsync("other", 50_000, "970436", "0123456789", this._config, "fedcba9876543210fedcba9876543210").ConfigureAwait(false);
        Assert.That(await this._service.CreditAsync(new BankTransfer("sepay", "3", "FTDIR1", 50_000, "HNMO other", "0123456789", "VND"), this._config).ConfigureAwait(false), Is.EqualTo(BankTopUpResult.Credited));
        Assert.That(await this._service.CreditAsync(new BankTransfer("casso", "4", "FTDIR1", 50_000, p2!.Code, "0123456789", "VND"), this._config).ConfigureAwait(false), Is.EqualTo(BankTopUpResult.AlreadyCredited));

        Assert.That((await this._wallet.GetSummaryAsync("buyer").ConfigureAwait(false))!.Grants, Has.Count.EqualTo(1));
        Assert.That((await this._wallet.GetSummaryAsync("other").ConfigureAwait(false))!.Grants, Has.Count.EqualTo(1));
    }

    /// <summary>M1: Casso and SePay reporting the same transfer without matching bank references yield exactly one grant.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task CassoAndSepayWithoutMatchingBankReferenceCreditOnceAsync()
    {
        var (_, p1) = await this._service.CreatePendingAsync("buyer", 50_000, "970436", "0123456789", this._config, "0123456789abcdef0123456789abcdef").ConfigureAwait(false);
        Assert.That(await this._service.CreditAsync(new BankTransfer("casso", "10", null, 50_000, p1!.Code, "0123456789", "VND"), this._config).ConfigureAwait(false), Is.EqualTo(BankTopUpResult.Credited));
        Assert.That(await this._service.CreditAsync(new BankTransfer("sepay", "20", "FTX99", 50_000, p1.Code, "0123456789", "VND"), this._config).ConfigureAwait(false), Is.EqualTo(BankTopUpResult.AlreadyCredited));
        Assert.That(await this._service.CreditAsync(new BankTransfer("sepay", "21", "FTX99", 50_000, "HNMO buyer", "0123456789", "VND"), this._config).ConfigureAwait(false), Is.EqualTo(BankTopUpResult.AlreadyCredited));
        Assert.That((await this._wallet.GetSummaryAsync("buyer").ConfigureAwait(false))!.Grants, Has.Count.EqualTo(1));

        // Direct cross-provider without matching bank reference also deduplicates.
        Assert.That(await this._service.CreditAsync(new BankTransfer("casso", "30", null, 30_000, "HNMO other", "0123456789", "VND"), this._config).ConfigureAwait(false), Is.EqualTo(BankTopUpResult.Credited));
        Assert.That(await this._service.CreditAsync(new BankTransfer("sepay", "31", "FTD99", 30_000, "HNMO other", "0123456789", "VND"), this._config).ConfigureAwait(false), Is.EqualTo(BankTopUpResult.AlreadyCredited));
        Assert.That((await this._wallet.GetSummaryAsync("other").ConfigureAwait(false))!.Grants, Has.Count.EqualTo(1));
    }

    /// <summary>M1 + M6: ReferenceUsedByOtherAccount and ReferenceConflict are never ignored; they return ReferenceConflict and park cleanly.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ReferenceConflictsAreNotIgnoredAndParkForReviewAsync()
    {
        await this._wallet.GrantAsync("other", this._config.CoinType, 100, "pre", "topup:bank:FTCONF1", "test").ConfigureAwait(false);
        var directOther = await this._service.CreditAsync(new BankTransfer("casso", "41", "FTCONF1", 50_000, "HNMO buyer", "0123456789", "VND"), this._config).ConfigureAwait(false);
        Assert.That(directOther, Is.EqualTo(BankTopUpResult.ReferenceConflict));

        await this._wallet.GrantAsync("buyer", this._config.CoinType, 100, "pre", "topup:bank:FTCONF2", "test").ConfigureAwait(false);
        var sameAcctDiffAmount = await this._service.CreditAsync(new BankTransfer("casso", "42", "FTCONF2", 50_000, "HNMO buyer", "0123456789", "VND"), this._config).ConfigureAwait(false);
        Assert.That(sameAcctDiffAmount, Is.EqualTo(BankTopUpResult.ReferenceConflict));

        Assert.That(this._store.Parked().Count(p => p.Reason == nameof(BankTopUpResult.ReferenceConflict)), Is.EqualTo(2));
    }

    /// <summary>M6: SePay returns 201 { success: true } once wrong-recipient / underpaid / unmatched transfers are durably parked, and admin can resolve or dismiss them.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task SepayParksAndAcknowledges201AndAdminCanResolveOrDismissAsync()
    {
        this._config.SepayApiKey = "sepay-secret";
        var (_, pending) = await this._service.CreatePendingAsync("buyer", 50_000, "970436", "0123456789", this._config, "0123456789abcdef0123456789abcdef").ConfigureAwait(false);
        var controller = this.CreateController(active: true, this._config);
        controller.ControllerContext.HttpContext.Request.Headers.Authorization = "Apikey sepay-secret";

        var underpaid = JsonDocument.Parse($$"""{"id":801,"transferType":"in","transferAmount":30000,"content":"{{pending!.Code}}","referenceCode":"FTUNDER1","accountNumber":"0123456789"}""").RootElement;
        var underRes = await controller.SepayAsync(underpaid).ConfigureAwait(false) as ObjectResult;
        Assert.That(underRes?.StatusCode, Is.EqualTo(201));

        var wrongAcct = JsonDocument.Parse("""{"id":802,"transferType":"in","transferAmount":40000,"content":"HNMO buyer","referenceCode":"FTWRONG1","accountNumber":"9999999999"}""").RootElement;
        var wrongRes = await controller.SepayAsync(wrongAcct).ConfigureAwait(false) as ObjectResult;
        Assert.That(wrongRes?.StatusCode, Is.EqualTo(201));

        var parkedUnder = this._store.Parked().Single(p => p.TransactionReference == "topup:bank:FTUNDER1");
        var parkedWrong = this._store.Parked().Single(p => p.TransactionReference == "topup:bank:FTWRONG1");
        Assert.That(parkedUnder.Reason, Is.EqualTo(nameof(BankTopUpResult.BelowRequested)));
        Assert.That(parkedWrong.Reason, Is.EqualTo(nameof(BankTopUpResult.WrongRecipientOrCurrency)));

        Assert.That(await this._service.ResolveParkedAsync(parkedUnder.Id, "buyer", this._config, "admin").ConfigureAwait(false), Is.EqualTo(BankTopUpResult.Credited));
        Assert.That(await this._service.ResolveParkedAsync(parkedUnder.Id, "buyer", this._config, "admin").ConfigureAwait(false), Is.EqualTo(BankTopUpResult.AlreadyCredited));
        Assert.That(this._store.Find(pending.Id)!.Status, Is.EqualTo(BankTopUpPendingStatus.Credited));
        Assert.That(this._service.DismissParked(parkedWrong.Id, "admin"), Is.EqualTo(BankTopUpResult.Rejected));
        Assert.That((await this._wallet.GetSummaryAsync("buyer").ConfigureAwait(false))!.Grants.Select(g => g.Amount), Is.EqualTo(new[] { 300 }));
    }

    /// <summary>M6: Less than 1 coin is refused at config validation, CreatePendingAsync, CreditAsync, and CashShopCoinService.GrantAsync.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task SubOneCoinIsRefusedEverywhereAsync()
    {
        var invalidCfg = new BankTopUpConfiguration { VndPerCoin = 20_000, MinimumVnd = 10_000, Accounts = this._config.Accounts };
        var validationResults = new List<System.ComponentModel.DataAnnotations.ValidationResult>();
        Assert.That(System.ComponentModel.DataAnnotations.Validator.TryValidateObject(invalidCfg, new System.ComponentModel.DataAnnotations.ValidationContext(invalidCfg), validationResults, true), Is.False);

        Assert.That((await this._service.CreatePendingAsync("buyer", 10_000, "970436", "0123456789", invalidCfg, "0123456789abcdef0123456789abcdef").ConfigureAwait(false)).Result, Is.EqualTo(BankTopUpCreateResult.BadAmount));
        Assert.That(await this._service.CreditAsync(new BankTransfer("casso", "901", "FTSUB1", 10_000, "HNMO buyer", "0123456789", "VND"), invalidCfg).ConfigureAwait(false), Is.EqualTo(BankTopUpResult.BelowMinimum));
        Assert.ThrowsAsync<ArgumentOutOfRangeException>(async () => await this._wallet.GrantAsync("buyer", CashShopCoinType.WCoinC, 0, "zero", "ref-zero", "test").ConfigureAwait(false));
    }

    /// <summary>M6: /topup/pending and /topup/status return identical non-enumerating payloads for existing and missing accounts.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task PublicPendingAndStatusAreNonEnumeratingAsync()
    {
        var controller = this.CreateController(active: true, this._config);
        var ticketA = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
        var ticketB = "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb";

        var existingPending = await controller.PendingAsync(JsonDocument.Parse($$"""{"account":"buyer","amount":50000,"bin":"970436","number":"0123456789","ticket":"{{ticketA}}"}""").RootElement).ConfigureAwait(false) as JsonResult;
        var missingPending = await controller.PendingAsync(JsonDocument.Parse($$"""{"account":"nobody","amount":50000,"bin":"970436","number":"0123456789","ticket":"{{ticketB}}"}""").RootElement).ConfigureAwait(false) as JsonResult;
        Assert.That(existingPending, Is.Not.Null);
        Assert.That(missingPending, Is.Not.Null);

        using var docA = JsonDocument.Parse(JsonSerializer.Serialize(existingPending!.Value));
        using var docB = JsonDocument.Parse(JsonSerializer.Serialize(missingPending!.Value));
        Assert.That(docA.RootElement.GetProperty("status").GetString(), Is.EqualTo("pending"));
        Assert.That(docB.RootElement.GetProperty("status").GetString(), Is.EqualTo("pending"));
        Assert.That(docA.RootElement.GetProperty("coins").GetInt32(), Is.EqualTo(docB.RootElement.GetProperty("coins").GetInt32()));

        var statusA = await controller.StatusAsync(ticketA).ConfigureAwait(false) as JsonResult;
        var statusB = await controller.StatusAsync(ticketB).ConfigureAwait(false) as JsonResult;
        using var statusDocA = JsonDocument.Parse(JsonSerializer.Serialize(statusA!.Value));
        using var statusDocB = JsonDocument.Parse(JsonSerializer.Serialize(statusB!.Value));
        Assert.That(statusDocA.RootElement.GetProperty("topUps").GetArrayLength(), Is.EqualTo(1));
        Assert.That(statusDocB.RootElement.GetProperty("topUps").GetArrayLength(), Is.EqualTo(1));
    }

    private TopUpController CreateController(bool active, BankTopUpConfiguration cfg, string? token = CassoToken, (bool Active, EscrowConfiguration Config)? escrow = null)
    {
        cfg.CassoSecureToken = token ?? string.Empty;
        var rows = new List<PlugInConfiguration>
        {
            new() { TypeId = typeof(BankTopUpPlugIn).GUID, IsActive = active, CustomConfiguration = JsonSerializer.Serialize(cfg) },
        };
        if (escrow is { } e)
        {
            rows.Add(new PlugInConfiguration { TypeId = typeof(EscrowContractsPlugIn).GUID, IsActive = e.Active, CustomConfiguration = JsonSerializer.Serialize(e.Config) });
        }

        var context = new Mock<IContext>();
        context.Setup(c => c.GetAsync<PlugInConfiguration>(It.IsAny<CancellationToken>())).ReturnsAsync((IEnumerable<PlugInConfiguration>)rows);
        var provider = new Mock<IPersistenceContextProvider>();
        provider.Setup(p => p.CreateNewTypedContext(It.IsAny<Type>(), It.IsAny<bool>(), It.IsAny<GameConfiguration?>())).Returns(context.Object);
        var http = new DefaultHttpContext();
        http.Request.Headers["secure-token"] = CassoToken;
        return new TopUpController(provider.Object, this._service, NullLogger<TopUpController>.Instance)
        {
            ControllerContext = new ControllerContext { HttpContext = http },
        };
    }
}
