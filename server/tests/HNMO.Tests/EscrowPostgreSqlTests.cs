// <copyright file="EscrowPostgreSqlTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.IO;
using System.Threading;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns.Escrow;
using HNMO.GameLogic.Views;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.EntityFramework;
using HNMO.Persistence.EntityFramework.Json;
using HNMO.PlugIns;

/// <summary>
/// The Zen of an owed escrow delivery against a real PostgreSQL database: it is given once, with one receipt, also when
/// the escrow store still has the delivery after the claim (a stop came before it left the store) and the character is
/// loaded again with a fresh context, and when two loads of the same character claim at the same time.
/// Set <c>HNMO_TEST_POSTGRES</c> to the connection string of a disposable PostgreSQL server, with a user which may create
/// databases, to run it. It creates a database with a unique name and drops it afterwards; it never touches another
/// database of that server.
/// </summary>
[TestFixture]
[NonParallelizable]
internal class EscrowPostgreSqlTests
{
    private const long DeliveryZen = 1000;

    /// <summary>The most connections the test database's pool opens (PostgreSQL allows 100 by default).</summary>
    private const int DatabasePoolSize = 50;

    private readonly string _databaseName = "hnmo_escrow_" + Guid.NewGuid().ToString("N");
    private readonly string _stateFile = Path.Combine(Path.GetTempPath(), $"hnmo-escrow-pg-{Guid.NewGuid():N}.json");
    private IDisposable? _connectionSettings;
    private PersistenceContextProvider _contextProvider = null!;
    private GameConfiguration _configuration = null!;

    /// <summary>Creates the database with all migrations and the data of version 0.75 with its test accounts.</summary>
    /// <returns>A task.</returns>
    [OneTimeSetUp]
    public async Task CreateDatabaseAsync()
    {
        var connectionString = Environment.GetEnvironmentVariable("HNMO_TEST_POSTGRES");
        if (string.IsNullOrEmpty(connectionString))
        {
            Assert.Ignore("Set HNMO_TEST_POSTGRES to run the PostgreSQL tests of escrow.");
        }

        var server = new NpgsqlConnectionStringBuilder(connectionString);

        // The pool of the test database stays below PostgreSQL's default max_connections (100): Npgsql's default pool
        // size is also 100, so 100 concurrent claims could open 100 connections, and with any other connection (another
        // pool's idle one) the server refused the next with "53300: sorry, too many clients already". A server's pools
        // queue for a free connection instead; the claims still run concurrently, each in its own context.
        var databaseConnection = $"Server={server.Host};Port={server.Port};User Id={server.Username};Password={server.Password};Database={this._databaseName};Command Timeout=120;Maximum Pool Size={DatabasePoolSize};";
        this._connectionSettings = ConnectionConfigurator.UseTemporarily(new OneDatabaseSettingProvider(databaseConnection));

        if (!JsonConverterRegistry.Converters.OfType<LocalizedStringJsonConverter>().Any())
        {
            JsonConverterRegistry.RegisterConverter(new LocalizedStringJsonConverter());
        }

        if (!JsonConverterRegistry.Converters.OfType<BinaryAsHexJsonConverter>().Any())
        {
            JsonConverterRegistry.RegisterConverter(new BinaryAsHexJsonConverter());
        }

        // Only this database, with its unique name, is created; the maintenance database is only used to create it.
        // Not pooled: the connection is closed afterwards and doesn't take one of the server's connections during the test.
        var maintenance = new NpgsqlConnectionStringBuilder(connectionString) { Database = "postgres", Pooling = false };
        await using (var connection = new NpgsqlConnection(maintenance.ConnectionString))
        {
            await connection.OpenAsync().ConfigureAwait(false);
            await using var create = connection.CreateCommand();
            create.CommandText = $"CREATE DATABASE \"{this._databaseName}\"";
            await create.ExecuteNonQueryAsync().ConfigureAwait(false);
        }

        this._contextProvider = new PersistenceContextProvider(new NullLoggerFactory(), null);
        await this._contextProvider.ApplyAllPendingUpdatesAsync().ConfigureAwait(false);
        await new Persistence.Initialization.Version075.DataInitialization(this._contextProvider, new NullLoggerFactory()).CreateInitialDataAsync(1, true).ConfigureAwait(false);

        using var context = this._contextProvider.CreateNewContext();
        this._configuration = (await context.GetAsync<GameConfiguration>().ConfigureAwait(false)).Single();
    }

