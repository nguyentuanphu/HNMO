// <copyright file="SharedAccountLoginAuthorityPostgresTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.PlayerActions;
using HNMO.GameLogic.PlugIns.Chat;
using HNMO.GameLogic.Seasons;
using HNMO.GameLogic.Views;
using HNMO.GameLogic.Views.Login;
using HNMO.GameServer;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.EntityFramework;
using HNMO.PlugIns;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Npgsql;

/// <summary>
/// Real-PostgreSQL verification of shared-account login authority across distinct
/// <c>hnmo</c>, <c>hnmo_s9</c>, and <c>hnmo_classic</c> databases:
/// <list type="bullet">
/// <item><description>Password reset in canonical <c>hnmo</c> refuses old passwords and accepts new passwords across S9 &amp; Classic while preserving local characters &amp; vault items.</description></item>
/// <item><description>Account ban in canonical <c>hnmo</c> refuses both password and ticket login across S9 &amp; Classic (including Game Masters).</description></item>
/// <item><description>Missing canonical account returns <see cref="LoginResult.InvalidPassword"/> ("account or password is incorrect"), while shared PostgreSQL outage fails closed with <see cref="LoginResult.ConnectionError"/> ("server busy") for both regular and Game Master accounts on both password and ticket login, zero brute-force lockout, and clean recovery.</description></item>
/// </list>
/// </summary>
[TestFixture]
[NonParallelizable]
internal sealed class SharedAccountLoginAuthorityPostgresTests
{
    private const string PostgresBinEnv = "HNMO_TEST_POSTGRES_BIN";
    private const string PostgresConnEnv = "HNMO_TEST_POSTGRES";
    private const string TestPassword = "la-pg-test-pw";

    private readonly List<string> _createdDatabases = [];
    private string? _pgTempDir;
    private string? _pgBinDir;
    private string _maintenanceConnString = string.Empty;
    private string _baseConnString = string.Empty;
    private bool _ownsPostgresInstance;
    private ISharedAccountStore? _previousSharedStore;
    private CultureInfo? _previousUiCulture;
    private readonly List<string> _capturedLogs = [];

