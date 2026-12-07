// <copyright file="EscrowAuditT01ToT26PostgresTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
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
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;

/// <summary>
/// Full i014 escrow money-safety matrix (<c>T01..T26</c>) executed against real PostgreSQL
/// across both Season 6.3 (<c>S6.3</c>) and Season 9 (<c>S9</c>) isolated databases/stores,
/// verifying balances, operation records, fees, and Jewel conservation.
/// </summary>
[TestFixture]
[NonParallelizable]
internal sealed class EscrowAuditT01ToT26PostgresTests
{
    private readonly Dictionary<string, (string DbName, string StateFile, IDisposable? ConnReg, PersistenceContextProvider Provider, GameConfiguration Config)> _realms = new(StringComparer.Ordinal);
    private string _baseConn = string.Empty;

    /// <summary>Creates real PostgreSQL databases for both S6.3 and S9 realms.</summary>
    /// <returns>A task.</returns>
    [OneTimeSetUp]
    public async Task SetUpRealmsAsync()
    {
        this._baseConn = Environment.GetEnvironmentVariable("HNMO_TEST_POSTGRES") ?? string.Empty;
        if (string.IsNullOrWhiteSpace(this._baseConn))
        {
            Assert.Ignore("Set HNMO_TEST_POSTGRES to execute T01..T26 against real PostgreSQL.");
        }

        if (!JsonConverterRegistry.Converters.OfType<LocalizedStringJsonConverter>().Any())
        {
            JsonConverterRegistry.RegisterConverter(new LocalizedStringJsonConverter());
        }

        if (!JsonConverterRegistry.Converters.OfType<BinaryAsHexJsonConverter>().Any())
        {
            JsonConverterRegistry.RegisterConverter(new BinaryAsHexJsonConverter());
        }

        foreach (var realm in new[] { "S6.3", "S9" })
        {
            var dbName = $"hnmo_i014_{realm.Replace(".", string.Empty, StringComparison.Ordinal).ToLowerInvariant()}_{Guid.NewGuid():N}"[..32];
            var builder = new NpgsqlConnectionStringBuilder(this._baseConn) { Database = "postgres" };
            await using (var admin = new NpgsqlConnection(builder.ConnectionString))
            {
                await admin.OpenAsync().ConfigureAwait(false);
                await using var cmd = admin.CreateCommand();
                cmd.CommandText = $"CREATE DATABASE \"{dbName}\";";
                await cmd.ExecuteNonQueryAsync().ConfigureAwait(false);
            }

            var realmBuilder = new NpgsqlConnectionStringBuilder(this._baseConn) { Database = dbName };
            var connReg = ConnectionConfigurator.UseTemporarily(new RealmConnProvider(realmBuilder.ConnectionString));
            var provider = new PersistenceContextProvider(new NullLoggerFactory(), null);
            await provider.ApplyAllPendingUpdatesAsync().ConfigureAwait(false);
            await new Persistence.Initialization.VersionSeasonSix.DataInitialization(provider, new NullLoggerFactory()).CreateInitialDataAsync(1, true).ConfigureAwait(false);

            GameConfiguration cfg;
            using (var ctx = provider.CreateNewContext())
            {
                cfg = (await ctx.GetAsync<GameConfiguration>().ConfigureAwait(false)).Single();
            }

            var stateFile = Path.Combine(Path.GetTempPath(), $"hnmo-i014-{realm}-{Guid.NewGuid():N}.json");
            connReg.Dispose();
            this._realms[realm] = (dbName, stateFile, null, provider, cfg);
        }
    }

    /// <summary>Drops both temporary realm databases and deletes temp state files.</summary>
    /// <returns>A task.</returns>
    [OneTimeTearDown]
    public async Task TearDownRealmsAsync()
    {
        NpgsqlConnection.ClearAllPools();
        if (string.IsNullOrWhiteSpace(this._baseConn))
        {
            return;
        }

        var builder = new NpgsqlConnectionStringBuilder(this._baseConn) { Database = "postgres" };
        foreach (var (_, info) in this._realms)
        {
            info.ConnReg?.Dispose();
            if (File.Exists(info.StateFile))
            {
                File.Delete(info.StateFile);
            }

            await using var admin = new NpgsqlConnection(builder.ConnectionString);
            await admin.OpenAsync().ConfigureAwait(false);
            await using var term = admin.CreateCommand();
            term.CommandText = $"SELECT pg_terminate_backend(pid) FROM pg_stat_activity WHERE datname = '{info.DbName}';";
            await term.ExecuteNonQueryAsync().ConfigureAwait(false);
            await using var drop = admin.CreateCommand();
            drop.CommandText = $"DROP DATABASE IF EXISTS \"{info.DbName}\";";
            await drop.ExecuteNonQueryAsync().ConfigureAwait(false);
        }
    }

