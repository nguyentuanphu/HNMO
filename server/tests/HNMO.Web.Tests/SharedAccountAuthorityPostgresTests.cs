// <copyright file="SharedAccountAuthorityPostgresTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.CashShop;
using HNMO.GameLogic.PlayerActions;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.Moderation;
using HNMO.GameLogic.Seasons;
using HNMO.GameLogic.Views;
using HNMO.GameLogic.Views.Login;
using HNMO.GameServer;
using HNMO.Interfaces;
using HNMO.LoginServer;
using HNMO.Persistence;
using HNMO.Persistence.EntityFramework;
using HNMO.PlugIns;
using HNMO.Web.AdminPanel.API;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.AdminPanel.Services;
using HNMO.Web.Tests.Mcp;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Npgsql;
using NUnit.Framework;

/// <summary>
/// Real-PostgreSQL integration tests with separate <c>hnmo</c> (shared) and <c>hnmo_s9</c> (realm) databases
/// verifying:
/// <list type="number">
/// <item><description>Item #3 Cases 1-7: Shared account write authority (sign-up, password reset + restart + S6 toggle, bans across mirror/password/ticket, top-up exact-once across restart, concurrent same-login and case-variant registrations, fail-loudly on shared DB unavailability without fallback to realm DB, mirror preserving realm characters/vault/inventory).</description></item>
/// <item><description>Owner 19:05 Decision: Fail-closed login on secondary realms when shared DB cannot verify account (shared DB down for password, ticket, and GM logins; banned in shared DB; old password after shared reset; recovery once shared DB returns; AdminPanel shared outage alert).</description></item>
/// </list>
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class SharedAccountAuthorityPostgresTests
{
    private const string PostgresConnEnv = "HNMO_TEST_POSTGRES";
    private const string PostgresBinEnv = "HNMO_TEST_POSTGRES_BIN";
    private const string TestPassword = "auth-pg-test-pw";

    private readonly List<string> _createdDatabases = [];
    private readonly List<GameServerContext> _gameContexts = [];
    private ISharedAccountStore? _previousSharedStore;
    private string? _pgTempDir;
    private string? _pgBinDir;
    private bool _ownsPostgresInstance;
    private string _maintenanceConnString = string.Empty;
    private string _baseConnString = string.Empty;

    /// <summary>Resolves <c>HNMO_TEST_POSTGRES</c> or starts an ephemeral PostgreSQL server via <c>HNMO_TEST_POSTGRES_BIN</c>.</summary>
    [OneTimeSetUp]
    public void SetUpPostgres()
    {
        var raw = Environment.GetEnvironmentVariable(PostgresConnEnv);
        if (!string.IsNullOrWhiteSpace(raw) && raw.Contains('=', StringComparison.Ordinal))
        {
            this._baseConnString = raw;
            this._maintenanceConnString = new NpgsqlConnectionStringBuilder(raw)
            {
                Database = "postgres",
                Pooling = false,
                CommandTimeout = 60,
            }.ConnectionString;
            return;
        }

        if (string.Equals(raw?.Trim(), "1", StringComparison.Ordinal)
            && PersistenceContextProvider.ResolveConnectionString() is { Length: > 0 } configured)
        {
            this._baseConnString = configured;
            this._maintenanceConnString = new NpgsqlConnectionStringBuilder(configured)
            {
                Database = "postgres",
                Pooling = false,
                CommandTimeout = 60,
            }.ConnectionString;
            return;
        }

        var bin = Environment.GetEnvironmentVariable(PostgresBinEnv);
        var pgCtlName = OperatingSystem.IsWindows() ? "pg_ctl.exe" : "pg_ctl";
        if (string.IsNullOrWhiteSpace(bin) || !File.Exists(Path.Combine(bin, pgCtlName)))
        {
            Assert.Ignore($"Set {PostgresConnEnv} or {PostgresBinEnv} to run real-PostgreSQL shared account authority tests.");
        }

        this._pgBinDir = bin;
        var pgPort = FindFreeTcpPort();
        this._pgTempDir = Path.Combine(Path.GetTempPath(), $"hnmo-auth-pg-{Guid.NewGuid():N}");
        var dataDir = Path.Combine(this._pgTempDir, "data");
        Directory.CreateDirectory(this._pgTempDir);
        var pwFile = Path.Combine(this._pgTempDir, "pw.txt");
        File.WriteAllText(pwFile, TestPassword);

        RunTool(bin, "initdb", "-D", dataDir, "-U", "postgres", "--pwfile", pwFile, "-A", "scram-sha-256", "-E", "UTF8", "--locale=C", "--no-sync");
        var socketOpt = OperatingSystem.IsWindows() ? string.Empty : $" -k {dataDir}";
        var startOpts = $"-p {pgPort} -c listen_addresses=127.0.0.1 -c max_connections=200 -c max_prepared_transactions=64 -c fsync=off -c synchronous_commit=off -c full_page_writes=off{socketOpt}";
        RunTool(bin, "pg_ctl", "start", "-D", dataDir, "-l", Path.Combine(this._pgTempDir, "pg.log"), "-o", startOpts, "-w", "-t", "60");
        this._ownsPostgresInstance = true;

        var builder = new NpgsqlConnectionStringBuilder
        {
            Host = "127.0.0.1",
            Port = pgPort,
            Username = "postgres",
            Password = TestPassword,
            Database = "postgres",
            Pooling = false,
            CommandTimeout = 60,
        };
        this._maintenanceConnString = builder.ConnectionString;
        this._baseConnString = this._maintenanceConnString;
    }

    /// <summary>Stops ephemeral Postgres and drops temporary databases.</summary>
    /// <returns>The cleanup task.</returns>
    [OneTimeTearDown]
    public async Task TearDownPostgresAsync()
    {
        try
        {
            NpgsqlConnection.ClearAllPools();
            if (!string.IsNullOrWhiteSpace(this._maintenanceConnString))
            {
                foreach (var dbName in this._createdDatabases)
                {
                    try
                    {
                        await ExecuteScalarAsync(
                            this._maintenanceConnString,
                            $"SELECT count(pg_terminate_backend(pid)) FROM pg_stat_activity WHERE datname = '{dbName}' AND pid <> pg_backend_pid();").ConfigureAwait(false);
                        await ExecuteScalarAsync(
                            this._maintenanceConnString,
                            $"DROP DATABASE IF EXISTS \"{dbName}\"; SELECT 1;").ConfigureAwait(false);
                    }
                    catch
                    {
                    }
                }
            }
        }
        finally
        {
            if (this._ownsPostgresInstance && this._pgBinDir is not null && this._pgTempDir is not null)
            {
                var dataDir = Path.Combine(this._pgTempDir, "data");
                if (File.Exists(Path.Combine(dataDir, "postmaster.pid")))
                {
                    try
                    {
                        RunTool(this._pgBinDir, "pg_ctl", "stop", "-D", dataDir, "-m", "fast", "-w", "-t", "30");
                    }
                    catch
                    {
                    }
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
    }

    /// <summary>Captures shared store state before each test.</summary>
    [SetUp]
    public void CaptureState()
    {
        ResetStaticPersistenceRegistries();
        this._previousSharedStore = SharedAccountStore.Current;
        SeasonSharedAccounts.Reset();
    }

    /// <summary>Restores static globals and disposes game contexts.</summary>
    /// <returns>The cleanup task.</returns>
    [TearDown]
    public async Task RestoreStateAsync()
    {
        foreach (var ctx in this._gameContexts)
        {
            await ctx.DisposeAsync().ConfigureAwait(false);
        }

        this._gameContexts.Clear();
        SharedAccountStore.Current = this._previousSharedStore;
        SharedAccountHealth.RecordSuccess();
        SeasonSharedAccounts.Reset();
        ResetStaticPersistenceRegistries();
    }

    /// <summary>
    /// Clears static PostgreSQL row-store registries set by <see cref="PersistenceContextProvider.EnableHnmoRowPersistence"/>
    /// so later test fixtures in the same process do not hit stale ephemeral PostgreSQL ports.
    /// </summary>
    internal static void ResetStaticPersistenceRegistries()
    {
        NameDuplicateReportStore.ClearAll();
        HnmoPlayerStateRowStoreRegistry.ResetForTests();
        ItemSerials.Configure(null);
        ItemTraceRegistry.ResetForTests();
        ItemTraceRegistry.OnWriteProblem = null;
        GiftItemRegistry.ResetForTests();
        HNMO.Interfaces.AuctionStoreRegistry.ResetForTests();
        GmCommandLogRegistry.ResetForTests();
        DbLogRetentionRegistry.Current = null;
        ItemTraceScan.Configure(null);
        HNMO.GameLogic.PlugIns.Chat.ChatLog.PersistentSink = null;
        HNMO.GameLogic.PlugIns.GiftCodes.GiftCodesPlugIn.ClearKnownContexts();
    }

    /// <summary>
    /// Case 1 + Case 2: S9-only registration writes one shared account in <c>hnmo</c> and allows S9 login;
    /// password reset in S9-only updates shared <c>hnmo</c> so new password works and old fails across server restart
    /// and after turning Season 6.3 back on.
    /// </summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task Cases1And2_RegistrationAndPasswordReset_PersistAcrossRestartAndSeasonSixEnableAsync()
    {
        var env = await this.CreateTwoDatabaseEnvAsync("c12").ConfigureAwait(false);
        using var scope = ConnectionConfigurator.UseTemporarily(new SingleDatabaseSettingProvider(env.S9Conn));
        var executor = AdminOperationTestServices.CreateExecutor("panel");
        var loginServer = new LoginServer();
        var configSource = ConfigSource(env.S9Config);

        // Case 1: Sign-up via S9 panel writes to shared `hnmo`, not `hnmo_s9`.
        var s9AccountOps = new AccountWriteOperations(env.S9Provider, configSource, loginServer, executor);
        var created = await s9AccountOps.CreateAsync("hero12", "PassOne12!", "hero12@example.test", CancellationToken.None).ConfigureAwait(false);
        Assert.That(created["status"]?.GetValue<string>(), Is.EqualTo("created"));
        Assert.That(await CountAccountsAsync(env.SharedConn, "hero12").ConfigureAwait(false), Is.EqualTo(1));
        Assert.That(await CountAccountsAsync(env.S9Conn, "hero12").ConfigureAwait(false), Is.Zero, "Registration must go strictly to shared DB first.");

        // First S9 game login succeeds against real PostgreSQL.
        var (okLogin, _, okResult) = await this.AttemptPasswordLoginAsync(env.S9Provider, env.S9Config, loginServer, "hero12", "PassOne12!").ConfigureAwait(false);
        Assert.That(okLogin, Is.True);
        Assert.That(okResult, Is.EqualTo(LoginResult.Ok));

        // Case 2: Website password change while S9 runs alone.
        var webController = new WebsiteAccountController(env.S9Provider, configSource, loginServer, EmptyServers(), NullLogger<WebsiteAccountController>.Instance)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() },
        };
        var pwChange = await webController.ChangePasswordAsync(new WebsitePasswordChangeRequest("hero12", "PassOne12!", "PassTwo99!")).ConfigureAwait(false);
        Assert.That(pwChange, Is.InstanceOf<OkObjectResult>());

        // Simulate full server restart (clear caches/static baseline, construct fresh providers & GameServerContext).
        SeasonSharedAccounts.Reset();
        var restartedS9 = new PersistenceContextProvider(NullLoggerFactory.Instance, null);
        SharedAccountStore.Current = new PostgresSharedAccountStore(env.SharedConn, NullLoggerFactory.Instance);
        var restartedLogin = new LoginServer();

        var (oldAfterRestart, _, oldResult) = await this.AttemptPasswordLoginAsync(restartedS9, env.S9Config, restartedLogin, "hero12", "PassOne12!").ConfigureAwait(false);
        Assert.That(oldAfterRestart, Is.False);
        Assert.That(oldResult, Is.EqualTo(LoginResult.InvalidPassword));

        var (newAfterRestart, _, newResult) = await this.AttemptPasswordLoginAsync(restartedS9, env.S9Config, restartedLogin, "hero12", "PassTwo99!").ConfigureAwait(false);
        Assert.That(newAfterRestart, Is.True);
        Assert.That(newResult, Is.EqualTo(LoginResult.Ok));

        // Turn Season 6.3 back on (point persistence at shared hnmo with SharedAccountStore = null).
        using var s6Scope = ConnectionConfigurator.UseTemporarily(new SingleDatabaseSettingProvider(env.SharedConn));
        SharedAccountStore.Current = null;
        var s6Provider = new PersistenceContextProvider(NullLoggerFactory.Instance, null);
        var s6Config = await EnsureMinimalConfigAsync(s6Provider).ConfigureAwait(false);
        var s6Login = new LoginServer();

        var (s6Old, _, _) = await this.AttemptPasswordLoginAsync(s6Provider, s6Config, s6Login, "hero12", "PassOne12!").ConfigureAwait(false);
        Assert.That(s6Old, Is.False, "Old password must remain invalid when S6 turns back on.");
        var (s6New, _, s6Res) = await this.AttemptPasswordLoginAsync(s6Provider, s6Config, s6Login, "hero12", "PassTwo99!").ConfigureAwait(false);
        Assert.That(s6New, Is.True);
        Assert.That(s6Res, Is.EqualTo(LoginResult.Ok));
    }

    /// <summary>
    /// Case 3: Account ban issued while S9 runs alone is persisted in shared <c>hnmo</c> and enforced across
    /// mirror calls for both password logins and one-time ticket logins, including when stale realm row is Normal.
    /// </summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task Case3_S9OnlyBan_NotUndoneByMirror_RefusesPasswordAndTicketLoginsAsync()
    {
        var env = await this.CreateTwoDatabaseEnvAsync("c3").ConfigureAwait(false);
        using var scope = ConnectionConfigurator.UseTemporarily(new SingleDatabaseSettingProvider(env.S9Conn));
        var executor = AdminOperationTestServices.CreateExecutor("panel");
        var loginServer = new LoginServer();
        var configSource = ConfigSource(env.S9Config);

        var writeOps = new AccountWriteOperations(env.S9Provider, configSource, loginServer, executor);
        await writeOps.CreateAsync("banhero", "Secret12!", "ban@example.test", CancellationToken.None).ConfigureAwait(false);

        // Initial login creates mirrored Normal row in hnmo_s9.
        Assert.That((await this.AttemptPasswordLoginAsync(env.S9Provider, env.S9Config, loginServer, "banhero", "Secret12!").ConfigureAwait(false)).Success, Is.True);

        // Ban via BanAdminOperations while S9 is solo.
        var banOps = new BanAdminOperations(env.S9Provider, configSource, loginServer, executor, TimeProvider.System);
        await banOps.IssueAsync(BanTargetKind.AccountBan, "banhero", "Cheating", "Gian lận", null, "QA ban test", CancellationToken.None).ConfigureAwait(false);

        // Even if hnmo_s9 local row was stale Normal, next mirror preserves shared ban state.
        await ExecuteNonQueryAsync(env.S9Conn, """UPDATE data."Account" SET "State" = 0 WHERE "LoginName" = 'banhero';""").ConfigureAwait(false);

        var (pwOk, _, pwRes) = await this.AttemptPasswordLoginAsync(env.S9Provider, env.S9Config, loginServer, "banhero", "Secret12!").ConfigureAwait(false);
        Assert.That(pwOk, Is.False);
        Assert.That(pwRes, Is.EqualTo(LoginResult.AccountBlocked));

        var ticketStore = new WebLoginTicketStore();
        var (ticket, _) = ticketStore.Issue("banhero");
        var (ticketOk, _, ticketRes) = await this.AttemptTicketLoginAsync(env.S9Provider, env.S9Config, loginServer, "banhero", ticket, ticketStore).ConfigureAwait(false);
        Assert.That(ticketOk, Is.False);
        Assert.That(ticketRes, Is.EqualTo(LoginResult.AccountBlocked));
    }

    /// <summary>
    /// Case 4: Synthetic top-up reference grants coins to shared <c>hnmo</c> and delivers them in-game once,
    /// surviving a server restart between grant creation and cash-shop collection without double-crediting.
    /// </summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task Case4_S9OnlyTopUp_SyntheticReference_CreditedOnceAcrossServerRestartAsync()
    {
        var env = await this.CreateTwoDatabaseEnvAsync("c4").ConfigureAwait(false);
        using var scope = ConnectionConfigurator.UseTemporarily(new SingleDatabaseSettingProvider(env.S9Conn));
        var executor = AdminOperationTestServices.CreateExecutor("panel");
        var loginServer = new LoginServer();
        var configSource = ConfigSource(env.S9Config);

        var writeOps = new AccountWriteOperations(env.S9Provider, configSource, loginServer, executor);
        await writeOps.CreateAsync("richhero", "Pass1234!", "rich@example.test", CancellationToken.None).ConfigureAwait(false);

        var coinService = new CashShopCoinService(env.S9Provider, configSource);
        var syntheticRef = "topup:synth:" + Guid.NewGuid().ToString("N");
        var (s1, _) = await coinService.GrantAsync("richhero", CashShopCoinType.WCoinC, 400, "Synthetic topup", syntheticRef, "test-bot", CancellationToken.None).ConfigureAwait(false);
        var (s2, _) = await coinService.GrantAsync("richhero", CashShopCoinType.WCoinC, 400, "Synthetic topup", syntheticRef, "test-bot", CancellationToken.None).ConfigureAwait(false);
        Assert.That(s1, Is.EqualTo(CashShopCoinGrantStatus.Created));
        Assert.That(s2, Is.EqualTo(CashShopCoinGrantStatus.AlreadyGranted));

        // Simulate server restart before delivery.
        SeasonSharedAccounts.Reset();
        var restartedS9 = new PersistenceContextProvider(NullLoggerFactory.Instance, null);
        SharedAccountStore.Current = new PostgresSharedAccountStore(env.SharedConn, NullLoggerFactory.Instance);
        var freshLogin = new LoginServer();

        var (_, player, _) = await this.AttemptPasswordLoginAsync(restartedS9, env.S9Config, freshLogin, "richhero", "Pass1234!", disconnectAfter: false).ConfigureAwait(false);
        ArgumentNullException.ThrowIfNull(player);
        await player.ApplyPendingCashShopCoinGrantsAsync().ConfigureAwait(false);
        await player.ApplyPendingCashShopCoinGrantsAsync().ConfigureAwait(false);
        await player.SaveProgressAsync().ConfigureAwait(false);

        const int welcomeCoins = 1000;
        Assert.That(player.Account!.WCoinC, Is.EqualTo(welcomeCoins + 400), "The welcome coins and the top-up must be credited exactly once each.");
        var finalShared = await ((PostgresSharedAccountStore)SharedAccountStore.Current!).FindAsync("richhero").ConfigureAwait(false);
        Assert.That(finalShared!.Coins.WCoinC, Is.EqualTo(welcomeCoins + 400));
    }

    /// <summary>
    /// Confirmations of one top-up at the same moment add its coins once: several on the Shared Host's list, and one of an
    /// old copy in a season's own file, which has its own lock, so only the database can refuse it. A second season with a
    /// database of its own doesn't pay it again either.
    /// </summary>
    /// <param name="separate">Whether the season has a database of its own (all but Season 6.3, whose database is the shared one).</param>
    /// <returns>The test task.</returns>
    [TestCase(true)]
    [TestCase(false)]
    public async Task TopUpConfirmedTwiceAtTheSameMomentIsPaidOnceAsync(bool separate)
    {
        if (!separate && HnmoSeasonInstance.IsSecondary)
        {
            Assert.Ignore("Only Season 6.3 keeps its accounts in the shared database itself; every other season refuses to run without one.");
        }

        var env = await this.CreateTwoDatabaseEnvAsync("tu").ConfigureAwait(false);
        var coinsConn = separate ? env.SharedConn : env.S9Conn;
        if (!separate)
        {
            SharedAccountStore.Current = null;
        }

        var (otherConn, otherProvider, otherConfig) = await this.CreateSeasonDatabaseAsync("tu").ConfigureAwait(false);
        using var scope = ConnectionConfigurator.UseTemporarily(new SingleDatabaseSettingProvider(env.S9Conn));
        var configSource = ConfigSource(env.S9Config);
        await new AccountWriteOperations(env.S9Provider, configSource, new LoginServer(), AdminOperationTestServices.CreateExecutor("panel"))
            .CreateAsync("richhero", "Pass1234!", "rich@example.test", CancellationToken.None).ConfigureAwait(false);
        var bank = new BankTopUpConfiguration { AccountName = "A", Accounts = [new BankTopUpAccount { Bin = "970436", Number = "0123456789" }], VndPerCoin = 100, MinimumVnd = 10_000, TransferPrefix = "HNMO" };
        var folder = Directory.CreateTempSubdirectory("hnmo-topup-pg-");
        try
        {
            for (var round = 0; round < 5; round++)
            {
                var file = Path.Combine(folder.FullName, $"shared{round}", HnmoStateStore.StateFileName);
                var copy = Path.Combine(folder.FullName, $"copy{round}", HnmoStateStore.StateFileName);
                Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
                var (topUp, _) = BankTopUpPendingStore.Open(file).Create("richhero", 50_000, 500, bank.Accounts[0], "HNMO", "0123456789abcdef", DateTime.UtcNow);
                var otherCopy = Path.Combine(folder.FullName, $"other{round}", HnmoStateStore.StateFileName);
                Directory.CreateDirectory(Path.GetDirectoryName(otherCopy)!);
                CopyState(file, copy);
                CopyState(file, otherCopy);
                BankTopUpService Service(string path) => new(new CashShopCoinService(env.S9Provider, configSource), NullLogger<BankTopUpService>.Instance, BankTopUpPendingStore.Open(path));

                using var start = new ManualResetEventSlim();
                var confirmations = new[] { file, file, copy, copy }
                    .Select(path => Task.Run(async () =>
                    {
                        var service = Service(path);
                        start.Wait();
                        return await service.ConfirmPendingAsync(topUp!.Id, bank, "host").ConfigureAwait(false);
                    }))
                    .ToList();
                start.Set();
                var results = await Task.WhenAll(confirmations).ConfigureAwait(false);
                Assert.That(results.Count(r => r == BankTopUpResult.Credited), Is.EqualTo(1), string.Join(", ", results));
                Assert.That(results.Where(r => r != BankTopUpResult.Credited), Is.All.EqualTo(BankTopUpResult.AlreadyCredited));
                if (separate)
                {
                    using (ConnectionConfigurator.UseTemporarily(new SingleDatabaseSettingProvider(otherConn)))
                    {
                        var other = new BankTopUpService(new CashShopCoinService(otherProvider, ConfigSource(otherConfig)), NullLogger<BankTopUpService>.Instance, BankTopUpPendingStore.Open(otherCopy));
                        Assert.That(await other.ConfirmPendingAsync(topUp!.Id, bank, "host").ConfigureAwait(false), Is.EqualTo(BankTopUpResult.AlreadyCredited), "the second season");
                    }
                }

                Assert.That(
                    await ExecuteScalarAsync(coinsConn, """SELECT coalesce(sum("Amount"), 0)::int FROM data."CashShopCoinGrant" WHERE "Reference" LIKE 'topup:%';""").ConfigureAwait(false),
                    Is.EqualTo(500 * (round + 1)));

                // The welcome coins of the new account are the only other coins: nothing is paid under another reference.
                Assert.That(
                    await ExecuteScalarAsync(coinsConn, """SELECT coalesce(sum("Amount"), 0)::int FROM data."CashShopCoinGrant" WHERE "Reference" IS DISTINCT FROM 'welcome-richhero';""").ConfigureAwait(false),
                    Is.EqualTo(500 * (round + 1)));
                Assert.That(
                    await ExecuteScalarAsync(coinsConn, """SELECT coalesce(sum("Amount"), 0)::int FROM data."CashShopCoinGrant" WHERE "Reference" = 'welcome-richhero';""").ConfigureAwait(false),
                    Is.EqualTo(1000));
            }
        }
        finally
        {
            folder.Delete(recursive: true);
        }

        // Every season but Season 6.3 keeps its file in a folder of its own, next to the given place.
        static void CopyState(string from, string to)
        {
            var source = BankTopUpPendingStore.Open(from).StoreKey;
            var target = Path.Combine(Path.GetDirectoryName(to)!, Path.GetRelativePath(Path.GetDirectoryName(from)!, source));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(source, target);
        }
    }

    /// <summary>
    /// Case 5: Concurrent registrations of the same login AND concurrent case variants (<c>CaseUser</c> vs <c>caseuser</c>)
    /// on real PostgreSQL must result in exactly one winner and one shared <c>Account</c> row.
    /// </summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task Case5_SimultaneousRegistrations_SameLoginAndCaseVariant_HaveExactlyOneWinnerAsync()
    {
        var env = await this.CreateTwoDatabaseEnvAsync("c5").ConfigureAwait(false);
        using var scope = ConnectionConfigurator.UseTemporarily(new SingleDatabaseSettingProvider(env.S9Conn));
        var executor = AdminOperationTestServices.CreateExecutor("api");
        var loginServer = new LoginServer();
        var configSource = ConfigSource(env.S9Config);

        // Same login race.
        var gate1 = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var ops1a = new AccountWriteOperations(env.S9Provider, configSource, loginServer, executor);
        var ops1b = new AccountWriteOperations(env.S9Provider, configSource, loginServer, executor);
        var t1 = Task.Run(async () =>
        {
            await gate1.Task.ConfigureAwait(false);
            return (await ops1a.CreateAsync("race99", "Secret11!", "a@test.local", CancellationToken.None).ConfigureAwait(false))["status"]?.GetValue<string>();
        });
        var t2 = Task.Run(async () =>
        {
            await gate1.Task.ConfigureAwait(false);
            return (await ops1b.CreateAsync("race99", "Secret22!", "b@test.local", CancellationToken.None).ConfigureAwait(false))["status"]?.GetValue<string>();
        });
        gate1.SetResult();
        var sameResults = await Task.WhenAll(t1, t2).ConfigureAwait(false);
        Assert.That(sameResults.Count(r => r == "created"), Is.EqualTo(1), "Same-login race must have exactly one winner.");

        // Case-variant race (`CaseUser` vs `caseuser`).
        var gate2 = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var ops2a = new AccountWriteOperations(env.S9Provider, configSource, loginServer, executor);
        var ops2b = new AccountWriteOperations(env.S9Provider, configSource, loginServer, executor);
        var c1 = Task.Run(async () =>
        {
            await gate2.Task.ConfigureAwait(false);
            return (await ops2a.CreateAsync("CaseUser", "Secret11!", "c1@test.local", CancellationToken.None).ConfigureAwait(false))["status"]?.GetValue<string>();
        });
        var c2 = Task.Run(async () =>
        {
            await gate2.Task.ConfigureAwait(false);
            return (await ops2b.CreateAsync("caseuser", "Secret22!", "c2@test.local", CancellationToken.None).ConfigureAwait(false))["status"]?.GetValue<string>();
        });
        gate2.SetResult();
        var caseResults = await Task.WhenAll(c1, c2).ConfigureAwait(false);
        Assert.That(caseResults.Count(r => r == "created"), Is.EqualTo(1), "Case-variant simultaneous registration (CaseUser vs caseuser) must have exactly one winner.");
        Assert.That(await CountAccountsCaseInsensitiveAsync(env.SharedConn, "caseuser").ConfigureAwait(false), Is.EqualTo(1));

        // Subsequent case variant must also be rejected cleanly.
        var lateCase = await ops2a.CreateAsync("CASEUSER", "Secret33!", "c3@test.local", CancellationToken.None).ConfigureAwait(false);
        Assert.That(lateCase["status"]?.GetValue<string>(), Is.EqualTo("already_exists"));
    }

    /// <summary>
    /// Case 6: When shared DB is unreachable, all shared account writes fail visibly and never write into <c>hnmo_s9</c>.
    /// </summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task Case6_SharedDbUnavailable_WritesFailVisiblyAndNeverFallBackToRealmDbAsync()
    {
        var env = await this.CreateTwoDatabaseEnvAsync("c6").ConfigureAwait(false);
        using var scope = ConnectionConfigurator.UseTemporarily(new SingleDatabaseSettingProvider(env.S9Conn));
        var closedPort = FindFreeTcpPort();
        var unreachableConn = new NpgsqlConnectionStringBuilder
        {
            Host = "127.0.0.1",
            Port = closedPort,
            Username = "postgres",
            Password = TestPassword,
            Database = "hnmo_down",
            Timeout = 2,
            CommandTimeout = 2,
            Pooling = false,
        }.ConnectionString;

        SharedAccountStore.Current = new PostgresSharedAccountStore(unreachableConn, NullLoggerFactory.Instance);
        var executor = AdminOperationTestServices.CreateExecutor("panel");
        var loginServer = new LoginServer();
        var configSource = ConfigSource(env.S9Config);

        var writeOps = new AccountWriteOperations(env.S9Provider, configSource, loginServer, executor);
        Assert.CatchAsync(async () => await writeOps.CreateAsync("downuser", "Pass1234!", "down@example.test", CancellationToken.None).ConfigureAwait(false));
        Assert.That(await CountAccountsAsync(env.S9Conn, "downuser").ConfigureAwait(false), Is.Zero, "Failed shared write must never fall back into hnmo_s9.");

        var coinService = new CashShopCoinService(env.S9Provider, configSource);
        Assert.CatchAsync(async () => await coinService.GrantAsync("downuser", CashShopCoinType.WCoinC, 100, "topup", "ref-down", "admin", CancellationToken.None).ConfigureAwait(false));
    }

    /// <summary>
    /// Case 7: <see cref="SeasonSharedAccounts.MirrorAsync"/> updates login credentials/state/coins without touching
    /// realm characters, vaults, or inventory items stored in <c>hnmo_s9</c>.
    /// </summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task Case7_MirrorNeverChangesRealmCharactersVaultOrInventoryAsync()
    {
        var env = await this.CreateTwoDatabaseEnvAsync("c7").ConfigureAwait(false);
        using var scope = ConnectionConfigurator.UseTemporarily(new SingleDatabaseSettingProvider(env.S9Conn));
        var executor = AdminOperationTestServices.CreateExecutor("panel");
        var loginServer = new LoginServer();
        var configSource = ConfigSource(env.S9Config);

        var writeOps = new AccountWriteOperations(env.S9Provider, configSource, loginServer, executor);
        await writeOps.CreateAsync("gearhero", "PassOne!", "g@example.test", CancellationToken.None).ConfigureAwait(false);
        await SeasonSharedAccounts.MirrorAsync(SharedAccountStore.Current, () => env.S9Provider.CreateNewPlayerContext(env.S9Config), "gearhero").ConfigureAwait(false);

        // Seed realm-specific character, inventory item, and vault item in hnmo_s9.
        using (var s9Ctx = env.S9Provider.CreateNewPlayerContext(env.S9Config))
        {
            var acc = (await s9Ctx.GetAccountByLoginNameAsync("gearhero").ConfigureAwait(false))!;
            var character = s9Ctx.CreateNew<Character>();
            character.Name = "BladeS9";
            character.CharacterClass = env.S9Config.CharacterClasses.First();
            character.CurrentMap = env.S9Config.Maps.First();
            character.Inventory = s9Ctx.CreateNew<ItemStorage>();
            var invItem = s9Ctx.CreateNew<Item>();
            invItem.Definition = env.S9Config.Items.First();
            invItem.ItemSlot = 12;
            invItem.Level = 9;
            character.Inventory.Items.Add(invItem);

            acc.Vault ??= s9Ctx.CreateNew<ItemStorage>();
            var vaultItem = s9Ctx.CreateNew<Item>();
            vaultItem.Definition = env.S9Config.Items.First();
            vaultItem.ItemSlot = 0;
            vaultItem.Level = 11;
            acc.Vault.Items.Add(vaultItem);
            acc.Characters.Add(character);
            await s9Ctx.SaveChangesAsync().ConfigureAwait(false);
        }

        // Update shared credentials & coins in hnmo and re-mirror into hnmo_s9.
        await writeOps.ResetPasswordAsync("gearhero", "PassTwo!", "Reset", CancellationToken.None).ConfigureAwait(false);
        await ((PostgresSharedAccountStore)SharedAccountStore.Current!).AddCoinsAsync("gearhero", new CoinBalances(300, 0, 0)).ConfigureAwait(false);
        await SeasonSharedAccounts.MirrorAsync(SharedAccountStore.Current, () => env.S9Provider.CreateNewPlayerContext(env.S9Config), "gearhero").ConfigureAwait(false);

        using var verifyCtx = env.S9Provider.CreateNewPlayerContext(env.S9Config);
        var loaded = await verifyCtx.GetAccountByLoginNameAsync("gearhero").ConfigureAwait(false);
        Assert.That(loaded, Is.Not.Null);
        Assert.That(loaded!.WCoinC, Is.EqualTo(300));
        Assert.That(loaded.Characters.Select(c => c.Name), Is.EquivalentTo(new[] { "BladeS9" }));
        Assert.That(loaded.Characters.First().Inventory?.Items.Single().Level, Is.EqualTo(9));
        Assert.That(loaded.Vault?.Items.Single().Level, Is.EqualTo(11));
    }

    /// <summary>
    /// Owner 19:05 Decision (Fail Closed): when the shared DB cannot verify the account (shared DB down,
    /// banned in shared DB while stale local DB says Normal, or old password after shared reset),
    /// password logins, ticket logins, AND GM logins on secondary realms must fail closed (never falling back
    /// to cached realm rows) and recover once shared DB returns.
    /// </summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task OwnerFailClosed_SharedDbOutageBanResetAndRecovery_WorksForPlayersAndGmsAsync()
    {
        var env = await this.CreateTwoDatabaseEnvAsync("fc").ConfigureAwait(false);
        using var scope = ConnectionConfigurator.UseTemporarily(new SingleDatabaseSettingProvider(env.S9Conn));
        var executor = AdminOperationTestServices.CreateExecutor("panel");
        var loginServer = new LoginServer();
        var configSource = ConfigSource(env.S9Config);

        var writeOps = new AccountWriteOperations(env.S9Provider, configSource, loginServer, executor);
        await writeOps.CreateAsync("player1", "Pw1!", "p@test.local", CancellationToken.None).ConfigureAwait(false);
        await writeOps.CreateAsync("gmuser1", "GmPw1!", "gm@test.local", CancellationToken.None).ConfigureAwait(false);
        await writeOps.SetStateAsync("gmuser1", AccountState.GameMaster, "Promote GM", CancellationToken.None).ConfigureAwait(false);

        // Warm realm local mirrors in hnmo_s9 by logging both accounts in once.
        Assert.That((await this.AttemptPasswordLoginAsync(env.S9Provider, env.S9Config, loginServer, "player1", "Pw1!").ConfigureAwait(false)).Success, Is.True);
        Assert.That((await this.AttemptPasswordLoginAsync(env.S9Provider, env.S9Config, loginServer, "gmuser1", "GmPw1!").ConfigureAwait(false)).Success, Is.True);

        // 1. Shared DB goes down -> stale hnmo_s9 copies MUST NOT let player, ticket, or GM log in!
        var closedPort = FindFreeTcpPort();
        var downStore = new PostgresSharedAccountStore(
            new NpgsqlConnectionStringBuilder
            {
                Host = "127.0.0.1",
                Port = closedPort,
                Username = "postgres",
                Password = TestPassword,
                Database = "hnmo_down",
                Timeout = 2,
                CommandTimeout = 2,
                Pooling = false,
            }.ConnectionString,
            NullLoggerFactory.Instance);
        SharedAccountStore.Current = downStore;

        var ticketStore = new WebLoginTicketStore();
        var (playerTicket, _) = ticketStore.Issue("player1");

        var (pwDownOk, _, pwDownRes) = await this.AttemptPasswordLoginAsync(env.S9Provider, env.S9Config, loginServer, "player1", "Pw1!").ConfigureAwait(false);
        Assert.That(pwDownOk, Is.False);
        Assert.That(pwDownRes, Is.EqualTo(LoginResult.ConnectionError), "Password login must fail closed when shared DB is down.");

        var (tDownOk, _, tDownRes) = await this.AttemptTicketLoginAsync(env.S9Provider, env.S9Config, loginServer, "player1", playerTicket, ticketStore).ConfigureAwait(false);
        Assert.That(tDownOk, Is.False);
        Assert.That(tDownRes, Is.EqualTo(LoginResult.ConnectionError), "Ticket login must fail closed when shared DB is down.");

        var (gmDownOk, _, gmDownRes) = await this.AttemptPasswordLoginAsync(env.S9Provider, env.S9Config, loginServer, "gmuser1", "GmPw1!").ConfigureAwait(false);
        Assert.That(gmDownOk, Is.False);
        Assert.That(gmDownRes, Is.EqualTo(LoginResult.ConnectionError), "GM accounts must follow the same fail-closed rule.");
        Assert.That(SharedAccountHealth.CurrentOutage, Is.Not.Null, "Outage must surface to AdminPanel health indicator.");

        // 2. Shared DB comes back -> resets password & bans player ONLY in shared hnmo (stale hnmo_s9 still has Normal + old Pw1!).
        SharedAccountStore.Current = env.SharedStore;
        await ExecuteNonQueryAsync(env.SharedConn, $"""UPDATE data."Account" SET "State" = {(int)AccountState.Banned} WHERE "LoginName" = 'player1';""").ConfigureAwait(false);
        var (bannedPwOk, _, bannedPwRes) = await this.AttemptPasswordLoginAsync(env.S9Provider, env.S9Config, loginServer, "player1", "Pw1!").ConfigureAwait(false);
        Assert.That(bannedPwOk, Is.False);
        Assert.That(bannedPwRes, Is.EqualTo(LoginResult.AccountBlocked));

        // Reset GM password directly in shared hnmo -> old password refused, new accepted.
        var gmNewHash = BCrypt.Net.BCrypt.HashPassword("GmPw2!", 4);
        await ExecuteNonQueryAsync(env.SharedConn, $"""UPDATE data."Account" SET "PasswordHash" = '{gmNewHash}' WHERE "LoginName" = 'gmuser1';""").ConfigureAwait(false);
        var (gmOldOk, _, gmOldRes) = await this.AttemptPasswordLoginAsync(env.S9Provider, env.S9Config, loginServer, "gmuser1", "GmPw1!").ConfigureAwait(false);
        Assert.That(gmOldOk, Is.False);
        Assert.That(gmOldRes, Is.EqualTo(LoginResult.InvalidPassword));

        var (gmBackOk, _, gmBackRes) = await this.AttemptPasswordLoginAsync(env.S9Provider, env.S9Config, loginServer, "gmuser1", "GmPw2!").ConfigureAwait(false);
        Assert.That(gmBackOk, Is.True);
        Assert.That(gmBackRes, Is.EqualTo(LoginResult.Ok));
        Assert.That(SharedAccountHealth.CurrentOutage, Is.Null, "Health outage indicator must clear once shared DB recovers.");
    }

    /// <summary>
    /// Change #506 (7815347054 item 3, Fail Closed): when the shared account is missing in the shared DB
    /// (whether absent everywhere or stale in the realm DB), BOTH password login AND ticket login on a
    /// secondary realm (Season 9 / Arena / Classic) must refuse with <see cref="LoginResult.InvalidPassword"/>
    /// ("account or password is incorrect"), never falling back to a stale realm row and without raising a
    /// shared DB connection outage.
    /// </summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task OwnerFailClosed_MissingSharedAccount_RefusesPasswordAndTicketLoginsWithInvalidPasswordAsync()
    {
        var env = await this.CreateTwoDatabaseEnvAsync("missing").ConfigureAwait(false);
        var classicName = $"hnmo_auth_c_{Guid.NewGuid():N}"[..24];
        this._createdDatabases.Add(classicName);
        var classicConn = new NpgsqlConnectionStringBuilder(this._baseConnString) { Database = classicName, Pooling = false, CommandTimeout = 60 }.ConnectionString;
        await ExecuteScalarAsync(this._maintenanceConnString, $"CREATE DATABASE \"{classicName}\"; SELECT 1;").ConfigureAwait(false);

        PersistenceContextProvider classicProvider;
        GameConfiguration classicConfig;
        using (ConnectionConfigurator.UseTemporarily(new SingleDatabaseSettingProvider(classicConn)))
        {
            classicProvider = new PersistenceContextProvider(NullLoggerFactory.Instance, null);
            classicProvider.EnableHnmoRowPersistence();
            await classicProvider.ApplyAllPendingUpdatesAsync().ConfigureAwait(false);
            classicConfig = await EnsureMinimalConfigAsync(classicProvider).ConfigureAwait(false);
        }

        // Seed stale accounts directly in S9 and Classic realm DBs only (shared hnmo has NO matching account), plus absent everywhere.
        foreach (var (conn, provider, cfg, ghostName) in new[]
        {
            (env.S9Conn, env.S9Provider, env.S9Config, "ghosts9"),
            (classicConn, classicProvider, classicConfig, "ghostcls"),
        })
        {
            using var realmScope = ConnectionConfigurator.UseTemporarily(new SingleDatabaseSettingProvider(conn));
            var realmLoginServer = new LoginServer();
            var executor = AdminOperationTestServices.CreateExecutor("panel");
            var writeOps = new AccountWriteOperations(provider, ConfigSource(cfg), realmLoginServer, executor);

            await writeOps.CreateAsync(ghostName, "GhostPw1!", $"{ghostName}@test.local", CancellationToken.None).ConfigureAwait(false);
            await SeasonSharedAccounts.MirrorAsync(SharedAccountStore.Current, () => provider.CreateNewPlayerContext(cfg), ghostName).ConfigureAwait(false);
            await ExecuteNonQueryAsync(env.SharedConn, $"""DELETE FROM data."Account" WHERE lower("LoginName") = '{ghostName}';""").ConfigureAwait(false);

            var ticketStore = new WebLoginTicketStore();
            var (ghostTicket, _) = ticketStore.Issue(ghostName);
            var (absentTicket, _) = ticketStore.Issue("nosuchusr");

            // 1. Password login with missing shared account (both stale local copy and completely absent): InvalidPassword.
            var (stalePwOk, _, stalePwRes) = await this.AttemptPasswordLoginAsync(provider, cfg, realmLoginServer, ghostName, "GhostPw1!").ConfigureAwait(false);
            Assert.That(stalePwOk, Is.False);
            Assert.That(stalePwRes, Is.EqualTo(LoginResult.InvalidPassword), $"Password login with missing shared account ({ghostName}) must return InvalidPassword.");

            var (absentPwOk, _, absentPwRes) = await this.AttemptPasswordLoginAsync(provider, cfg, realmLoginServer, "nosuchusr", "AnyPw1!").ConfigureAwait(false);
            Assert.That(absentPwOk, Is.False);
            Assert.That(absentPwRes, Is.EqualTo(LoginResult.InvalidPassword), "Password login for absent shared account must return InvalidPassword.");

            // 2. Ticket login with missing shared account (both stale local copy and completely absent): InvalidPassword.
            var (staleTicketOk, _, staleTicketRes) = await this.AttemptTicketLoginAsync(provider, cfg, realmLoginServer, ghostName, ghostTicket, ticketStore).ConfigureAwait(false);
            Assert.That(staleTicketOk, Is.False);
            Assert.That(staleTicketRes, Is.EqualTo(LoginResult.InvalidPassword), $"Ticket login with missing shared account ({ghostName}) must return InvalidPassword.");

            var (absentTicketOk, _, absentTicketRes) = await this.AttemptTicketLoginAsync(provider, cfg, realmLoginServer, "nosuchusr", absentTicket, ticketStore).ConfigureAwait(false);
            Assert.That(absentTicketOk, Is.False);
            Assert.That(absentTicketRes, Is.EqualTo(LoginResult.InvalidPassword), "Ticket login for absent shared account must return InvalidPassword.");
            Assert.That(SharedAccountHealth.CurrentOutage, Is.Null, "Healthy shared DB missing-account lookup must not report a DB connection outage.");
        }
    }

    /// <summary>
    /// Verifies that a Classic 0.97d secondary database shares canonical account creation, password reset, ban enforcement,
    /// and outage fail-closed behavior with Season 6.3 / Season 9 via <see cref="SharedAccountStore"/>.
    /// </summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task ClassicSecondaryRealm_SharesAuthorityAndOutageFailClosedWithSharedDbAsync()
    {
        var env = await this.CreateTwoDatabaseEnvAsync("clsauth").ConfigureAwait(false);
        var classicName = $"hnmo_cls_{Guid.NewGuid():N}"[..24];
        this._createdDatabases.Add(classicName);
        var classicConn = new NpgsqlConnectionStringBuilder(this._baseConnString) { Database = classicName, Pooling = false, CommandTimeout = 60 }.ConnectionString;
        await ExecuteScalarAsync(this._maintenanceConnString, $"CREATE DATABASE \"{classicName}\"; SELECT 1;").ConfigureAwait(false);

        PersistenceContextProvider classicProvider;
        GameConfiguration classicConfig;
        using (ConnectionConfigurator.UseTemporarily(new SingleDatabaseSettingProvider(classicConn)))
        {
            classicProvider = new PersistenceContextProvider(NullLoggerFactory.Instance, null);
            classicProvider.EnableHnmoRowPersistence();
            await classicProvider.ApplyAllPendingUpdatesAsync().ConfigureAwait(false);
            classicConfig = await EnsureMinimalConfigAsync(classicProvider).ConfigureAwait(false);
        }

        using var scope = ConnectionConfigurator.UseTemporarily(new SingleDatabaseSettingProvider(classicConn));
        var executor = AdminOperationTestServices.CreateExecutor("panel");
        var loginServer = new LoginServer();
        var writeOps = new AccountWriteOperations(classicProvider, ConfigSource(classicConfig), loginServer, executor);

        await writeOps.CreateAsync("clshero", "ClsPw1!", "cls@test.local", CancellationToken.None).ConfigureAwait(false);
        Assert.That(await CountAccountsAsync(env.SharedConn, "clshero").ConfigureAwait(false), Is.EqualTo(1));

        // Login succeeds and mirrors into hnmo_classic.
        var (ok, _, res) = await this.AttemptPasswordLoginAsync(classicProvider, classicConfig, loginServer, "clshero", "ClsPw1!").ConfigureAwait(false);
        Assert.That(ok, Is.True);
        Assert.That(res, Is.EqualTo(LoginResult.Ok));
        Assert.That(await CountAccountsAsync(classicConn, "clshero").ConfigureAwait(false), Is.EqualTo(1));

        // Shared outage refuses cached Classic login with ConnectionError; recovery restores Ok.
        var closedPort = FindFreeTcpPort();
        SharedAccountStore.Current = new PostgresSharedAccountStore(
            new NpgsqlConnectionStringBuilder
            {
                Host = "127.0.0.1",
                Port = closedPort,
                Username = "postgres",
                Password = TestPassword,
                Database = "hnmo_down",
                Timeout = 2,
                CommandTimeout = 2,
                Pooling = false,
            }.ConnectionString,
            NullLoggerFactory.Instance);
        try
        {
            var ticketStore = new WebLoginTicketStore();
            var (clsTicket, _) = ticketStore.Issue("clshero");
            var (downPwOk, _, downPwRes) = await this.AttemptPasswordLoginAsync(classicProvider, classicConfig, loginServer, "clshero", "ClsPw1!").ConfigureAwait(false);
            Assert.That(downPwOk, Is.False);
            Assert.That(downPwRes, Is.EqualTo(LoginResult.ConnectionError));

            var (downTkOk, _, downTkRes) = await this.AttemptTicketLoginAsync(classicProvider, classicConfig, loginServer, "clshero", clsTicket, ticketStore).ConfigureAwait(false);
            Assert.That(downTkOk, Is.False);
            Assert.That(downTkRes, Is.EqualTo(LoginResult.ConnectionError));

            SharedAccountStore.Current = env.SharedStore;
            var (backOk, _, backRes) = await this.AttemptPasswordLoginAsync(classicProvider, classicConfig, loginServer, "clshero", "ClsPw1!").ConfigureAwait(false);
            Assert.That(backOk, Is.True);
            Assert.That(backRes, Is.EqualTo(LoginResult.Ok));
        }
        finally
        {
            SharedAccountStore.Current = env.SharedStore;
            SharedAccountHealth.RecordSuccess();
        }
    }

    /// <summary>
    /// Should-Fix #2: when mirroring a shared account into the realm DB fails to save (returning <c>false</c> or throwing),
    /// both password and ticket logins fail closed with <see cref="LoginResult.ConnectionError"/> AND record the outage
    /// in <see cref="SharedAccountHealth"/> so AdminPanel alerts the host.
    /// </summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task OwnerFailClosed_MirrorSaveFailure_RecordsSharedAccountOutageAndReturnsConnectionErrorAsync()
    {
        var env = await this.CreateTwoDatabaseEnvAsync("msave").ConfigureAwait(false);
        using var scope = ConnectionConfigurator.UseTemporarily(new SingleDatabaseSettingProvider(env.S9Conn));
        var loginServer = new LoginServer();
        var executor = AdminOperationTestServices.CreateExecutor("panel");
        var writeOps = new AccountWriteOperations(env.S9Provider, ConfigSource(env.S9Config), loginServer, executor);
        await writeOps.CreateAsync("savefailu", "SavePw1!", "savefail@test.local", CancellationToken.None).ConfigureAwait(false);

        var throwOnSave = false;
        var providerMock = new Mock<IPersistenceContextProvider>();
        providerMock.Setup(p => p.CreateNewPlayerContext(It.IsAny<GameConfiguration>())).Returns(() =>
        {
            var inner = env.S9Provider.CreateNewPlayerContext(env.S9Config);
            var ctxMock = new Mock<IPlayerContext>();
            ctxMock.Setup(c => c.GetAccountByLoginNameAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
                .Returns<string, CancellationToken>((login, ct) => inner.GetAccountByLoginNameAsync(login, ct));
            ctxMock.Setup(c => c.CreateNew<Account>()).Returns(() => inner.CreateNew<Account>());
            ctxMock.Setup(c => c.CreateNew<ItemStorage>()).Returns(() => inner.CreateNew<ItemStorage>());
            ctxMock.Setup(c => c.SaveChangesAsync(It.IsAny<CancellationToken>()))
                .Returns(() => throwOnSave
                    ? ValueTask.FromException<bool>(new InvalidOperationException("Simulated mirror commit exception"))
                    : ValueTask.FromResult(false));
            ctxMock.Setup(c => c.Dispose()).Callback(() => inner.Dispose());
            return ctxMock.Object;
        });

        try
        {
            // Part A: local SaveChangesAsync returns false during password login -> ConnectionError + SharedAccountHealth outage!
            SharedAccountHealth.RecordSuccess();
            Assert.That(SharedAccountHealth.CurrentOutage, Is.Null);
            var (falsePwOk, _, falsePwRes) = await this.AttemptPasswordLoginAsync(providerMock.Object, env.S9Config, loginServer, "savefailu", "SavePw1!").ConfigureAwait(false);
            Assert.That(falsePwOk, Is.False);
            Assert.That(falsePwRes, Is.EqualTo(LoginResult.ConnectionError));
            Assert.That(SharedAccountHealth.CurrentOutage, Is.Not.Null, "SaveChangesAsync()==false on mirror must surface SharedAccountHealth outage.");

            // Part B: local SaveChangesAsync throws during ticket login -> ConnectionError + SharedAccountHealth outage!
            SharedAccountHealth.RecordSuccess();
            throwOnSave = true;
            var ticketStore = new WebLoginTicketStore();
            var (ticket, _) = ticketStore.Issue("savefailu");
            var (throwTkOk, _, throwTkRes) = await this.AttemptTicketLoginAsync(providerMock.Object, env.S9Config, loginServer, "savefailu", ticket, ticketStore).ConfigureAwait(false);
            Assert.That(throwTkOk, Is.False);
            Assert.That(throwTkRes, Is.EqualTo(LoginResult.ConnectionError));
            Assert.That(SharedAccountHealth.CurrentOutage, Is.Not.Null, "Exception during mirror save must surface SharedAccountHealth outage.");
            Assert.That(SharedAccountHealth.CurrentOutage!.Detail, Is.EqualTo("InvalidOperationException"));
        }
        finally
        {
            SharedAccountHealth.RecordSuccess();
        }
    }

    /// <summary>
    /// The account editor of a season's panel opens the account of that season's database (own ids, characters, vault).
    /// Saving a character there doesn't write older shared values back, and a save of the shared values reaches both databases.
    /// </summary>
    /// <param name="season">The season of the panel. All but Season 6.3 have a database of their own.</param>
    /// <returns>The test task.</returns>
    [TestCase(HnmoSeasonInstance.SeasonSix)]
    [TestCase(HnmoSeasonInstance.SeasonNine)]
    [TestCase(HnmoSeasonInstance.Arena)]
    [TestCase(HnmoSeasonInstance.Classic)]
    public async Task AccountEditor_OpensTheSeasonsOwnAccountAsync(string season)
    {
        var separate = season != HnmoSeasonInstance.SeasonSix;
        var env = await this.CreateTwoDatabaseEnvAsync($"ed{season}"[..4]).ConfigureAwait(false);
        using var scope = ConnectionConfigurator.UseTemporarily(new SingleDatabaseSettingProvider(env.S9Conn));
        if (!separate)
        {
            // Season 6.3's own database is the shared one: there is no second store.
            SharedAccountStore.Current = null;
        }

        var configSource = ConfigSource(env.S9Config);
        var writeOps = new AccountWriteOperations(env.S9Provider, configSource, new LoginServer(), AdminOperationTestServices.CreateExecutor("panel"));
        await writeOps.CreateAsync("edithero", "PassOne!", "one@example.test", CancellationToken.None).ConfigureAwait(false);
        await writeOps.CreateAsync("neverin", "PassOne!", "never@example.test", CancellationToken.None).ConfigureAwait(false);
        if (separate)
        {
            await SeasonSharedAccounts.MirrorAsync(SharedAccountStore.Current, () => env.S9Provider.CreateNewPlayerContext(env.S9Config), "edithero").ConfigureAwait(false);
        }

        using (var context = env.S9Provider.CreateNewPlayerContext(env.S9Config))
        {
            var account = (await context.GetAccountByLoginNameAsync("edithero").ConfigureAwait(false))!;
            var character = context.CreateNew<Character>();
            character.Name = "OwnHero";
            character.CharacterClass = env.S9Config.CharacterClasses.First();
            character.CurrentMap = env.S9Config.Maps.First();
            character.Inventory = context.CreateNew<ItemStorage>();
            account.Characters.Add(character);
            account.Vault ??= context.CreateNew<ItemStorage>();
            account.Vault.Money = 77;
            await context.SaveChangesAsync().ConfigureAwait(false);
        }

        var source = new AccountDataSource(NullLogger<AccountDataSource>.Instance, env.S9Provider, configSource);
        IDataSource<Account> accounts = source;
        Assert.That(source.HasSeparateSharedAccounts, Is.EqualTo(separate));
        Assert.That(await source.FindSeasonAccountIdAsync("neverin").ConfigureAwait(false), separate ? Is.Null : Is.Not.Null);
        var sharedId = await ReadAccountIdAsync(env.SharedConn, "edithero").ConfigureAwait(false);
        var ownId = (await source.FindSeasonAccountIdAsync("edithero").ConfigureAwait(false))!.Value;
        Assert.That(ownId, Is.EqualTo(await ReadAccountIdAsync(env.S9Conn, "edithero").ConfigureAwait(false)));

        var edited = await accounts.GetOwnerAsync(ownId, CancellationToken.None).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(edited.Characters.Select(c => c.Name), Is.EqualTo(new[] { "OwnHero" }));
            Assert.That(edited.Vault!.Money, Is.EqualTo(77));
        });

        if (separate)
        {
            Assert.That(sharedId, Is.Not.EqualTo(ownId));
            await source.DiscardChangesAsync().ConfigureAwait(false);
            Assert.That(async () => await source.GetOwnerAsync(sharedId!.Value, CancellationToken.None).ConfigureAwait(false), Throws.InstanceOf<OwnerNotFoundException>(), "an id of the shared database opens nothing here");
            edited = await accounts.GetOwnerAsync(ownId, CancellationToken.None).ConfigureAwait(false);

            // While the editor is open, the shared values change.
            await writeOps.SetSharedDetailsAsync("edithero", new SharedAccountDetails("two@example.test", "vi", new DateTime(2027, 1, 2, 3, 4, 5), "5678"), new SharedAccountDetails("one@example.test", "en", null, null), "test", CancellationToken.None).ConfigureAwait(false);
            await writeOps.SetStateAsync("edithero", AccountState.TemporarilyBanned, "test", CancellationToken.None).ConfigureAwait(false);
            await env.SharedStore.AddCoinsAsync("edithero", new CoinBalances(300, 0, 0)).ConfigureAwait(false);
            await SeasonSharedAccounts.MirrorAsync(SharedAccountStore.Current, () => env.S9Provider.CreateNewPlayerContext(env.S9Config), "edithero").ConfigureAwait(false);
        }

        edited.Characters.Single().Experience = 4711;
        await (await source.GetContextAsync(CancellationToken.None).ConfigureAwait(false)).SaveChangesAsync().ConfigureAwait(false);

        using var verify = env.S9Provider.CreateNewPlayerContext(env.S9Config);
        var own = (await verify.GetAccountByLoginNameAsync("edithero").ConfigureAwait(false))!;
        Assert.That(own.Characters.Single().Experience, Is.EqualTo(4711));
        if (separate)
        {
            var shared = (await source.FindSharedAccountAsync("edithero").ConfigureAwait(false))!;
            Assert.Multiple(() =>
            {
                Assert.That(shared.State, Is.EqualTo(AccountState.TemporarilyBanned));
                Assert.That(shared.EMail, Is.EqualTo("two@example.test"));
                Assert.That(shared.LanguageIsoCode, Is.EqualTo("vi"));
                Assert.That(shared.SecurityCode, Is.EqualTo("5678"));
                Assert.That(shared.ChatBanUntil, Is.EqualTo(new DateTime(2027, 1, 2, 3, 4, 5, DateTimeKind.Utc)));
                Assert.That(shared.Coins.WCoinC, Is.EqualTo(300));
                Assert.That(own.State, Is.EqualTo(shared.State), "the save of the character kept the newer state");
                Assert.That(own.EMail, Is.EqualTo(shared.EMail));
                Assert.That(own.ChatBanUntil, Is.EqualTo(shared.ChatBanUntil));
                Assert.That(own.WCoinC, Is.EqualTo(300));
            });
        }
    }

    private static async Task<Guid?> ReadAccountIdAsync(string connectionString, string loginName)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync().ConfigureAwait(false);
        await using var command = new NpgsqlCommand("SELECT \"Id\" FROM data.\"Account\" WHERE \"LoginName\" = @login", connection);
        command.Parameters.AddWithValue("login", loginName);
        return (Guid?)await command.ExecuteScalarAsync().ConfigureAwait(false);
    }

    private async Task<(
        string SharedConn,
        string S9Conn,
        PostgresSharedAccountStore SharedStore,
        PersistenceContextProvider S9Provider,
        GameConfiguration S9Config)> CreateTwoDatabaseEnvAsync(string suffix)
    {
        var sharedName = $"hnmo_auth_s_{suffix}_{Guid.NewGuid():N}"[..24];
        this._createdDatabases.Add(sharedName);

        var sharedConn = new NpgsqlConnectionStringBuilder(this._baseConnString) { Database = sharedName, Pooling = false, CommandTimeout = 60 }.ConnectionString;
        await ExecuteScalarAsync(this._maintenanceConnString, $"CREATE DATABASE \"{sharedName}\"; SELECT 1;").ConfigureAwait(false);

        var sharedStore = new PostgresSharedAccountStore(sharedConn, NullLoggerFactory.Instance);
        await sharedStore.EnsureSharedSchemaMigratedAsync().ConfigureAwait(false);

        var (s9Conn, s9Provider, s9Config) = await this.CreateSeasonDatabaseAsync(suffix).ConfigureAwait(false);
        SharedAccountStore.Current = sharedStore;
        return (sharedConn, s9Conn, sharedStore, s9Provider, s9Config);
    }

    private async Task<(string Conn, PersistenceContextProvider Provider, GameConfiguration Config)> CreateSeasonDatabaseAsync(string suffix)
    {
        var name = $"hnmo_auth_9_{suffix}_{Guid.NewGuid():N}"[..24];
        this._createdDatabases.Add(name);
        var conn = new NpgsqlConnectionStringBuilder(this._baseConnString) { Database = name, Pooling = false, CommandTimeout = 60 }.ConnectionString;
        await ExecuteScalarAsync(this._maintenanceConnString, $"CREATE DATABASE \"{name}\"; SELECT 1;").ConfigureAwait(false);

        using (ConnectionConfigurator.UseTemporarily(new SingleDatabaseSettingProvider(conn)))
        {
            var provider = new PersistenceContextProvider(NullLoggerFactory.Instance, null);
            provider.EnableHnmoRowPersistence();
            await provider.ApplyAllPendingUpdatesAsync().ConfigureAwait(false);
            return (conn, provider, await EnsureMinimalConfigAsync(provider).ConfigureAwait(false));
        }
    }

    private static async Task<GameConfiguration> EnsureMinimalConfigAsync(PersistenceContextProvider provider)
    {
        using var checkCtx = provider.CreateNewConfigurationContext();
        var existingId = await checkCtx.GetDefaultGameConfigurationIdAsync(CancellationToken.None).ConfigureAwait(false);
        if (existingId is { } foundId && foundId != Guid.Empty)
        {
            IDataSource<GameConfiguration> existingSource = new GameConfigurationDataSource(NullLogger<GameConfigurationDataSource>.Instance, provider);
            return await existingSource.GetOwnerAsync(foundId, CancellationToken.None).ConfigureAwait(false);
        }

        using var ctx = provider.CreateNewContext();
        var config = ctx.CreateNew<GameConfiguration>();
        var map = ctx.CreateNew<GameMapDefinition>();
        map.Number = 0;
        map.Name = "Lorencia";
        map.TerrainData = new byte[ushort.MaxValue + 3];
        config.Maps.Add(map);
        var cls = ctx.CreateNew<CharacterClass>();
        cls.Name = "Dark Knight";
        cls.HomeMap = map;
        config.CharacterClasses.Add(cls);
        var itemDef = ctx.CreateNew<ItemDefinition>();
        itemDef.Group = 14;
        itemDef.Number = 0;
        itemDef.Name = "Apple";
        itemDef.Width = 1;
        itemDef.Height = 1;
        config.Items.Add(itemDef);
        config.MaximumPartySize = 5;
        config.RecoveryInterval = int.MaxValue;
        config.MaximumInventoryMoney = int.MaxValue;
        config.ItemDropDuration = TimeSpan.FromMinutes(1);
        await ctx.SaveChangesAsync().ConfigureAwait(false);

        IDataSource<GameConfiguration> createdSource = new GameConfigurationDataSource(NullLogger<GameConfigurationDataSource>.Instance, provider);
        return await createdSource.GetOwnerAsync(Guid.Empty, CancellationToken.None).ConfigureAwait(false);
    }

    private async Task<(bool Success, Player? Player, LoginResult? Result)> AttemptPasswordLoginAsync(
        IPersistenceContextProvider persistence,
        GameConfiguration config,
        ILoginServer loginServer,
        string loginName,
        string password,
        bool disconnectAfter = true)
    {
        var gameContext = this.CreateGameContext(persistence, config, loginServer);
        var player = new CapturingLoginPlayer(gameContext);
        await gameContext.AddPlayerAsync(player).ConfigureAwait(false);
        await player.PlayerState.TryAdvanceToAsync(PlayerState.LoginScreen).ConfigureAwait(false);

        await new LoginAction().LoginAsync(player, loginName, password).ConfigureAwait(false);
        var success = player.Account is not null && player.LastLoginResult == LoginResult.Ok;
        var res = player.LastLoginResult;
        if (disconnectAfter)
        {
            await player.DisconnectAsync().ConfigureAwait(false);
            if (player.ReleaseLoginServerRegistration() is { } reg)
            {
                await loginServer.LogOffAsync(reg, gameContext.Id).ConfigureAwait(false);
            }
        }

        return (success, disconnectAfter ? null : player, res);
    }

    private async Task<(bool Success, Player? Player, LoginResult? Result)> AttemptTicketLoginAsync(
        IPersistenceContextProvider persistence,
        GameConfiguration config,
        ILoginServer loginServer,
        string loginName,
        string ticket,
        WebLoginTicketStore ticketStore)
    {
        var gameContext = this.CreateGameContext(persistence, config, loginServer);
        var player = new CapturingLoginPlayer(gameContext);
        await gameContext.AddPlayerAsync(player).ConfigureAwait(false);
        await player.PlayerState.TryAdvanceToAsync(PlayerState.LoginScreen).ConfigureAwait(false);

        await new LoginAction().LoginWithTicketAsync(player, loginName, ticket, ticketStore).ConfigureAwait(false);
        var success = player.Account is not null && player.LastLoginResult == LoginResult.Ok;
        var res = player.LastLoginResult;
        await player.DisconnectAsync().ConfigureAwait(false);
        if (player.ReleaseLoginServerRegistration() is { } reg)
        {
            await loginServer.LogOffAsync(reg, gameContext.Id).ConfigureAwait(false);
        }

        return (success, null, res);
    }

    private GameServerContext CreateGameContext(IPersistenceContextProvider persistence, GameConfiguration config, ILoginServer loginServer)
    {
        var mapInitializer = new MapInitializer(config, NullLogger<MapInitializer>.Instance, NullDropGenerator.Instance, null);
        var def = new GameServerDefinition
        {
            ServerID = 0,
            GameConfiguration = config,
            ServerConfiguration = new GameServerConfiguration { MaximumPlayers = 20 },
        };
        var ctx = new GameServerContext(
            def,
            new Mock<IGuildServer>().Object,
            new Mock<IEventPublisher>().Object,
            loginServer,
            new Mock<IFriendServer>().Object,
            persistence,
            mapInitializer,
            NullLoggerFactory.Instance,
            new PlugInManager([], NullLoggerFactory.Instance, null, null),
            NullDropGenerator.Instance,
            new ConfigurationChangeMediator());
        mapInitializer.PlugInManager = ctx.PlugInManager;
        mapInitializer.PathFinderPool = ctx.PathFinderPool;
        this._gameContexts.Add(ctx);
        return ctx;
    }

    private static IServerProvider EmptyServers()
    {
        var m = new Mock<IServerProvider>();
        m.SetupGet(s => s.Servers).Returns([]);
        return m.Object;
    }

    private static IDataSource<GameConfiguration> ConfigSource(GameConfiguration config)
    {
        var m = new Mock<IDataSource<GameConfiguration>>();
        m.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(config);
        return m.Object;
    }

    private static async Task<long> CountAccountsAsync(string connString, string loginName)
        => await ExecuteScalarAsync(
            connString,
            $"SELECT count(*) FROM data.\"Account\" WHERE \"LoginName\" = '{loginName.Replace("'", "''", StringComparison.Ordinal)}';").ConfigureAwait(false);

    private static async Task<long> CountAccountsCaseInsensitiveAsync(string connString, string loginName)
        => await ExecuteScalarAsync(
            connString,
            $"SELECT count(*) FROM data.\"Account\" WHERE lower(\"LoginName\") = lower('{loginName.Replace("'", "''", StringComparison.Ordinal)}');").ConfigureAwait(false);

    private static async Task ExecuteNonQueryAsync(string connectionString, string sql)
    {
        await using var conn = new NpgsqlConnection(connectionString);
        await conn.OpenAsync().ConfigureAwait(false);
        await using var cmd = new NpgsqlCommand(sql, conn);
        await cmd.ExecuteNonQueryAsync().ConfigureAwait(false);
    }

    private static async Task<long> ExecuteScalarAsync(string connectionString, string sql)
    {
        await using var conn = new NpgsqlConnection(connectionString);
        await conn.OpenAsync().ConfigureAwait(false);
        await using var cmd = new NpgsqlCommand(sql, conn);
        var result = await cmd.ExecuteScalarAsync().ConfigureAwait(false);
        return result is null or DBNull ? 0 : Convert.ToInt64(result, System.Globalization.CultureInfo.InvariantCulture);
    }

    private static int FindFreeTcpPort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }

    private static void RunTool(string bin, string tool, params string[] arguments)
    {
        var exe = Path.Combine(bin, OperatingSystem.IsWindows() ? tool + ".exe" : tool);
        using var process = Process.Start(new ProcessStartInfo(exe, arguments)
        {
            UseShellExecute = false,
            RedirectStandardOutput = false,
            RedirectStandardError = false,
            CreateNoWindow = true,
        }) ?? throw new InvalidOperationException($"Failed to start {exe}");
        if (!process.WaitForExit(300_000))
        {
            try { process.Kill(entireProcessTree: true); } catch { }
            throw new TimeoutException($"{tool} timed out after 300s.");
        }

        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException($"{tool} exited with {process.ExitCode}.");
        }
    }

    private sealed class SingleDatabaseSettingProvider(string connectionString) : IDatabaseConnectionSettingProvider
    {
        public Task? Initialization => null;

        public Task InitializeAsync(CancellationToken cancellationToken)
            => cancellationToken.IsCancellationRequested ? Task.FromCanceled(cancellationToken) : Task.CompletedTask;

        public ConnectionSetting GetConnectionSetting<TContextType>()
            where TContextType : DbContext
            => this.GetConnectionSetting(typeof(TContextType));

        public ConnectionSetting GetConnectionSetting(Type contextType)
            => new() { ContextTypeName = contextType.FullName, ConnectionString = connectionString, DatabaseEngine = DatabaseEngine.Npgsql };
    }

    private sealed class CapturingLoginPlayer(IGameContext gameContext) : Player(gameContext)
    {
        public LoginResult? LastLoginResult { get; private set; }

        protected override ICustomPlugInContainer<IViewPlugIn> CreateViewPlugInContainer()
        {
            var loginPlugIn = new Mock<IShowLoginResultPlugIn>();
            loginPlugIn
                .Setup(p => p.ShowLoginResultAsync(It.IsAny<LoginResult>()))
                .Callback<LoginResult>(r => this.LastLoginResult = r)
                .Returns(ValueTask.CompletedTask);

            var banNotice = new Mock<IHnmoBanNoticeViewPlugIn>();
            banNotice.Setup(v => v.SendBanNoticeAsync(It.IsAny<string>())).Returns(ValueTask.CompletedTask);

            var container = new Mock<ICustomPlugInContainer<IViewPlugIn>> { DefaultValue = DefaultValue.Mock };
            container.Setup(c => c.GetPlugIn<IShowLoginResultPlugIn>()).Returns(loginPlugIn.Object);
            container.Setup(c => c.GetPlugIn<IHnmoBanNoticeViewPlugIn>()).Returns(banNotice.Object);
            return container.Object;
        }
    }
}
