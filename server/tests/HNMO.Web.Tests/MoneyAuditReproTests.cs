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
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;
using HNMO.Web.AdminPanel.API;
using HNMO.Web.AdminPanel.Services;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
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

    /// <summary>A transfer for a contract on hold belongs to the contract: it's noted there and isn't kept as an unknown top-up.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ATransferForAHeldContractIsNotedAtTheContractAsync()
    {
        var file = Path.Combine(this._dir.FullName, "escrow-held.json");
        var escrowCfg = new EscrowConfiguration
        {
            Enabled = true,
            HostVndEnabled = true,
            HostVndComplianceAcknowledged = true,
            HostVndBankAccountNumber = "8888",
            FileName = file,
            HostVndFeePercent = 0,
        };
        var store = EscrowStore.Open(file);
        var host = new EscrowHostVndEngine(escrowCfg, store);
        var now = DateTime.UtcNow;
        var created = host.CreateHostVndContract("seller1", "CharS", string.Empty, [new EscrowItemSnapshot { Group = 7, Number = 22, Level = 1, NameEn = "Helm" }], 0, null, 50_000, "970407", "Tcb", "1909001122", "SELLER", 24, true, now).Contract!;
        var reserved = host.ReserveForHostPayment("buyer1", "CharB", created.ContractId, now).Contract!;
        Assert.That(new EscrowEngine(escrowCfg, store).SetFrozen(created.ContractId, freeze: true, "check"), Is.True);

        var controller = this.CreateController(active: true, this._config, escrow: (true, escrowCfg));
        var body = JsonDocument.Parse($$"""{"error":0,"data":[{"id":6,"tid":"FTH1","description":"{{reserved.HostVnd!.PaymentReference}}","amount":50000}]}""").RootElement;
        for (var i = 0; i < 2; i++)
        {
            Assert.That(await controller.CassoAsync(body).ConfigureAwait(false), Is.TypeOf<OkObjectResult>());
        }

        var contract = store.Read(d => d.Contracts.Single());
        Assert.Multiple(() =>
        {
            Assert.That(contract.Status, Is.EqualTo(EscrowContractStatus.Frozen));
            Assert.That(contract.HostVnd!.PayoutStatus, Is.EqualTo(EscrowHostVndEngine.PaidOnHoldStatus));
            Assert.That(contract.HostVnd!.PaidOnHoldVnd, Is.EqualTo(50_000));
            Assert.That(contract.LatePayments, Is.Empty);
            Assert.That(this._store.Parked(), Is.Empty);
        });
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

    /// <summary>Audit 1: RecordMilestoneAsync handles duplicate TopUpMilestonesPlugIn configs and malformed JSON without throwing post-credit.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task RecordMilestoneToleratesDuplicateConfigsAndMalformedJsonAsync()
    {
        using (var ctx = this._database.CreateNewTypedContext(typeof(PlugInConfiguration), true))
        {
            var first = ctx.CreateNew<PlugInConfiguration>();
            first.TypeId = typeof(TopUpMilestonesPlugIn).GUID;
            first.IsActive = true;
            first.CustomConfiguration = "{malformed-json";
            var second = ctx.CreateNew<PlugInConfiguration>();
            second.TypeId = typeof(TopUpMilestonesPlugIn).GUID;
            second.IsActive = true;
            second.CustomConfiguration = "{}";
            await ctx.SaveChangesAsync().ConfigureAwait(false);
        }

        var svc = new BankTopUpService(this._wallet, NullLogger<BankTopUpService>.Instance, this._store, this._database);
        var res = await svc.CreditAsync(new BankTransfer("casso", "7001", "FTMSDUP1", 50_000, "HNMO buyer", "0123456789", "VND"), this._config).ConfigureAwait(false);
        Assert.That(res, Is.EqualTo(BankTopUpResult.Credited));
        Assert.That((await this._wallet.GetSummaryAsync("buyer").ConfigureAwait(false))!.Grants, Has.Count.EqualTo(1));
    }

    /// <summary>Audit 2: A same-provider retry with a different ProviderId and missing BankReference never double-credits a pending top-up.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task SameProviderRetryWithoutBankReferenceDoesNotDoubleCreditAsync()
    {
        var (_, p1) = await this._service.CreatePendingAsync("buyer", 50_000, "970436", "0123456789", this._config, "11111111111111111111111111111111").ConfigureAwait(false);
        Assert.That(await this._service.CreditAsync(new BankTransfer("casso", "101", null, 50_000, p1!.Code, "0123456789", "VND"), this._config).ConfigureAwait(false), Is.EqualTo(BankTopUpResult.Credited));
        Assert.That(await this._service.CreditAsync(new BankTransfer("casso", "102", null, 50_000, p1.Code, "0123456789", "VND"), this._config).ConfigureAwait(false), Is.EqualTo(BankTopUpResult.AlreadyCredited));
        Assert.That(await this._service.CreditAsync(new BankTransfer("casso", "103", "FT103", 50_000, p1.Code, "0123456789", "VND"), this._config).ConfigureAwait(false), Is.EqualTo(BankTopUpResult.AlreadyCredited));
        Assert.That((await this._wallet.GetSummaryAsync("buyer").ConfigureAwait(false))!.Grants, Has.Count.EqualTo(1));

        var (_, p2) = await this._service.CreatePendingAsync("other", 50_000, "970436", "0123456789", this._config, "22222222222222222222222222222222").ConfigureAwait(false);
        Assert.That(await this._service.CreditAsync(new BankTransfer("casso", "201", "FT201", 50_000, p2!.Code, "0123456789", "VND"), this._config).ConfigureAwait(false), Is.EqualTo(BankTopUpResult.Credited));
        Assert.That(await this._service.CreditAsync(new BankTransfer("casso", "202", null, 50_000, p2.Code, "0123456789", "VND"), this._config).ConfigureAwait(false), Is.EqualTo(BankTopUpResult.AlreadyCredited));
        Assert.That((await this._wallet.GetSummaryAsync("other").ConfigureAwait(false))!.Grants, Has.Count.EqualTo(1));
    }

    /// <summary>Audit 3: DismissParked serializes on StoreGates with ResolveParkedAsync so a concurrent credit is reported as AlreadyCredited, never Rejected.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task DismissParkedWaitsForConcurrentResolveParkedAndReportsAlreadyCreditedAsync()
    {
        var enteredSave = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseSave = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var gatedDb = GatedPersistenceProxy.Wrap(this._database, enteredSave, releaseSave);
        var source = new Mock<IDataSource<GameConfiguration>>();
        source.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(new GameConfiguration());
        var gatedWallet = new CashShopCoinService(gatedDb, source.Object);
        var gatedService = new BankTopUpService(gatedWallet, NullLogger<BankTopUpService>.Instance, this._store);

        Assert.That(await gatedService.CreditAsync(new BankTransfer("casso", "301", "FTRACE1", 50_000, "HNMO missing", "0123456789", "VND"), this._config).ConfigureAwait(false), Is.EqualTo(BankTopUpResult.AccountNotFound));
        var parked = this._store.Parked().Single(p => p.TransactionReference == "topup:bank:FTRACE1");

        var resolveTask = gatedService.ResolveParkedAsync(parked.Id, "buyer", this._config, "admin").AsTask();
        await enteredSave.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);

        var dismissTask = Task.Run(() => gatedService.DismissParked(parked.Id, "admin2"));
        Assert.That(dismissTask.Wait(TimeSpan.FromMilliseconds(150)), Is.False, "DismissParked must wait for ResolveParkedAsync's StoreGates lock.");

        releaseSave.SetResult();
        var resolveResult = await resolveTask.ConfigureAwait(false);
        var dismissResult = await dismissTask.ConfigureAwait(false);

        Assert.That(resolveResult, Is.EqualTo(BankTopUpResult.Credited));
        Assert.That(dismissResult, Is.EqualTo(BankTopUpResult.AlreadyCredited));
        Assert.That(this._store.FindParked(parked.Id)!.Status, Is.EqualTo(BankTopUpParkedStatus.Resolved));
    }

    /// <summary>Audit 4: ParkTransfer deduplicates by normalized bank reference, cross-provider match, and existing non-conflict receipts while preserving ReferenceConflict parking.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ParkTransferDeduplicatesByBankRefCrossProviderAndReceiptAsync()
    {
        var now = DateTime.UtcNow;
        this._store.ParkTransfer(new BankTopUpParkedTransfer
        {
            Provider = "casso",
            ProviderId = "401",
            BankReference = null,
            TransactionReference = "topup:casso:401",
            AmountVnd = 50_000,
            Currency = "VND",
            RecipientAccount = "0123456789",
            Message = "HNMO nobody",
            Reason = nameof(BankTopUpResult.AccountNotFound),
            CreatedUtc = now,
        });
        this._store.ParkTransfer(new BankTopUpParkedTransfer
        {
            Provider = "sepay",
            ProviderId = "402",
            BankReference = "FTPARK1",
            TransactionReference = "topup:bank:FTPARK1",
            AmountVnd = 50_000,
            Currency = "VND",
            RecipientAccount = "0123456789",
            Message = "hnmo  nobody",
            Reason = nameof(BankTopUpResult.AccountNotFound),
            CreatedUtc = now.AddMinutes(1),
        });
        this._store.ParkTransfer(new BankTopUpParkedTransfer
        {
            Provider = "casso",
            ProviderId = "403",
            BankReference = "ftpark1",
            TransactionReference = "topup:casso:403",
            AmountVnd = 50_000,
            Currency = "VND",
            RecipientAccount = "0123456789",
            Message = "other text",
            Reason = nameof(BankTopUpResult.AccountNotFound),
            CreatedUtc = now.AddMinutes(2),
        });
        Assert.That(this._store.Parked(), Has.Count.EqualTo(1));

        // Credited receipt prevents parking a duplicate non-conflict transfer.
        Assert.That(await this._service.CreditAsync(new BankTransfer("casso", "501", "FTCRED1", 50_000, "HNMO buyer", "0123456789", "VND"), this._config).ConfigureAwait(false), Is.EqualTo(BankTopUpResult.Credited));
        var skipped = this._store.ParkTransfer(new BankTopUpParkedTransfer
        {
            Provider = "sepay",
            ProviderId = "502",
            BankReference = "FTCRED1",
            TransactionReference = "topup:bank:FTCRED1",
            AmountVnd = 50_000,
            Currency = "VND",
            RecipientAccount = "0123456789",
            Message = "HNMO buyer",
            Reason = nameof(BankTopUpResult.AccountNotFound),
            CreatedUtc = now.AddMinutes(3),
        });
        Assert.That(skipped.Status, Is.EqualTo(BankTopUpParkedStatus.Resolved));
        Assert.That(this._store.Parked(), Has.Count.EqualTo(1));

        // ReferenceConflict must still park once even when a matching receipt exists.
        this._store.ParkTransfer(new BankTopUpParkedTransfer
        {
            Provider = "casso",
            ProviderId = "601",
            BankReference = "FTCRED1",
            TransactionReference = "topup:bank:FTCRED1",
            AmountVnd = 50_000,
            Currency = "VND",
            RecipientAccount = "0123456789",
            Message = "HNMO other",
            Reason = nameof(BankTopUpResult.ReferenceConflict),
            CreatedUtc = now.AddMinutes(4),
        });
        this._store.ParkTransfer(new BankTopUpParkedTransfer
        {
            Provider = "sepay",
            ProviderId = "602",
            BankReference = "ftcred1",
            TransactionReference = "topup:sepay:602",
            AmountVnd = 50_000,
            Currency = "VND",
            RecipientAccount = "0123456789",
            Message = "HNMO other",
            Reason = nameof(BankTopUpResult.ReferenceConflict),
            CreatedUtc = now.AddMinutes(4),
        });
        Assert.That(this._store.Parked().Count(p => p.Reason == nameof(BankTopUpResult.ReferenceConflict)), Is.EqualTo(1));
    }

    /// <summary>Audit 6: Unverified pending refs are indexed by AddPendingTransactionReference and FindReceipt, Rejected cannot revert to Pending, and future receipts do not cross-provider match.</summary>
    [Test]
    public void PendingStoreHandlesUnverifiedRefsInvalidTransitionAndFutureReceiptBound()
    {
        var now = new DateTime(2026, 12, 20, 12, 0, 0, DateTimeKind.Utc);
        var (unverified, _) = this._store.Create("ghost", 50_000, 500, this._config.Accounts[0], "HNMO", "33333333333333333333333333333333", now, unverified: true);
        Assert.That(this._store.Finish(unverified!.Id, BankTopUpPendingStatus.Credited, "casso", 50_000, now, "topup:bank:FTUNV1"), Is.EqualTo(BankTopUpPendingStatus.Pending));
        this._store.AddPendingTransactionReference(unverified.Id, "topup:sepay:99");
        Assert.That(this._store.FindReceipt("topup:sepay:99")?.PendingId, Is.EqualTo(unverified.Id));

        var (pending, _) = this._store.Create("buyer", 50_000, 500, this._config.Accounts[0], "HNMO", "44444444444444444444444444444444", now, unverified: false);
        Assert.That(this._store.Finish(pending!.Id, BankTopUpPendingStatus.Rejected, "admin", null, now), Is.EqualTo(BankTopUpPendingStatus.Pending));
        Assert.That(this._store.Finish(pending.Id, BankTopUpPendingStatus.Pending, "admin", null, now.AddMinutes(1)), Is.EqualTo(BankTopUpPendingStatus.Rejected));
        Assert.That(this._store.Find(pending.Id)!.Status, Is.EqualTo(BankTopUpPendingStatus.Rejected));

        this._store.RecordReceipt(new BankTopUpTransferReceipt
        {
            GrantReference = "topup:bank:FTFUTURE",
            References = ["topup:bank:FTFUTURE"],
            Provider = "casso",
            HasBankReference = false,
            Login = "buyer",
            AmountVnd = 50_000,
            RecipientAccount = "0123456789",
            NormalizedMessage = "hnmo buyer future",
            CreditedUtc = now.AddMinutes(5),
        });
        Assert.That(this._store.FindRecentCrossProviderMatch("sepay", 50_000, "0123456789", "hnmo buyer future", incomingHasBankReference: true, now), Is.Null);
        Assert.That(this._store.FindRecentCrossProviderMatch("sepay", 50_000, "0123456789", "hnmo buyer future", incomingHasBankReference: true, now.AddMinutes(5)), Is.Not.Null);
    }

    /// <summary>Proxy pausing <see cref="IContext.SaveChangesAsync"/> to test <see cref="BankTopUpService.DismissParked"/> concurrency.</summary>
    public class GatedPersistenceProxy : System.Reflection.DispatchProxy
    {
        private IPersistenceContextProvider _inner = null!;
        private TaskCompletionSource _entered = null!;
        private TaskCompletionSource _release = null!;

        /// <summary>Wraps a persistence provider so player saves pause between <paramref name="entered"/> and <paramref name="release"/>.</summary>
        public static IPersistenceContextProvider Wrap(IPersistenceContextProvider inner, TaskCompletionSource entered, TaskCompletionSource release)
        {
            var proxy = Create<IPersistenceContextProvider, GatedPersistenceProxy>();
            var self = (GatedPersistenceProxy)(object)proxy;
            self._inner = inner;
            self._entered = entered;
            self._release = release;
            return proxy;
        }

        /// <inheritdoc />
        protected override object? Invoke(System.Reflection.MethodInfo? targetMethod, object?[]? args)
        {
            var result = targetMethod!.Invoke(this._inner, args);
            if (targetMethod.Name == nameof(IPersistenceContextProvider.CreateNewPlayerContext) && result is IPlayerContext playerCtx)
            {
                return GatedPlayerContextProxy.Wrap(playerCtx, this._entered, this._release);
            }

            return result;
        }
    }

    /// <summary>Proxy pausing <see cref="IContext.SaveChangesAsync"/> on a player context.</summary>
    public class GatedPlayerContextProxy : System.Reflection.DispatchProxy
    {
        private IPlayerContext _inner = null!;
        private TaskCompletionSource _entered = null!;
        private TaskCompletionSource _release = null!;

        /// <summary>Wraps an <see cref="IPlayerContext"/> with a pause gate on save.</summary>
        public static IPlayerContext Wrap(IPlayerContext inner, TaskCompletionSource entered, TaskCompletionSource release)
        {
            var proxy = Create<IPlayerContext, GatedPlayerContextProxy>();
            var self = (GatedPlayerContextProxy)(object)proxy;
            self._inner = inner;
            self._entered = entered;
            self._release = release;
            return proxy;
        }

        /// <inheritdoc />
        protected override object? Invoke(System.Reflection.MethodInfo? targetMethod, object?[]? args)
        {
            if (targetMethod?.Name == nameof(IContext.SaveChangesAsync))
            {
                return this.SaveWithGateAsync(targetMethod, args);
            }

            return targetMethod!.Invoke(this._inner, args);
        }

        private async ValueTask<bool> SaveWithGateAsync(System.Reflection.MethodInfo targetMethod, object?[]? args)
        {
            this._entered.TrySetResult();
            await this._release.Task.ConfigureAwait(false);
            return await ((ValueTask<bool>)targetMethod.Invoke(this._inner, args)!).ConfigureAwait(false);
        }
    }

    private TopUpController CreateController(bool active, BankTopUpConfiguration cfg, string? token = CassoToken, (bool Active, EscrowConfiguration Config)? escrow = null)
    {
        var protector = new WebhookSecretProtector(new EphemeralDataProtectionProvider());
        cfg.CassoSecureToken = string.IsNullOrEmpty(token)
            ? string.Empty
            : protector.Protect(token, WebhookSecretProtection.BankTopUpCassoContext);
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
        var services = new ServiceCollection()
            .AddSingleton<IWebhookSecretProtector>(protector)
            .BuildServiceProvider();
        var http = new DefaultHttpContext { RequestServices = services };
        http.Request.Headers["secure-token"] = CassoToken;
        return new TopUpController(provider.Object, this._service, NullLogger<TopUpController>.Instance)
        {
            ControllerContext = new ControllerContext { HttpContext = http },
        };
    }
}