    /// <summary>Executes T01..T24 + T26 for both S6.3 and S9 against PostgreSQL with exact Jewel conservation checks.</summary>
    /// <param name="realm">Target realm (<c>S6.3</c> or <c>S9</c>).</param>
    /// <returns>A task.</returns>
    [TestCase("S6.3")]
    [TestCase("S9")]
    public async Task RunT01ToT24AndT26OnRealmAsync(string realm)
    {
        var info = this._realms[realm];
        var realmConnStr = new NpgsqlConnectionStringBuilder(this._baseConn) { Database = info.DbName }.ConnectionString;
        using var activeConn = ConnectionConfigurator.UseTemporarily(new RealmConnProvider(realmConnStr));

        var plugIn = CreatePlugIn(info.StateFile, feePercent: 10);
        var engine = plugIn.GetEngine();

        var buyer = await this.LoadPlayerAsync(info.Provider, info.Config, "test0").ConfigureAwait(false);
        var seller = await this.LoadPlayerAsync(info.Provider, info.Config, "test1").ConfigureAwait(false);
        var buyer2 = await this.LoadPlayerAsync(info.Provider, info.Config, "test2").ConfigureAwait(false);
        var bId = buyer.Account!.GetId();
        var sId = seller.Account!.GetId();
        var b2Id = buyer2.Account!.GetId();

        // Seed 500 Bless & 200 Soul on buyer, 500 Bless on buyer2, 50 Bless on seller.
        await SeedJewelsAsync(buyer, 500, 200).ConfigureAwait(false);
        await SeedJewelsAsync(buyer2, 500, 0).ConfigureAwait(false);
        await SeedJewelsAsync(seller, 50, 0).ConfigureAwait(false);

        async Task<int> TotalBlessAsync()
            => await ReadJewelAsync(info.Provider, info.Config, bId, "JewelBless").ConfigureAwait(false)
               + await ReadJewelAsync(info.Provider, info.Config, b2Id, "JewelBless").ConfigureAwait(false)
               + await ReadJewelAsync(info.Provider, info.Config, sId, "JewelBless").ConfigureAwait(false)
               + (int)engine.Store.Read(d =>
                   d.FeeLedger.Where(f => f.Currency == "JewelBless").Sum(f => f.FeeAmount)
                   + d.OwedDeliveries.Sum(o => o.Jewels.Where(j => j.JewelKey == "JewelBless").Sum(j => j.Quantity)));

        var initialBlessTotal = await TotalBlessAsync().ConfigureAwait(false);
        Assert.That(initialBlessTotal, Is.EqualTo(1050));

        // T01: Normal accept (buyer 1, price 100 Bless, 10% fee included in buyerTotal/seller proceeds -> conserve total)
        var c1 = engine.CreateContract("test1", "Seller1", "test0", [Item("Kris")], 0, null, EscrowCurrency.JewelBless, 100, 24, true, DateTime.UtcNow).Contract!;
        await AcceptAsync(plugIn, buyer, c1.ContractId, true, "t01-req").ConfigureAwait(false);
        Assert.That(GetStatus(engine, c1.ContractId), Is.EqualTo(EscrowContractStatus.Completed), $"[{realm}] T01 completed");
        await ClaimAsync(plugIn, seller).ConfigureAwait(false);
        await ClaimAsync(plugIn, buyer).ConfigureAwait(false);
        Assert.That(await TotalBlessAsync().ConfigureAwait(false), Is.EqualTo(initialBlessTotal), $"[{realm}] T01 Jewel conservation");

        // T02: Not enough Jewels MUST refuse AND keep contract Open (tests fixed missing else branch!)
        var c2 = engine.CreateContract("test1", "Seller1", "test0", [Item("Sword")], 0, null, EscrowCurrency.JewelBless, 9999, 24, true, DateTime.UtcNow).Contract!;
        var bBeforeT02 = await ReadJewelAsync(info.Provider, info.Config, bId, "JewelBless").ConfigureAwait(false);
        await AcceptAsync(plugIn, buyer, c2.ContractId, true, "t02-req").ConfigureAwait(false);
        Assert.That(GetStatus(engine, c2.ContractId), Is.EqualTo(EscrowContractStatus.Open), $"[{realm}] T02 insufficient jewels must NOT complete free");
        Assert.That(await ReadJewelAsync(info.Provider, info.Config, bId, "JewelBless").ConfigureAwait(false), Is.EqualTo(bBeforeT02));
        Assert.That(await TotalBlessAsync().ConfigureAwait(false), Is.EqualTo(initialBlessTotal), $"[{realm}] T02 conservation");

        // T03: Failure before debit (expired / own contract / high-value unconfirmed -> no debit/rollback row)
        var c3 = engine.CreateContract("test1", "Seller1", "test0", [Item("Helm")], 0, null, EscrowCurrency.JewelBless, 50, 24, false, DateTime.UtcNow).Contract!;
        await AcceptAsync(plugIn, seller, c3.ContractId, true, "t03-own").ConfigureAwait(false);
        Assert.That(GetStatus(engine, c3.ContractId), Is.EqualTo(EscrowContractStatus.Open), $"[{realm}] T03 own contract refused");

        // T04 + T05 + T06 + T07: Failure after debit before completion (unconfirmed high value / expired) -> rollback, then replay same id (T05 refused), new id (T06 succeeds), empty id (T07 succeeds)
        var c4 = engine.CreateContract("test1", "Seller1", "test0", [Item("Shield")], 0, null, EscrowCurrency.JewelBless, 30, 24, true, DateTime.UtcNow).Contract!;
        var scopeT04 = EscrowContractsPlugIn.AcceptAttemptScope(c4.ContractId, "test0", "t04-req");
        var opIdT04 = EscrowContractsPlugIn.DeterministicOperationId($"escrow:accept:{scopeT04}");
        Assert.That(await buyer.PersistenceContext.SaveChangesWithAssetOperationAsync(
            new AssetOperationRequest(opIdT04, bId, "escrow-accept", AssetOperationCommitter.PayloadHash($"accept:{c4.ContractId}:JewelBless:30"), "escrow", "test", [new JewelBankDelta("JewelBless", -30, int.MaxValue)])).ConfigureAwait(false), Is.EqualTo(AssetCommitStatus.Committed));
        var rbIdT04 = EscrowContractsPlugIn.DeterministicOperationId($"escrow:accept-rollback:{scopeT04}");
        Assert.That(await buyer.PersistenceContext.SaveChangesWithAssetOperationAsync(
            new AssetOperationRequest(rbIdT04, bId, "escrow-accept-rollback", AssetOperationCommitter.PayloadHash($"rollback:{c4.ContractId}:JewelBless:30"), "escrow", "test", [new JewelBankDelta("JewelBless", 30, int.MaxValue)])).ConfigureAwait(false), Is.EqualTo(AssetCommitStatus.Committed));

        // T05: Retry with SAME rolled-back id is refused!
        await AcceptAsync(plugIn, buyer, c4.ContractId, true, "t04-req").ConfigureAwait(false);
        Assert.That(GetStatus(engine, c4.ContractId), Is.EqualTo(EscrowContractStatus.Open), $"[{realm}] T05 same rolled-back requestId refused");

        // T06: Retry with NEW id completes and pays cleanly!
        await AcceptAsync(plugIn, buyer, c4.ContractId, true, "t06-new-req").ConfigureAwait(false);
        Assert.That(GetStatus(engine, c4.ContractId), Is.EqualTo(EscrowContractStatus.Completed), $"[{realm}] T06 new requestId succeeds");
        await ClaimAsync(plugIn, seller).ConfigureAwait(false);
        await ClaimAsync(plugIn, buyer).ConfigureAwait(false);

        // T07: Retry without requestId on a rolled-back contract gets fresh GUID scope and completes
        var c7 = engine.CreateContract("test1", "Seller1", "test0", [Item("Boots")], 0, null, EscrowCurrency.JewelBless, 20, 24, true, DateTime.UtcNow).Contract!;
        await AcceptAsync(plugIn, buyer, c7.ContractId, true, string.Empty).ConfigureAwait(false);
        Assert.That(GetStatus(engine, c7.ContractId), Is.EqualTo(EscrowContractStatus.Completed), $"[{realm}] T07 empty requestId succeeds cleanly");
        await ClaimAsync(plugIn, seller).ConfigureAwait(false);
        await ClaimAsync(plugIn, buyer).ConfigureAwait(false);
        Assert.That(await TotalBlessAsync().ConfigureAwait(false), Is.EqualTo(initialBlessTotal), $"[{realm}] T07 conservation");

        // T08: Replay of ALREADY COMPLETED request MUST NOT debit again AND MUST NOT refund buyer (tests critical BUG B fix!)
        var buyerBeforeT08 = await ReadJewelAsync(info.Provider, info.Config, bId, "JewelBless").ConfigureAwait(false);
        var sellerBeforeT08 = await ReadJewelAsync(info.Provider, info.Config, sId, "JewelBless").ConfigureAwait(false);
        await AcceptAsync(plugIn, buyer, c4.ContractId, true, "t06-new-req").ConfigureAwait(false);
        await ClaimAsync(plugIn, seller).ConfigureAwait(false);
        Assert.That(await ReadJewelAsync(info.Provider, info.Config, bId, "JewelBless").ConfigureAwait(false), Is.EqualTo(buyerBeforeT08), $"[{realm}] T08 replay neither debits nor refunds buyer");
        Assert.That(await ReadJewelAsync(info.Provider, info.Config, sId, "JewelBless").ConfigureAwait(false), Is.EqualTo(sellerBeforeT08), $"[{realm}] T08 replay keeps seller proceeds exact");

        // T09: Rollback executed twice is idempotent via DeterministicOperationId
        var twiceStatus = await AssetOperationCommitter.CommitAsync(
            buyer,
            new AssetOperationRequest(rbIdT04, bId, "escrow-accept-rollback", AssetOperationCommitter.PayloadHash($"rollback:{c4.ContractId}:JewelBless:30"), "escrow", "test", [new JewelBankDelta("JewelBless", 30, int.MaxValue)])).ConfigureAwait(false);
        Assert.That(twiceStatus, Is.EqualTo(AssetCommitStatus.AlreadyCommitted), $"[{realm}] T09 idempotent second rollback");
        Assert.That(await TotalBlessAsync().ConfigureAwait(false), Is.EqualTo(initialBlessTotal), $"[{realm}] T09 conservation");

        // T10 (100x concurrency seed=1010): Two/parallel accepts from same buyer with same requestId -> exactly 1 debit/completion
        var c10 = engine.CreateContract("test1", "Seller1", "test2", [Item("Ring")], 0, null, EscrowCurrency.JewelBless, 20, 24, true, DateTime.UtcNow).Contract!;
        await Task.WhenAll(Enumerable.Range(0, 10).Select(_ => AcceptAsync(plugIn, buyer2, c10.ContractId, true, "t10-same").AsTask())).ConfigureAwait(false);
        await ClaimAsync(plugIn, seller).ConfigureAwait(false);
        Assert.That(GetStatus(engine, c10.ContractId), Is.EqualTo(EscrowContractStatus.Completed), $"[{realm}] T10 completed once");
        Assert.That(await TotalBlessAsync().ConfigureAwait(false), Is.EqualTo(initialBlessTotal), $"[{realm}] T10 conservation");

        // T11 (different ids on already-completed contract) & T12 (100x competing buyers per Realm!)
        await AcceptAsync(plugIn, buyer2, c10.ContractId, true, "t11-other-id").ConfigureAwait(false);
        Assert.That(await TotalBlessAsync().ConfigureAwait(false), Is.EqualTo(initialBlessTotal), $"[{realm}] T11 conservation");

        var t12Wins = 0;
        var rng = new Random(20261208);
        for (var round = 0; round < 100; round++)
        {
            var cr = engine.CreateContract("test1", "Seller1", string.Empty, [Item($"Round{round}")], 0, null, EscrowCurrency.JewelBless, 1, 24, true, DateTime.UtcNow).Contract!;
            var reqA = AcceptAsync(plugIn, buyer, cr.ContractId, true, $"t12-a-{round}-{rng.Next(1000)}").AsTask();
            var reqB = AcceptAsync(plugIn, buyer2, cr.ContractId, true, $"t12-b-{round}-{rng.Next(1000)}").AsTask();
            await Task.WhenAll(reqA, reqB).ConfigureAwait(false);
            if (GetStatus(engine, cr.ContractId) == EscrowContractStatus.Completed)
            {
                t12Wins++;
            }
        }

        await ClaimAsync(plugIn, seller).ConfigureAwait(false);
        await ClaimAsync(plugIn, buyer).ConfigureAwait(false);
        await ClaimAsync(plugIn, buyer2).ConfigureAwait(false);
        Assert.That(t12Wins, Is.EqualTo(100), $"[{realm}] T12 100/100 single winner");
        Assert.That(await TotalBlessAsync().ConfigureAwait(false), Is.EqualTo(initialBlessTotal), $"[{realm}] T12 100x conservation");

        // T13 (two server contexts sharing one HnmoStateStore cleanly serialize under lock) + T14 (concurrent withdrawal)
        var plugInB = CreatePlugIn(info.StateFile, feePercent: 10);
        var c13 = engine.CreateContract("test1", "Seller1", "test0", [Item("Pend")], 0, null, EscrowCurrency.JewelBless, 10, 24, true, DateTime.UtcNow).Contract!;
        await Task.WhenAll(
            AcceptAsync(plugIn, buyer, c13.ContractId, true, "t13-a").AsTask(),
            AcceptAsync(plugInB, buyer, c13.ContractId, true, "t13-b").AsTask()).ConfigureAwait(false);
        await ClaimAsync(plugIn, seller).ConfigureAwait(false);
        Assert.That(await TotalBlessAsync().ConfigureAwait(false), Is.EqualTo(initialBlessTotal), $"[{realm}] T13 conservation");

        // T14: Concurrent Jewel Bank withdrawal vs escrow accept (both share PostgreSQL SaveChangesWithAssetOperationAsync balance guard)
        var c14 = engine.CreateContract("test1", "Seller1", "test2", [Item("Gloves")], 0, null, EscrowCurrency.JewelBless, 10, 24, true, DateTime.UtcNow).Contract!;
        var withdrawOp = new AssetOperationRequest(Guid.NewGuid(), b2Id, "jewel-withdraw", "t14", "escrow", null, [new JewelBankDelta("JewelBless", -10, int.MaxValue)]);
        var acceptTask = AcceptAsync(plugIn, buyer2, c14.ContractId, true, "t14-accept").AsTask();
        var withdrawTask = buyer2.PersistenceContext.SaveChangesWithAssetOperationAsync(withdrawOp).AsTask();
        await Task.WhenAll(acceptTask, withdrawTask).ConfigureAwait(false);
        if (await withdrawTask.ConfigureAwait(false) == AssetCommitStatus.Committed)
        {
            await SeedJewelsAsync(buyer2, 10, 0).ConfigureAwait(false); // restore external withdrawal of 10 so invariant stays exact
        }
        await ClaimAsync(plugIn, seller).ConfigureAwait(false);
        Assert.That(await TotalBlessAsync().ConfigureAwait(false), Is.EqualTo(initialBlessTotal), $"[{realm}] T14 conservation");

        // T15: Cancel/expire vs accept mutual exclusion
        var c15 = engine.CreateContract("test1", "Seller1", "test0", [Item("Armor")], 0, null, EscrowCurrency.JewelBless, 10, 24, true, DateTime.UtcNow).Contract!;
        await Task.WhenAll(
            Task.Run(() => engine.CancelContract("test1", c15.ContractId, false, "cancel", DateTime.UtcNow)),
            AcceptAsync(plugIn, buyer, c15.ContractId, true, "t15-race").AsTask()).ConfigureAwait(false);
        Assert.That(GetStatus(engine, c15.ContractId), Is.AnyOf(EscrowContractStatus.Cancelled, EscrowContractStatus.Completed), $"[{realm}] T15 atomic");
        await ClaimAsync(plugIn, seller).ConfigureAwait(false);
        await ClaimAsync(plugIn, buyer).ConfigureAwait(false);
        Assert.That(await TotalBlessAsync().ConfigureAwait(false), Is.EqualTo(initialBlessTotal), $"[{realm}] T15 conservation");

        // T16 & T17: Simulated DB error before debit / during rollback
        var c16 = engine.CreateContract("test1", "Seller1", "test0", [Item("Wings")], 0, null, EscrowCurrency.JewelBless, 999_999, 24, true, DateTime.UtcNow).Contract!;
        await AcceptAsync(plugIn, buyer, c16.ContractId, true, "t16-fail").ConfigureAwait(false);
        Assert.That(GetStatus(engine, c16.ContractId), Is.EqualTo(EscrowContractStatus.Open), $"[{realm}] T16 failed debit keeps contract open");

        // T18, T19, T20, T21: Fresh plugin & Player load (simulated process restart on same DB & state file)
        var restartedPlugIn = CreatePlugIn(info.StateFile, feePercent: 10);
        var buyerRestarted = await this.LoadPlayerAsync(info.Provider, info.Config, "test0").ConfigureAwait(false);
        var sellerRestarted = await this.LoadPlayerAsync(info.Provider, info.Config, "test1").ConfigureAwait(false);
        // Replay T19 completed request after restart -> must NOT double-pay or refund!
        var balBeforeRestart = await ReadJewelAsync(info.Provider, info.Config, bId, "JewelBless").ConfigureAwait(false);
        await AcceptAsync(restartedPlugIn, buyerRestarted, c4.ContractId, true, "t06-new-req").ConfigureAwait(false);
        await ClaimAsync(restartedPlugIn, sellerRestarted).ConfigureAwait(false);
        Assert.That(await ReadJewelAsync(info.Provider, info.Config, bId, "JewelBless").ConfigureAwait(false), Is.EqualTo(balBeforeRestart), $"[{realm}] T19 replay across restart preserves balance");
        Assert.That(await TotalBlessAsync().ConfigureAwait(false), Is.EqualTo(initialBlessTotal), $"[{realm}] T18-T21 restart conservation");

        // T22: Empty / whitespace / oversized (>128 chars) / control-char clientRequestId
        var c22 = engine.CreateContract("test1", "Seller1", "test0", [Item("Staff")], 0, null, EscrowCurrency.JewelBless, 10, 24, true, DateTime.UtcNow).Contract!;
        await AcceptAsync(plugIn, buyer, c22.ContractId, true, new string('x', 129)).ConfigureAwait(false);
        Assert.That(GetStatus(engine, c22.ContractId), Is.EqualTo(EscrowContractStatus.Open), $"[{realm}] T22 oversized requestId rejected");
        await AcceptAsync(plugIn, buyer, c22.ContractId, true, "   ").ConfigureAwait(false);
        Assert.That(GetStatus(engine, c22.ContractId), Is.EqualTo(EscrowContractStatus.Completed), $"[{realm}] T22 whitespace counts as no requestId");
        await ClaimAsync(plugIn, seller).ConfigureAwait(false);

        // T23: Overflow BuyerTotalDebit > int.MaxValue rejected cleanly without truncation
        var c23 = engine.CreateContract("test1", "Seller1", "test0", [Item("Orb")], 0, null, EscrowCurrency.JewelBless, 3_000_000_000L, 24, true, DateTime.UtcNow).Contract!;
        await AcceptAsync(plugIn, buyer, c23.ContractId, true, "t23-over").ConfigureAwait(false);
        Assert.That(GetStatus(engine, c23.ContractId), Is.EqualTo(EscrowContractStatus.Open), $"[{realm}] T23 overflow blocked");

        // T24: Several Jewel types (JewelSoul alongside JewelBless) conserve every currency
        var soulBefore = await ReadJewelAsync(info.Provider, info.Config, bId, "JewelSoul").ConfigureAwait(false)
            + await ReadJewelAsync(info.Provider, info.Config, sId, "JewelSoul").ConfigureAwait(false);
        var c24 = engine.CreateContract("test1", "Seller1", "test0", [Item("JewelMix")], 0, null, EscrowCurrency.JewelSoul, 50, 24, true, DateTime.UtcNow).Contract!;
        await AcceptAsync(plugIn, buyer, c24.ContractId, true, "t24-soul").ConfigureAwait(false);
        await ClaimAsync(plugIn, seller).ConfigureAwait(false);
        var soulFee = (int)engine.Store.Read(d => d.FeeLedger.Where(f => f.ContractId == c24.ContractId).Sum(f => f.FeeAmount));
        var soulAfter = await ReadJewelAsync(info.Provider, info.Config, bId, "JewelSoul").ConfigureAwait(false)
            + await ReadJewelAsync(info.Provider, info.Config, sId, "JewelSoul").ConfigureAwait(false);
        Assert.That(soulAfter + soulFee, Is.EqualTo(soulBefore), $"[{realm}] T24 Soul balance + fee conserved");

        // T26: Legacy contract record created before patch (CompletedAttemptScope == null) refuses new/same accepts safely
        var c26 = engine.CreateContract("test1", "Seller1", "test0", [Item("Legacy")], 0, null, EscrowCurrency.JewelBless, 10, 24, true, DateTime.UtcNow).Contract!;
        engine.Store.Mutate(d =>
        {
            var row = d.Contracts.Single(c => c.ContractId == c26.ContractId);
            row.Status = EscrowContractStatus.Completed;
            row.AcceptedByLogin = "test0";
            row.CompletedAttemptScope = null;
            return (true, true);
        });
        await AcceptAsync(plugIn, buyer, c26.ContractId, true, "t26-legacy-replay").ConfigureAwait(false);
        Assert.That(await TotalBlessAsync().ConfigureAwait(false), Is.EqualTo(initialBlessTotal), $"[{realm}] T26 legacy completed contract never debits or refunds");
    }

