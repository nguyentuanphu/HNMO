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

    /// <summary>(1) Two different transfers without any id must not share one reference (the second one is real money).</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task TwoTransfersWithoutIdsAreTwoCreditsAsync()
    {
        var first = await this._service.CreditAsync(new BankTransfer("casso", string.Empty, null, 50_000, "HNMO buyer"), this._config).ConfigureAwait(false);
        var second = await this._service.CreditAsync(new BankTransfer("casso", string.Empty, null, 70_000, "HNMO other"), this._config).ConfigureAwait(false);
        Assert.That(first, Is.EqualTo(BankTopUpResult.Credited));
        Assert.That(second, Is.Not.EqualTo(BankTopUpResult.AlreadyCredited), "reference 'topup:casso:' is the same for every id-less transfer");
        Assert.That((await this._wallet.GetSummaryAsync("other").ConfigureAwait(false))!.Grants, Is.Not.Empty);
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

    /// <summary>(1) The webhook answers success for a receipt that was not credited (unknown account): the provider never retries, only a log line remains.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task WebhookDoesNotAcknowledgeAnUncreditedReceiptAsync()
    {
        var controller = this.CreateController(active: true, this._config);
        var body = JsonDocument.Parse("""{"error":0,"data":[{"id":9001,"tid":"FTX1","description":"HNMO nobody1","amount":50000}]}""").RootElement;
        var result = await controller.CassoAsync(body).ConfigureAwait(false);
        Assert.That((await this._wallet.GetSummaryAsync("nobody1").ConfigureAwait(false)), Is.Null);
        var json = JsonSerializer.Serialize((result as ObjectResult)?.Value);
        Assert.That(json, Does.Not.Contain("true"), "success:true was returned although 50,000 VND credited nobody");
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