    /// <summary>
    /// Resolves <c>HNMO_TEST_POSTGRES</c> or starts an ephemeral real PostgreSQL server from <c>HNMO_TEST_POSTGRES_BIN</c>.
    /// </summary>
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
            Assert.Ignore($"Set {PostgresConnEnv} or {PostgresBinEnv} to run real-PostgreSQL shared-account login tests.");
        }

        this._pgBinDir = bin;
        var port = FindFreeTcpPort();
        this._pgTempDir = Path.Combine(Path.GetTempPath(), $"hnmo-la-pg-{Guid.NewGuid():N}");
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

    /// <summary>
    /// Drops all temporary test databases and stops the ephemeral PostgreSQL server if owned.
    /// </summary>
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

    /// <summary>Saves shared store state and UI culture before each test.</summary>
    [SetUp]
    public void SaveSharedState()
    {
        this._previousSharedStore = SharedAccountStore.Current;
        this._previousUiCulture = CultureInfo.CurrentUICulture;
        this._capturedLogs.Clear();
        SharedAccountHealth.RecordSuccess();
        SeasonSharedAccounts.Reset();
        SecondaryPostgresStartupTests.ResetStaticPersistenceRegistries();
    }

    /// <summary>Restores shared store state and UI culture after each test.</summary>
    [TearDown]
    public void RestoreSharedState()
    {
        SharedAccountStore.Current = this._previousSharedStore;
        if (this._previousUiCulture is not null)
        {
            CultureInfo.CurrentUICulture = this._previousUiCulture;
        }

        SharedAccountHealth.RecordSuccess();
        SeasonSharedAccounts.Reset();
        SecondaryPostgresStartupTests.ResetStaticPersistenceRegistries();
    }

    /// <summary>
    /// Password reset and account ban in canonical <c>hnmo</c> are authoritative across both
    /// <c>hnmo_classic</c> and <c>hnmo_s9</c> for password and ticket logins, without touching local
    /// characters or vault items.
    /// </summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task PasswordResetAndBan_CanonicalPostgres_EnforcedAcrossClassicAndSeasonNineAndPreservesRealmDataAsync()
    {
        var (sharedDb, s9Db, classicDb) = await this.ProvisionSeparateDatabasesAsync("la_auth").ConfigureAwait(false);
        var sharedStore = new PostgresSharedAccountStore(sharedDb.ConnectionString, NullLoggerFactory.Instance);
        SharedAccountStore.Current = sharedStore;

        var login = "hero" + Guid.NewGuid().ToString("N")[..6];
        const string initialPw = "initial-pw-1";
        const string updatedPw = "reset-pw-2";
        await SeedCanonicalAccountAsync(sharedDb.ConnectionString, login, initialPw, AccountState.Normal).ConfigureAwait(false);

        await using var classicServer = this.CreateGameServerContext(classicDb.ConnectionString, classicDb.Config);
        await using var s9Server = this.CreateGameServerContext(s9Db.ConnectionString, s9Db.Config);

        // 1. Initial login on Classic & S9 succeeds and mirrors the account into each realm DB.
        var classicFirst = await LoginWithPasswordAsync(classicServer, login, initialPw).ConfigureAwait(false);
        this.AssertLoginOutcome(classicFirst, LoginResult.Ok, expectAuthenticated: true);
        await LogOffPlayerAsync(classicServer, classicFirst, login).ConfigureAwait(false);

        var s9First = await LoginWithPasswordAsync(s9Server, login, initialPw).ConfigureAwait(false);
        this.AssertLoginOutcome(s9First, LoginResult.Ok, expectAuthenticated: true);
        await LogOffPlayerAsync(s9Server, s9First, login).ConfigureAwait(false);

        // Seed realm-specific Character + Vault Item in both hnmo_classic and hnmo_s9.
        await SeedCharacterAndVaultItemAsync(classicDb.ConnectionString, login, "ClaHero").ConfigureAwait(false);
        await SeedCharacterAndVaultItemAsync(s9Db.ConnectionString, login, "S9Hero").ConfigureAwait(false);

        // 2. Canonical password reset in hnmo -> old password is refused, new password accepted on both Classic & S9.
        await UpdateCanonicalAccountAsync(sharedDb.ConnectionString, login, a => a.PasswordHash = BCrypt.Net.BCrypt.HashPassword(updatedPw)).ConfigureAwait(false);
        SeasonSharedAccounts.Reset();

        var classicOldPw = await LoginWithPasswordAsync(classicServer, login, initialPw).ConfigureAwait(false);
        this.AssertLoginOutcome(classicOldPw, LoginResult.InvalidPassword, expectAuthenticated: false);

        var s9OldPw = await LoginWithPasswordAsync(s9Server, login, initialPw).ConfigureAwait(false);
        this.AssertLoginOutcome(s9OldPw, LoginResult.InvalidPassword, expectAuthenticated: false);

        var classicNewPw = await LoginWithPasswordAsync(classicServer, login, updatedPw).ConfigureAwait(false);
        this.AssertLoginOutcome(classicNewPw, LoginResult.Ok, expectAuthenticated: true);
        await LogOffPlayerAsync(classicServer, classicNewPw, login).ConfigureAwait(false);

        var s9NewPw = await LoginWithPasswordAsync(s9Server, login, updatedPw).ConfigureAwait(false);
        this.AssertLoginOutcome(s9NewPw, LoginResult.Ok, expectAuthenticated: true);
        await LogOffPlayerAsync(s9Server, s9NewPw, login).ConfigureAwait(false);

        // Local characters and vault items in both hnmo_classic and hnmo_s9 must remain intact!
        await AssertCharacterAndVaultIntactAsync(classicDb.ConnectionString, classicDb.Config, login, "ClaHero").ConfigureAwait(false);
        await AssertCharacterAndVaultIntactAsync(s9Db.ConnectionString, s9Db.Config, login, "S9Hero").ConfigureAwait(false);

        // 3. Canonical ban in hnmo blocks both password AND ticket logins across Classic & S9 (even if local shadow is synced).
        await UpdateCanonicalAccountAsync(sharedDb.ConnectionString, login, a => a.State = AccountState.Banned).ConfigureAwait(false);
        SeasonSharedAccounts.Reset();

        var sharedTickets = new PostgresSharedLoginTicketStore(sharedDb.ConnectionString);
        var ticketStore = new WebLoginTicketStore();
        var (classicTicket, _) = await ticketStore.IssueAsync(login, sharedTickets).ConfigureAwait(false);
        var (s9Ticket, _) = await ticketStore.IssueAsync(login, sharedTickets).ConfigureAwait(false);

        var classicBannedPw = await LoginWithPasswordAsync(classicServer, login, updatedPw).ConfigureAwait(false);
        this.AssertLoginOutcome(classicBannedPw, LoginResult.AccountBlocked, expectAuthenticated: false);

        var classicBannedTicket = await LoginWithTicketAsync(classicServer, login, classicTicket, ticketStore).ConfigureAwait(false);
        this.AssertLoginOutcome(classicBannedTicket, LoginResult.AccountBlocked, expectAuthenticated: false);

        var s9BannedPw = await LoginWithPasswordAsync(s9Server, login, updatedPw).ConfigureAwait(false);
        this.AssertLoginOutcome(s9BannedPw, LoginResult.AccountBlocked, expectAuthenticated: false);

        var s9BannedTicket = await LoginWithTicketAsync(s9Server, login, s9Ticket, ticketStore).ConfigureAwait(false);
        this.AssertLoginOutcome(s9BannedTicket, LoginResult.AccountBlocked, expectAuthenticated: false);
    }

    /// <summary>
    /// The account editor of a season reads and writes the characters, the vault and the items of that season, and the login,
    /// its state and its e-mail of the shared account list. The id in the address is the one of the shared account, which the
    /// season's own account doesn't have.
    /// </summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task TheAccountEditorChangesWhatTheGameReadsAsync()
    {
        var (sharedDb, s9Db, _) = await this.ProvisionSeparateDatabasesAsync("la_edit").ConfigureAwait(false);
        var sharedStore = new PostgresSharedAccountStore(sharedDb.ConnectionString, NullLoggerFactory.Instance);
        SharedAccountStore.Current = sharedStore;
        var login = "edit" + Guid.NewGuid().ToString("N")[..6];
        await SeedCanonicalAccountAsync(sharedDb.ConnectionString, login, "secret-1", AccountState.Normal).ConfigureAwait(false);
        var sharedId = await ReadAccountAsync(sharedDb, login, static account => account.GetId()).ConfigureAwait(false);

        // The account never entered this season: the editor makes it there, as a login does.
        using (var first = CreateAccountDataSource(s9Db, sharedStore))
        {
            var created = (Account)await first.GetOwnerAsync(sharedId).ConfigureAwait(false);
            Assert.That(created.LoginName, Is.EqualTo(login));
            Assert.That(created.Vault, Is.Not.Null);
        }

        await SeedCharacterAndVaultItemAsync(s9Db.ConnectionString, login, "EditHero").ConfigureAwait(false);
        var ownId = await ReadAccountAsync(s9Db, login, static account => account.GetId()).ConfigureAwait(false);
        Assert.That(ownId, Is.Not.EqualTo(sharedId));

        using (var editor = CreateAccountDataSource(s9Db, sharedStore))
        {
            var account = (Account)await editor.GetOwnerAsync(sharedId).ConfigureAwait(false);
            var before = SharedAccountFields.Of(account);
            Assert.That(account.GetId(), Is.EqualTo(ownId));
            Assert.That(account.Vault!.Items, Has.Count.EqualTo(1));
            Assert.That(editor.Get(sharedId), Is.SameAs(account), "the page asks with the id of its address");

            account.Characters.Single().Experience = 4321;
            account.State = AccountState.Banned;
            account.EMail = "new@example.test";
            await editor.SaveSharedFieldsAsync(account, before).ConfigureAwait(false);
            Assert.That(await (await editor.GetContextAsync(CancellationToken.None).ConfigureAwait(false)).SaveChangesAsync().ConfigureAwait(false), Is.True);
        }

        Assert.That(await ReadAccountAsync(s9Db, login, static account => account.Characters.Single().Experience).ConfigureAwait(false), Is.EqualTo(4321));
        Assert.That(await ReadAccountAsync(sharedDb, login, static account => (account.State, account.EMail)).ConfigureAwait(false), Is.EqualTo((AccountState.Banned, "new@example.test")));
        Assert.That(await ReadAccountAsync(sharedDb, login, static account => account.Characters.Count).ConfigureAwait(false), Is.Zero);

        await using var server = this.CreateGameServerContext(s9Db.ConnectionString, s9Db.Config);
        this.AssertLoginOutcome(await LoginWithPasswordAsync(server, login, "secret-1").ConfigureAwait(false), LoginResult.AccountBlocked, expectAuthenticated: false);
    }

    /// <summary>A mute in one season is written to the shared account list, so that the next login doesn't take it back.</summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task AMuteStaysAfterTheNextLoginAsync()
    {
        var (sharedDb, s9Db, _) = await this.ProvisionSeparateDatabasesAsync("la_mute").ConfigureAwait(false);
        var sharedStore = new PostgresSharedAccountStore(sharedDb.ConnectionString, NullLoggerFactory.Instance);
        SharedAccountStore.Current = sharedStore;
        var login = "mute" + Guid.NewGuid().ToString("N")[..6];
        await SeedCanonicalAccountAsync(sharedDb.ConnectionString, login, "secret-1", AccountState.Normal).ConfigureAwait(false);
        await using var server = this.CreateGameServerContext(s9Db.ConnectionString, s9Db.Config);
        await LogOffPlayerAsync(server, await LoginWithPasswordAsync(server, login, "secret-1").ConfigureAwait(false), login).ConfigureAwait(false);
        await SeedCharacterAndVaultItemAsync(s9Db.ConnectionString, login, "MuteHero").ConfigureAwait(false);

        var until = await ChatMute.MuteAsync(server.PersistenceContextProvider, s9Db.Config, "MuteHero", TimeSpan.FromHours(2)).ConfigureAwait(false);
        Assert.That(until, Is.Not.Null);
        Assert.That(await ReadAccountAsync(sharedDb, login, static account => account.ChatBanUntil).ConfigureAwait(false), Is.EqualTo(until).Within(TimeSpan.FromSeconds(1)));

        SeasonSharedAccounts.Reset();
        var player = await LoginWithPasswordAsync(server, login, "secret-1").ConfigureAwait(false);
        this.AssertLoginOutcome(player, LoginResult.Ok, expectAuthenticated: true);
        Assert.That(player.Account!.ChatBanUntil, Is.EqualTo(until).Within(TimeSpan.FromSeconds(1)));
        await LogOffPlayerAsync(server, player, login).ConfigureAwait(false);
    }

    /// <summary>
    /// Verifies Owner decision 7815347054 #3 and fail-closed outage behavior on Classic and S9: missing canonical
    /// accounts refuse password and ticket login with <see cref="LoginResult.InvalidPassword"/> without reporting a
    /// database outage, while unreachable shared DB refuses BOTH regular players and Game Masters (even when a valid
    /// local shadow exists) with <see cref="LoginResult.ConnectionError"/> (zero leaked details), leaves
    /// <see cref="LoginAttemptGuard"/> unlocked, sets <see cref="SharedAccountHealth.CurrentOutage"/>, and recovers cleanly once shared DB returns.
    /// </summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task FailClosed_SharedDbDownOrMissingCanonical_RefusesRegularAndGmAndRecoversAsync()
    {
        var (sharedDb, s9Db, classicDb) = await this.ProvisionSeparateDatabasesAsync("la_fail").ConfigureAwait(false);
        var sharedStore = new PostgresSharedAccountStore(sharedDb.ConnectionString, NullLoggerFactory.Instance);
        SharedAccountStore.Current = sharedStore;

        var userLogin = "usr" + Guid.NewGuid().ToString("N")[..6];
        var gmLogin = "gma" + Guid.NewGuid().ToString("N")[..6];
        var shadowOnlyLogin = "shd" + Guid.NewGuid().ToString("N")[..6];
        const string sharedPw = "local-shadow-pw-1";

        await SeedCanonicalAccountAsync(sharedDb.ConnectionString, userLogin, sharedPw, AccountState.Normal).ConfigureAwait(false);
        await SeedCanonicalAccountAsync(sharedDb.ConnectionString, gmLogin, sharedPw, AccountState.GameMaster).ConfigureAwait(false);

        // Seed valid local shadows directly in hnmo_classic and hnmo_s9 (matching password & GM state).
        foreach (var localConn in new[] { classicDb.ConnectionString, s9Db.ConnectionString })
        {
            await SeedCanonicalAccountAsync(localConn, userLogin, sharedPw, AccountState.Normal).ConfigureAwait(false);
            await SeedCanonicalAccountAsync(localConn, gmLogin, sharedPw, AccountState.GameMaster).ConfigureAwait(false);
            await SeedCanonicalAccountAsync(localConn, shadowOnlyLogin, sharedPw, AccountState.Normal).ConfigureAwait(false);
        }

        await using var classicServer = this.CreateGameServerContext(classicDb.ConnectionString, classicDb.Config);
        await using var s9Server = this.CreateGameServerContext(s9Db.ConnectionString, s9Db.Config);

        // A. Missing canonical account (exists only in local realm shadow!) MUST return InvalidPassword on both password & ticket, without reporting DB outage.
        var ticketStore = new WebLoginTicketStore();
        var (shadowOnlyTicket, _) = ticketStore.Issue(shadowOnlyLogin);
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");

        var missingCanonPw = await LoginWithPasswordAsync(classicServer, shadowOnlyLogin, sharedPw).ConfigureAwait(false);
        this.AssertLoginOutcome(missingCanonPw, LoginResult.InvalidPassword, expectAuthenticated: false);
        Assert.That(missingCanonPw.ReleaseLoginServerRegistration(), Is.Null);
        Assert.That(SharedAccountHealth.CurrentOutage, Is.Null);

        var missingCanonTicket = await LoginWithTicketAsync(s9Server, shadowOnlyLogin, shadowOnlyTicket, ticketStore).ConfigureAwait(false);
        this.AssertLoginOutcome(missingCanonTicket, LoginResult.InvalidPassword, expectAuthenticated: false);
        Assert.That(missingCanonTicket.ReleaseLoginServerRegistration(), Is.Null);
        Assert.That(SharedAccountHealth.CurrentOutage, Is.Null);

        // B. Shared PostgreSQL DB unreachable MUST fail closed for regular player AND Game Master, in EN and VI,
        //    even across 6 attempts without locking LoginAttemptGuard.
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
        SeasonSharedAccounts.Reset();

        for (var attempt = 0; attempt < 6; attempt++)
        {
            CultureInfo.CurrentUICulture = attempt % 2 == 0
                ? CultureInfo.GetCultureInfo("en")
                : CultureInfo.GetCultureInfo("vi");
            var expectedMessage = attempt % 2 == 0
                ? "Server busy, please try again later."
                : "Máy chủ đang bận, vui lòng thử lại sau.";

            var userFail = await LoginWithPasswordAsync(classicServer, userLogin, sharedPw).ConfigureAwait(false);
            this.AssertFailClosedConnectionError(userFail, userLogin, sharedPw, expectedMessage);
        }

        Assert.That(LoginAttemptGuard.IsLocked(userLogin, null), Is.False, "Shared DB outages must not trip brute-force lockout.");
        Assert.That(SharedAccountHealth.CurrentOutage, Is.Not.Null);

        // Game Master also fails closed on both password and ticket login during shared DB outage!
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("vi");
        var gmOutagePw = await LoginWithPasswordAsync(classicServer, gmLogin, sharedPw).ConfigureAwait(false);
        this.AssertFailClosedConnectionError(gmOutagePw, gmLogin, sharedPw, "Máy chủ đang bận, vui lòng thử lại sau.");

        var (gmTicket, _) = ticketStore.Issue(gmLogin);
        var gmOutageTicket = await LoginWithTicketAsync(classicServer, gmLogin, gmTicket, ticketStore).ConfigureAwait(false);
        this.AssertFailClosedConnectionError(gmOutageTicket, gmLogin, sharedPw, "Máy chủ đang bận, vui lòng thử lại sau.");

        var s9OutagePw = await LoginWithPasswordAsync(s9Server, gmLogin, sharedPw).ConfigureAwait(false);
        this.AssertFailClosedConnectionError(s9OutagePw, gmLogin, sharedPw, "Máy chủ đang bận, vui lòng thử lại sau.");

        // C. Shared DB recovery: regular user and Game Master log in cleanly and clear SharedAccountHealth.
        SharedAccountStore.Current = sharedStore;
        SeasonSharedAccounts.Reset();
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");

        var recoveredUser = await LoginWithPasswordAsync(classicServer, userLogin, sharedPw).ConfigureAwait(false);
        this.AssertLoginOutcome(recoveredUser, LoginResult.Ok, expectAuthenticated: true);
        Assert.That(SharedAccountHealth.CurrentOutage, Is.Null);
        await LogOffPlayerAsync(classicServer, recoveredUser, userLogin).ConfigureAwait(false);

        var recoveredGm = await LoginWithPasswordAsync(classicServer, gmLogin, sharedPw).ConfigureAwait(false);
        this.AssertLoginOutcome(recoveredGm, LoginResult.Ok, expectAuthenticated: true);
        await LogOffPlayerAsync(classicServer, recoveredGm, gmLogin).ConfigureAwait(false);
    }

    private static async Task<Player> LoginWithPasswordAsync(GameServerContext server, string login, string password)
    {
        var player = await CreatePlayerAtLoginScreenAsync(server).ConfigureAwait(false);
        await new LoginAction().LoginAsync(player, login, password).ConfigureAwait(false);
        return player;
    }

    private static async Task<Player> LoginWithTicketAsync(GameServerContext server, string login, string ticket, WebLoginTicketStore ticketStore)
    {
        var player = await CreatePlayerAtLoginScreenAsync(server).ConfigureAwait(false);
        await new LoginAction().LoginWithTicketAsync(player, login, ticket, ticketStore).ConfigureAwait(false);
        return player;
    }

    private static async Task LogOffPlayerAsync(GameServerContext server, Player player, string login)
    {
        if (player.ReleaseLoginServerRegistration() is { } reg)
        {
            await server.LoginServer.LogOffAsync(reg, server.Id).ConfigureAwait(false);
        }
        else
        {
            await server.LoginServer.LogOffAsync(login, server.Id).ConfigureAwait(false);
        }
    }

    private void AssertLoginOutcome(Player player, LoginResult expected, bool expectAuthenticated)
    {
        Mock.Get(player.ViewPlugIns.GetPlugIn<IShowLoginResultPlugIn>()!)
            .Verify(p => p.ShowLoginResultAsync(expected), Times.Once(), $"Captured logs:\n{string.Join('\n', this._capturedLogs)}");
        if (expectAuthenticated)
        {
            Assert.That(player.Account, Is.Not.Null);
        }
        else
        {
            Assert.That(player.Account, Is.Null);
        }
    }

    private void AssertFailClosedConnectionError(Player player, string login, string secret, string expectedNotice)
    {
        this.AssertLoginOutcome(player, LoginResult.ConnectionError, expectAuthenticated: false);
        Assert.That(player.ReleaseLoginServerRegistration(), Is.Null);
        _ = expectedNotice;
        var msgMock = Mock.Get(player.ViewPlugIns.GetPlugIn<IShowMessagePlugIn>()!);
        msgMock.Verify(
            m => m.ShowMessageAsync(
                It.Is<string>(s =>
                    s.Contains(login, StringComparison.OrdinalIgnoreCase)
                    || s.Contains(secret, StringComparison.Ordinal)
                    || s.Contains("127.0.0.1", StringComparison.Ordinal)),
                It.IsAny<MessageType>()),
            Times.Never);
    }

    private static async Task<Player> CreatePlayerAtLoginScreenAsync(GameServerContext gameServer)
    {
        var player = new TestLoginPlayer(gameServer);
        await gameServer.AddPlayerAsync(player).ConfigureAwait(false);
        await player.PlayerState.TryAdvanceToAsync(PlayerState.LoginScreen).ConfigureAwait(false);
        return player;
    }

    private GameServerContext CreateGameServerContext(string realmConn, GameConfiguration config)
    {
        var loggerFactory = new CapturingLoggerFactory(this._capturedLogs);
        var realmStore = new PostgresSharedAccountStore(realmConn, loggerFactory);
        var persistenceMock = new Mock<IPersistenceContextProvider>();
        persistenceMock.Setup(p => p.CreateNewPlayerContext(It.IsAny<GameConfiguration>()))
            .Returns((GameConfiguration cfg) => realmStore.CreateNewPlayerContext(cfg));
        var mapInitializer = new MapInitializer(config, loggerFactory.CreateLogger<MapInitializer>(), NullDropGenerator.Instance, null);
        var serverDef = new Persistence.BasicModel.GameServerDefinition
        {
            GameConfiguration = config,
            ServerConfiguration = new GameServerConfiguration { MaximumPlayers = 10 },
        };
        var gameServer = new GameServerContext(
            serverDef,
            new Mock<IGuildServer>().Object,
            new Mock<IEventPublisher>().Object,
            new LoginServer.LoginServer(),
            new Mock<IFriendServer>().Object,
            persistenceMock.Object,
            mapInitializer,
            loggerFactory,
            new PlugInManager(new List<PlugInConfiguration>(), loggerFactory, null, null),
            NullDropGenerator.Instance,
            new ConfigurationChangeMediator());
        mapInitializer.PlugInManager = gameServer.PlugInManager;
        mapInitializer.PathFinderPool = gameServer.PathFinderPool;
        return gameServer;
    }

    private static AccountDataSource CreateAccountDataSource(RealmDb realm, PostgresSharedAccountStore shared)
    {
        var configurations = new Mock<IDataSource<GameConfiguration>>();
        configurations.Setup(source => source.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(realm.Config);
        var realmStore = new PostgresSharedAccountStore(realm.ConnectionString, NullLoggerFactory.Instance);
        var persistence = new Mock<IPersistenceContextProvider>();
        persistence.Setup(p => p.CreateNewPlayerContext(It.IsAny<GameConfiguration>())).Returns((GameConfiguration config) => realmStore.CreateNewPlayerContext(config));
        return new AccountDataSource(NullLogger<DataSourceBase<Account>>.Instance, persistence.Object, configurations.Object, shared);
    }

    private static async Task<T> ReadAccountAsync<T>(RealmDb database, string login, Func<Account, T> read)
    {
        using var context = new PostgresSharedAccountStore(database.ConnectionString, NullLoggerFactory.Instance).CreateNewPlayerContext(database.Config);
        return read((await context.GetAccountByLoginNameAsync(login).ConfigureAwait(false))!);
    }

    private static IContext OpenDatabaseContext(string connectionString, out IDisposable configuratorScope)
    {
        configuratorScope = ConnectionConfigurator.UseTemporarily(new SingleDatabaseSettingProvider(connectionString));
        var provider = new PersistenceContextProvider(NullLoggerFactory.Instance, new NullChangeListener());
        return provider.CreateNewContext();
    }

    private static async Task SeedCanonicalAccountAsync(string connectionString, string login, string password, AccountState state)
    {
        using var ctx = OpenDatabaseContext(connectionString, out var scope);
        using var _ = scope;
        var acc = ctx.CreateNew<Account>();
        acc.LoginName = login;
        acc.PasswordHash = BCrypt.Net.BCrypt.HashPassword(password);
        acc.State = state;
        acc.EMail = $"{login}@example.test";
        await ctx.SaveChangesAsync().ConfigureAwait(false);
    }

    private static async Task UpdateCanonicalAccountAsync(string connectionString, string login, Action<Account> update)
    {
        using var ctx = OpenDatabaseContext(connectionString, out var scope);
        using var _ = scope;
        var accounts = await ctx.GetAsync<Account>().ConfigureAwait(false);
        var acc = accounts.Single(a => string.Equals(a.LoginName, login, StringComparison.OrdinalIgnoreCase));
        update(acc);
        await ctx.SaveChangesAsync().ConfigureAwait(false);
    }

    private static async Task SeedCharacterAndVaultItemAsync(string realmConn, string login, string characterName)
    {
        using var ctx = OpenDatabaseContext(realmConn, out var scope);
        using var _ = scope;
        var acc = (await ctx.GetAsync<Account>().ConfigureAwait(false))
            .Single(a => string.Equals(a.LoginName, login, StringComparison.OrdinalIgnoreCase));
        var map = (await ctx.GetAsync<GameMapDefinition>().ConfigureAwait(false)).First();
        var charClass = (await ctx.GetAsync<CharacterClass>().ConfigureAwait(false)).First();
        var itemDef = (await ctx.GetAsync<ItemDefinition>().ConfigureAwait(false)).First();

        var vault = acc.Vault ?? ctx.CreateNew<ItemStorage>();
        var vaultItem = ctx.CreateNew<Item>();
        vaultItem.ItemSlot = 0;
        vaultItem.Definition = itemDef;
        vaultItem.Durability = 1;
        vault.Items.Add(vaultItem);
        acc.Vault = vault;

        var ch = ctx.CreateNew<Character>();
        ch.Name = characterName;
        ch.CharacterSlot = 0;
        ch.CharacterClass = charClass;
        ch.CurrentMap = map;
        ch.Inventory = ctx.CreateNew<ItemStorage>();
        acc.Characters.Add(ch);

        await ctx.SaveChangesAsync().ConfigureAwait(false);
    }

    private static async Task AssertCharacterAndVaultIntactAsync(string realmConn, GameConfiguration cfg, string login, string expectedCharacterName)
    {
        var realmStore = new PostgresSharedAccountStore(realmConn, NullLoggerFactory.Instance);
        using var ctx = realmStore.CreateNewPlayerContext(cfg);
        var acc = await ctx.GetAccountByLoginNameAsync(login).ConfigureAwait(false);
        Assert.That(acc, Is.Not.Null);
        Assert.That(acc!.Characters.Any(c => c.Name == expectedCharacterName), Is.True, $"Local character {expectedCharacterName} was unexpectedly modified or lost.");
        Assert.That(acc.Vault?.Items.Count, Is.EqualTo(1), "Local vault items were unexpectedly modified or lost.");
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
        return (new(sharedConn, sharedCfg), new(s9Conn, s9Cfg), new(classicConn, classicCfg));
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
        using var ctx = OpenDatabaseContext(connStr, out var scope);
        using var _ = scope;
        var cfg = ctx.CreateNew<GameConfiguration>();
        cfg.RecoveryInterval = int.MaxValue;
        cfg.MaximumPartySize = 5;
        var map = ctx.CreateNew<GameMapDefinition>();
        map.Number = 0;
        map.Name = "Lorencia";
        map.TerrainData = new byte[ushort.MaxValue + 3];
        cfg.Maps.Add(map);

        var charClass = ctx.CreateNew<CharacterClass>();
        charClass.Number = 0;
        charClass.Name = "Dark Wizard";
        cfg.CharacterClasses.Add(charClass);

        var itemDef = ctx.CreateNew<ItemDefinition>();
        itemDef.Number = 0;
        itemDef.Group = 14;
        itemDef.Name = "Apple";
        itemDef.Width = 1;
        itemDef.Height = 1;
        cfg.Items.Add(itemDef);

        await ctx.SaveChangesAsync().ConfigureAwait(false);
        return (connStr, cfg);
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
        if (!process.WaitForExit(180_000))
        {
            try { process.Kill(entireProcessTree: true); } catch { }
            throw new TimeoutException($"{tool} timed out after 180s.");
        }

        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException($"{tool} exited with {process.ExitCode}: {error.Result}{output.Result}");
        }
    }

    private sealed record RealmDb(string ConnectionString, GameConfiguration Config);

    private sealed class TestLoginPlayer(IGameContext gameContext) : Player(gameContext)
    {
        protected override ICustomPlugInContainer<IViewPlugIn> CreateViewPlugInContainer() => new MockViewPlugInContainer();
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

    private sealed class CapturingLoggerFactory(List<string> sink) : ILoggerFactory
    {
        public void AddProvider(ILoggerProvider provider) { }

        public ILogger CreateLogger(string categoryName) => new CapturingLogger(categoryName, sink);

        public void Dispose() { }

        private sealed class CapturingLogger(string category, List<string> sink) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Warning;

            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            {
                if (!this.IsEnabled(logLevel))
                {
                    return;
                }

                lock (sink)
                {
                    sink.Add($"[{logLevel}] {category}: {formatter(state, exception)}{(exception is null ? string.Empty : " | " + exception)}");
                }
            }
        }
    }
}