    /// <summary>Drops the database and brings back the previous connection settings.</summary>
    /// <returns>A task.</returns>
    [OneTimeTearDown]
    public async Task DropDatabaseAsync()
    {
        if (File.Exists(this._stateFile))
        {
            File.Delete(this._stateFile);
        }

        if (this._connectionSettings is null)
        {
            return;
        }

        try
        {
            NpgsqlConnection.ClearAllPools();
            await using var context = new EntityDataContext();
            await context.Database.EnsureDeletedAsync().ConfigureAwait(false);
        }
        finally
        {
            this._connectionSettings.Dispose();
        }
    }

    /// <summary>
    /// The delivery is claimed, then it is back in the escrow store (its removal was lost) and the character is loaded
    /// again with a fresh context: the second claim finds the receipt and gives nothing; the database holds the Zen once.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task AnOwedDeliveryIsGivenOnceAcrossAReloadAsync()
    {
        const string login = "test4";
        var plugIn = this.CreatePlugIn();
        var player = await this.LoadAsync(login).ConfigureAwait(false);
        var moneyBefore = await this.ReadMoneyAsync(login).ConfigureAwait(false);
        var delivery = PutDelivery(plugIn, login, "C-PGRELOAD", null);

        await plugIn.HandlePacketAsync(player, 4, "{}").ConfigureAwait(false);
        Assert.That(await this.ReadMoneyAsync(login).ConfigureAwait(false), Is.EqualTo(moneyBefore + DeliveryZen), "given and saved");

        PutDelivery(plugIn, login, "C-PGRELOAD", delivery);
        var reloaded = await this.LoadAsync(login).ConfigureAwait(false);
        await plugIn.HandlePacketAsync(reloaded, 4, "{}").ConfigureAwait(false);
        Assert.That(await reloaded.SaveProgressAsync().ConfigureAwait(false), Is.True);

        Assert.That(reloaded.Money, Is.EqualTo(moneyBefore + DeliveryZen), "the reload gives no Zen again");
        Assert.That(await this.ReadMoneyAsync(login).ConfigureAwait(false), Is.EqualTo(moneyBefore + DeliveryZen), "the database holds it once");
        Assert.That(plugIn.GetEngine().PeekOwedDeliveries(login), Is.Empty, "the delivery left the escrow store");
        Assert.That(await this.ReceiptsAsync(login).ConfigureAwait(false), Is.EqualTo(1), "one receipt");
    }

    /// <summary>
    /// Two loads of the character (two contexts) claim the same delivery at the same time: the database holds it once, and
    /// the load whose receipt wasn't written takes it back out of its bag.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task TwoLoadsClaimingAtTheSameTimeGetTheDeliveryOnceAsync()
    {
        const string login = "test5";
        var plugIn = this.CreatePlugIn();
        var first = await this.LoadAsync(login).ConfigureAwait(false);
        var second = await this.LoadAsync(login).ConfigureAwait(false);
        var moneyBefore = await this.ReadMoneyAsync(login).ConfigureAwait(false);
        var delivery = PutDelivery(plugIn, login, "C-PGRACE", null);

        // Each load claims while the escrow store still has the delivery (the other claim's removal isn't there yet).
        var firstClaim = plugIn.HandlePacketAsync(first, 4, "{}").AsTask();
        PutDelivery(plugIn, login, "C-PGRACE", delivery);
        var secondClaim = plugIn.HandlePacketAsync(second, 4, "{}").AsTask();
        await Task.WhenAll(firstClaim, secondClaim).ConfigureAwait(false);

        Assert.That(first.Money + second.Money, Is.EqualTo((2 * moneyBefore) + DeliveryZen), "only one load holds the Zen; the other took it back");
        Assert.That(await this.ReadMoneyAsync(login).ConfigureAwait(false), Is.EqualTo(moneyBefore + DeliveryZen), "given exactly once");
        Assert.That(await this.ReceiptsAsync(login).ConfigureAwait(false), Is.EqualTo(1), "one receipt");
        Assert.That(plugIn.GetEngine().PeekOwedDeliveries(login), Is.Empty, "the delivery left the escrow store");
    }

