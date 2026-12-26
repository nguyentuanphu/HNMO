// <copyright file="SharedAccountWriteAuthorityPostgresTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns.Moderation;
using HNMO.GameLogic.Seasons;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.EntityFramework;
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

/// <summary>
/// Real-PostgreSQL verification of shared-account write authority across distinct <c>hnmo</c>, <c>hnmo_s9</c>,
/// and <c>hnmo_classic</c> databases:
/// <list type="bullet">
/// <item><description>Registration, website &amp; admin password resets, bans, and synthetic-ref coin top-ups target canonical <c>hnmo</c> across restarts and S6 re-enable.</description></item>
/// <item><description>Concurrent duplicate and case-variant registrations create only one canonical account and reject all contenders with 409 Conflict.</description></item>
/// <item><description>Shared DB unavailability fails closed, records <see cref="SharedAccountHealth.CurrentOutage"/>, surfaces the Admin Panel host problem, and recovers cleanly.</description></item>
/// </list>
/// </summary>
[TestFixture]
[NonParallelizable]
internal sealed class SharedAccountWriteAuthorityPostgresTests
{
    private const string PostgresBinEnv = "HNMO_TEST_POSTGRES_BIN";
    private const string PostgresConnEnv = "HNMO_TEST_POSTGRES";
    private const string TestPassword = "wa-pg-test-pw";

    private readonly List<string> _createdDatabases = [];
    private string? _pgTempDir;
    private string? _pgBinDir;
    private string _maintenanceConnString = string.Empty;
    private string _baseConnString = string.Empty;
    private bool _ownsPostgresInstance;
    private ISharedAccountStore? _previousSharedStore;

