// <copyright file="VipTransactionIntegrityPostgresTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.CashShop;
using HNMO.GameLogic.PlayerActions;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.Moderation;
using HNMO.GameLogic.PlugIns.Vip;
using HNMO.GameLogic.Seasons;
using HNMO.GameLogic.Views.Login;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.EntityFramework;
using HNMO.PlugIns;
using HNMO.Web.AdminPanel.API;
using HNMO.Web.AdminPanel.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Npgsql;

/// <summary>
/// Real-PostgreSQL negative-control tests (separate <c>hnmo</c> canonical and <c>hnmo_s9</c>/<c>hnmo_arena</c>
/// realm databases) verifying VIP purchase canonical-first 2PC debit, idempotent replay, short-balance refusal,
/// daily-claim shared outbox recovery, concurrent cross-realm balance protection, and realm pinning.
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class VipTransactionIntegrityPostgresTests
{
    private const string PostgresBinEnv = "HNMO_TEST_POSTGRES_BIN";
    private const string PostgresConnEnv = "HNMO_TEST_POSTGRES";
    private const string TestPassword = "hnmo_vip_pg_test_pw";
    private static readonly DateTime NowUtc = new(2026, 11, 17, 1, 0, 0, DateTimeKind.Utc);

    private readonly System.Collections.Generic.List<string> _createdDatabases = [];
    private string _baseConnString = string.Empty;
    private string _maintenanceConnString = string.Empty;
    private string? _pgBinDir;
    private string? _pgTempDir;
    private int _pgPort;
    private bool _ownsPostgresInstance;
    private ISharedAccountStore? _previousSharedStore;
    private string? _previousRealmEnv;

    /// <summary>Resolves <c>HNMO_TEST_POSTGRES</c> or launches an ephemeral PostgreSQL server with <c>max_prepared_transactions=64</c>.</summary>
    [OneTimeSetUp]
    public void SetUpPostgres()
    {
        var existingConn = Environment.GetEnvironmentVariable(PostgresConnEnv);
        if (string.Equals(existingConn?.Trim(), "1", StringComparison.Ordinal))
        {
            existingConn = PersistenceContextProvider.ResolveConnectionString();
        }

        if (!string.IsNullOrWhiteSpace(existingConn))
        {
            var builder = new NpgsqlConnectionStringBuilder(existingConn)
            {
                Pooling = false,
                CommandTimeout = 60,
            };
            this._baseConnString = builder.ConnectionString;
            this._maintenanceConnString = new NpgsqlConnectionStringBuilder(builder.ConnectionString) { Database = "postgres" }.ConnectionString;
            return;
        }

        var bin = Environment.GetEnvironmentVariable(PostgresBinEnv);
        var pgCtlName = OperatingSystem.IsWindows() ? "pg_ctl.exe" : "pg_ctl";
        if (string.IsNullOrWhiteSpace(bin) || !File.Exists(Path.Combine(bin, pgCtlName)))
        {
            Assert.Ignore($"Set {PostgresConnEnv} or {PostgresBinEnv} to run real-PostgreSQL VIP integrity tests.");
        }

        this._pgBinDir = bin;
        this._pgPort = FindFreeTcpPort();
        this._pgTempDir = Path.Combine(Path.GetTempPath(), $"hnmo-vip-pg-{Guid.NewGuid():N}");
        var dataDir = Path.Combine(this._pgTempDir, "data");
        Directory.CreateDirectory(this._pgTempDir);
        var pwFile = Path.Combine(this._pgTempDir, "pw.txt");
        File.WriteAllText(pwFile, TestPassword);

        RunTool(bin, "initdb", "-D", dataDir, "-U", "postgres", "--pwfile", pwFile, "-A", "scram-sha-256", "-E", "UTF8", "--locale=C", "--no-sync");
        var socketOpt = OperatingSystem.IsWindows() ? string.Empty : $" -k {dataDir}";
        var startOpts = $"-p {this._pgPort} -c listen_addresses=127.0.0.1 -c max_connections=200 -c max_prepared_transactions=64 -c fsync=off -c synchronous_commit=off -c full_page_writes=off{socketOpt}";
        RunTool(bin, "pg_ctl", "start", "-D", dataDir, "-l", Path.Combine(this._pgTempDir, "pg.log"), "-o", startOpts, "-w", "-t", "60");
        this._ownsPostgresInstance = true;

        var connBuilder = new NpgsqlConnectionStringBuilder
        {
            Host = "127.0.0.1",
            Port = this._pgPort,
            Username = "postgres",
            Password = TestPassword,
            Database = "postgres",
            Pooling = false,
            CommandTimeout = 60,
        };
        this._baseConnString = connBuilder.ConnectionString;
        this._maintenanceConnString = this._baseConnString;
    }

    /// <summary>Captures static shared store and realm env state before each test.</summary>
    [SetUp]
    public void SetUpTest()
    {
        this._previousSharedStore = SharedAccountStore.Current;
        this._previousRealmEnv = Environment.GetEnvironmentVariable(SharedCoinRealm.EnvironmentVariableName);
        SeasonSharedAccounts.Reset();
        PostgresBootstrap.ResetCacheForTests();
    }

    /// <summary>Restores static shared store, bootstrap conflict notices, and realm env state after each test.</summary>
    [TearDown]
    public void TearDownTest()
    {
        SharedAccountStore.Current = this._previousSharedStore;
        Environment.SetEnvironmentVariable(SharedCoinRealm.EnvironmentVariableName, this._previousRealmEnv);
        SeasonSharedAccounts.Reset();
        PostgresBootstrap.ResetCacheForTests();
    }

    /// <summary>Verifies zero prepared transactions remain, drops created test databases, and stops any ephemeral PostgreSQL instance.</summary>
    /// <returns>The async task.</returns>
    [OneTimeTearDown]
    public async Task TearDownPostgresAsync()
    {
        NpgsqlConnection.ClearAllPools();
        Exception? cleanupError = null;
        try
        {
            if (!string.IsNullOrWhiteSpace(this._maintenanceConnString))
            {
                var leftoverPrepared = await CountPreparedTransactionsForPrefixAsync(this._maintenanceConnString, "hnmo_vip_").ConfigureAwait(false);
                foreach (var db in this._createdDatabases)
                {
                    await ExecuteNonQueryAsync(this._maintenanceConnString, $"DROP DATABASE IF EXISTS \"{db}\" WITH (FORCE);").ConfigureAwait(false);
                }

                if (leftoverPrepared != 0)
                {
                    throw new InvalidOperationException($"Expected 0 leftover pg_prepared_xacts for hnmo_vip_% databases, found {leftoverPrepared}.");
                }
            }
        }
        catch (Exception ex)
        {
            cleanupError = ex;
        }
        finally
        {
            if (this._ownsPostgresInstance && !string.IsNullOrWhiteSpace(this._pgBinDir) && !string.IsNullOrWhiteSpace(this._pgTempDir))
            {
                try
                {
                    RunTool(this._pgBinDir, "pg_ctl", "stop", "-D", Path.Combine(this._pgTempDir, "data"), "-m", "immediate", "-w", "-t", "30");
                }
                catch
                {
                }

                try
                {
                    Directory.Delete(this._pgTempDir, recursive: true);
                }
                catch
                {
                }
            }
        }

        if (cleanupError is not null)
        {
            ExceptionDispatchInfo.Capture(cleanupError).Throw();
        }
    }

    private static async Task<int> CountPreparedTransactionsForPrefixAsync(string maintenanceConnStr, string prefix)
    {
        await using var conn = new NpgsqlConnection(maintenanceConnStr);
        await conn.OpenAsync().ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = @"SELECT count(*)::int FROM pg_prepared_xacts WHERE database LIKE @pattern ESCAPE '\';";
        cmd.Parameters.AddWithValue("pattern", prefix.Replace("_", @"\_", StringComparison.Ordinal) + "%");
        return Convert.ToInt32(await cmd.ExecuteScalarAsync().ConfigureAwait(false), System.Globalization.CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// Neg-3a: Secondary-realm website VIP purchase must debit canonical <c>hnmo</c> atomically once
    /// and survive subsequent <c>StateAsync</c> / shared auth sync without reverting realm coins.
    /// </summary>
    /// <returns>The async test task.</returns>
    [Test]
    public async Task Neg3a_SecondaryRealmWebsitePurchase_DebitsCanonicalExactlyOnceAndSurvivesAuthSyncAsync()
    {
        var env = await this.CreateTwoRealmEnvAsync("neg3a").ConfigureAwait(false);
        const string login = "vipneg3a";
        var (canonId, shadowId) = await SeedMirroredAccountAsync(env.SharedConn, env.S9Provider, env.S9Config, login, wCoinC: 500).ConfigureAwait(false);
        Assert.That(shadowId, Is.Not.EqualTo(canonId), "Shadow account Id must differ from canonical Id.");

        SharedAccountStore.Current = env.SharedStore;
        Environment.SetEnvironmentVariable(SharedCoinRealm.EnvironmentVariableName, "s9");

        var controller = CreateWebsiteController(env.S9Provider, env.S9Config, login, env.SharedStore);
        var beforeCanon = await GetCanonicalCoinsAsync(env.SharedConn, login).ConfigureAwait(false);
        var beforeRealm = await GetRealmCoinsAsync(env.S9Conn, login).ConfigureAwait(false);

        var offer = GetFirstOffer(Content(await controller.StateAsync(new(login, "secret")).ConfigureAwait(false)));
        var opId = Guid.NewGuid();
        var purchase = Content(await controller.PurchaseAsync(new(login, "secret", opId, offer.LevelId, offer.Days, offer.OfferToken)).ConfigureAwait(false));
        Assert.That(purchase.GetProperty("status").GetString(), Is.EqualTo("Applied"));

        // Trigger subsequent auth/state sync (AuthenticateRealmAccountAsync overwrites realm from canonical hnmo).
        var afterState = Content(await controller.StateAsync(new(login, "secret", opId)).ConfigureAwait(false));
        Assert.That(afterState.GetProperty("active").GetProperty("levelId").GetInt32(), Is.EqualTo(1));

        var afterCanon = await GetCanonicalCoinsAsync(env.SharedConn, login).ConfigureAwait(false);
        var afterRealm = await GetRealmCoinsAsync(env.S9Conn, login).ConfigureAwait(false);
        var receiptCount = await CountCoinGrantsAsync(env.S9Conn, shadowId, "vip:%").ConfigureAwait(false);
        var assetOpCount = await CountAssetOperationsAsync(env.S9Conn, opId).ConfigureAwait(false);

        TestContext.Progress.WriteLine($"[Neg-3a] canon {beforeCanon.WCoinC}->{afterCanon.WCoinC}, realm {beforeRealm.WCoinC}->{afterRealm.WCoinC}, receipts={receiptCount}, assetOps={assetOpCount}");
        Assert.Multiple(() =>
        {
            Assert.That(beforeCanon.WCoinC, Is.EqualTo(500));
            Assert.That(beforeRealm.WCoinC, Is.EqualTo(500));
            Assert.That(afterCanon.WCoinC, Is.EqualTo(400), "Canonical hnmo must be debited by 100.");
            Assert.That(afterRealm.WCoinC, Is.EqualTo(400), "Secondary realm coins must survive subsequent auth sync at 400.");
            Assert.That(receiptCount, Is.EqualTo(1));
            Assert.That(assetOpCount, Is.EqualTo(1));
        });
    }

    /// <summary>
    /// Neg-3b: <see cref="PostgresSharedAccountStore.AddCoinsAsync"/> must refuse short debits atomically
    /// (never clamping at 0 via <c>GREATEST(0, ...)</c>), and coordinated VIP purchase must refuse short canonical balance.
    /// </summary>
    /// <returns>The async test task.</returns>
    [Test]
    public async Task Neg3b_PostgresAddCoinsAsync_AndCoordinatedPurchase_RefuseShortBalanceWithoutClampingToZeroAsync()
    {
        var env = await this.CreateTwoRealmEnvAsync("neg3b").ConfigureAwait(false);
        const string login = "vipshort";
        await SeedMirroredAccountAsync(env.SharedConn, env.S9Provider, env.S9Config, login, wCoinC: 50, realmWCoinCOverride: 500).ConfigureAwait(false);

        // 1. Direct AddCoinsAsync debit exceeding balance (50 - 100) must refuse (return null) and keep 50 intact.
        var clampedAttempt = await env.SharedStore.AddCoinsAsync(login, new CoinBalances(-100, 0, 0)).ConfigureAwait(false);
        var canonAfterDirect = await GetCanonicalCoinsAsync(env.SharedConn, login).ConfigureAwait(false);
        TestContext.Progress.WriteLine($"[Neg-3b direct] clampedResult={clampedAttempt}, canon={canonAfterDirect.WCoinC}");
        Assert.That(clampedAttempt, Is.Null, "Short AddCoinsAsync debit must return null instead of clamping to 0.");
        Assert.That(canonAfterDirect.WCoinC, Is.EqualTo(50));

        // 2. Coordinated purchase with stale higher local balance (500) vs canonical 50 must refuse cleanly.
        SharedAccountStore.Current = env.SharedStore;
        Environment.SetEnvironmentVariable(SharedCoinRealm.EnvironmentVariableName, "s9");
        var controller = CreateWebsiteController(env.S9Provider, env.S9Config, login, env.SharedStore);
        var offer = GetFirstOffer(Content(await controller.StateAsync(new(login, "secret")).ConfigureAwait(false)));

        // Re-inflate stale local shadow balance to 500 while canonical stays 50.
        await ExecuteNonQueryAsync(env.S9Conn, $"UPDATE data.\"Account\" SET \"WCoinC\" = 500 WHERE lower(\"LoginName\") = '{login}';").ConfigureAwait(false);
        var resp = Content(await controller.PurchaseAsync(new(login, "secret", Guid.NewGuid(), offer.LevelId, offer.Days, offer.OfferToken)).ConfigureAwait(false));
        var afterCanon = await GetCanonicalCoinsAsync(env.SharedConn, login).ConfigureAwait(false);
        var activeGrants = await CountActiveVipGrantsAsync(env.S9Conn, login).ConfigureAwait(false);

        TestContext.Progress.WriteLine($"[Neg-3b purchase] status={resp.GetProperty("status").GetString()}, canon={afterCanon.WCoinC}, grants={activeGrants}");
        Assert.Multiple(() =>
        {
            Assert.That(resp.GetProperty("status").GetString(), Is.EqualTo("Refused"));
            Assert.That(afterCanon.WCoinC, Is.EqualTo(50));
            Assert.That(activeGrants, Is.EqualTo(0));
        });
    }

    /// <summary>
    /// Neg-3c: On a separate-database host with no <see cref="ICoordinatedSharedCoinStore"/>,
    /// VIP purchase must return <c>Pending</c> (never <c>Applied</c>) with 0 canonical or realm mutations.
    /// </summary>
    /// <returns>The async test task.</returns>
    [Test]
    public async Task Neg3c_SeparateDatabaseWithoutCoordinator_ReturnsPendingNeverAppliedAsync()
    {
        var env = await this.CreateTwoRealmEnvAsync("neg3c").ConfigureAwait(false);
        const string login = "vipnoco";
        var (_, shadowId) = await SeedMirroredAccountAsync(env.SharedConn, env.S9Provider, env.S9Config, login, wCoinC: 500).ConfigureAwait(false);

        var nonCoordinated = new NonCoordinatedSharedStore(env.SharedStore);
        SharedAccountStore.Current = nonCoordinated;
        Environment.SetEnvironmentVariable(SharedCoinRealm.EnvironmentVariableName, "s9");

        var controller = CreateWebsiteController(env.S9Provider, env.S9Config, login, nonCoordinated);
        var offer = GetFirstOffer(Content(await controller.StateAsync(new(login, "secret")).ConfigureAwait(false)));
        var purchase = Content(await controller.PurchaseAsync(new(login, "secret", Guid.NewGuid(), offer.LevelId, offer.Days, offer.OfferToken)).ConfigureAwait(false));

        var afterCanon = await GetCanonicalCoinsAsync(env.SharedConn, login).ConfigureAwait(false);
        var afterRealm = await GetRealmCoinsAsync(env.S9Conn, login).ConfigureAwait(false);
        var receipts = await CountCoinGrantsAsync(env.S9Conn, shadowId, "vip:%").ConfigureAwait(false);
        var grants = await CountActiveVipGrantsAsync(env.S9Conn, login).ConfigureAwait(false);

        TestContext.Progress.WriteLine($"[Neg-3c] status={purchase.GetProperty("status").GetString()}, canon={afterCanon.WCoinC}, realm={afterRealm.WCoinC}, receipts={receipts}");
        Assert.Multiple(() =>
        {
            Assert.That(purchase.GetProperty("status").GetString(), Is.EqualTo("Pending"));
            Assert.That(afterCanon.WCoinC, Is.EqualTo(500));
            Assert.That(afterRealm.WCoinC, Is.EqualTo(500));
            Assert.That(receipts, Is.EqualTo(0));
            Assert.That(grants, Is.EqualTo(0));
        });
    }

    /// <summary>
    /// Neg-4: Replaying the exact same <c>operationId</c> 10 times across fresh controllers/contexts
    /// debits canonical <c>hnmo</c> once, issues 1 VIP extension, keeps receipt count = 1, and rolls back
    /// any prepared canonical tx on <see cref="AssetCommitStatus.AlreadyCommitted"/> race.
    /// </summary>
    /// <returns>The async test task.</returns>
    [Test]
    public async Task Neg4_ReplaySameOperationIdTenTimes_InFreshControllers_DebitsAndGrantsExactlyOnceAsync()
    {
        var env = await this.CreateTwoRealmEnvAsync("neg4").ConfigureAwait(false);
        const string login = "viprepl";
        var (_, shadowId) = await SeedMirroredAccountAsync(env.SharedConn, env.S9Provider, env.S9Config, login, wCoinC: 1000).ConfigureAwait(false);

        SharedAccountStore.Current = env.SharedStore;
        Environment.SetEnvironmentVariable(SharedCoinRealm.EnvironmentVariableName, "s9");

        var initialState = Content(await CreateWebsiteController(env.S9Provider, env.S9Config, login, env.SharedStore)
            .StateAsync(new(login, "secret")).ConfigureAwait(false));
        var offer = GetFirstOffer(initialState);
        var opId = Guid.NewGuid();
        var request = new WebsiteVipRequest(login, "secret", opId, offer.LevelId, offer.Days, offer.OfferToken);

        for (var i = 0; i < 10; i++)
        {
            var freshController = CreateWebsiteController(env.S9Provider, env.S9Config, login, env.SharedStore);
            var reply = Content(await freshController.PurchaseAsync(request).ConfigureAwait(false));
            Assert.That(reply.GetProperty("status").GetString(), Is.EqualTo("Applied"), $"Replay attempt #{i + 1}");
            Assert.That(reply.GetProperty("active").GetProperty("untilUtc").GetDateTime(), Is.EqualTo(NowUtc.AddDays(7)));
        }

        // Also replay SharedCoinCoordinator.ExecuteAsync 10 times across fresh contexts for one opId.
        var coordOpId = Guid.NewGuid();
        for (var i = 0; i < 10; i++)
        {
            using var localCtx = env.S9Provider.CreateNewPlayerContext(env.S9Config);
            var acc = (await localCtx.GetAccountByLoginNameAsync(login).ConfigureAwait(false))!;
            var res = await SharedCoinCoordinator.ExecuteAsync(
                env.SharedStore,
                localCtx,
                () => env.S9Provider.CreateNewPlayerContext(env.S9Config),
                acc,
                coordOpId,
                new CoinBalances(-50, 0, 0),
                "vip-replay-probe",
                "website",
                "payload-hash-50",
                "s9",
                NullLogger.Instance).ConfigureAwait(false);
            Assert.That(res.Outcome, Is.EqualTo(i == 0 ? SharedCoinCommitOutcome.Committed : SharedCoinCommitOutcome.AlreadyCommitted));
        }

        // Also verify AlreadyCommitted race inside SaveChangesWithAssetOperationAsync triggers RollbackPreparedAsync (not CommitPreparedAsync).
        var raceStore = new Mock<ICoordinatedSharedCoinStore>();
        var racePrepared = new PreparedCoinTransaction(SharedCoinGid.Build("s9", opId), new CoinBalances(850, 0, 0), new CoinBalances(800, 0, 0), new NoopAsyncDisposable());
        raceStore.Setup(s => s.BeginPreparedCoinChangeAsync(login, It.IsAny<CoinBalances>(), It.IsAny<string>(), It.IsAny<long>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(racePrepared);
        raceStore.Setup(s => s.FindAsync(login, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new SharedAccount(login, "x", string.Empty, string.Empty, AccountState.Normal, null, null, new CoinBalances(850, 0, 0)));
        var emptyCheck = new Mock<IPlayerContext>();
        emptyCheck.Setup(c => c.GetAssetOperationAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync((AssetOperation?)null);
        var racingLocal = new Mock<IPlayerContext>();
        racingLocal.Setup(c => c.SaveChangesWithAssetOperationAsync(It.IsAny<AssetOperationRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(AssetCommitStatus.AlreadyCommitted);
        var raceResult = await SharedCoinCoordinator.ExecuteAsync(
            raceStore.Object,
            racingLocal.Object,
            () => emptyCheck.Object,
            new HNMO.Persistence.BasicModel.Account { Id = shadowId, LoginName = login, WCoinC = 850 },
            opId,
            new CoinBalances(-50, 0, 0),
            "vip-purchase",
            "website",
            "hash-race",
            "s9",
            NullLogger.Instance).ConfigureAwait(false);

        raceStore.Verify(s => s.RollbackPreparedAsync(racePrepared.Gid, It.IsAny<CancellationToken>()), Times.Once);
        raceStore.Verify(s => s.CommitPreparedAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
        Assert.That(raceResult.Outcome, Is.EqualTo(SharedCoinCommitOutcome.AlreadyCommitted));

        var afterCanon = await GetCanonicalCoinsAsync(env.SharedConn, login).ConfigureAwait(false);
        var afterRealm = await GetRealmCoinsAsync(env.S9Conn, login).ConfigureAwait(false);
        var vipReceipts = await CountCoinGrantsAsync(env.S9Conn, shadowId, "vip:%").ConfigureAwait(false);
        var assetOps = await CountAssetOperationsAsync(env.S9Conn, opId).ConfigureAwait(false);
        var coordAssetOps = await CountAssetOperationsAsync(env.S9Conn, coordOpId).ConfigureAwait(false);
        var prepared = await env.SharedStore.ListPreparedTransactionsAsync("s9").ConfigureAwait(false);

        TestContext.Progress.WriteLine($"[Neg-4] canon 1000->{afterCanon.WCoinC}, realm 1000->{afterRealm.WCoinC}, vipReceipts={vipReceipts}, opAssets={assetOps}, coordAssets={coordAssetOps}");
        Assert.Multiple(() =>
        {
            Assert.That(afterCanon.WCoinC, Is.EqualTo(850), "1000 - 100 (VIP x10 replay) - 50 (Coord x10 replay) = 850");
            Assert.That(afterRealm.WCoinC, Is.EqualTo(850));
            Assert.That(vipReceipts, Is.EqualTo(1));
            Assert.That(assetOps, Is.EqualTo(1));
            Assert.That(coordAssetOps, Is.EqualTo(1));
            Assert.That(prepared, Is.Empty);
        });
    }

    /// <summary>
    /// Neg-5a: Website daily claim failure on canonical shared write must keep the reward Pending
    /// (never marking realm <c>AppliedAt</c> or returning <c>DailyApplied</c>), and upon recovery both retry
    /// and subsequent auth sync settle canonical and realm coins exactly once.
    /// </summary>
    /// <returns>The async test task.</returns>
    [Test]
    public async Task Neg5a_WebsiteDailyClaim_OutageKeepsPendingAndRecoverySettlesOnceByRetryOrAuthAsync()
    {
        var env = await this.CreateTwoRealmEnvAsync("neg5a").ConfigureAwait(false);
        const string retryLogin = "vipdayw1";
        const string authLogin = "vipdayw2";
        var (canonId1, shadowId1) = await SeedMirroredAccountAsync(env.SharedConn, env.S9Provider, env.S9Config, retryLogin, wCoinC: 500).ConfigureAwait(false);
        var (canonId2, shadowId2) = await SeedMirroredAccountAsync(env.SharedConn, env.S9Provider, env.S9Config, authLogin, wCoinC: 500).ConfigureAwait(false);

        SharedAccountStore.Current = env.SharedStore;
        Environment.SetEnvironmentVariable(SharedCoinRealm.EnvironmentVariableName, "s9");

        // Buy Bronze VIP cleanly for both accounts while shared DB is healthy.
        foreach (var login in new[] { retryLogin, authLogin })
        {
            var c = CreateWebsiteController(env.S9Provider, env.S9Config, login, env.SharedStore);
            var offer = GetFirstOffer(Content(await c.StateAsync(new(login, "secret")).ConfigureAwait(false)));
            Assert.That(Content(await c.PurchaseAsync(new(login, "secret", Guid.NewGuid(), offer.LevelId, offer.Days, offer.OfferToken)).ConfigureAwait(false)).GetProperty("status").GetString(), Is.EqualTo("Applied"));
        }

        // Inject shared-write outage after realm step.
        var toggleStore = new ToggleFailingSharedStore(env.SharedStore) { FailWrites = true };
        SharedAccountStore.Current = toggleStore;

        var dailyRetryDuringOutage = Content(await CreateWebsiteController(env.S9Provider, env.S9Config, retryLogin, toggleStore).DailyAsync(new(retryLogin, "secret")).ConfigureAwait(false));
        var dailyAuthDuringOutage = Content(await CreateWebsiteController(env.S9Provider, env.S9Config, authLogin, toggleStore).DailyAsync(new(authLogin, "secret")).ConfigureAwait(false));

        Assert.Multiple(async () =>
        {
            Assert.That(dailyRetryDuringOutage.GetProperty("status").GetString(), Is.EqualTo("DailyPending"), "Outage must return DailyPending, never DailyApplied.");
            Assert.That(dailyAuthDuringOutage.GetProperty("status").GetString(), Is.EqualTo("DailyPending"));
            Assert.That((await GetCanonicalCoinsAsync(env.SharedConn, retryLogin).ConfigureAwait(false)).GoblinPoints, Is.EqualTo(0));
            Assert.That((await GetCanonicalCoinsAsync(env.SharedConn, authLogin).ConfigureAwait(false)).GoblinPoints, Is.EqualTo(0));
            Assert.That(await CountPendingRealmGrantsAsync(env.S9Conn, shadowId1, "vipdaily:%").ConfigureAwait(false), Is.EqualTo(1));
            Assert.That(await CountPendingRealmGrantsAsync(env.S9Conn, shadowId2, "vipdaily:%").ConfigureAwait(false), Is.EqualTo(1));
        });

        // Recover canonical DB.
        toggleStore.FailWrites = false;

        // Path 1: Retry via DailyAsync settles exactly once.
        var settledByRetry = Content(await CreateWebsiteController(env.S9Provider, env.S9Config, retryLogin, toggleStore).DailyAsync(new(retryLogin, "secret")).ConfigureAwait(false));
        var secondRetry = Content(await CreateWebsiteController(env.S9Provider, env.S9Config, retryLogin, toggleStore).DailyAsync(new(retryLogin, "secret")).ConfigureAwait(false));

        // Path 2: Read-only StateAsync does not mutate pending grants; auth-sync reconciliation settles without repeating DailyAsync.
        var stateBeforeSync = Content(await CreateWebsiteController(env.S9Provider, env.S9Config, authLogin, toggleStore).StateAsync(new(authLogin, "secret")).ConfigureAwait(false));
        Assert.That(stateBeforeSync.GetProperty("daily").GetProperty("claimed").GetBoolean(), Is.False);
        using (var reconcileCtx = env.S9Provider.CreateNewPlayerContext(env.S9Config))
        {
            var authAcc = (await reconcileCtx.GetAccountByLoginNameAsync(authLogin).ConfigureAwait(false))!;
            await SeasonSharedAccounts.ReconcilePendingDailyGrantsAsync(toggleStore, toggleStore, env.S9Config, reconcileCtx, authAcc, NowUtc).ConfigureAwait(false);
        }

        var secondAuthDaily = Content(await CreateWebsiteController(env.S9Provider, env.S9Config, authLogin, toggleStore).DailyAsync(new(authLogin, "secret")).ConfigureAwait(false));

        var canon1 = await GetCanonicalCoinsAsync(env.SharedConn, retryLogin).ConfigureAwait(false);
        var realm1 = await GetRealmCoinsAsync(env.S9Conn, retryLogin).ConfigureAwait(false);
        var canon2 = await GetCanonicalCoinsAsync(env.SharedConn, authLogin).ConfigureAwait(false);
        var realm2 = await GetRealmCoinsAsync(env.S9Conn, authLogin).ConfigureAwait(false);
        var canonOutbox1 = await CountCoinGrantsAsync(env.SharedConn, canonId1, "vip-daily:%").ConfigureAwait(false);
        var canonOutbox2 = await CountCoinGrantsAsync(env.SharedConn, canonId2, "vip-daily:%").ConfigureAwait(false);

        TestContext.Progress.WriteLine($"[Neg-5a] retryGP canon={canon1.GoblinPoints}/realm={realm1.GoblinPoints}/outbox={canonOutbox1}, authGP canon={canon2.GoblinPoints}/realm={realm2.GoblinPoints}/outbox={canonOutbox2}");
        Assert.Multiple(async () =>
        {
            Assert.That(settledByRetry.GetProperty("status").GetString(), Is.EqualTo("DailyApplied"));
            Assert.That(secondRetry.GetProperty("status").GetString(), Is.EqualTo("AlreadyClaimed"));
            Assert.That(secondAuthDaily.GetProperty("status").GetString(), Is.EqualTo("AlreadyClaimed"));
            Assert.That(canon1.GoblinPoints, Is.EqualTo(10));
            Assert.That(realm1.GoblinPoints, Is.EqualTo(10));
            Assert.That(canon2.GoblinPoints, Is.EqualTo(10));
            Assert.That(realm2.GoblinPoints, Is.EqualTo(10));
            Assert.That(canonOutbox1, Is.EqualTo(1));
            Assert.That(canonOutbox2, Is.EqualTo(1));
            Assert.That(await CountPendingRealmGrantsAsync(env.S9Conn, shadowId1, "vipdaily:%").ConfigureAwait(false), Is.EqualTo(0));
            Assert.That(await CountPendingRealmGrantsAsync(env.S9Conn, shadowId2, "vipdaily:%").ConfigureAwait(false), Is.EqualTo(0));
        });
    }

    /// <summary>
    /// Neg-5b: In-world <see cref="VipGameActions"/> daily claim failure on shared write keeps the reward Pending,
    /// and once canonical recovers, retry or pending grant settlement credits canonical and realm coins once.
    /// </summary>
    /// <returns>The async test task.</returns>
    [Test]
    public async Task Neg5b_GameActionsDailyClaim_OutageKeepsPendingAndRecoverySettlesOnceByRetryAndSyncAsync()
    {
        var env = await this.CreateTwoRealmEnvAsync("neg5b").ConfigureAwait(false);
        const string retryLogin = "vipdayg1";
        const string syncLogin = "vipdayg2";
        var (canonId1, shadowId1) = await SeedMirroredAccountAsync(env.SharedConn, env.S9Provider, env.S9Config, retryLogin, wCoinC: 500).ConfigureAwait(false);
        var (canonId2, shadowId2) = await SeedMirroredAccountAsync(env.SharedConn, env.S9Provider, env.S9Config, syncLogin, wCoinC: 500).ConfigureAwait(false);

        var toggleStore = new ToggleFailingSharedStore(env.SharedStore);
        SharedAccountStore.Current = toggleStore;
        Environment.SetEnvironmentVariable(SharedCoinRealm.EnvironmentVariableName, "s9");

        var vipConfig = new VipConfiguration { Enabled = true };
        var store = VipStateStore.CreateInMemory();
        var clock = new FixedClock();
        var actions = new VipGameActions(vipConfig, store, clock);

        await using var player1 = await this.CreateOnlinePlayerAsync(env.S9Provider, env.S9Config, retryLogin).ConfigureAwait(false);
        await using var player2 = await this.CreateOnlinePlayerAsync(env.S9Provider, env.S9Config, syncLogin).ConfigureAwait(false);

        // Purchase VIP cleanly while shared store is healthy.
        foreach (var p in new[] { player1, player2 })
        {
            using var stateDoc = JsonDocument.Parse((await actions.HandleAsync(p, new("state")).ConfigureAwait(false))!);
            var offer = GetFirstOffer(stateDoc.RootElement);
            using var buyDoc = JsonDocument.Parse((await actions.HandleAsync(p, new("purchase", Guid.NewGuid(), offer.LevelId, offer.Days, offer.OfferToken)).ConfigureAwait(false))!);
            Assert.That(buyDoc.RootElement.GetProperty("status").GetString(), Is.EqualTo("Applied"));
        }

        // Inject outage -> daily must remain Pending on both.
        toggleStore.FailWrites = true;
        using var outage1 = JsonDocument.Parse((await actions.HandleAsync(player1, new("daily")).ConfigureAwait(false))!);
        using var outage2 = JsonDocument.Parse((await actions.HandleAsync(player2, new("daily")).ConfigureAwait(false))!);

        Assert.Multiple(async () =>
        {
            Assert.That(outage1.RootElement.GetProperty("status").GetString(), Is.EqualTo("DailyPending"));
            Assert.That(outage2.RootElement.GetProperty("status").GetString(), Is.EqualTo("DailyPending"));
            Assert.That((await GetCanonicalCoinsAsync(env.SharedConn, retryLogin).ConfigureAwait(false)).GoblinPoints, Is.EqualTo(0));
            Assert.That((await GetCanonicalCoinsAsync(env.SharedConn, syncLogin).ConfigureAwait(false)).GoblinPoints, Is.EqualTo(0));
            Assert.That(await CountPendingRealmGrantsAsync(env.S9Conn, shadowId1, "vipdaily:%").ConfigureAwait(false), Is.EqualTo(1));
            Assert.That(await CountPendingRealmGrantsAsync(env.S9Conn, shadowId2, "vipdaily:%").ConfigureAwait(false), Is.EqualTo(1));
        });

        // Recover canonical DB.
        toggleStore.FailWrites = false;

        // Player 1: Retry via VipGameActions daily.
        using var retry1 = JsonDocument.Parse((await actions.HandleAsync(player1, new("daily")).ConfigureAwait(false))!);
        using var repeat1 = JsonDocument.Parse((await actions.HandleAsync(player1, new("daily")).ConfigureAwait(false))!);

        // Player 2: Reconcile via ApplyPendingGrantsAsync (or AuthenticateRealmAccountAsync), then verify daily reports AlreadyClaimed.
        await SeasonSharedAccounts.ApplyPendingGrantsAsync(toggleStore, player2, NowUtc).ConfigureAwait(false);
        using var repeat2 = JsonDocument.Parse((await actions.HandleAsync(player2, new("daily")).ConfigureAwait(false))!);

        var canon1 = await GetCanonicalCoinsAsync(env.SharedConn, retryLogin).ConfigureAwait(false);
        var canon2 = await GetCanonicalCoinsAsync(env.SharedConn, syncLogin).ConfigureAwait(false);
        var outbox1 = await CountCoinGrantsAsync(env.SharedConn, canonId1, "vip-daily:%").ConfigureAwait(false);
        var outbox2 = await CountCoinGrantsAsync(env.SharedConn, canonId2, "vip-daily:%").ConfigureAwait(false);

        TestContext.Progress.WriteLine($"[Neg-5b] p1GP canon={canon1.GoblinPoints}/player={player1.Account!.GoblinPoints}/outbox={outbox1}, p2GP canon={canon2.GoblinPoints}/player={player2.Account!.GoblinPoints}/outbox={outbox2}");
        Assert.Multiple(() =>
        {
            Assert.That(retry1.RootElement.GetProperty("status").GetString(), Is.EqualTo("DailyApplied"));
            Assert.That(repeat1.RootElement.GetProperty("status").GetString(), Is.EqualTo("AlreadyClaimed"));
            Assert.That(repeat2.RootElement.GetProperty("status").GetString(), Is.EqualTo("AlreadyClaimed"));
            Assert.That(canon1.GoblinPoints, Is.EqualTo(10));
            Assert.That(player1.Account!.GoblinPoints, Is.EqualTo(10));
            Assert.That(canon2.GoblinPoints, Is.EqualTo(10));
            Assert.That(player2.Account!.GoblinPoints, Is.EqualTo(10));
            Assert.That(outbox1, Is.EqualTo(1));
            Assert.That(outbox2, Is.EqualTo(1));
        });
    }

    /// <summary>
    /// Neg-6: Two realms racing to purchase concurrently when canonical balance covers only 1 purchase
    /// must let exactly 1 succeed, refuse the other, and leave canonical balance at <c>initial - cost</c>.
    /// </summary>
    /// <returns>The async test task.</returns>
    [Test]
    public async Task Neg6_TwoRealmsConcurrentPurchaseForSingleBalance_AllowsOneRefusesOneWithZeroOverDebitAsync()
    {
        var env = await this.CreateTwoRealmEnvAsync("neg6", includeArena: true).ConfigureAwait(false);
        const string login = "viprace";
        await SeedMirroredAccountAsync(env.SharedConn, env.S9Provider, env.S9Config, login, wCoinC: 100).ConfigureAwait(false);
        await SeedShadowOnlyAsync(env.ArenaProvider!, env.ArenaConfig!, login, env.SharedConn).ConfigureAwait(false);

        SharedAccountStore.Current = env.SharedStore;
        Environment.SetEnvironmentVariable(SharedCoinRealm.EnvironmentVariableName, "s9");

        var s9Controller = CreateWebsiteController(env.S9Provider, env.S9Config, login, env.SharedStore, "s9");
        var arenaController = CreateWebsiteController(env.ArenaProvider!, env.ArenaConfig!, login, env.SharedStore, "arena");

        var s9Offer = GetFirstOffer(Content(await s9Controller.StateAsync(new(login, "secret")).ConfigureAwait(false)));
        var arenaOffer = GetFirstOffer(Content(await arenaController.StateAsync(new(login, "secret")).ConfigureAwait(false)));

        var barrier = new SemaphoreSlim(0, 2);
        async Task<string> RunPurchaseAsync(WebsiteVipController ctrl, (int LevelId, int Days, string OfferToken) offer)
        {
            await barrier.WaitAsync().ConfigureAwait(false);
            var json = Content(await ctrl.PurchaseAsync(new(login, "secret", Guid.NewGuid(), offer.LevelId, offer.Days, offer.OfferToken)).ConfigureAwait(false));
            return json.GetProperty("status").GetString() ?? string.Empty;
        }

        var t1 = Task.Run(() => RunPurchaseAsync(s9Controller, s9Offer));
        var t2 = Task.Run(() => RunPurchaseAsync(arenaController, arenaOffer));
        await Task.Delay(50).ConfigureAwait(false);
        barrier.Release(2);

        var outcomes = await Task.WhenAll(t1, t2).ConfigureAwait(false);
        var afterCanon = await GetCanonicalCoinsAsync(env.SharedConn, login).ConfigureAwait(false);
        var s9Grants = await CountActiveVipGrantsAsync(env.S9Conn, login).ConfigureAwait(false);
        var arenaGrants = await CountActiveVipGrantsAsync(env.ArenaConn!, login).ConfigureAwait(false);

        TestContext.Progress.WriteLine($"[Neg-6] outcomes=[{string.Join(", ", outcomes)}], canon 100->{afterCanon.WCoinC}, s9Grants={s9Grants}, arenaGrants={arenaGrants}");
        Assert.Multiple(() =>
        {
            Assert.That(outcomes.Count(o => o == "Applied"), Is.EqualTo(1), "Exactly 1 realm purchase may succeed for 100-coin balance.");
            Assert.That(outcomes.Count(o => o == "Refused"), Is.EqualTo(1), "Concurrent over-budget purchase must be refused.");
            Assert.That(afterCanon.WCoinC, Is.EqualTo(0), "Canonical balance must be initial(100) - cost(100) = 0 (never negative).");
            Assert.That(s9Grants + arenaGrants, Is.EqualTo(3), "Exactly 1 set of 3 VIP attribute grants may exist across both realms.");
        });
    }

    /// <summary>
    /// Neg-S6-off (server side): Offer tokens are pinned to their realm; replaying an S6 offer token on S9 must fail cleanly.
    /// </summary>
    /// <returns>The async test task.</returns>
    [Test]
    public async Task NegS6Off_WebsiteVipController_RejectsCrossRealmOfferTokenAsync()
    {
        var env = await this.CreateTwoRealmEnvAsync("negs6off").ConfigureAwait(false);
        const string login = "vippin";
        await SeedMirroredAccountAsync(env.SharedConn, env.S9Provider, env.S9Config, login, wCoinC: 500).ConfigureAwait(false);

        SharedAccountStore.Current = env.SharedStore;

        // Quote minted on S6.
        Environment.SetEnvironmentVariable(SharedCoinRealm.EnvironmentVariableName, "s6");
        var s6Controller = CreateWebsiteController(env.S9Provider, env.S9Config, login, env.SharedStore);
        var s6Offer = GetFirstOffer(Content(await s6Controller.StateAsync(new(login, "secret")).ConfigureAwait(false)));

        // Submit S6 token to S9 controller.
        Environment.SetEnvironmentVariable(SharedCoinRealm.EnvironmentVariableName, "s9");
        var s9Controller = CreateWebsiteController(env.S9Provider, env.S9Config, login, env.SharedStore);
        var replayResult = Content(await s9Controller.PurchaseAsync(new(login, "secret", Guid.NewGuid(), s6Offer.LevelId, s6Offer.Days, s6Offer.OfferToken)).ConfigureAwait(false));
        var mismatchAction = await s9Controller.PurchaseAsync(new(login, "secret", Guid.NewGuid(), s6Offer.LevelId, s6Offer.Days, s6Offer.OfferToken, Realm: "s6")).ConfigureAwait(false);
        var seasonMismatchAction = await s9Controller.StateAsync(new(login, "secret", Season: "s6")).ConfigureAwait(false);
        var status = replayResult.GetProperty("status").GetString();
        var afterCanon = await GetCanonicalCoinsAsync(env.SharedConn, login).ConfigureAwait(false);
        var grants = await CountActiveVipGrantsAsync(env.S9Conn, login).ConfigureAwait(false);

        TestContext.Progress.WriteLine($"[Neg-S6-off token] status={status}, mismatch={mismatchAction.GetType().Name}, canon={afterCanon.WCoinC}, grants={grants}");
        Assert.Multiple(() =>
        {
            Assert.That(status, Is.Not.EqualTo("Applied"), "Cross-realm offer token must never be accepted.");
            Assert.That(status, Is.AnyOf("PriceChanged", "Conflict", "Refused"));
            Assert.That(mismatchAction, Is.InstanceOf<BadRequestObjectResult>());
            Assert.That(seasonMismatchAction, Is.InstanceOf<BadRequestObjectResult>());
            Assert.That(afterCanon.WCoinC, Is.EqualTo(500));
            Assert.That(grants, Is.EqualTo(0));
        });
    }

    /// <summary>
    /// Major 1: If local commit throws (lost commit answer after committing) and the subsequent verification read
    /// <see cref="IPlayerContext.GetAssetOperationAsync"/> also throws, <see cref="SeasonSharedAccounts.SaveVipWithCoordinatedCoinsAsync"/>
    /// must NOT return <see cref="VipSaveOutcome.AbortedBeforeCommit"/> or roll back in-memory coins/grants, and must
    /// disable saves (<see cref="Player.SavesDisabled"/>).
    /// </summary>
    /// <returns>The async test task.</returns>
    [Test]
    public async Task Major1_PostCommitVerificationReadFailure_MapsToPendingKeepsMemoryAndDisablesSavesAsync()
    {
        var env = await this.CreateTwoRealmEnvAsync("maj1").ConfigureAwait(false);
        const string login = "vipmaj1";
        await SeedMirroredAccountAsync(env.SharedConn, env.S9Provider, env.S9Config, login, wCoinC: 500).ConfigureAwait(false);

        SharedAccountStore.Current = env.SharedStore;
        Environment.SetEnvironmentVariable(SharedCoinRealm.EnvironmentVariableName, "s9");

        var vipConfig = new VipConfiguration { Enabled = true };
        var store = VipStateStore.CreateInMemory();
        var clock = new FixedClock();
        var actions = new VipGameActions(vipConfig, store, clock);

        var wrappedProvider = new LostCommitAndFailingVerificationProvider(env.S9Provider);
        await using var player = await this.CreateOnlinePlayerAsync(wrappedProvider, env.S9Config, login).ConfigureAwait(false);

        using var stateDoc = JsonDocument.Parse((await actions.HandleAsync(player, new("state")).ConfigureAwait(false))!);
        var offer = GetFirstOffer(stateDoc.RootElement);
        wrappedProvider.ArmFault = true;

        var opId = Guid.NewGuid();
        var gid = SharedCoinGid.Build("s9", opId);
        try
        {
            using var buyDoc = JsonDocument.Parse((await actions.HandleAsync(player, new("purchase", opId, offer.LevelId, offer.Days, offer.OfferToken)).ConfigureAwait(false))!);
            var buyStatus = buyDoc.RootElement.GetProperty("status").GetString();
            if (player.DisconnectWithoutSaveTask is { } disconnectTask)
            {
                await disconnectTask.ConfigureAwait(false);
            }

            Assert.Multiple(() =>
            {
                Assert.That(buyStatus, Is.EqualTo("Pending"), "Post-commit verification failure must map to Pending, never AbortedBeforeCommit.");
                Assert.That(player.Account!.WCoinC, Is.EqualTo(400), "In-memory coins must not roll back after a lost local commit answer.");
                Assert.That(VipWallet.HasUnconfirmed(player.PersistenceContext), Is.True, "Unconfirmed VIP receipt must remain in memory for retry.");
                Assert.That(player.SavesDisabled, Is.True, "Player saves must be disabled so stale memory never overwrites DB.");
            });

            // Resolve the orphaned 2PC prepared transaction left by the simulated post-commit read outage:
            // recovery commits canonical because the local AssetOperation receipt committed.
            Assert.That(await env.SharedStore.ListPreparedTransactionsAsync("s9").ConfigureAwait(false), Is.EqualTo(new[] { gid }));
            var recovered = await SharedCoinCoordinator.RecoverAsync(
                env.SharedStore,
                () => env.S9Provider.CreateNewPlayerContext(env.S9Config),
                "s9",
                NullLogger.Instance).ConfigureAwait(false);
            var canonAfterRecover = await GetCanonicalCoinsAsync(env.SharedConn, login).ConfigureAwait(false);
            Assert.Multiple(() =>
            {
                Assert.That(recovered.Committed, Is.EqualTo(new[] { gid }));
                Assert.That(recovered.RolledBack, Is.Empty);
                Assert.That(canonAfterRecover.WCoinC, Is.EqualTo(400));
            });
            Assert.That(await env.SharedStore.ListPreparedTransactionsAsync("s9").ConfigureAwait(false), Is.Empty);
        }
        finally
        {
            await env.SharedStore.RollbackPreparedAsync(gid).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Minor 5b (PG): When <see cref="SharedCoinCoordinator.ExecuteAsync"/> hits pre-check <see cref="SharedCoinCommitOutcome.AlreadyCommitted"/>,
    /// <see cref="IPlayerContext.AcceptChangesOfCommittedOperation"/> must clear newly added local entities so a subsequent save
    /// on the same EF <see cref="PlayerContext"/> does not fail with a duplicate primary-key violation.
    /// </summary>
    /// <returns>The async test task.</returns>
    [Test]
    public async Task Minor5b_PreCheckAlreadyCommitted_AllowsRetriedEfContextSaveAsync()
    {
        var env = await this.CreateTwoRealmEnvAsync("min5b").ConfigureAwait(false);
        const string login = "vipm5b";
        var (_, shadowId) = await SeedMirroredAccountAsync(env.SharedConn, env.S9Provider, env.S9Config, login, wCoinC: 500).ConfigureAwait(false);
        var opId = Guid.NewGuid();
        const string payload = "min5b-payload-hash";

        using (var firstCtx = env.S9Provider.CreateNewPlayerContext(env.S9Config))
        {
            var acc = (await firstCtx.GetAccountByLoginNameAsync(login).ConfigureAwait(false))!;
            var res = await SharedCoinCoordinator.ExecuteAsync(
                env.SharedStore,
                firstCtx,
                () => env.S9Provider.CreateNewPlayerContext(env.S9Config),
                acc,
                opId,
                new CoinBalances(-100, 0, 0),
                "vip-purchase",
                "website",
                payload,
                "s9",
                NullLogger.Instance).ConfigureAwait(false);
            Assert.That(res.Outcome, Is.EqualTo(SharedCoinCommitOutcome.Committed));
        }

        // Simulate retrying the same already-committed local changes in a fresh EF context that staged a duplicate AssetOperation row.
        using var retriedCtx = env.S9Provider.CreateNewPlayerContext(env.S9Config);
        var retryAcc = (await retriedCtx.GetAccountByLoginNameAsync(login).ConfigureAwait(false))!;
        var duplicateGrant = retriedCtx.CreateNew<CashShopCoinGrant>();
        duplicateGrant.AccountId = shadowId;
        duplicateGrant.Reference = $"dup-check-{opId:N}";
        duplicateGrant.CoinType = CashShopCoinType.WCoinC;
        duplicateGrant.Amount = -100;
        duplicateGrant.CreatedAt = NowUtc;
        duplicateGrant.AppliedAt = NowUtc;
        await retriedCtx.SaveChangesAsync().ConfigureAwait(false);

        var replayOp = retriedCtx.CreateNew<AssetOperation>();
        replayOp.Id = opId;
        replayOp.AccountId = shadowId;
        replayOp.Kind = "vip-purchase";
        replayOp.PayloadHash = payload;
        replayOp.Source = "website";
        replayOp.Detail = string.Empty;
        replayOp.PendingKey = string.Empty;
        replayOp.CreatedAt = NowUtc;

        var preCheckResult = await SharedCoinCoordinator.ExecuteAsync(
            env.SharedStore,
            retriedCtx,
            () => env.S9Provider.CreateNewPlayerContext(env.S9Config),
            retryAcc,
            opId,
            new CoinBalances(-100, 0, 0),
            "vip-purchase",
            "website",
            payload,
            "s9",
            NullLogger.Instance).ConfigureAwait(false);
        Assert.That(preCheckResult.Outcome, Is.EqualTo(SharedCoinCommitOutcome.AlreadyCommitted));

        var followupGrant = retriedCtx.CreateNew<CashShopCoinGrant>();
        followupGrant.AccountId = shadowId;
        followupGrant.Reference = $"followup-{Guid.NewGuid():N}";
        followupGrant.CoinType = CashShopCoinType.WCoinC;
        followupGrant.Amount = 1;
        followupGrant.CreatedAt = NowUtc;
        var saved = await retriedCtx.SaveChangesAsync().ConfigureAwait(false);
        Assert.That(saved, Is.True, "Subsequent save on retried EF context must succeed once pre-check accepts committed entries.");
    }

    /// <summary>
    /// Major 2: VIP daily claims are scoped per realm across S6.3, S9, and Arena on the same host calendar day,
    /// and roll over according to the configured host timezone rather than hard-coded Sydney midnight.
    /// </summary>
    /// <returns>The async test task.</returns>
    [Test]
    public async Task Major2_DailyClaim_IsPerRealmAcrossS6S9AndArena_AndRespectsHostTimeZoneAsync()
    {
        var env = await this.CreateTwoRealmEnvAsync("maj2", includeArena: true).ConfigureAwait(false);
        const string login = "vipmaj2";
        var (canonId, _) = await SeedMirroredAccountAsync(env.SharedConn, env.S9Provider, env.S9Config, login, wCoinC: 1000).ConfigureAwait(false);
        await SeedShadowOnlyAsync(env.ArenaProvider!, env.ArenaConfig!, login, env.SharedConn).ConfigureAwait(false);

        // Create S6 database first without SharedAccountStore so S6 controller executes real primary S6 flow.
        var (s6Provider, s6Config) = await CreateMigratedRealmAsync(env.SharedConn).ConfigureAwait(false);

        // Purchase VIP on S6.3, S9, and Arena.
        SharedAccountStore.Current = null;
        Environment.SetEnvironmentVariable(SharedCoinRealm.EnvironmentVariableName, "s6");
        var s6Ctrl = CreateWebsiteController(s6Provider, s6Config, login, null, realm: "s6");
        var s6Offer = GetFirstOffer(Content(await s6Ctrl.StateAsync(new(login, "secret")).ConfigureAwait(false)));
        Assert.That(Content(await s6Ctrl.PurchaseAsync(new(login, "secret", Guid.NewGuid(), s6Offer.LevelId, s6Offer.Days, s6Offer.OfferToken)).ConfigureAwait(false)).GetProperty("status").GetString(), Is.EqualTo("Applied"));

        SharedAccountStore.Current = env.SharedStore;
        Environment.SetEnvironmentVariable(SharedCoinRealm.EnvironmentVariableName, "s9");
        var s9Ctrl = CreateWebsiteController(env.S9Provider, env.S9Config, login, env.SharedStore, realm: "s9");
        var s9Offer = GetFirstOffer(Content(await s9Ctrl.StateAsync(new(login, "secret")).ConfigureAwait(false)));
        Assert.That(Content(await s9Ctrl.PurchaseAsync(new(login, "secret", Guid.NewGuid(), s9Offer.LevelId, s9Offer.Days, s9Offer.OfferToken)).ConfigureAwait(false)).GetProperty("status").GetString(), Is.EqualTo("Applied"));

        Environment.SetEnvironmentVariable(SharedCoinRealm.EnvironmentVariableName, "arena");
        var arenaCtrl = CreateWebsiteController(env.ArenaProvider!, env.ArenaConfig!, login, env.SharedStore, realm: "arena");
        var arenaOffer = GetFirstOffer(Content(await arenaCtrl.StateAsync(new(login, "secret")).ConfigureAwait(false)));
        Assert.That(Content(await arenaCtrl.PurchaseAsync(new(login, "secret", Guid.NewGuid(), arenaOffer.LevelId, arenaOffer.Days, arenaOffer.OfferToken)).ConfigureAwait(false)).GetProperty("status").GetString(), Is.EqualTo("Applied"));

        // Claim daily on all 3 realms on the same day -> all 3 apply (10 GP each = 30 total).
        SharedAccountStore.Current = null;
        Environment.SetEnvironmentVariable(SharedCoinRealm.EnvironmentVariableName, "s6");
        var s6Daily = Content(await s6Ctrl.DailyAsync(new(login, "secret")).ConfigureAwait(false));
        SharedAccountStore.Current = env.SharedStore;
        Environment.SetEnvironmentVariable(SharedCoinRealm.EnvironmentVariableName, "s9");
        var s9Daily = Content(await s9Ctrl.DailyAsync(new(login, "secret")).ConfigureAwait(false));
        Environment.SetEnvironmentVariable(SharedCoinRealm.EnvironmentVariableName, "arena");
        var arenaDaily = Content(await arenaCtrl.DailyAsync(new(login, "secret")).ConfigureAwait(false));

        var s6DailyRepeat = Content(await s6Ctrl.DailyAsync(new(login, "secret")).ConfigureAwait(false));
        var s9DailyRepeat = Content(await s9Ctrl.DailyAsync(new(login, "secret")).ConfigureAwait(false));
        var arenaDailyRepeat = Content(await arenaCtrl.DailyAsync(new(login, "secret")).ConfigureAwait(false));

        var gpAfterThreeRealms = (await GetCanonicalCoinsAsync(env.SharedConn, login).ConfigureAwait(false)).GoblinPoints;
        var s9OutboxCount = await CountCoinGrantsAsync(env.SharedConn, canonId, "vip-daily:s9:%").ConfigureAwait(false);
        var arenaOutboxCount = await CountCoinGrantsAsync(env.SharedConn, canonId, "vip-daily:arena:%").ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(s6Daily.GetProperty("status").GetString(), Is.EqualTo("DailyApplied"), "S6.3 daily must apply.");
            Assert.That(s9Daily.GetProperty("status").GetString(), Is.EqualTo("DailyApplied"), "S9 daily must apply alongside S6.3.");
            Assert.That(arenaDaily.GetProperty("status").GetString(), Is.EqualTo("DailyApplied"), "Arena daily must apply alongside S9.");
            Assert.That(s6DailyRepeat.GetProperty("status").GetString(), Is.EqualTo("AlreadyClaimed"));
            Assert.That(s9DailyRepeat.GetProperty("status").GetString(), Is.EqualTo("AlreadyClaimed"));
            Assert.That(arenaDailyRepeat.GetProperty("status").GetString(), Is.EqualTo("AlreadyClaimed"));
            Assert.That(gpAfterThreeRealms, Is.EqualTo(30));
            Assert.That(s9OutboxCount, Is.EqualTo(1));
            Assert.That(arenaOutboxCount, Is.EqualTo(1));
        });

        // Non-Sydney host timezone midnight boundary (Asia/Ho_Chi_Minh UTC+7 vs Sydney AEDT UTC+11):
        // At 2026-11-18T12:30Z: Sydney=2026-11-18 23:30, HCM=2026-11-18 19:30.
        // At 2026-11-18T15:00Z: Sydney=2026-11-19 02:00 (next Sydney day), HCM=2026-11-18 22:00 (SAME HCM day!).
        // At 2026-11-18T17:30Z: HCM=2026-11-19 00:30 (next HCM day!).
        var hcmZone = HostSettings.ResolveTimeZone("Asia/Ho_Chi_Minh");
        var hcmBeforeSydneyMidnight = new DateTime(2026, 11, 18, 12, 30, 0, DateTimeKind.Utc);
        var hcmAfterSydneyMidnight = new DateTime(2026, 11, 18, 15, 0, 0, DateTimeKind.Utc);
        var hcmAfterHcmMidnight = new DateTime(2026, 11, 18, 17, 30, 0, DateTimeKind.Utc);

        using var s9HcmCtx = env.S9Provider.CreateNewPlayerContext(env.S9Config);
        var s9HcmAcc = (await s9HcmCtx.GetAccountByLoginNameAsync(login).ConfigureAwait(false))!;
        var s9Wallet = new VipWallet(new VipConfiguration { Enabled = true }, VipStateStore.CreateInMemory(), env.S9Config, NullLogger.Instance, "s9");
        var s9DailyHcm = new VipDailyCoins(env.S9Provider, env.S9Config, s9Wallet, VipStateStore.CreateInMemory(), NullLogger.Instance, resolveTimeZone: () => hcmZone);

        var r1 = await s9DailyHcm.ClaimSeparateRealmAsync(
            s9HcmCtx,
            s9HcmAcc,
            hcmBeforeSydneyMidnight,
            () => s9HcmCtx.SaveChangesAsync(),
            (day, coinType, amount, grantedBy, reason, ct) =>
                SeasonSharedAccounts.SettleDailyOutboxAsync(env.SharedStore, null, env.S9Config, s9HcmAcc, day, coinType, amount, hcmBeforeSydneyMidnight, grantedBy, reason, "s9", ct)).ConfigureAwait(false);
        var r2 = await s9DailyHcm.ClaimSeparateRealmAsync(
            s9HcmCtx,
            s9HcmAcc,
            hcmAfterSydneyMidnight,
            () => s9HcmCtx.SaveChangesAsync(),
            (day, coinType, amount, grantedBy, reason, ct) =>
                SeasonSharedAccounts.SettleDailyOutboxAsync(env.SharedStore, null, env.S9Config, s9HcmAcc, day, coinType, amount, hcmAfterSydneyMidnight, grantedBy, reason, "s9", ct)).ConfigureAwait(false);
        var r3 = await s9DailyHcm.ClaimSeparateRealmAsync(
            s9HcmCtx,
            s9HcmAcc,
            hcmAfterHcmMidnight,
            () => s9HcmCtx.SaveChangesAsync(),
            (day, coinType, amount, grantedBy, reason, ct) =>
                SeasonSharedAccounts.SettleDailyOutboxAsync(env.SharedStore, null, env.S9Config, s9HcmAcc, day, coinType, amount, hcmAfterHcmMidnight, grantedBy, reason, "s9", ct)).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(r1.Status, Is.EqualTo("DailyApplied"), "First HCM 2026-11-18 claim should apply.");
            Assert.That(r2.Status, Is.EqualTo("AlreadyClaimed"), "After Sydney midnight but before HCM midnight must remain AlreadyClaimed.");
            Assert.That(r3.Status, Is.EqualTo("DailyApplied"), "After HCM midnight must roll over and apply 2026-11-19 bonus.");
        });
    }

    /// <summary>
    /// Major 3: When pre-existing case-duplicate accounts (<c>Bob</c> and <c>bob</c>) exist, game login, repository lookups,
    /// and canonical coin grants/updates must all fail closed with bilingual EN+VI messages instead of picking an arbitrary row.
    /// </summary>
    /// <returns>The async test task.</returns>
    [Test]
    public async Task Major3_CaseDuplicateLogins_LoginAndCanonicalCoinOperationsFailClosedWithBilingualNoticeAsync()
    {
        var env = await this.CreateTwoRealmEnvAsync("maj3").ConfigureAwait(false);
        await ExecuteNonQueryAsync(env.SharedConn, """DROP INDEX IF EXISTS data.ix_account_login_name_lower;""").ConfigureAwait(false);
        await InsertCaseDuplicatePairAsync(env.SharedConn, "Bob", "pwUpper", 100).ConfigureAwait(false);
        await InsertCaseDuplicatePairAsync(env.SharedConn, "bob", "pwLower", 200).ConfigureAwait(false);
        PostgresBootstrap.ResetCacheForTests();
        await PostgresBootstrap.EnsureSharedSchemaAsync(env.SharedConn, NullLogger.Instance).ConfigureAwait(false);

        var (s6Provider, s6Config) = await CreateMigratedRealmAsync(env.SharedConn).ConfigureAwait(false);

        // 1. Repository lookups must throw AccountLoginCaseConflictException (subclass of InvalidOperationException) with EN+VI message.
        using (var repoCtx = s6Provider.CreateNewPlayerContext(s6Config))
        {
            var authEx = Assert.CatchAsync(async () => await repoCtx.AuthenticateAsync("Bob", "pwUpper").ConfigureAwait(false));
            var loadEx = Assert.CatchAsync(async () => await repoCtx.GetAccountByLoginNameAsync("bob").ConfigureAwait(false));
            Assert.Multiple(() =>
            {
                Assert.That(authEx, Is.Not.Null);
                Assert.That(authEx!.Message, Does.Contain("rename").IgnoreCase);
                Assert.That(authEx.Message, Does.Contain("đổi tên").IgnoreCase);
                Assert.That(loadEx, Is.Not.Null);
                Assert.That(loadEx!.Message, Does.Contain("rename").IgnoreCase);
                Assert.That(loadEx.Message, Does.Contain("đổi tên").IgnoreCase);
            });
        }

        // 2. Game login must fail closed with ConnectionError and send bilingual EN+VI notice.
        var loginServer = new HNMO.LoginServer.LoginServer();
        using var gameContext = LoginTestSetup.CreateGameServerContext(s6Provider, loginServer, gameConfiguration: s6Config);
        var player = new LoginTestPlayer(gameContext);
        await gameContext.AddPlayerAsync(player).ConfigureAwait(false);
        await player.PlayerState.TryAdvanceToAsync(PlayerState.LoginScreen).ConfigureAwait(false);

        string? capturedNotice = null;
        Mock.Get(player.ViewPlugIns.GetPlugIn<IHnmoBanNoticeViewPlugIn>()!)
            .Setup(v => v.SendBanNoticeAsync(It.IsAny<string>()))
            .Callback<string>(json => capturedNotice = json)
            .Returns(ValueTask.CompletedTask);

        var action = new LoginAction(new BanManagerService(new InMemoryHnmoPlayerStateRowBackend()));
        await action.LoginAsync(player, "Bob", "pwUpper").ConfigureAwait(false);

        Mock.Get(player.ViewPlugIns.GetPlugIn<IShowLoginResultPlugIn>()!)
            .Verify(v => v.ShowLoginResultAsync(LoginResult.ConnectionError), Times.Once);
        Assert.That(capturedNotice, Is.Not.Null.And.Not.Empty);
        using (var noticeDoc = JsonDocument.Parse(capturedNotice!))
        {
            Assert.That(noticeDoc.RootElement.GetProperty("messageEn").GetString(), Does.Contain("rename").IgnoreCase);
            Assert.That(noticeDoc.RootElement.GetProperty("messageVi").GetString(), Does.Contain("đổi tên").IgnoreCase);
        }

        // 3. Canonical coin grants & PostgresSharedAccountStore operations must fail closed without touching either row.
        var cfgSource = new Mock<IDataSource<GameConfiguration>>();
        cfgSource.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(s6Config);
        var coinService = new CashShopCoinService(s6Provider, cfgSource.Object);

        var grantEx = Assert.CatchAsync(async () => await coinService.GrantAsync("Bob", CashShopCoinType.WCoinC, 50, "test", null, "admin").ConfigureAwait(false));
        var storeFindEx = Assert.CatchAsync(async () => await env.SharedStore.FindAsync("Bob").ConfigureAwait(false));
        var storeAddEx = Assert.CatchAsync(async () => await env.SharedStore.AddCoinsAsync("Bob", new CoinBalances(50, 0, 0)).ConfigureAwait(false));

        Assert.Multiple(() =>
        {
            Assert.That(grantEx, Is.Not.Null);
            Assert.That(grantEx!.Message, Does.Contain("rename").IgnoreCase);
            Assert.That(grantEx.Message, Does.Contain("đổi tên").IgnoreCase);
            Assert.That(storeFindEx, Is.Not.Null);
            Assert.That(storeAddEx, Is.Not.Null);
        });

        // 4. Website API must fail closed with 409 and bilingual EN+VI message.
        var webCtrl = CreateWebsiteController(s6Provider, s6Config, "Bob", env.SharedStore, realm: "s6");
        var webRes = await webCtrl.StateAsync(new("Bob", "pwUpper")).ConfigureAwait(false);
        Assert.That(webRes, Is.InstanceOf<ConflictObjectResult>());

        var bobUpperCoins = await GetExactLoginCoinsAsync(env.SharedConn, "Bob").ConfigureAwait(false);
        var bobLowerCoins = await GetExactLoginCoinsAsync(env.SharedConn, "bob").ConfigureAwait(false);
        Assert.That(bobUpperCoins.WCoinC, Is.EqualTo(100));
        Assert.That(bobLowerCoins.WCoinC, Is.EqualTo(200));
    }

    /// <summary>
    /// Minor 6: <see cref="WebsiteVipController.StateAsync"/> must remain strictly read-only so polling VIP state
    /// while a player is online in-game never settles or consumes pending canonical shared coin grants early.
    /// </summary>
    /// <returns>The async test task.</returns>
    [Test]
    public async Task Minor6_WebsiteVipState_WhenOnline_IsReadOnlyAndDoesNotSettlePendingCanonicalGrantsAsync()
    {
        var env = await this.CreateTwoRealmEnvAsync("min6").ConfigureAwait(false);
        const string login = "vipmin6";
        var (canonId, _) = await SeedMirroredAccountAsync(env.SharedConn, env.S9Provider, env.S9Config, login, wCoinC: 500).ConfigureAwait(false);

        // Insert a pending grant in canonical hnmo while the player is online in-game.
        await using (var conn = new NpgsqlConnection(env.SharedConn))
        {
            await conn.OpenAsync().ConfigureAwait(false);
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                INSERT INTO data."CashShopCoinGrant" ("Id", "AccountId", "Reference", "CoinType", "Amount", "Reason", "GrantedBy", "CreatedAt", "AppliedAt")
                VALUES (@id, @acc, @ref, 0, 100, 'topup', 'admin', @now, NULL);
                """;
            cmd.Parameters.AddWithValue("id", GuidV7.NewGuid());
            cmd.Parameters.AddWithValue("acc", canonId);
            cmd.Parameters.AddWithValue("ref", $"pending-online-{Guid.NewGuid():N}");
            cmd.Parameters.AddWithValue("now", NowUtc);
            await cmd.ExecuteNonQueryAsync().ConfigureAwait(false);
        }

        SharedAccountStore.Current = env.SharedStore;
        Environment.SetEnvironmentVariable(SharedCoinRealm.EnvironmentVariableName, "s9");
        var ctrl = CreateWebsiteControllerWithOnlineStatus(env.S9Provider, env.S9Config, login, env.SharedStore, reserved: false, realm: "s9");

        var state = Content(await ctrl.StateAsync(new(login, "secret")).ConfigureAwait(false));
        Assert.That(state.GetProperty("enabled").GetBoolean(), Is.True);

        var canonAfter = await GetCanonicalCoinsAsync(env.SharedConn, login).ConfigureAwait(false);
        var pendingCanonCount = await CountPendingRealmGrantsAsync(env.SharedConn, canonId, "pending-online-%").ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(canonAfter.WCoinC, Is.EqualTo(500), "Online StateAsync must not settle pending canonical grants into balance.");
            Assert.That(pendingCanonCount, Is.EqualTo(1), "Pending canonical grant must remain AppliedAt IS NULL for the online session.");
        });
    }

    /// <summary>
    /// Open Question 7: Confirms that separate realm processes maintain independent in-memory <see cref="HNMO.LoginServer.LoginServer"/>
    /// instances (no cross-realm single-session lock), while concurrent canonical coin operations across simultaneous sessions
    /// serialize under PostgreSQL row locks (<c>FOR UPDATE</c>) + 2PC without double-spending or lost updates.
    /// </summary>
    /// <returns>The async test task.</returns>
    [Test]
    public async Task Q7_SimultaneousRealms_SerializeCanonicalCoinsWithoutDoubleSpendOrLostUpdateAsync()
    {
        var env = await this.CreateTwoRealmEnvAsync("q7", includeArena: true).ConfigureAwait(false);
        const string contentionLogin = "vipq7a";
        const string additiveLogin = "vipq7b";
        await SeedMirroredAccountAsync(env.SharedConn, env.S9Provider, env.S9Config, contentionLogin, wCoinC: 300).ConfigureAwait(false);
        await SeedShadowOnlyAsync(env.ArenaProvider!, env.ArenaConfig!, contentionLogin, env.SharedConn).ConfigureAwait(false);
        await SeedMirroredAccountAsync(env.SharedConn, env.S9Provider, env.S9Config, additiveLogin, wCoinC: 300).ConfigureAwait(false);
        await SeedShadowOnlyAsync(env.ArenaProvider!, env.ArenaConfig!, additiveLogin, env.SharedConn).ConfigureAwait(false);

        // 1. Separate LoginServer instances (S6.3 process vs S9 process) admit the same account concurrently.
        var s6LoginServer = new HNMO.LoginServer.LoginServer();
        var s9LoginServer = new HNMO.LoginServer.LoginServer();
        Assert.That(await s6LoginServer.TryLoginAsync(contentionLogin, 0).ConfigureAwait(false), Is.True);
        Assert.That(await s9LoginServer.TryLoginAsync(contentionLogin, 0).ConfigureAwait(false), Is.True);

        // 2. Concurrent S6.3 atomic canonical debit (-200) vs S9 coordinated spend (-200) on WCoinC = 300: only one wins!
        var gate1 = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var s6Task = Task.Run(async () =>
        {
            await gate1.Task.ConfigureAwait(false);
            var after = await env.SharedStore.AddCoinsAsync(contentionLogin, new CoinBalances(-200, 0, 0)).ConfigureAwait(false);
            return after is not null;
        });
        var s9Task = Task.Run(async () =>
        {
            await gate1.Task.ConfigureAwait(false);
            using var ctx = env.S9Provider.CreateNewPlayerContext(env.S9Config);
            var acc = (await ctx.GetAccountByLoginNameAsync(contentionLogin).ConfigureAwait(false))!;
            var res = await SharedCoinCoordinator.ExecuteAsync(
                env.SharedStore,
                ctx,
                () => env.S9Provider.CreateNewPlayerContext(env.S9Config),
                acc,
                Guid.NewGuid(),
                new CoinBalances(-200, 0, 0),
                "q7-s9",
                "game",
                "q7-h1",
                "s9",
                NullLogger.Instance).ConfigureAwait(false);
            return res.Outcome == SharedCoinCommitOutcome.Committed;
        });
        gate1.SetResult();
        var results1 = await Task.WhenAll(s6Task, s9Task).ConfigureAwait(false);
        var canonAfterContention = await GetCanonicalCoinsAsync(env.SharedConn, contentionLogin).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(results1.Count(x => x), Is.EqualTo(1), "Exactly one -200 debit must succeed against 300 canonical WCoinC.");
            Assert.That(canonAfterContention.WCoinC, Is.EqualTo(100), "Canonical balance must remain exact at 100.");
        });

        // 3. Concurrent affordable spends (-100 S9 + -100 Arena on 300 WCoinC): both commit cleanly, zero lost update.
        var gate2 = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var tS9 = Task.Run(async () =>
        {
            await gate2.Task.ConfigureAwait(false);
            using var ctx = env.S9Provider.CreateNewPlayerContext(env.S9Config);
            var acc = (await ctx.GetAccountByLoginNameAsync(additiveLogin).ConfigureAwait(false))!;
            var res = await SharedCoinCoordinator.ExecuteAsync(
                env.SharedStore,
                ctx,
                () => env.S9Provider.CreateNewPlayerContext(env.S9Config),
                acc,
                Guid.NewGuid(),
                new CoinBalances(-100, 0, 0),
                "q7-s9-add",
                "game",
                "q7-h2",
                "s9",
                NullLogger.Instance).ConfigureAwait(false);
            return res.Outcome == SharedCoinCommitOutcome.Committed;
        });
        var tArena = Task.Run(async () =>
        {
            await gate2.Task.ConfigureAwait(false);
            using var ctx = env.ArenaProvider!.CreateNewPlayerContext(env.ArenaConfig!);
            var acc = (await ctx.GetAccountByLoginNameAsync(additiveLogin).ConfigureAwait(false))!;
            var res = await SharedCoinCoordinator.ExecuteAsync(
                env.SharedStore,
                ctx,
                () => env.ArenaProvider.CreateNewPlayerContext(env.ArenaConfig!),
                acc,
                Guid.NewGuid(),
                new CoinBalances(-100, 0, 0),
                "q7-arena-add",
                "game",
                "q7-h3",
                "arena",
                NullLogger.Instance).ConfigureAwait(false);
            return res.Outcome == SharedCoinCommitOutcome.Committed;
        });
        gate2.SetResult();
        var results2 = await Task.WhenAll(tS9, tArena).ConfigureAwait(false);
        var canonAfterAdditive = await GetCanonicalCoinsAsync(env.SharedConn, additiveLogin).ConfigureAwait(false);

        TestContext.Progress.WriteLine($"[Q7] contention canon={canonAfterContention.WCoinC}, additive canon={canonAfterAdditive.WCoinC}");
        Assert.Multiple(() =>
        {
            Assert.That(results2, Is.All.True, "Both affordable cross-realm debits must commit.");
            Assert.That(canonAfterAdditive.WCoinC, Is.EqualTo(100), "Concurrent S9 + Arena debits must not lose an update.");
        });
    }

    private sealed class LostCommitAndFailingVerificationProvider(IPersistenceContextProvider inner) : IPersistenceContextProvider
    {
        public bool ArmFault { get; set; }

        public bool VerificationPhase { get; set; }

        public IRepositoryProvider RepositoryProvider => inner.RepositoryProvider;

        public IContext CreateNewContext() => inner.CreateNewContext();

        public IContext CreateNewContext(GameConfiguration gameConfiguration) => inner.CreateNewContext(gameConfiguration);

        public IPlayerContext CreateNewPlayerContext(GameConfiguration gameConfiguration)
        {
            var real = inner.CreateNewPlayerContext(gameConfiguration);
            var proxy = DispatchProxy.Create<IPlayerContext, FaultingContextProxy>();
            var handler = (FaultingContextProxy)(object)proxy;
            handler.Inner = real;
            handler.Owner = this;
            return proxy;
        }

        public IConfigurationContext CreateNewConfigurationContext() => inner.CreateNewConfigurationContext();

        public IContext CreateNewTradeContext() => inner.CreateNewTradeContext();

        public IFriendServerContext CreateNewFriendServerContext() => inner.CreateNewFriendServerContext();

        public IGuildServerContext CreateNewGuildContext() => inner.CreateNewGuildContext();

        public IContext CreateNewTypedContext(Type editType, bool useCache, GameConfiguration? gameConfiguration = null)
            => inner.CreateNewTypedContext(editType, useCache, gameConfiguration);
    }

    private class FaultingContextProxy : DispatchProxy
    {
        public IPlayerContext Inner { get; set; } = null!;

        public LostCommitAndFailingVerificationProvider Owner { get; set; } = null!;

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            if (targetMethod is null)
            {
                throw new MissingMethodException();
            }

            if (this.Owner.ArmFault && targetMethod.Name == nameof(IPlayerContext.SaveChangesWithAssetOperationAsync))
            {
                return this.CommitThenThrowAsync((AssetOperationRequest)args![0]!, (CancellationToken)args[1]!);
            }

            if (this.Owner.VerificationPhase && targetMethod.Name == nameof(IPlayerContext.GetAssetOperationAsync))
            {
                return ValueTask.FromException<AssetOperation?>(new InvalidOperationException("Simulated verification read failure after lost commit answer."));
            }

            try
            {
                return targetMethod.Invoke(this.Inner, args);
            }
            catch (TargetInvocationException ex) when (ex.InnerException is not null)
            {
                ExceptionDispatchInfo.Capture(ex.InnerException).Throw();
                throw;
            }
        }

        private async ValueTask<AssetCommitStatus> CommitThenThrowAsync(AssetOperationRequest request, CancellationToken ct)
        {
            _ = await this.Inner.SaveChangesWithAssetOperationAsync(request, ct).ConfigureAwait(false);
            this.Owner.VerificationPhase = true;
            throw new IOException("Simulated lost commit answer after local DB commit.");
        }
    }

    private static async Task InsertCaseDuplicatePairAsync(string sharedConn, string loginName, string password, int wCoinC)
    {
        var hash = BCrypt.Net.BCrypt.HashPassword(password, 4);
        await using var conn = new NpgsqlConnection(sharedConn);
        await conn.OpenAsync().ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO data."Account" ("Id", "LoginName", "PasswordHash", "SecurityCode", "EMail", "RegistrationDate", "State", "TimeZone", "IsVaultExtended", "IsTemplate", "IsBot", "IsNetworkObservationActive", "VaultPassword", "WCoinC", "WCoinP", "GoblinPoints")
            VALUES (@id, @login, @hash, '', '', @now, 0, 0, false, false, false, false, '', @c, 0, 0);
            """;
        cmd.Parameters.AddWithValue("id", GuidV7.NewGuid());
        cmd.Parameters.AddWithValue("login", loginName);
        cmd.Parameters.AddWithValue("hash", hash);
        cmd.Parameters.AddWithValue("now", NowUtc);
        cmd.Parameters.AddWithValue("c", wCoinC);
        await cmd.ExecuteNonQueryAsync().ConfigureAwait(false);
    }

    private static async Task<CoinBalances> GetExactLoginCoinsAsync(string connStr, string exactLogin)
    {
        await using var conn = new NpgsqlConnection(connStr);
        await conn.OpenAsync().ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT \"WCoinC\", \"WCoinP\", \"GoblinPoints\" FROM data.\"Account\" WHERE \"LoginName\" = @login;";
        cmd.Parameters.AddWithValue("login", exactLogin);
        await using var reader = await cmd.ExecuteReaderAsync().ConfigureAwait(false);
        Assert.That(await reader.ReadAsync().ConfigureAwait(false), Is.True);
        return new CoinBalances(reader.GetInt32(0), reader.GetInt32(1), reader.GetInt32(2));
    }

    private static WebsiteVipController CreateWebsiteControllerWithOnlineStatus(
        IPersistenceContextProvider persistence,
        GameConfiguration config,
        string login,
        ISharedAccountStore sharedStore,
        bool reserved,
        string? realm = null)
    {
        var configs = new Mock<IDataSource<GameConfiguration>>();
        configs.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(config);
        var loginServer = new Mock<ILoginServer>();
        loginServer.Setup(l => l.TryReserveAccountAsync(login, It.IsAny<int>())).ReturnsAsync(reserved);
        loginServer.Setup(l => l.ReleaseAccountReservationAsync(login, It.IsAny<int>())).Returns(ValueTask.CompletedTask);
        var sharedPersistence = sharedStore as ISharedPersistenceContextProvider;
        return new WebsiteVipController(
            persistence,
            configs.Object,
            loginServer.Object,
            NullLogger<WebsiteVipController>.Instance,
            VipStateStore.CreateInMemory(),
            new FixedClock(),
            sharedPersistence,
            realm)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() },
        };
    }

    private static WebsiteVipController CreateWebsiteController(
        IPersistenceContextProvider persistence,
        GameConfiguration config,
        string login,
        ISharedAccountStore? sharedStore,
        string? realm = null)
    {
        var configs = new Mock<IDataSource<GameConfiguration>>();
        configs.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(config);
        var loginServer = new Mock<ILoginServer>();
        loginServer.Setup(l => l.TryReserveAccountAsync(login, It.IsAny<int>())).ReturnsAsync(true);
        loginServer.Setup(l => l.ReleaseAccountReservationAsync(login, It.IsAny<int>())).Returns(ValueTask.CompletedTask);
        var sharedPersistence = sharedStore as ISharedPersistenceContextProvider;
        return new WebsiteVipController(
            persistence,
            configs.Object,
            loginServer.Object,
            NullLogger<WebsiteVipController>.Instance,
            VipStateStore.CreateInMemory(),
            new FixedClock(),
            sharedPersistence,
            realm)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() },
        };
    }

    private static JsonElement Content(IActionResult result)
    {
        Assert.That(result, Is.InstanceOf<ContentResult>(), $"Expected JSON ContentResult, got {result.GetType().Name}");
        using var json = JsonDocument.Parse(((ContentResult)result).Content!);
        return json.RootElement.Clone();
    }

    private static (int LevelId, int Days, string OfferToken) GetFirstOffer(JsonElement state)
    {
        var offer = state.GetProperty("offers")[0];
        return (offer.GetProperty("levelId").GetInt32(), offer.GetProperty("days").GetInt32(), offer.GetProperty("offerToken").GetString()!);
    }

    private static async Task<(Guid CanonicalId, Guid ShadowId)> SeedMirroredAccountAsync(
        string sharedConn,
        ExplicitDbPersistenceProvider realmProvider,
        GameConfiguration realmConfig,
        string login,
        int wCoinC,
        int? realmWCoinCOverride = null)
    {
        var canonId = GuidV7.NewGuid();
        var hash = BCrypt.Net.BCrypt.HashPassword("secret", 4);
        await using (var conn = new NpgsqlConnection(sharedConn))
        {
            await conn.OpenAsync().ConfigureAwait(false);
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                INSERT INTO data."Account" ("Id", "LoginName", "PasswordHash", "SecurityCode", "EMail", "RegistrationDate", "State", "TimeZone", "IsVaultExtended", "IsTemplate", "IsBot", "IsNetworkObservationActive", "VaultPassword", "WCoinC", "WCoinP", "GoblinPoints")
                VALUES (@id, @login, @hash, '', '', @now, 0, 0, false, false, false, false, '', @c, 0, 0);
                """;
            cmd.Parameters.AddWithValue("id", canonId);
            cmd.Parameters.AddWithValue("login", login);
            cmd.Parameters.AddWithValue("hash", hash);
            cmd.Parameters.AddWithValue("now", NowUtc);
            cmd.Parameters.AddWithValue("c", wCoinC);
            await cmd.ExecuteNonQueryAsync().ConfigureAwait(false);
        }

        using var realmCtx = realmProvider.CreateNewPlayerContext(realmConfig);
        var shadow = realmCtx.CreateNew<Account>();
        shadow.LoginName = login;
        shadow.PasswordHash = hash;
        shadow.RegistrationDate = NowUtc;
        shadow.Vault = realmCtx.CreateNew<ItemStorage>();
        shadow.WCoinC = realmWCoinCOverride ?? wCoinC;
        await realmCtx.SaveChangesAsync().ConfigureAwait(false);
        return (canonId, shadow.GetId());
    }

    private static async Task SeedShadowOnlyAsync(
        ExplicitDbPersistenceProvider realmProvider,
        GameConfiguration realmConfig,
        string login,
        string sharedConn)
    {
        var shared = await new PostgresSharedAccountStore(sharedConn).FindAsync(login).ConfigureAwait(false);
        using var realmCtx = realmProvider.CreateNewPlayerContext(realmConfig);
        var shadow = realmCtx.CreateNew<Account>();
        shadow.LoginName = shared!.LoginName;
        shadow.PasswordHash = shared.PasswordHash;
        shadow.RegistrationDate = NowUtc;
        shadow.Vault = realmCtx.CreateNew<ItemStorage>();
        shared.Coins.ApplyTo(shadow);
        await realmCtx.SaveChangesAsync().ConfigureAwait(false);
    }

    private async Task<Player> CreateOnlinePlayerAsync(IPersistenceContextProvider provider, GameConfiguration config, string login)
    {
        var mapInit = new MapInitializer(config, NullLogger<MapInitializer>.Instance, NullDropGenerator.Instance, null);
        var plugInManager = new PlugInManager([], NullLoggerFactory.Instance, null, null);
        var gameContext = new GameContext(config, provider, mapInit, NullLoggerFactory.Instance, plugInManager, NullDropGenerator.Instance, new ConfigurationChangeMediator());
        gameContext.FeaturePlugIns.AddPlugIn(new CashShopFeaturePlugIn(), true);
        mapInit.PlugInManager = gameContext.PlugInManager;
        mapInit.PathFinderPool = gameContext.PathFinderPool;

        var player = await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);
        var account = (await player.PersistenceContext.GetAccountByLoginNameAsync(login).ConfigureAwait(false))!;
        player.Account = account;
        return player;
    }

    private async Task<(
        string SharedConn,
        string S9Conn,
        string? ArenaConn,
        PostgresSharedAccountStore SharedStore,
        ExplicitDbPersistenceProvider S9Provider,
        GameConfiguration S9Config,
        ExplicitDbPersistenceProvider? ArenaProvider,
        GameConfiguration? ArenaConfig)> CreateTwoRealmEnvAsync(string suffix, bool includeArena = false)
    {
        var sharedDb = $"hnmo_vip_s_{suffix}_{Guid.NewGuid():N}"[..24];
        var s9Db = $"hnmo_vip_9_{suffix}_{Guid.NewGuid():N}"[..24];
        this._createdDatabases.Add(sharedDb);
        this._createdDatabases.Add(s9Db);
        await ExecuteNonQueryAsync(this._maintenanceConnString, $"CREATE DATABASE \"{sharedDb}\";").ConfigureAwait(false);
        await ExecuteNonQueryAsync(this._maintenanceConnString, $"CREATE DATABASE \"{s9Db}\";").ConfigureAwait(false);

        var sharedConn = this.BuildDbConn(sharedDb);
        var s9Conn = this.BuildDbConn(s9Db);
        var sharedStore = new PostgresSharedAccountStore(sharedConn, NullLoggerFactory.Instance);
        await sharedStore.EnsureSharedSchemaMigratedAsync().ConfigureAwait(false);

        var (s9Provider, s9Config) = await CreateMigratedRealmAsync(s9Conn).ConfigureAwait(false);
        string? arenaConn = null;
        ExplicitDbPersistenceProvider? arenaProvider = null;
        GameConfiguration? arenaConfig = null;
        if (includeArena)
        {
            var arenaDb = $"hnmo_vip_a_{suffix}_{Guid.NewGuid():N}"[..24];
            this._createdDatabases.Add(arenaDb);
            await ExecuteNonQueryAsync(this._maintenanceConnString, $"CREATE DATABASE \"{arenaDb}\";").ConfigureAwait(false);
            arenaConn = this.BuildDbConn(arenaDb);
            (arenaProvider, arenaConfig) = await CreateMigratedRealmAsync(arenaConn).ConfigureAwait(false);
        }

        return (sharedConn, s9Conn, arenaConn, sharedStore, s9Provider, s9Config, arenaProvider, arenaConfig);
    }

    private static async Task<(ExplicitDbPersistenceProvider Provider, GameConfiguration Config)> CreateMigratedRealmAsync(string connStr)
    {
        await using (var migration = new EntityDataContext { ConnectionStringOverride = connStr })
        {
            await migration.Database.MigrateAsync().ConfigureAwait(false);
        }

        await PostgresBootstrap.EnsureSharedSchemaAsync(connStr).ConfigureAwait(false);

        var provider = new ExplicitDbPersistenceProvider(connStr);
        using (var setup = provider.CreateNewContext())
        {
            var config = setup.CreateNew<GameConfiguration>();
            foreach (var attr in new[] { Stats.IsVip, Stats.BonusExperienceRate, Stats.MoneyAmountRate })
            {
                config.Attributes.Add(setup.CreateNew<AttributeDefinition>(attr.Id, attr.Designation, attr.Description));
            }

            var map = setup.CreateNew<GameMapDefinition>();
            map.Number = 0;
            map.Name = "Lorencia";
            map.TerrainData = new byte[ushort.MaxValue + 3];
            config.Maps.Add(map);
            config.MaximumPartySize = 5;
            config.RecoveryInterval = int.MaxValue;
            config.MaximumInventoryMoney = int.MaxValue;
            config.ItemDropDuration = TimeSpan.FromMinutes(1);

            var vip = setup.CreateNew<PlugInConfiguration>();
            vip.TypeId = typeof(VipPlugIn).GUID;
            vip.IsActive = true;
            vip.CustomConfiguration = JsonSerializer.Serialize(new VipConfiguration { Enabled = true });
            config.PlugInConfigurations.Add(vip);

            var cashShop = setup.CreateNew<PlugInConfiguration>();
            cashShop.TypeId = typeof(CashShopFeaturePlugIn).GUID;
            cashShop.IsActive = true;
            config.PlugInConfigurations.Add(cashShop);

            await setup.SaveChangesAsync().ConfigureAwait(false);
        }

        IDataSource<GameConfiguration> ds = new GameConfigurationDataSource(NullLogger<GameConfigurationDataSource>.Instance, provider);
        var loaded = await ds.GetOwnerAsync(Guid.Empty, CancellationToken.None).ConfigureAwait(false);
        return (provider, loaded);
    }

    private string BuildDbConn(string db)
        => new NpgsqlConnectionStringBuilder(this._baseConnString) { Database = db, Pooling = false, CommandTimeout = 60 }.ConnectionString;

    private static async Task<CoinBalances> GetCanonicalCoinsAsync(string connStr, string login)
    {
        await using var conn = new NpgsqlConnection(connStr);
        await conn.OpenAsync().ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT \"WCoinC\", \"WCoinP\", \"GoblinPoints\" FROM data.\"Account\" WHERE lower(\"LoginName\") = lower(@login) LIMIT 1;";
        cmd.Parameters.AddWithValue("login", login);
        await using var reader = await cmd.ExecuteReaderAsync().ConfigureAwait(false);
        Assert.That(await reader.ReadAsync().ConfigureAwait(false), Is.True, $"Missing account {login}");
        return new CoinBalances(reader.GetInt32(0), reader.GetInt32(1), reader.GetInt32(2));
    }

    private static Task<CoinBalances> GetRealmCoinsAsync(string connStr, string login) => GetCanonicalCoinsAsync(connStr, login);

    private static async Task<int> CountCoinGrantsAsync(string connStr, Guid accountId, string referenceLike)
    {
        await using var conn = new NpgsqlConnection(connStr);
        await conn.OpenAsync().ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT count(*)::int FROM data.\"CashShopCoinGrant\" WHERE \"AccountId\" = @id AND \"Reference\" LIKE @ref;";
        cmd.Parameters.AddWithValue("id", accountId);
        cmd.Parameters.AddWithValue("ref", referenceLike);
        return Convert.ToInt32(await cmd.ExecuteScalarAsync().ConfigureAwait(false), System.Globalization.CultureInfo.InvariantCulture);
    }

    private static async Task<int> CountPendingRealmGrantsAsync(string connStr, Guid accountId, string referenceLike)
    {
        await using var conn = new NpgsqlConnection(connStr);
        await conn.OpenAsync().ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT count(*)::int FROM data.\"CashShopCoinGrant\" WHERE \"AccountId\" = @id AND \"Reference\" LIKE @ref AND \"AppliedAt\" IS NULL;";
        cmd.Parameters.AddWithValue("id", accountId);
        cmd.Parameters.AddWithValue("ref", referenceLike);
        return Convert.ToInt32(await cmd.ExecuteScalarAsync().ConfigureAwait(false), System.Globalization.CultureInfo.InvariantCulture);
    }

    private static async Task<int> CountAssetOperationsAsync(string connStr, Guid opId)
    {
        await using var conn = new NpgsqlConnection(connStr);
        await conn.OpenAsync().ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT count(*)::int FROM data.\"AssetOperation\" WHERE \"Id\" = @id;";
        cmd.Parameters.AddWithValue("id", opId);
        return Convert.ToInt32(await cmd.ExecuteScalarAsync().ConfigureAwait(false), System.Globalization.CultureInfo.InvariantCulture);
    }

    private static async Task<int> CountActiveVipGrantsAsync(string connStr, string login)
    {
        await using var conn = new NpgsqlConnection(connStr);
        await conn.OpenAsync().ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT count(*)::int
            FROM data."AccountAttributeGrant" g
            JOIN data."Account" a ON a."Id" = g."AccountId"
            WHERE lower(a."LoginName") = lower(@login) AND g."ValidUntil" > @now;
            """;
        cmd.Parameters.AddWithValue("login", login);
        cmd.Parameters.AddWithValue("now", NowUtc);
        return Convert.ToInt32(await cmd.ExecuteScalarAsync().ConfigureAwait(false), System.Globalization.CultureInfo.InvariantCulture);
    }

    private static async Task ExecuteNonQueryAsync(string connStr, string sql)
    {
        await using var conn = new NpgsqlConnection(connStr);
        await conn.OpenAsync().ConfigureAwait(false);
        await using var cmd = new NpgsqlCommand(sql, conn);
        await cmd.ExecuteNonQueryAsync().ConfigureAwait(false);
    }

    private static int FindFreeTcpPort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }

    private static void RunTool(string binDir, string toolName, params string[] args)
    {
        var exe = Path.Combine(binDir, OperatingSystem.IsWindows() ? $"{toolName}.exe" : toolName);
        using var process = Process.Start(new ProcessStartInfo(exe, args)
        {
            UseShellExecute = false,
            RedirectStandardOutput = false,
            RedirectStandardError = false,
            CreateNoWindow = true,
        }) ?? throw new InvalidOperationException($"Failed to start {exe}.");
        if (!process.WaitForExit(300_000))
        {
            try { process.Kill(entireProcessTree: true); } catch { }
            throw new TimeoutException($"{toolName} timed out after 300s.");
        }

        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException($"{toolName} exited {process.ExitCode}.");
        }
    }

    private sealed class FixedClock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(NowUtc);
    }

    private sealed class NoopAsyncDisposable : IAsyncDisposable
    {
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed class NonCoordinatedSharedStore(PostgresSharedAccountStore inner) : ISharedAccountStore, ISharedPersistenceContextProvider
    {
        public IPlayerContext CreateNewPlayerContext(GameConfiguration gameConfiguration) => inner.CreateNewPlayerContext(gameConfiguration);

        public ValueTask<SharedAccount?> FindAsync(string loginName, CancellationToken cancellationToken = default) => inner.FindAsync(loginName, cancellationToken);

        public ValueTask<CoinBalances?> AddCoinsAsync(string loginName, CoinBalances change, CancellationToken cancellationToken = default) => inner.AddCoinsAsync(loginName, change, cancellationToken);

        public ValueTask<(CoinBalances Before, CoinBalances After)?> AddCoinsAndReportAsync(string loginName, CoinBalances change, CancellationToken cancellationToken = default) => inner.AddCoinsAndReportAsync(loginName, change, cancellationToken);

        public ValueTask<SharedCoinGrantApplyResult?> ApplyPendingGrantsAsync(string loginName, DateTime nowUtc, CancellationToken cancellationToken = default) => inner.ApplyPendingGrantsAsync(loginName, nowUtc, cancellationToken);

        public ValueTask<bool> SetAccountStateAsync(string loginName, AccountState state, CancellationToken cancellationToken = default) => inner.SetAccountStateAsync(loginName, state, cancellationToken);

        public ValueTask<bool> SetAccountLanguageAsync(string loginName, string languageIsoCode, CancellationToken cancellationToken = default) => inner.SetAccountLanguageAsync(loginName, languageIsoCode, cancellationToken);
    }

    private sealed class ToggleFailingSharedStore(PostgresSharedAccountStore inner) : ICoordinatedSharedCoinStore, ISharedPersistenceContextProvider
    {
        public bool FailWrites { get; set; }

        public IPlayerContext CreateNewPlayerContext(GameConfiguration gameConfiguration)
        {
            var real = inner.CreateNewPlayerContext(gameConfiguration);
            if (!this.FailWrites)
            {
                return real;
            }

            var proxy = DispatchProxy.Create<IPlayerContext, FailingWritePlayerContextProxy>();
            ((FailingWritePlayerContextProxy)(object)proxy).Inner = real;
            return proxy;
        }

        public ValueTask<SharedAccount?> FindAsync(string loginName, CancellationToken cancellationToken = default)
            => inner.FindAsync(loginName, cancellationToken);

        public ValueTask<CoinBalances?> AddCoinsAsync(string loginName, CoinBalances change, CancellationToken cancellationToken = default)
            => this.FailWrites ? ValueTask.FromException<CoinBalances?>(new InvalidOperationException("Simulated canonical shared write outage.")) : inner.AddCoinsAsync(loginName, change, cancellationToken);

        public ValueTask<(CoinBalances Before, CoinBalances After)?> AddCoinsAndReportAsync(string loginName, CoinBalances change, CancellationToken cancellationToken = default)
            => this.FailWrites ? ValueTask.FromException<(CoinBalances, CoinBalances)?>(new InvalidOperationException("Simulated canonical shared write outage.")) : inner.AddCoinsAndReportAsync(loginName, change, cancellationToken);

        public ValueTask<SharedCoinGrantApplyResult?> ApplyPendingGrantsAsync(string loginName, DateTime nowUtc, CancellationToken cancellationToken = default)
            => this.FailWrites ? ValueTask.FromException<SharedCoinGrantApplyResult?>(new InvalidOperationException("Simulated canonical shared write outage.")) : inner.ApplyPendingGrantsAsync(loginName, nowUtc, cancellationToken);

        public ValueTask<SharedDailyOutboxResult?> EnqueueAndApplyKeyedDailyGrantAsync(string loginName, string hostDay, CashShopCoinType coinType, int amount, DateTime nowUtc, string? grantedBy, string? reason, string? realm = null, CancellationToken cancellationToken = default)
            => this.FailWrites ? ValueTask.FromException<SharedDailyOutboxResult?>(new InvalidOperationException("Simulated canonical shared write outage.")) : inner.EnqueueAndApplyKeyedDailyGrantAsync(loginName, hostDay, coinType, amount, nowUtc, grantedBy, reason, realm, cancellationToken);

        public ValueTask<bool> SetAccountStateAsync(string loginName, AccountState state, CancellationToken cancellationToken = default)
            => inner.SetAccountStateAsync(loginName, state, cancellationToken);

        public ValueTask<bool> SetAccountLanguageAsync(string loginName, string languageIsoCode, CancellationToken cancellationToken = default)
            => inner.SetAccountLanguageAsync(loginName, languageIsoCode, cancellationToken);

        public ValueTask<PreparedCoinTransaction?> BeginPreparedCoinChangeAsync(string loginName, CoinBalances change, string gid, long operationLockKey, CancellationToken cancellationToken = default)
            => this.FailWrites ? ValueTask.FromException<PreparedCoinTransaction?>(new InvalidOperationException("Simulated canonical shared prepare outage.")) : inner.BeginPreparedCoinChangeAsync(loginName, change, gid, operationLockKey, cancellationToken);

        public ValueTask CommitPreparedAsync(string gid, CancellationToken cancellationToken = default)
            => this.FailWrites ? ValueTask.FromException(new InvalidOperationException("Simulated canonical commit outage.")) : inner.CommitPreparedAsync(gid, cancellationToken);

        public ValueTask RollbackPreparedAsync(string gid, CancellationToken cancellationToken = default)
            => inner.RollbackPreparedAsync(gid, cancellationToken);

        public ValueTask<IReadOnlyList<string>> ListPreparedTransactionsAsync(string realmId, CancellationToken cancellationToken = default)
            => inner.ListPreparedTransactionsAsync(realmId, cancellationToken);

        public ValueTask<IAsyncDisposable?> TryAcquireRecoveryLockAsync(string realmId, CancellationToken cancellationToken = default)
            => inner.TryAcquireRecoveryLockAsync(realmId, cancellationToken);

        public ValueTask<IAsyncDisposable?> TryLockOperationAsync(long operationLockKey, CancellationToken cancellationToken = default)
            => inner.TryLockOperationAsync(operationLockKey, cancellationToken);
    }

    private class FailingWritePlayerContextProxy : DispatchProxy
    {
        public IPlayerContext Inner { get; set; } = null!;

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            if (targetMethod is null)
            {
                throw new MissingMethodException();
            }

            if (targetMethod.Name == nameof(IContext.SaveChangesAsync))
            {
                return ValueTask.FromException<bool>(new InvalidOperationException("Simulated canonical shared write outage."));
            }

            if (targetMethod.Name == nameof(IPlayerContext.SaveChangesWithAssetOperationAsync))
            {
                return ValueTask.FromException<AssetCommitStatus>(new InvalidOperationException("Simulated canonical shared write outage."));
            }

            try
            {
                return targetMethod.Invoke(this.Inner, args);
            }
            catch (TargetInvocationException ex) when (ex.InnerException is not null)
            {
                ExceptionDispatchInfo.Capture(ex.InnerException).Throw();
                throw;
            }
        }
    }

    private sealed class ExplicitDbPersistenceProvider(string connStr) : IPersistenceContextProvider
    {
        private readonly CacheAwareRepositoryProvider _repositoryProvider = new(NullLoggerFactory.Instance, null);

        public IRepositoryProvider RepositoryProvider => this._repositoryProvider;

        public IContext CreateNewContext()
        {
            var repo = new NonCachingRepositoryProvider(NullLoggerFactory.Instance, null, null, this._repositoryProvider.ContextStack);
            return new EntityFrameworkContext(new EntityDataContext { ConnectionStringOverride = connStr }, NullLoggerFactory.Instance, repo, true, null);
        }

        public IContext CreateNewContext(GameConfiguration gameConfiguration)
            => new CachingEntityFrameworkContext(
                new EntityDataContext
                {
                    ConnectionStringOverride = connStr,
                    CurrentGameConfiguration = gameConfiguration as HNMO.Persistence.EntityFramework.Model.GameConfiguration,
                },
                this._repositoryProvider,
                null,
                NullLoggerFactory.Instance.CreateLogger<CachingEntityFrameworkContext>());

        public IPlayerContext CreateNewPlayerContext(GameConfiguration gameConfiguration)
            => new PlayerContext(
                new AccountContext
                {
                    ConnectionStringOverride = connStr,
                    CurrentGameConfiguration = gameConfiguration as HNMO.Persistence.EntityFramework.Model.GameConfiguration,
                },
                this._repositoryProvider,
                NullLoggerFactory.Instance.CreateLogger<PlayerContext>());

        public IConfigurationContext CreateNewConfigurationContext()
            => throw new NotSupportedException();

        public IContext CreateNewTradeContext()
            => throw new NotSupportedException();

        public IFriendServerContext CreateNewFriendServerContext()
            => throw new NotSupportedException();

        public IGuildServerContext CreateNewGuildContext()
            => throw new NotSupportedException();

        public IContext CreateNewTypedContext(Type editType, bool useCache, GameConfiguration? gameConfiguration = null)
        {
            var dbContext = TypedContext.Create(editType);
            dbContext.ConnectionStringOverride = connStr;
            dbContext.CurrentGameConfiguration = gameConfiguration as HNMO.Persistence.EntityFramework.Model.GameConfiguration;
            if (useCache)
            {
                return new CachingEntityFrameworkContext(dbContext, this._repositoryProvider, null, NullLoggerFactory.Instance.CreateLogger<CachingEntityFrameworkContext>());
            }

            var repo = new NonCachingRepositoryProvider(NullLoggerFactory.Instance, null, null, this._repositoryProvider.ContextStack);
            return new EntityFrameworkContext(dbContext, NullLoggerFactory.Instance, repo, true, null);
        }
    }
}