    /// <summary>100 concurrent loads claiming the same owed delivery against PostgreSQL grant Zen and record a receipt once.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task HundredConcurrentClaimsDeliverExactlyOnceAsync()
    {
        const string login = "test2";
        var moneyBefore = await this.ReadMoneyAsync(login).ConfigureAwait(false);
        var plugIn = this.CreatePlugIn();
        PutDelivery(plugIn, login, "c-pg-100x", null);

        var players = new Player[100];
        for (var i = 0; i < players.Length; i++)
        {
            players[i] = await this.LoadAsync(login).ConfigureAwait(false);
        }

        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var claims = players.Select(async p =>
        {
            await gate.Task.ConfigureAwait(false);
            await plugIn.HandlePacketAsync(p, 4, "{}").ConfigureAwait(false);
            return p.Money;
        }).ToArray();

        gate.SetResult();
        var monies = await Task.WhenAll(claims).ConfigureAwait(false);

        Assert.That(monies.Sum(m => m - moneyBefore), Is.EqualTo(DeliveryZen), "only one of 100 concurrent claims keeps the Zen");
        Assert.That(await this.ReadMoneyAsync(login).ConfigureAwait(false), Is.EqualTo(moneyBefore + DeliveryZen), "given exactly once in DB");
        Assert.That(await this.ReceiptsAsync(login).ConfigureAwait(false), Is.EqualTo(1), "one receipt in DB");
        Assert.That(plugIn.GetEngine().PeekOwedDeliveries(login), Is.Empty, "the delivery left the escrow store");
    }

    /// <summary>
    /// Retrying a Jewel Bank accept with the same clientRequestId after a rolled-back attempt must not accept the
    /// contract unpaid on the AlreadyCommitted debit receipt (i014).
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task RetryAcceptWithSameRequestIdAfterRollbackIsRefusedAsync()
    {
        const string buyerLogin = "test3";
        const string sellerLogin = "test4";
        var buyer = await this.LoadAsync(buyerLogin).ConfigureAwait(false);
        var buyerAccountId = buyer.Account!.GetId();

        var seedOp = new AssetOperationRequest(
            Guid.NewGuid(),
            buyerAccountId,
            "jewel-deposit",
            "seed-bless-100",
            "test",
            null,
            [new JewelBankDelta("bless", 100, int.MaxValue)]);
        Assert.That(await buyer.PersistenceContext.SaveChangesWithAssetOperationAsync(seedOp).ConfigureAwait(false), Is.EqualTo(AssetCommitStatus.Committed));

        var plugIn = new EscrowContractsPlugIn
        {
            Configuration = new EscrowConfiguration
            {
                Enabled = true,
                FileName = this._stateFile,
                MinAccountAgeDays = 0,
                RequireSecondPassword = false,
                HighValueThresholdJewels = 10,
            },
        };

        var engine = plugIn.GetEngine();
        var (createErr, created) = engine.CreateContract(
            sellerLogin,
            "Seller4",
            buyerLogin,
            [new EscrowItemSnapshot { Group = 0, Number = 1, Level = 9, NameEn = "Kris" }],
            0,
            null,
            EscrowCurrency.JewelBless,
            20,
            24,
            true,
            DateTime.UtcNow);
        Assert.That(createErr, Is.EqualTo("Ok"));
        var contractId = created!.ContractId;

        using (var firstDoc = System.Text.Json.JsonDocument.Parse(
            System.Text.Json.JsonSerializer.Serialize(new { contractId, pin = string.Empty, confirmHighValue = false, clientRequestId = "req-retry-1" })))
        {
            await plugIn.AcceptContractFromPlayerAsync(buyer, firstDoc.RootElement).ConfigureAwait(false);
        }

        Assert.That(engine.Store.Read(d => d.Contracts.Single(c => c.ContractId == contractId).Status), Is.EqualTo(EscrowContractStatus.Open));
        Assert.That(await this.ReadJewelBalanceAsync(buyerAccountId, "bless").ConfigureAwait(false), Is.EqualTo(100), "rolled-back accept restores balance");

        using (var replayDoc = System.Text.Json.JsonDocument.Parse(
            System.Text.Json.JsonSerializer.Serialize(new { contractId, pin = string.Empty, confirmHighValue = true, clientRequestId = "req-retry-1" })))
        {
            await plugIn.AcceptContractFromPlayerAsync(buyer, replayDoc.RootElement).ConfigureAwait(false);
        }

        Assert.That(engine.Store.Read(d => d.Contracts.Single(c => c.ContractId == contractId).Status), Is.EqualTo(EscrowContractStatus.Open), "retrying rolled-back clientRequestId must not accept unpaid");
        Assert.That(await this.ReadJewelBalanceAsync(buyerAccountId, "bless").ConfigureAwait(false), Is.EqualTo(100));

        using (var freshDoc = System.Text.Json.JsonDocument.Parse(
            System.Text.Json.JsonSerializer.Serialize(new { contractId, pin = string.Empty, confirmHighValue = true, clientRequestId = "req-retry-2" })))
        {
            await plugIn.AcceptContractFromPlayerAsync(buyer, freshDoc.RootElement).ConfigureAwait(false);
        }

        Assert.That(engine.Store.Read(d => d.Contracts.Single(c => c.ContractId == contractId).Status), Is.EqualTo(EscrowContractStatus.Completed), "fresh request id pays and completes");
        Assert.That(await this.ReadJewelBalanceAsync(buyerAccountId, "bless").ConfigureAwait(false), Is.EqualTo(80));
    }