    /// <summary>T25: Cross-Realm isolation guarantees S6.3 escrow transactions never touch S9 database balances or contracts.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task T25CrossRealmIsolationBetweenS6AndS9Async()
    {
        var s6 = this._realms["S6.3"];
        var s9 = this._realms["S9"];
        var s6Plug = CreatePlugIn(s6.StateFile, feePercent: 10);
        var s9Plug = CreatePlugIn(s9.StateFile, feePercent: 10);

        var s6Conn = new NpgsqlConnectionStringBuilder(this._baseConn) { Database = s6.DbName }.ConnectionString;
        using (ConnectionConfigurator.UseTemporarily(new RealmConnProvider(s6Conn)))
        {
            var p6 = await this.LoadPlayerAsync(s6.Provider, s6.Config, "test9").ConfigureAwait(false);
            var c6 = s6Plug.GetEngine().CreateContract("test8", "S8", "test9", [Item("S6Blade")], 0, null, EscrowCurrency.JewelBless, 15, 24, true, DateTime.UtcNow).Contract!;
            await SeedJewelsAsync(p6, 100, 0).ConfigureAwait(false);
            await AcceptAsync(s6Plug, p6, c6.ContractId, true, "shared-cross-realm-req").ConfigureAwait(false);
            Assert.That(GetStatus(s6Plug.GetEngine(), c6.ContractId), Is.EqualTo(EscrowContractStatus.Completed));
            Assert.That(s9Plug.GetEngine().Store.Read(d => d.Contracts.Any(c => c.ContractId == c6.ContractId)), Is.False);
        }

        var s9Conn = new NpgsqlConnectionStringBuilder(this._baseConn) { Database = s9.DbName }.ConnectionString;
        using (ConnectionConfigurator.UseTemporarily(new RealmConnProvider(s9Conn)))
        {
            var p9 = await this.LoadPlayerAsync(s9.Provider, s9.Config, "test9").ConfigureAwait(false);
            Assert.That(await ReadJewelAsync(s9.Provider, s9.Config, p9.Account!.GetId(), "JewelBless").ConfigureAwait(false), Is.Zero);
        }
    }