    /// <summary>Starts or connects to a real PostgreSQL instance for the test fixture.</summary>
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
            this._baseConnString = existingConn;
            this._maintenanceConnString = new NpgsqlConnectionStringBuilder(existingConn)
            {
                Database = "postgres",
                Pooling = false,
                CommandTimeout = 120,
            }.ConnectionString;
            return;
        }

        var bin = Environment.GetEnvironmentVariable(PostgresBinEnv);
        var pgCtlName = OperatingSystem.IsWindows() ? "pg_ctl.exe" : "pg_ctl";
        if (string.IsNullOrWhiteSpace(bin) || !File.Exists(Path.Combine(bin, pgCtlName)))
        {
            Assert.Ignore($"Set {PostgresConnEnv} or {PostgresBinEnv} to run real-PostgreSQL shared-account write-authority tests.");
        }

        this._pgBinDir = bin;
        var port = FindFreeTcpPort();
        this._pgTempDir = Path.Combine(Path.GetTempPath(), $"hnmo-wa-pg-{Guid.NewGuid():N}");
        var dataDir = Path.Combine(this._pgTempDir, "data");
        Directory.CreateDirectory(this._pgTempDir);
        var pwFile = Path.Combine(this._pgTempDir, "pw.txt");
        File.WriteAllText(pwFile, TestPassword);

        RunTool(bin!, "initdb", "-D", dataDir, "-U", "postgres", "--pwfile", pwFile, "-A", "scram-sha-256", "-E", "UTF8", "--locale=C", "--no-sync");
        var socketOpt = OperatingSystem.IsWindows() ? string.Empty : $" -k {dataDir}";
        var startOpts = $"-p {port} -c listen_addresses=127.0.0.1 -c max_connections=200 -c max_prepared_transactions=64 -c fsync=off -c synchronous_commit=off -c full_page_writes=off{socketOpt}";
        RunTool(bin!, "pg_ctl", "start", "-D", dataDir, "-l", Path.Combine(this._pgTempDir, "pg.log"), "-o", startOpts, "-w", "-t", "60");
        this._ownsPostgresInstance = true;

        this._maintenanceConnString = new NpgsqlConnectionStringBuilder
        {
            Host = "127.0.0.1",
            Port = port,
            Username = "postgres",
            Password = TestPassword,
            Database = "postgres",
            Pooling = false,
            CommandTimeout = 120,
        }.ConnectionString;
        this._baseConnString = this._maintenanceConnString;
    }

    /// <summary>Stops owned ephemeral PostgreSQL and drops temporary databases.</summary>
    /// <returns>The cleanup task.</returns>
    [OneTimeTearDown]
    public async Task TearDownPostgresAsync()
    {
        try
        {
            NpgsqlConnection.ClearAllPools();
            if (!string.IsNullOrWhiteSpace(this._maintenanceConnString))
            {
                foreach (var db in this._createdDatabases)
                {
                    try
                    {
                        await ExecuteScalarAsync(
                            this._maintenanceConnString,
                            $"SELECT count(pg_terminate_backend(pid)) FROM pg_stat_activity WHERE datname = '{db}' AND pid <> pg_backend_pid();").ConfigureAwait(false);
                        await ExecuteScalarAsync(this._maintenanceConnString, $"DROP DATABASE IF EXISTS \"{db}\"; SELECT 1;").ConfigureAwait(false);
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

    /// <summary>Saves shared global store state before each test.</summary>
    [SetUp]
    public void SaveSharedState()
    {
        this._previousSharedStore = SharedAccountStore.Current;
        SharedAccountHealth.RecordSuccess();
        SeasonSharedAccounts.Reset();
    }

    /// <summary>Restores shared global store state after each test.</summary>
    [TearDown]
    public void RestoreSharedState()
    {
        SharedAccountStore.Current = this._previousSharedStore;
        SharedAccountHealth.RecordSuccess();
        SeasonSharedAccounts.Reset();
    }

    /// <summary>
    /// Verifies on real PostgreSQL (<c>hnmo</c> + <c>hnmo_s9</c> + <c>hnmo_classic</c>) that registration,
    /// password reset across restart and S6 re-enable, ban persistence across password/ticket login,
    /// and single top-up crediting with synthetic references remain authoritative in shared <c>hnmo</c>.
    /// </summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task RegistrationPasswordResetBanAndTopUp_ClassicAndSeasonNine_PersistAcrossRestartAndS6ReenableAsync()
    {
        var (sharedDb, s9Db, classicDb) = await this.ProvisionSeparateDatabasesAsync("wa_flow").ConfigureAwait(false);
        var sharedStore = new PostgresSharedAccountStore(sharedDb.ConnectionString, NullLoggerFactory.Instance);
        var classicProvider = CreateRealmProvider(classicDb.ConnectionString);
        var s9Provider = CreateRealmProvider(s9Db.ConnectionString);
        var s6Provider = CreateRealmProvider(sharedDb.ConnectionString);
        var login = CreateMockLogin();
        var executor = AdminOperationTestServices.CreateExecutor("panel");

        SharedAccountStore.Current = sharedStore;

        // 1. Register via secondary Classic panel (S6 off).
        var classicAccounts = new AccountController(new AccountWriteOperations(classicProvider, ConfigSource(classicDb.Config), login.Object, executor))
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() },
        };
        var regResult = await classicAccounts.RegisterAsync(
            new AccountRegistration { LoginName = "clauser", Password = "initial-pw-1", EMail = "cla@example.test" },
            CancellationToken.None).ConfigureAwait(false);
        Assert.That(((Microsoft.AspNetCore.Mvc.Infrastructure.IStatusCodeActionResult)regResult).StatusCode, Is.EqualTo(StatusCodes.Status201Created));

        // Canonical hnmo owns clauser; hnmo_classic does not yet hold a shadow row.
        var canonicalAfterReg = await sharedStore.FindAsync("clauser").ConfigureAwait(false);
        Assert.That(canonicalAfterReg, Is.Not.Null);
        Assert.That(await CountAccountsAsync(classicDb.ConnectionString, "clauser").ConfigureAwait(false), Is.Zero);

        // Mirror into both hnmo_classic and hnmo_s9 as first login would.
        Assert.That(
            await SeasonSharedAccounts.MirrorDetailedAsync(sharedStore, () => classicProvider.CreateNewPlayerContext(classicDb.Config), "clauser").ConfigureAwait(false),
            Is.EqualTo(SharedAccountMirrorStatus.Mirrored));
        Assert.That(
            await SeasonSharedAccounts.MirrorDetailedAsync(sharedStore, () => s9Provider.CreateNewPlayerContext(s9Db.Config), "clauser").ConfigureAwait(false),
            Is.EqualTo(SharedAccountMirrorStatus.Mirrored));

        // 2. Password reset from Classic admin/website updates canonical hnmo.
        var classicWriteOps = new AccountWriteOperations(classicProvider, ConfigSource(classicDb.Config), login.Object, executor);
        await classicWriteOps.ResetPasswordAsync("clauser", "reset-pw-2", "Support reset", CancellationToken.None).ConfigureAwait(false);

        // Simulate process restart + S6 re-enable (clear Npgsql pools, reset in-memory caches, switch to Primary S6).
        NpgsqlConnection.ClearAllPools();
        SeasonSharedAccounts.Reset();
        SharedAccountStore.Current = null;

        var s6Controller = new AccountController(new AccountWriteOperations(s6Provider, ConfigSource(sharedDb.Config), login.Object, executor))
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() },
        };
        var dupAfterS6On = await s6Controller.RegisterAsync(
            new AccountRegistration { LoginName = "clauser", Password = "hijack-pw", EMail = "evil@example.test" },
            CancellationToken.None).ConfigureAwait(false);
        Assert.That(dupAfterS6On, Is.InstanceOf<ConflictResult>(), "Re-enabled S6 must reject duplicate takeover of account registered on Classic.");

        using (var s6Players = s6Provider.CreateNewPlayerContext(sharedDb.Config))
        {
            Assert.That(await s6Players.AuthenticateAsync("clauser", "initial-pw-1").ConfigureAwait(false), Is.Null, "Old password must be refused on S6 after restart.");
            Assert.That(await s6Players.AuthenticateAsync("clauser", "reset-pw-2").ConfigureAwait(false), Is.EqualTo(AccountState.Normal));
        }

        // Back to co-hosted secondary mode: MirrorDetailedAsync keeps reset-pw-2 and rejects initial-pw-1 on S9 & Classic.
        SharedAccountStore.Current = sharedStore;
        foreach (var (provider, cfg) in new[] { (s9Provider, s9Db.Config), (classicProvider, classicDb.Config) })
        {
            Assert.That(
                await SeasonSharedAccounts.MirrorDetailedAsync(sharedStore, () => provider.CreateNewPlayerContext(cfg), "clauser").ConfigureAwait(false),
                Is.EqualTo(SharedAccountMirrorStatus.Mirrored));
            using var check = provider.CreateNewPlayerContext(cfg);
            Assert.That(await check.AuthenticateAsync("clauser", "initial-pw-1").ConfigureAwait(false), Is.Null);
            Assert.That(await check.AuthenticateAsync("clauser", "reset-pw-2").ConfigureAwait(false), Is.EqualTo(AccountState.Normal));
        }

        // 3. Single synthetic-reference top-up via Classic panel persists once in hnmo across restart.
        const string syntheticRef = "topup:syn:classic-20261217-01";
        var coinService = new CashShopCoinService(classicProvider, ConfigSource(classicDb.Config));
        var first = await coinService.GrantAsync("clauser", CashShopCoinType.WCoinC, 600, "Bank top-up", syntheticRef, "bank", CancellationToken.None).ConfigureAwait(false);
        var duplicate = await coinService.GrantAsync("clauser", CashShopCoinType.WCoinC, 600, "Bank top-up", syntheticRef, "bank", CancellationToken.None).ConfigureAwait(false);
        Assert.That(first.Status, Is.EqualTo(CashShopCoinGrantStatus.Created));
        Assert.That(duplicate.Status, Is.EqualTo(CashShopCoinGrantStatus.AlreadyGranted));

        NpgsqlConnection.ClearAllPools();
        var applied1 = await sharedStore.ApplyPendingGrantsAsync("clauser", DateTime.UtcNow).ConfigureAwait(false);
        var applied2 = await sharedStore.ApplyPendingGrantsAsync("clauser", DateTime.UtcNow).ConfigureAwait(false);
        Assert.That(applied1?.Balances.WCoinC, Is.EqualTo(1600), "The top-up and the 1000 welcome coins of the registration.");
        Assert.That((await sharedStore.FindAsync("clauser").ConfigureAwait(false))!.Coins.WCoinC, Is.EqualTo(1600), "Repeated restart grant application must not double-credit synthetic ref.");

        // 4. Account ban via Classic persists in shared hnmo and blocks both password AND ticket endpoints across S9/Classic.
        await classicWriteOps.SetStateAsync("clauser", AccountState.Banned, "Policy violation", CancellationToken.None).ConfigureAwait(false);

        NpgsqlConnection.ClearAllPools();
        var s9Tickets = new WebsiteLoginTicketController(s9Provider, ConfigSource(s9Db.Config), banRows: sharedStore.RowBackend)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() },
        };
        var pwTicket = await s9Tickets.IssueAsync(new("clauser", "reset-pw-2")).ConfigureAwait(false);
        var verifiedTicket = await s9Tickets.IssueVerifiedAsync(new("clauser")).ConfigureAwait(false);
        Assert.That((pwTicket as ContentResult)?.StatusCode, Is.EqualTo(StatusCodes.Status403Forbidden));
        Assert.That((verifiedTicket as ContentResult)?.StatusCode, Is.EqualTo(StatusCodes.Status403Forbidden));
        Assert.That(((ContentResult)pwTicket).Content, Does.Contain("blocked"));
    }

    /// <summary>
    /// Setting the coins of an account on real PostgreSQL reads and grants in one transaction, for the shared accounts as
    /// well: several changes at the same moment end with one of the values, and later ones start from it.
    /// </summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task SettingCoinsAtTheSameMomentEndsWithOneOfTheValuesAsync()
    {
        var (sharedDb, _, classicDb) = await this.ProvisionSeparateDatabasesAsync("wa_set").ConfigureAwait(false);
        var sharedStore = new PostgresSharedAccountStore(sharedDb.ConnectionString, NullLoggerFactory.Instance);
        SharedAccountStore.Current = sharedStore;
        var classicProvider = CreateRealmProvider(classicDb.ConnectionString);
        var accounts = new AccountController(new AccountWriteOperations(classicProvider, ConfigSource(classicDb.Config), CreateMockLogin().Object, AdminOperationTestServices.CreateExecutor("panel")))
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() },
        };
        await accounts.RegisterAsync(new AccountRegistration { LoginName = "setuser", Password = "initial-pw-1", EMail = "set@example.test" }, CancellationToken.None).ConfigureAwait(false);

        int[] values = [100, 200, 300, 400];
        await Task.WhenAll(values.Select(value => Task.Run(async () =>
        {
            var service = new CashShopCoinService(classicProvider, ConfigSource(classicDb.Config));
            await service.SetBalanceAsync("setuser", CashShopCoinType.WCoinC, value, "set", "admin").ConfigureAwait(false);
        }))).ConfigureAwait(false);

        var applied = await sharedStore.ApplyPendingGrantsAsync("setuser", DateTime.UtcNow).ConfigureAwait(false);
        Assert.That(applied?.Balances.WCoinC, Is.AnyOf(100, 200, 300, 400));

        var coins = new CashShopCoinService(classicProvider, ConfigSource(classicDb.Config));
        var result = await coins.SetBalanceAsync("setuser", CashShopCoinType.WCoinC, 50, "set", "admin").ConfigureAwait(false);
        Assert.That(result.Amount, Is.EqualTo(50 - applied!.Value.Balances.WCoinC));
        await coins.GrantAsync("setuser", CashShopCoinType.WCoinC, 7, "Bank top-up", "topup:syn:set-01", "bank", CancellationToken.None).ConfigureAwait(false);
        applied = await sharedStore.ApplyPendingGrantsAsync("setuser", DateTime.UtcNow).ConfigureAwait(false);
        Assert.That(applied?.Balances.WCoinC, Is.EqualTo(57));
    }

    /// <summary>
    /// Concurrent duplicate and case-variant registrations against real PostgreSQL must create at most
    /// ONE canonical account in shared <c>hnmo</c> and return <see cref="ConflictResult"/> (409) for every loser.
    /// </summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task ConcurrentDuplicateAndCaseVariantRegistrations_OnlyCreateOneCanonicalAccountAsync()
    {
        var (sharedDb, _, _) = await this.ProvisionSeparateDatabasesAsync("wa_race").ConfigureAwait(false);
        var sharedStore = new PostgresSharedAccountStore(sharedDb.ConnectionString, NullLoggerFactory.Instance);
        SharedAccountStore.Current = sharedStore;

        var login = CreateMockLogin();
        var executor = AdminOperationTestServices.CreateExecutor("api");
        string[] variants =
        [
            "CaseHero",
            "casehero",
            "CASEHERO",
            "cAsEhErO",
            "Casehero",
            "caseHero",
            "CaSeHeRo",
            "CASEhero",
        ];

        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var tasks = variants.Select(variant => Task.Run(async () =>
        {
            await gate.Task.ConfigureAwait(false);
            var controller = CreateControllerWithShared(sharedStore, sharedDb.Config, login.Object, executor);
            controller.ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() };
            var result = await controller.RegisterAsync(
                new AccountRegistration { LoginName = variant, Password = "race-password-1", EMail = $"{variant}@example.test" },
                CancellationToken.None).ConfigureAwait(false);
            return result switch
            {
                ConflictResult => StatusCodes.Status409Conflict,
                Microsoft.AspNetCore.Mvc.Infrastructure.IStatusCodeActionResult { StatusCode: { } status } => status,
                _ => 500,
            };
        })).ToArray();

        gate.SetResult();
        var statusCodes = await Task.WhenAll(tasks).ConfigureAwait(false);

        Assert.That(statusCodes.Count(c => c == StatusCodes.Status201Created), Is.EqualTo(1), $"Expected exactly 1 winner (201) among case variants, got [{string.Join(", ", statusCodes)}].");
        Assert.That(statusCodes.Count(c => c == StatusCodes.Status409Conflict), Is.EqualTo(variants.Length - 1));
        Assert.That(await CountAccountsIgnoreCaseAsync(sharedDb.ConnectionString, "casehero").ConfigureAwait(false), Is.EqualTo(1));
    }

    /// <summary>
    /// Verifies that shared PostgreSQL unavailability sets <see cref="SharedAccountHealth.CurrentOutage"/>,
    /// surfaces the outage in <see cref="HostOverviewService.Problems"/>, and clears cleanly upon recovery.
    /// </summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task OutageAndHostOverview_SharedDbDownSurfacesProblemOnAdminPanelAsync()
    {
        var (sharedDb, _, classicDb) = await this.ProvisionSeparateDatabasesAsync("wa_outage").ConfigureAwait(false);
        var sharedStore = new PostgresSharedAccountStore(sharedDb.ConnectionString, NullLoggerFactory.Instance);
        var classicProvider = CreateRealmProvider(classicDb.ConnectionString);
        var closedPort = FindFreeTcpPort();
        var deadConn = new NpgsqlConnectionStringBuilder(sharedDb.ConnectionString)
        {
            Host = "127.0.0.1",
            Port = closedPort,
            Timeout = 1,
            CommandTimeout = 1,
        }.ConnectionString;
        var brokenStore = new PostgresSharedAccountStore(deadConn, NullLoggerFactory.Instance);
        SharedAccountStore.Current = brokenStore;

        var outcome = await SeasonSharedAccounts.MirrorDetailedAsync(
            brokenStore,
            () => classicProvider.CreateNewPlayerContext(classicDb.Config),
            "nobody").ConfigureAwait(false);
        Assert.That(outcome, Is.EqualTo(SharedAccountMirrorStatus.Unavailable));
        Assert.That(SharedAccountHealth.CurrentOutage, Is.Not.Null);

        var overview = new HostOverview(
            DatabaseUp: true,
            ConnectServerUp: true,
            [new HostSeasonState(HnmoSeasonInstance.Classic, true, true)],
            0,
            TimeSpan.FromMinutes(5),
            HostAddresses.From(new HostSettings { ClassicEnabled = true }, null),
            new LicenseStatusInfo(10, "ok", "ok", "license.hnmo", false),
            new FolderSeatStatus(false, true, 1, "ok", []),
            "1.0.8",
            null,
            [],
            SharedAccountOutage: SharedAccountHealth.CurrentOutage);
        var problems = HostOverviewService.Problems(overview, []);
        Assert.That(problems.Any(p => p.TextEn.Contains("shared account database is unreachable", StringComparison.OrdinalIgnoreCase)), Is.True);
        Assert.That(problems.Any(p => p.TextVi.Contains("tài khoản dùng chung", StringComparison.OrdinalIgnoreCase)), Is.True);

        // Recovery clears SharedAccountHealth.CurrentOutage and the HostOverview problem.
        await SeasonSharedAccounts.MirrorDetailedAsync(
            sharedStore,
            () => classicProvider.CreateNewPlayerContext(classicDb.Config),
            "nobody").ConfigureAwait(false);
        Assert.That(SharedAccountHealth.CurrentOutage, Is.Null);
        Assert.That(HostOverviewService.Problems(overview with { SharedAccountOutage = SharedAccountHealth.CurrentOutage }, []), Is.Empty);
    }

    /// <summary>
    /// i393: every season's program saves a new account and its welcome coins together in the shared database, and the
    /// coins reach the balance once.
    /// </summary>
    /// <param name="season">The season whose program makes the account.</param>
    [TestCase("s6")]
    [TestCase("s9")]
    [TestCase("arena")]
    [TestCase("classic")]
    public async Task NewAccountAndItsWelcomeCoinsAreSavedTogetherAsync(string season)
    {
        var (connection, config) = await this.CreateSingleDatabaseAsync("wc_" + season).ConfigureAwait(false);
        var store = new PostgresSharedAccountStore(connection, NullLoggerFactory.Instance);
        var controller = CreateControllerWithShared(store, config, Mock.Of<ILoginServer>(), AdminOperationTestServices.CreateExecutor("api"));
        controller.ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() };

        var answers = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => controller.RegisterAsync(
            new AccountRegistration { LoginName = "Newbie", Password = "secret1" }, CancellationToken.None))).ConfigureAwait(false);

        Assert.That(answers.Count(a => a is ObjectResult { StatusCode: StatusCodes.Status201Created, Value: HNMO.Web.AdminPanel.Services.WelcomeCoinResult { Coins: "1000 WCoinC", CoinsFailed: false } }), Is.EqualTo(1));
        Assert.That(await ExecuteScalarAsync(connection, "SELECT count(*) FROM data.\"CashShopCoinGrant\" WHERE \"Reference\" = 'welcome-newbie' AND \"Amount\" = 1000").ConfigureAwait(false), Is.EqualTo(1));
        await store.ApplyPendingGrantsAsync("Newbie", DateTime.UtcNow).ConfigureAwait(false);
        await store.ApplyPendingGrantsAsync("Newbie", DateTime.UtcNow).ConfigureAwait(false);
        Assert.That(await ExecuteScalarAsync(connection, "SELECT \"WCoinC\" FROM data.\"Account\" WHERE \"LoginName\" = 'Newbie'").ConfigureAwait(false), Is.EqualTo(1000));
    }

    /// <summary>
    /// i393: coins which the database refuses don't keep a player out: the account is made without them, the answer says
    /// so, and the second try (the player's password again) gives them once.
    /// </summary>
    [Test]
    public async Task AccountIsMadeWhenItsWelcomeCoinsCannotBeSavedAsync()
    {
        var (connection, config) = await this.CreateSingleDatabaseAsync("wcfail").ConfigureAwait(false);
        await ExecuteScalarAsync(
            connection,
            """
            CREATE FUNCTION data.refuse_grant() RETURNS trigger LANGUAGE plpgsql AS $$ BEGIN RAISE EXCEPTION 'refused'; END $$;
            CREATE TRIGGER refuse_grant BEFORE INSERT ON data."CashShopCoinGrant" FOR EACH ROW EXECUTE FUNCTION data.refuse_grant();
            SELECT 1::bigint;
            """).ConfigureAwait(false);
        var store = new PostgresSharedAccountStore(connection, NullLoggerFactory.Instance);
        var controller = CreateControllerWithShared(store, config, Mock.Of<ILoginServer>(), AdminOperationTestServices.CreateExecutor("api"));
        controller.ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() };

        var answer = await controller.RegisterAsync(new AccountRegistration { LoginName = "Newbie", Password = "secret1" }, CancellationToken.None).ConfigureAwait(false);

        Assert.That(answer, Is.InstanceOf<ObjectResult>());
        Assert.That(((ObjectResult)answer).StatusCode, Is.EqualTo(StatusCodes.Status201Created));
        Assert.That(((ObjectResult)answer).Value, Is.EqualTo(new HNMO.Web.AdminPanel.Services.WelcomeCoinResult(string.Empty, true)));
        Assert.That(await CountAccountsAsync(connection, "Newbie").ConfigureAwait(false), Is.EqualTo(1));

        async Task<HNMO.Web.AdminPanel.Services.WelcomeCoinResult> AskAgainAsync()
        {
            using var context = store.CreateNewPlayerContext(config);
            var account = await context.GetAccountByLoginNameAsync("Newbie", "secret1").ConfigureAwait(false);
            return await HNMO.Web.AdminPanel.Services.WelcomeCoins.GiveMissedAsync(context, account!, CancellationToken.None).ConfigureAwait(false);
        }

        Assert.That(await AskAgainAsync().ConfigureAwait(false), Is.EqualTo(new HNMO.Web.AdminPanel.Services.WelcomeCoinResult(string.Empty, true)), "a second try which fails says so");
        await ExecuteScalarAsync(connection, "DROP TRIGGER refuse_grant ON data.\"CashShopCoinGrant\"; SELECT 1::bigint;").ConfigureAwait(false);
        var together = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => Task.Run(AskAgainAsync))).ConfigureAwait(false);
        Assert.That(together, Is.All.EqualTo(new HNMO.Web.AdminPanel.Services.WelcomeCoinResult("1000 WCoinC", false)), "second tries at the same time all see the coins");
        Assert.That(await ExecuteScalarAsync(connection, "SELECT count(*) FROM data.\"CashShopCoinGrant\"").ConfigureAwait(false), Is.EqualTo(1));
    }

    /// <summary>
    /// i393: after the update, player accounts since 11 December which got none receive the coins once; nobody else does,
    /// and nobody twice, also when four programs start side by side and again later.
    /// </summary>
    [Test]
    public async Task MissedWelcomeCoinsAreGivenOnceAsync()
    {
        var (connection, _) = await this.CreateSingleDatabaseAsync("wcmiss").ConfigureAwait(false);
        async Task AddAsync(string login, string date = "2026-12-15T00:00:00Z", string state = "Normal", bool bot = false, bool template = false, string? grant = null)
        {
            using var context = new PostgresSharedAccountStore(connection, NullLoggerFactory.Instance).CreateNewPlayerContext(new GameConfiguration());
            var account = context.CreateNew<Account>();
            account.LoginName = login;
            account.PasswordHash = "x";
            account.RegistrationDate = DateTime.Parse(date, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal);
            account.State = Enum.Parse<AccountState>(state);
            account.IsBot = bot;
            account.IsTemplate = template;
            if (grant is not null)
            {
                var given = context.CreateNew<CashShopCoinGrant>();
                given.AccountId = account.GetId();
                given.Amount = 1000;
                given.Reference = grant;
                given.CreatedAt = DateTime.UtcNow;
            }

            Assert.That(await context.SaveChangesAsync().ConfigureAwait(false), Is.True);
        }

        await AddAsync("Missed").ConfigureAwait(false);
        await AddAsync("firstday", "2026-12-10T13:00:00Z").ConfigureAwait(false);
        await AddAsync("banned", state: "TemporarilyBanned").ConfigureAwait(false);
        await AddAsync("hadother", grant: "topup-1").ConfigureAwait(false);
        await AddAsync("before", "2026-12-10T12:59:59Z").ConfigureAwait(false);
        await AddAsync("gotthem", grant: "welcome-gotthem").ConfigureAwait(false);
        await AddAsync("renamed", grant: "welcome-oldname").ConfigureAwait(false);
        await AddAsync("robot", bot: true).ConfigureAwait(false);
        await AddAsync("template", template: true).ConfigureAwait(false);
        await AddAsync("master", state: "GameMaster").ConfigureAwait(false);
        await AddAsync("Test300").ConfigureAwait(false);

        Task<int?> GiveAsync(int amount) => PostgresMissedWelcomeCoins.GiveOnceAsync(connection, amount, CashShopCoinType.WCoinP, "server", "Welcome coins", ["test300"]);
        var results = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => GiveAsync(500))).ConfigureAwait(false);
        Assert.That(results.Where(r => r is not null), Is.EqualTo(new int?[] { 4 }));
        await AddAsync("later").ConfigureAwait(false);
        Assert.That(await GiveAsync(500).ConfigureAwait(false), Is.Null);

        var got = new List<string>();
        await using var db = new NpgsqlConnection(connection);
        await db.OpenAsync().ConfigureAwait(false);
        await using var read = new NpgsqlCommand("""
            SELECT a."LoginName" || ':' || g."Reference" FROM data."CashShopCoinGrant" g JOIN data."Account" a ON a."Id" = g."AccountId"
            WHERE g."Amount" = 500 AND g."CoinType" = 1 AND g."AppliedAt" IS NULL ORDER BY 1
            """, db);
        await using var rows = await read.ExecuteReaderAsync().ConfigureAwait(false);
        while (await rows.ReadAsync().ConfigureAwait(false))
        {
            got.Add(rows.GetString(0));
        }

        Assert.That(got, Is.EquivalentTo(new[] { "Missed:welcome-missed", "firstday:welcome-firstday", "banned:welcome-banned", "hadother:welcome-hadother" }));
    }

    /// <summary>i393: an amount of 0 gives nothing, and the accounts don't get coins later when the host sets an amount.</summary>
    [Test]
    public async Task NoMissedWelcomeCoinsForAnAmountOfZeroAsync()
    {
        var (connection, _) = await this.CreateSingleDatabaseAsync("wczero").ConfigureAwait(false);
        await ExecuteScalarAsync(connection, "SELECT 1").ConfigureAwait(false);
        Assert.That(await PostgresMissedWelcomeCoins.GiveOnceAsync(connection, 0, CashShopCoinType.WCoinC, "server", "Welcome coins", []).ConfigureAwait(false), Is.Zero);
        Assert.That(await PostgresMissedWelcomeCoins.GiveOnceAsync(connection, 1000, CashShopCoinType.WCoinC, "server", "Welcome coins", []).ConfigureAwait(false), Is.Null);
    }

    /// <summary>Verifies registration language and <see cref="PostgresSharedAccountStore.SetAccountLanguageAsync"/> persist to PostgreSQL.</summary>
    [Test]
    public async Task RegistrationAndSharedStorePersistAccountLanguageInPostgresAsync()
    {
        var (connection, cfg) = await this.CreateSingleDatabaseAsync("lang").ConfigureAwait(false);
        var store = new PostgresSharedAccountStore(connection, NullLoggerFactory.Instance);
        var controller = CreateControllerWithShared(store, cfg, CreateMockLogin().Object, AdminOperationTestServices.CreateExecutor("api"));
        controller.ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() };

        var regResponse = await controller.RegisterAsync(
            new AccountRegistration { LoginName = "langpg", Password = "secret1", LanguageIsoCode = "vi-VN" },
            CancellationToken.None).ConfigureAwait(false);
        Assert.That((regResponse as ObjectResult)?.StatusCode, Is.EqualTo(StatusCodes.Status201Created));

        static async Task<string?> ReadLanguageAsync(string connStr, string login)
        {
            await using var conn = new NpgsqlConnection(connStr);
            await conn.OpenAsync().ConfigureAwait(false);
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = """SELECT "LanguageIsoCode" FROM data."Account" WHERE "LoginName" = @login;""";
            cmd.Parameters.AddWithValue("login", login);
            return (await cmd.ExecuteScalarAsync().ConfigureAwait(false))?.ToString();
        }

        Assert.That(await ReadLanguageAsync(connection, "langpg").ConfigureAwait(false), Is.EqualTo("vi"));
        Assert.That(await store.SetAccountLanguageAsync("LANGPG", "en").ConfigureAwait(false), Is.True);
        Assert.That(await ReadLanguageAsync(connection, "langpg").ConfigureAwait(false), Is.EqualTo("en"));
        Assert.That(await store.SetAccountLanguageAsync("missing", "vi").ConfigureAwait(false), Is.False);
    }

    private async Task<(string Connection, GameConfiguration Config)> CreateSingleDatabaseAsync(string prefix)
    {
        var name = $"hnmo_{prefix}_{Guid.NewGuid().ToString("N")[..10]}";
        this._createdDatabases.Add(name);
        return await this.CreateMigratedDatabaseAsync(name).ConfigureAwait(false);
    }

    private static IPersistenceContextProvider CreateRealmProvider(string realmConn)
    {
        var store = new PostgresSharedAccountStore(realmConn, NullLoggerFactory.Instance);
        var mock = new Mock<IPersistenceContextProvider>();
        mock.Setup(p => p.CreateNewPlayerContext(It.IsAny<GameConfiguration>()))
            .Returns((GameConfiguration cfg) => store.CreateNewPlayerContext(cfg));
        return mock.Object;
    }

    private static AccountController CreateControllerWithShared(
        PostgresSharedAccountStore store,
        GameConfiguration cfg,
        ILoginServer login,
        AdminOperationExecutor executor)
        => new(new AccountWriteOperations(SharedStoreAsProvider(store), ConfigSource(cfg), login, executor, store));

    private static IPersistenceContextProvider SharedStoreAsProvider(PostgresSharedAccountStore store)
    {
        var mock = new Mock<IPersistenceContextProvider>();
        mock.Setup(p => p.CreateNewPlayerContext(It.IsAny<GameConfiguration>()))
            .Returns((GameConfiguration cfg) => store.CreateNewPlayerContext(cfg));
        return mock.Object;
    }

    private async Task<(RealmDb Shared, RealmDb S9, RealmDb Classic)> ProvisionSeparateDatabasesAsync(string prefix)
    {
        var suffix = Guid.NewGuid().ToString("N")[..10];
        var baseName = $"hnmo_{prefix}_{suffix}";
        var s9Name = HnmoSeasonInstance.DatabaseNameFor(HnmoSeasonInstance.SeasonNine, baseName);
        var classicName = HnmoSeasonInstance.DatabaseNameFor(HnmoSeasonInstance.Classic, baseName);
        this._createdDatabases.Add(baseName);
        this._createdDatabases.Add(s9Name);
        this._createdDatabases.Add(classicName);

        var (sharedConn, sharedCfg) = await this.CreateMigratedDatabaseAsync(baseName).ConfigureAwait(false);
        var (s9Conn, s9Cfg) = await this.CreateMigratedDatabaseAsync(s9Name).ConfigureAwait(false);
        var (classicConn, classicCfg) = await this.CreateMigratedDatabaseAsync(classicName).ConfigureAwait(false);

        return (
            new(sharedConn, sharedCfg),
            new(s9Conn, s9Cfg),
            new(classicConn, classicCfg));
    }

    private async Task<(string ConnectionString, GameConfiguration Config)> CreateMigratedDatabaseAsync(string dbName)
    {
        await ExecuteScalarAsync(this._maintenanceConnString, $"CREATE DATABASE \"{dbName}\"; SELECT 1;").ConfigureAwait(false);
        var connStr = new NpgsqlConnectionStringBuilder(this._baseConnString)
        {
            Database = dbName,
            Pooling = false,
            CommandTimeout = 120,
        }.ConnectionString;

        var store = new PostgresSharedAccountStore(connStr, NullLoggerFactory.Instance);
        await store.EnsureSharedSchemaMigratedAsync().ConfigureAwait(false);
        using var scope = ConnectionConfigurator.UseTemporarily(new SingleDatabaseSettingProvider(connStr));
        var provider = new PersistenceContextProvider(NullLoggerFactory.Instance, new NullChangeListener());
        using var cfgContext = provider.CreateNewContext();
        var cfg = cfgContext.CreateNew<GameConfiguration>();
        await cfgContext.SaveChangesAsync().ConfigureAwait(false);
        return (connStr, cfg);
    }

    private sealed class NullChangeListener : IConfigurationChangeListener
    {
        public ValueTask ConfigurationChangedAsync(Type type, Guid id, object configuration, object? parent) => ValueTask.CompletedTask;

        public ValueTask ConfigurationAddedAsync(Type type, Guid id, object configuration, object? parent, Microsoft.EntityFrameworkCore.Metadata.INavigationBase? parentCollectionNavigation) => ValueTask.CompletedTask;

        public ValueTask ConfigurationRemovedAsync(Type type, Guid id, object? parent, Microsoft.EntityFrameworkCore.Metadata.INavigationBase? parentCollectionNavigation) => ValueTask.CompletedTask;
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

    private static Mock<ILoginServer> CreateMockLogin()
    {
        var login = new Mock<ILoginServer>();
        login.Setup(l => l.GetSnapshotAsync()).ReturnsAsync(new Dictionary<string, byte>());
        login.Setup(l => l.TryReserveAccountAsync(It.IsAny<string>(), It.IsAny<int>())).ReturnsAsync(true);
        return login;
    }

    private static IDataSource<GameConfiguration> ConfigSource(GameConfiguration config)
    {
        var mock = new Mock<IDataSource<GameConfiguration>>();
        mock.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(config);
        return mock.Object;
    }

    private static async Task<long> CountAccountsAsync(string connStr, string loginName)
    {
        await using var conn = new NpgsqlConnection(connStr);
        await conn.OpenAsync().ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """SELECT count(*) FROM data."Account" WHERE "LoginName" = @login;""";
        cmd.Parameters.AddWithValue("login", loginName);
        return Convert.ToInt64(await cmd.ExecuteScalarAsync().ConfigureAwait(false), CultureInfo.InvariantCulture);
    }

    private static async Task<long> CountAccountsIgnoreCaseAsync(string connStr, string loginName)
    {
        await using var conn = new NpgsqlConnection(connStr);
        await conn.OpenAsync().ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """SELECT count(*) FROM data."Account" WHERE lower("LoginName") = lower(@login) AND NOT "IsTemplate" AND NOT "IsBot";""";
        cmd.Parameters.AddWithValue("login", loginName);
        return Convert.ToInt64(await cmd.ExecuteScalarAsync().ConfigureAwait(false), CultureInfo.InvariantCulture);
    }

    private static async Task<long> ExecuteScalarAsync(string connectionString, string sql)
    {
        await using var conn = new NpgsqlConnection(connectionString);
        await conn.OpenAsync().ConfigureAwait(false);
        await using var cmd = new NpgsqlCommand(sql, conn);
        var result = await cmd.ExecuteScalarAsync().ConfigureAwait(false);
        return result is null or DBNull ? 0 : Convert.ToInt64(result, CultureInfo.InvariantCulture);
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
        var redirect = !string.Equals(tool, "pg_ctl", StringComparison.OrdinalIgnoreCase);
        using var process = Process.Start(new ProcessStartInfo(exe, arguments)
        {
            UseShellExecute = false,
            RedirectStandardOutput = redirect,
            RedirectStandardError = redirect,
            CreateNoWindow = true,
        }) ?? throw new InvalidOperationException($"Failed to start {exe}");
        var output = redirect ? process.StandardOutput.ReadToEndAsync() : Task.FromResult(string.Empty);
        var error = redirect ? process.StandardError.ReadToEndAsync() : Task.FromResult(string.Empty);
        if (!process.WaitForExit(300_000))
        {
            try { process.Kill(entireProcessTree: true); } catch { }
            throw new TimeoutException($"{tool} timed out after 300s.");
        }

        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException($"{tool} exited with {process.ExitCode}: {error.Result}{output.Result}");
        }
    }

    private sealed record RealmDb(string ConnectionString, GameConfiguration Config);
}