    /// <summary>
    /// A contract with <c>BuyerTotalDebit</c> above <see cref="int.MaxValue"/> must be refused without truncating the
    /// Jewel Bank debit to <see cref="int.MaxValue"/> (i014).
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task BuyerTotalDebitAboveIntMaxValueIsRefusedWithoutTruncationAsync()
    {
        const string buyerLogin = "test5";
        const string sellerLogin = "test6";
        var buyer = await this.LoadAsync(buyerLogin).ConfigureAwait(false);
        var buyerAccountId = buyer.Account!.GetId();

        var seedOp = new AssetOperationRequest(
            Guid.NewGuid(),
            buyerAccountId,
            "jewel-deposit",
            "seed-bless-500-max",
            "test",
            null,
            [new JewelBankDelta("bless", 500, int.MaxValue)]);
        Assert.That(await buyer.PersistenceContext.SaveChangesWithAssetOperationAsync(seedOp).ConfigureAwait(false), Is.EqualTo(AssetCommitStatus.Committed));

        var plugIn = this.CreatePlugIn();
        var engine = plugIn.GetEngine();
        var (createErr, created) = engine.CreateContract(
            sellerLogin,
            "Seller6",
            buyerLogin,
            [new EscrowItemSnapshot { Group = 0, Number = 1, Level = 9, NameEn = "Kris" }],
            0,
            null,
            EscrowCurrency.JewelBless,
            3_000_000_000L,
            24,
            true,
            DateTime.UtcNow);
        Assert.That(createErr, Is.EqualTo("Ok"));
        var contractId = created!.ContractId;

        using var doc = System.Text.Json.JsonDocument.Parse(
            System.Text.Json.JsonSerializer.Serialize(new { contractId, pin = string.Empty, confirmHighValue = true, clientRequestId = "req-over-max" }));
        await plugIn.AcceptContractFromPlayerAsync(buyer, doc.RootElement).ConfigureAwait(false);

        Assert.That(engine.Store.Read(d => d.Contracts.Single(c => c.ContractId == contractId).Status), Is.EqualTo(EscrowContractStatus.Open));
        Assert.That(await this.ReadJewelBalanceAsync(buyerAccountId, "bless").ConfigureAwait(false), Is.EqualTo(500));
    }