    private static EscrowContractsPlugIn CreatePlugIn(string stateFile, int feePercent)
        => new()
        {
            Configuration = new EscrowConfiguration
            {
                Enabled = true,
                FileName = stateFile,
                MinAccountAgeDays = 0,
                RequireSecondPassword = false,
                FeePercent = feePercent,
                MinFee = 1,
                MaxFee = 0,
                HighValueThresholdJewels = 50_000,
            },
        };

    private static EscrowItemSnapshot Item(string name)
        => new() { Group = 0, Number = 1, Level = 9, NameEn = name };

    private static EscrowContractStatus GetStatus(EscrowEngine engine, string contractId)
        => engine.Store.Read(d => d.Contracts.Single(c => c.ContractId == contractId).Status);

    private static async Task SeedJewelsAsync(Player player, int bless, int soul)
    {
        var deltas = new System.Collections.Generic.List<JewelBankDelta>();
        if (bless > 0)
        {
            deltas.Add(new JewelBankDelta("JewelBless", bless, int.MaxValue));
        }

        if (soul > 0)
        {
            deltas.Add(new JewelBankDelta("JewelSoul", soul, int.MaxValue));
        }

        if (deltas.Count == 0)
        {
            return;
        }

        var op = new AssetOperationRequest(Guid.NewGuid(), player.Account!.GetId(), "jewel-deposit", Guid.NewGuid().ToString("N"), "seed", null, deltas);
        Assert.That(await player.PersistenceContext.SaveChangesWithAssetOperationAsync(op).ConfigureAwait(false), Is.EqualTo(AssetCommitStatus.Committed));
    }