    /// <summary>
    /// Conservation of Jewels across escrow accept, owed delivery claim, and cancellation against PostgreSQL (i014).
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task TotalJewelsUnchangedAcrossAcceptAndClaimAsync()
    {
        const string buyerLogin = "test7";
        const string sellerLogin = "test8";
        var buyer = await this.LoadAsync(buyerLogin).ConfigureAwait(false);
        var seller = await this.LoadAsync(sellerLogin).ConfigureAwait(false);
        var buyerAccountId = buyer.Account!.GetId();
        var sellerAccountId = seller.Account!.GetId();

        var seedBuyer = new AssetOperationRequest(Guid.NewGuid(), buyerAccountId, "jewel-deposit", "seed-b-50", "test", null, [new JewelBankDelta("bless", 50, int.MaxValue)]);
        var seedSeller = new AssetOperationRequest(Guid.NewGuid(), sellerAccountId, "jewel-deposit", "seed-s-10", "test", null, [new JewelBankDelta("bless", 10, int.MaxValue)]);
        Assert.That(await buyer.PersistenceContext.SaveChangesWithAssetOperationAsync(seedBuyer).ConfigureAwait(false), Is.EqualTo(AssetCommitStatus.Committed));
        Assert.That(await seller.PersistenceContext.SaveChangesWithAssetOperationAsync(seedSeller).ConfigureAwait(false), Is.EqualTo(AssetCommitStatus.Committed));

        var initialTotal = await this.ReadJewelBalanceAsync(buyerAccountId, "bless").ConfigureAwait(false)
            + await this.ReadJewelBalanceAsync(sellerAccountId, "bless").ConfigureAwait(false);

        var plugIn = this.CreatePlugIn();
        var engine = plugIn.GetEngine();
        var (createErr, created) = engine.CreateContract(
            sellerLogin,
            "Seller8",
            buyerLogin,
            [new EscrowItemSnapshot { Group = 0, Number = 1, Level = 9, NameEn = "Kris" }],
            0,
            null,
            EscrowCurrency.JewelBless,
            20,
            24,
            true,
            DateTime.UtcNow);
        Assert.That(createErr, Is.EqualTo("Ok"));
        var contractId = created!.ContractId;

        using var acceptDoc = System.Text.Json.JsonDocument.Parse(
            System.Text.Json.JsonSerializer.Serialize(new { contractId, pin = string.Empty, confirmHighValue = true, clientRequestId = "req-conserve-1" }));
        await plugIn.AcceptContractFromPlayerAsync(buyer, acceptDoc.RootElement).ConfigureAwait(false);

        await plugIn.HandlePacketAsync(seller, 4, "{}").ConfigureAwait(false);
        await plugIn.HandlePacketAsync(buyer, 4, "{}").ConfigureAwait(false);

        var finalTotal = await this.ReadJewelBalanceAsync(buyerAccountId, "bless").ConfigureAwait(false)
            + await this.ReadJewelBalanceAsync(sellerAccountId, "bless").ConfigureAwait(false);
        var feeCollected = engine.Store.Read(d => d.FeeLedger.Where(f => f.ContractId == contractId).Sum(f => f.FeeAmount));
        Assert.That(feeCollected, Is.GreaterThan(0), "escrow fee ledger must record the deducted fee");
        Assert.That(finalTotal + feeCollected, Is.EqualTo(initialTotal), "total Jewels across buyer, seller, and host fee ledger must be conserved");
    }

    private async Task<int> ReadJewelBalanceAsync(Guid accountId, string jewelKey)
    {
        using var context = this._contextProvider.CreateNewPlayerContext(this._configuration);
        return (await context.GetAsync<JewelBankBalance>().ConfigureAwait(false))
            .SingleOrDefault(b => b.AccountId == accountId && b.JewelKey == jewelKey)?.Count ?? 0;
    }

    /// <summary>
    /// K3 round 9 (SF-4, MF-1): the goods commit of a claim loses its answer, with the receipt written or not. The player is
    /// disconnected without a save: spending the Zen and saving writes nothing. The next login loads the character from
    /// the database and claims again: the database holds the delivery's Zen exactly once, with one receipt.
    /// </summary>
    /// <param name="receiptWritten">The lost commit went through.</param>
    /// <returns>A task.</returns>
    [TestCase(true)]
    [TestCase(false)]
    public async Task ALostAnswerGivesTheGoodsOnceAcrossTheRelogAsync(bool receiptWritten)
    {
        var login = receiptWritten ? "test9" : "test1";
        var plugIn = this.CreatePlugIn();
        var player = await this.LoadAsync(login).ConfigureAwait(false);
        var moneyBefore = await this.ReadMoneyAsync(login).ConfigureAwait(false);
        PutDelivery(plugIn, login, "C-PGLOST", null);
        var character = player.SelectedCharacter!;
        plugIn.CommitForTests = async (p, request) =>
        {
            if (receiptWritten)
            {
                Assert.That(await p.PersistenceContext.SaveChangesWithAssetOperationAsync(request).ConfigureAwait(false), Is.EqualTo(AssetCommitStatus.Committed));
            }

            return null;
        };

        await plugIn.HandlePacketAsync(player, 4, "{}").ConfigureAwait(false);
        plugIn.CommitForTests = null;
        Assert.That(player.SavesDisabled, Is.True);

        // MF-1: the Zen spent in the context (to less than before the claim) and a save: nothing is written.
        character.Inventory!.Money = 0;
        Assert.That(await player.SaveProgressAsync().ConfigureAwait(false), Is.False);
        await player.DisconnectWithoutSaveTask!.ConfigureAwait(false);
        Assert.That(player.PlayerState.CurrentState, Is.AnyOf(PlayerState.Disconnected, PlayerState.Finished), "disconnected");
        Assert.That(await this.ReadMoneyAsync(login).ConfigureAwait(false), Is.EqualTo(moneyBefore + (receiptWritten ? DeliveryZen : 0)), "only what the commit wrote");

        var relogged = await this.LoadAsync(login).ConfigureAwait(false);
        await relogged.SetAccountAsync(relogged.Account!).ConfigureAwait(false);
        await plugIn.HandlePacketAsync(relogged, 4, "{}").ConfigureAwait(false);
        await plugIn.HandlePacketAsync(relogged, 4, "{}").ConfigureAwait(false);
        Assert.That(await relogged.SaveProgressAsync().ConfigureAwait(false), Is.True);

        Assert.That(relogged.Money, Is.EqualTo(moneyBefore + DeliveryZen));
        Assert.That(await this.ReadMoneyAsync(login).ConfigureAwait(false), Is.EqualTo(moneyBefore + DeliveryZen), "the database holds it once");
        Assert.That(await this.ReceiptsAsync(login).ConfigureAwait(false), Is.EqualTo(1), "one receipt");
        Assert.That(plugIn.GetEngine().PeekOwedDeliveries(login), Is.Empty);
    }

    /// <summary>
    /// Negative control of the test above: the context whose commit lost its answer (no receipt) is saved anyway, as a
    /// plain save would without the disconnect. The Zen goes to the database with no receipt and the next login is given
    /// it again: the duplication the disconnect-without-save prevents.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task WithoutTheDisconnectALostAnswerDuplicatesAsync()
    {
        const string login = "test0";
        var plugIn = this.CreatePlugIn();
        var player = await this.LoadAsync(login).ConfigureAwait(false);
        var moneyBefore = await this.ReadMoneyAsync(login).ConfigureAwait(false);
        PutDelivery(plugIn, login, "C-PGDUP", null);
        plugIn.CommitForTests = async (p, _) =>
        {
            // The commit never got there; a plain save of the context (the one the disconnect skips) writes the Zen.
            Assert.That(await p.PersistenceContext.SaveChangesAsync().ConfigureAwait(false), Is.True);
            return null;
        };
        await plugIn.HandlePacketAsync(player, 4, "{}").ConfigureAwait(false);
        plugIn.CommitForTests = null;
        await player.DisconnectWithoutSaveTask!.ConfigureAwait(false);
        var written = await this.ReadMoneyAsync(login).ConfigureAwait(false);
        Assert.That(written, Is.GreaterThanOrEqualTo(moneyBefore + DeliveryZen), "written with no receipt");
        Assert.That(await this.ReceiptsAsync(login).ConfigureAwait(false), Is.Zero);

        var relogged = await this.LoadAsync(login).ConfigureAwait(false);
        await relogged.SetAccountAsync(relogged.Account!).ConfigureAwait(false);
        await plugIn.HandlePacketAsync(relogged, 4, "{}").ConfigureAwait(false);
        Assert.That(await this.ReadMoneyAsync(login).ConfigureAwait(false), Is.EqualTo(written + DeliveryZen), "given again");
    }