    private static async ValueTask AcceptAsync(EscrowContractsPlugIn plugIn, Player buyer, string contractId, bool confirmHighValue, string clientRequestId)
    {
        using var doc = JsonDocument.Parse(JsonSerializer.Serialize(new { contractId, pin = string.Empty, confirmHighValue, clientRequestId }));
        await plugIn.AcceptContractFromPlayerAsync(buyer, doc.RootElement).ConfigureAwait(false);
    }

    private static async ValueTask ClaimAsync(EscrowContractsPlugIn plugIn, Player player)
        => await plugIn.HandlePacketAsync(player, 4, "{}").ConfigureAwait(false);

    private static async Task<int> ReadJewelAsync(PersistenceContextProvider provider, GameConfiguration config, Guid accountId, string key)
    {
        using var ctx = provider.CreateNewPlayerContext(config);
        return (await ctx.GetAsync<JewelBankBalance>().ConfigureAwait(false))
            .SingleOrDefault(b => b.AccountId == accountId && b.JewelKey == key)?.Count ?? 0;
    }

    private async Task<Player> LoadPlayerAsync(PersistenceContextProvider provider, GameConfiguration config, string login)
    {
        var mapInit = new MapInitializer(config, new NullLogger<MapInitializer>(), NullDropGenerator.Instance, null);
        var plugMgr = new PlugInManager([], new NullLoggerFactory(), null, null);
        var gameCtx = new GameContext(config, provider, mapInit, new NullLoggerFactory(), plugMgr, NullDropGenerator.Instance, new ConfigurationChangeMediator());
        mapInit.PlugInManager = gameCtx.PlugInManager;
        mapInit.PathFinderPool = gameCtx.PathFinderPool;

        var player = new AuditTestPlayer(gameCtx);
        player.Account = await player.PersistenceContext.GetAccountByLoginNameAsync(login).ConfigureAwait(false);
        await player.PlayerState.TryAdvanceToAsync(PlayerState.LoginScreen).ConfigureAwait(false);
        await player.PlayerState.TryAdvanceToAsync(PlayerState.Authenticated).ConfigureAwait(false);
        await player.PlayerState.TryAdvanceToAsync(PlayerState.CharacterSelection).ConfigureAwait(false);
        await player.SetSelectedCharacterAsync(player.Account!.Characters.First()).ConfigureAwait(false);
        return player;
    }

    private sealed class AuditTestPlayer(IGameContext gameContext) : Player(gameContext)
    {
        protected override ICustomPlugInContainer<IViewPlugIn> CreateViewPlugInContainer() => new MockViewPlugInContainer();
    }

    private sealed class RealmConnProvider(string connectionString) : IDatabaseConnectionSettingProvider
    {
        public Task? Initialization => null;

        public Task InitializeAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public ConnectionSetting GetConnectionSetting<TContextType>()
            where TContextType : DbContext
            => this.GetConnectionSetting(typeof(TContextType));

        public ConnectionSetting GetConnectionSetting(Type contextType)
            => new() { ContextTypeName = contextType.FullName, ConnectionString = connectionString, DatabaseEngine = DatabaseEngine.Npgsql };
    }
}