    /// <summary>
    /// The player's own Entity Framework context is blocked when its saves are turned off: a save of it from anywhere (not
    /// through a gate) and an asset commit write nothing to the database. Negative control: with saves on, the same calls
    /// write.
    /// </summary>
    /// <param name="savesOff">The player's saves are off.</param>
    /// <returns>A task.</returns>
    [TestCase(true)]
    [TestCase(false)]
    public async Task ABlockedPlayerContextWritesNothingAsync(bool savesOff)
    {
        const string login = "test2";
        var player = await this.LoadAsync(login).ConfigureAwait(false);
        Assert.That(player.PersistenceContext, Is.InstanceOf<ISaveBlockingContext>(), "the database player context can be blocked");
        var moneyBefore = await this.ReadMoneyAsync(login).ConfigureAwait(false);
        if (savesOff)
        {
            player.DisableSavesForTests();
        }

        player.Money = (int)moneyBefore + 777;
        var saved = await ((IContext)player.PersistenceContext).SaveChangesAsync().ConfigureAwait(false);
        Assert.That(saved, Is.EqualTo(!savesOff), "a plain save");
        Assert.That(await this.ReadMoneyAsync(login).ConfigureAwait(false), Is.EqualTo(savesOff ? moneyBefore : moneyBefore + 777));

        player.Money = (int)moneyBefore + 1_000;
        var operation = new AssetOperationRequest(Guid.NewGuid(), player.Account!.GetId(), "guard-probe", "x", "game", "x", []);
        var status = await player.PersistenceContext.SaveChangesWithAssetOperationAsync(operation).ConfigureAwait(false);
        Assert.That(status, Is.EqualTo(savesOff ? AssetCommitStatus.Refused : AssetCommitStatus.Committed), "an asset commit");
        Assert.That(await this.ReadMoneyAsync(login).ConfigureAwait(false), Is.EqualTo(savesOff ? moneyBefore : moneyBefore + 1_000));
        using var check = this._contextProvider.CreateNewPlayerContext(this._configuration);
        Assert.That(await check.GetAssetOperationAsync(operation.OperationId).ConfigureAwait(false), savesOff ? Is.Null : Is.Not.Null, "the receipt");
    }

    /// <summary>
    /// #583 round 2 (SF-1): the block is checked once the context's save lock is held. A plain save and an asset commit
    /// which were already waiting for the lock when the saves were turned off write nothing.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task SavesWaitingForTheContextLockAreRefusedAfterTheBlockAsync()
    {
        const string login = "test2";
        var player = await this.LoadAsync(login).ConfigureAwait(false);
        var moneyBefore = await this.ReadMoneyAsync(login).ConfigureAwait(false);
        var contextLock = (Nito.AsyncEx.AsyncLock)typeof(EntityFrameworkContextBase)
            .GetField("_lock", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
            .GetValue(player.PersistenceContext)!;
        player.Money = (int)moneyBefore + 333;
        var operation = new AssetOperationRequest(Guid.NewGuid(), player.Account!.GetId(), "guard-probe", "x", "game", "x", []);

        Task<bool> save;
        Task<AssetCommitStatus> commit;
        using (await contextLock.LockAsync().ConfigureAwait(false))
        {
            save = Task.Run(async () => await player.PersistenceContext.SaveChangesAsync().ConfigureAwait(false));
            commit = Task.Run(async () => await player.PersistenceContext.SaveChangesWithAssetOperationAsync(operation).ConfigureAwait(false));
            await Task.Delay(300).ConfigureAwait(false);
            Assert.That((save.IsCompleted, commit.IsCompleted), Is.EqualTo((false, false)), "precondition: both wait for the context's lock");
            player.DisableSavesForTests();
        }

        Assert.That(await save.ConfigureAwait(false), Is.False, "the waiting save");
        Assert.That(await commit.ConfigureAwait(false), Is.EqualTo(AssetCommitStatus.Refused), "the waiting commit");
        Assert.That(await this.ReadMoneyAsync(login).ConfigureAwait(false), Is.EqualTo(moneyBefore), "nothing written");
        using var check = this._contextProvider.CreateNewPlayerContext(this._configuration);
        Assert.That(await check.GetAssetOperationAsync(operation.OperationId).ConfigureAwait(false), Is.Null, "no receipt");
    }

    // Puts the delivery into the escrow store (again, with the same id, when it is given).
    private static EscrowOwedDelivery PutDelivery(EscrowContractsPlugIn plugIn, string login, string contractId, EscrowOwedDelivery? again)
    {
        var delivery = again ?? new EscrowOwedDelivery { RecipientLogin = login, ContractId = contractId, ReasonEn = "test", ReasonVi = "thử", Zen = DeliveryZen };
        plugIn.GetEngine().Store.Mutate(data =>
        {
            data.OwedDeliveries.RemoveAll(o => o.DeliveryId == delivery.DeliveryId);
            data.OwedDeliveries.Add(new EscrowOwedDelivery
            {
                DeliveryId = delivery.DeliveryId,
                RecipientLogin = delivery.RecipientLogin,
                ContractId = delivery.ContractId,
                ReasonEn = delivery.ReasonEn,
                ReasonVi = delivery.ReasonVi,
                Zen = delivery.Zen,
            });
            return (true, true);
        });
        return delivery;
    }

    private EscrowContractsPlugIn CreatePlugIn()
        => new() { Configuration = new EscrowConfiguration { Enabled = true, FileName = this._stateFile, MinAccountAgeDays = 0, RequireSecondPassword = false } };

    // What a fresh context (a restart) reads of the character's Zen.
    private async Task<long> ReadMoneyAsync(string login)
    {
        using var context = this._contextProvider.CreateNewPlayerContext(this._configuration);
        return (await context.GetAccountByLoginNameAsync(login).ConfigureAwait(false))!.Characters.First().Inventory!.Money;
    }

    private async Task<int> ReceiptsAsync(string login)
    {
        using var context = this._contextProvider.CreateNewPlayerContext(this._configuration);
        var accountId = await context.GetAccountIdByLoginNameAsync(login).ConfigureAwait(false);
        return (await context.GetAsync<AssetOperation>().ConfigureAwait(false)).Count(r => r.AccountId == accountId && r.Kind == "escrow-claim");
    }

    // A fresh game context and player context, as after a restart, with the character selected.
    private async Task<Player> LoadAsync(string login)
    {
        var mapInitializer = new MapInitializer(this._configuration, new NullLogger<MapInitializer>(), NullDropGenerator.Instance, null);
        var plugInManager = new PlugInManager([], new NullLoggerFactory(), null, null);
        var gameContext = new GameContext(this._configuration, this._contextProvider, mapInitializer, new NullLoggerFactory(), plugInManager, NullDropGenerator.Instance, new ConfigurationChangeMediator());
        mapInitializer.PlugInManager = gameContext.PlugInManager;
        mapInitializer.PathFinderPool = gameContext.PathFinderPool;

        var player = new TestPlayer(gameContext);
        player.Account = await player.PersistenceContext.GetAccountByLoginNameAsync(login).ConfigureAwait(false);
        await player.PlayerState.TryAdvanceToAsync(PlayerState.LoginScreen).ConfigureAwait(false);
        await player.PlayerState.TryAdvanceToAsync(PlayerState.Authenticated).ConfigureAwait(false);
        await player.PlayerState.TryAdvanceToAsync(PlayerState.CharacterSelection).ConfigureAwait(false);
        await player.SetSelectedCharacterAsync(player.Account!.Characters.First()).ConfigureAwait(false);
        return player;
    }

    private sealed class TestPlayer : Player
    {
        public TestPlayer(IGameContext gameContext)
            : base(gameContext)
        {
        }

        protected override ICustomPlugInContainer<IViewPlugIn> CreateViewPlugInContainer() => new MockViewPlugInContainer();
    }

    private sealed class OneDatabaseSettingProvider : IDatabaseConnectionSettingProvider
    {
        private readonly string _connectionString;

        public OneDatabaseSettingProvider(string connectionString)
        {
            this._connectionString = connectionString;
        }

        public Task? Initialization => null;

        public Task InitializeAsync(CancellationToken cancellationToken)
            => cancellationToken.IsCancellationRequested ? Task.FromCanceled(cancellationToken) : Task.CompletedTask;

        public ConnectionSetting GetConnectionSetting<TContextType>()
            where TContextType : DbContext
            => this.GetConnectionSetting(typeof(TContextType));

        public ConnectionSetting GetConnectionSetting(Type contextType)
            => new() { ContextTypeName = contextType.FullName, ConnectionString = this._connectionString, DatabaseEngine = DatabaseEngine.Npgsql };
    }
}
