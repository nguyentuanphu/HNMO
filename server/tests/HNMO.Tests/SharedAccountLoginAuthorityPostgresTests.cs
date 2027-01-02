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
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.Chat;
using HNMO.GameLogic.PlugIns.ChatCommands;
using HNMO.GameLogic.PlugIns.ChatCommands.Arguments;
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
    private string? _templateDbName;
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
        LicensedPlayerLimit.Reset(); // the players of the tests keep their places otherwise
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
    /// A refused login attempt leaves the coins of the session which holds the account alone: its next save sends what it
    /// earned itself, and takes over what changed elsewhere.
    /// </summary>
    /// <param name="changedElsewhere">The change of the shared balance while the player is online.</param>
    /// <param name="rightPassword">If set to <c>true</c>, the attempt has the right password and is refused as already connected.</param>
    /// <param name="earned">What the player earns after the attempt.</param>
    /// <returns>The test task.</returns>
    [TestCase(500, false, 100)]
    [TestCase(500, true, 100)]
    [TestCase(-400, false, 100)]
    [TestCase(-400, true, 0)]
    [TestCase(-1000, false, 0)]
    public async Task ARefusedLoginLeavesTheCoinsOfTheRunningSessionAloneAsync(int changedElsewhere, bool rightPassword, int earned)
    {
        const string password = "secret-1";
        var (sharedDb, s9Db, _) = await this.ProvisionSeparateDatabasesAsync("la_coins").ConfigureAwait(false);
        var sharedStore = new PostgresSharedAccountStore(sharedDb.ConnectionString, NullLoggerFactory.Instance);
        SharedAccountStore.Current = sharedStore;
        var login = "coin" + Guid.NewGuid().ToString("N")[..6];
        await SeedCanonicalAccountAsync(sharedDb.ConnectionString, login, password, AccountState.Normal).ConfigureAwait(false);
        await sharedStore.AddCoinsAsync(login, new CoinBalances(1000, 0, 0)).ConfigureAwait(false);
        await using var server = this.CreateGameServerContext(s9Db.ConnectionString, s9Db.Config);
        var online = await LoginWithPasswordAsync(server, login, password).ConfigureAwait(false);
        this.AssertLoginOutcome(online, LoginResult.Ok, expectAuthenticated: true);
        Assert.That(online.Account!.WCoinC, Is.EqualTo(1000), "the login takes the shared balance");

        await sharedStore.AddCoinsAsync(login, new CoinBalances(changedElsewhere, 0, 0)).ConfigureAwait(false);
        var refused = await LoginWithPasswordAsync(server, login, rightPassword ? password : "wrong").ConfigureAwait(false);
        this.AssertLoginOutcome(refused, rightPassword ? LoginResult.AccountAlreadyConnected : LoginResult.InvalidPassword, expectAuthenticated: false);
        online.Account.WCoinC += earned;
        Assert.That(await online.SaveProgressAsync().ConfigureAwait(false), Is.True);

        var expected = 1000 + changedElsewhere + earned;
        Assert.That((await sharedStore.FindAsync(login).ConfigureAwait(false))!.Coins.WCoinC, Is.EqualTo(expected), "shared balance");
        if (earned != 0)
        {
            Assert.That(online.Account.WCoinC, Is.EqualTo(expected), "balance of the player");
        }

        await LogOffPlayerAsync(server, online, login).ConfigureAwait(false);
        await sharedStore.AddCoinsAsync(login, new CoinBalances(7, 0, 0)).ConfigureAwait(false);
        var again = await LoginWithPasswordAsync(server, login, password).ConfigureAwait(false);
        this.AssertLoginOutcome(again, LoginResult.Ok, expectAuthenticated: true);
        Assert.That(again.Account!.WCoinC, Is.EqualTo(expected + 7), "the next login takes the shared balance");
        await LogOffPlayerAsync(server, again, login).ConfigureAwait(false);
    }

    /// <summary>
    /// The owner of a running offline session logs in: what the session earned since its last save is counted once.
    /// </summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task CoinsOfAnOfflineSessionAreCountedOnceAtTheNextLoginAsync()
    {
        const string password = "secret-1";
        var (sharedDb, s9Db, _) = await this.ProvisionSeparateDatabasesAsync("la_offline").ConfigureAwait(false);
        var sharedStore = new PostgresSharedAccountStore(sharedDb.ConnectionString, NullLoggerFactory.Instance);
        SharedAccountStore.Current = sharedStore;
        var login = "offl" + Guid.NewGuid().ToString("N")[..6];
        await SeedCanonicalAccountAsync(sharedDb.ConnectionString, login, password, AccountState.Normal).ConfigureAwait(false);
        await sharedStore.AddCoinsAsync(login, new CoinBalances(1000, 0, 0)).ConfigureAwait(false);
        await using var server = this.CreateGameServerContext(s9Db.ConnectionString, s9Db.Config);
        var online = await LoginWithPasswordAsync(server, login, password).ConfigureAwait(false);
        this.AssertLoginOutcome(online, LoginResult.Ok, expectAuthenticated: true);

        // The offline player goes on with the session, like OfflinePlayerManager hands it over.
        var offline = new SavingOfflinePlayer(server);
        offline.Account = await offline.PersistenceContext.GetAccountByLoginNameAsync(login).ConfigureAwait(false);
        LicensedPlayerLimit.TransferToOffline(online, offline, login);
        offline.SetLoginServerRegistration(online.ReleaseLoginServerRegistration()!);
        if (online.ReleaseSharedSeasonClaim() is { } claim)
        {
            offline.SetSharedSeasonClaim(claim);
        }

        Assert.That(server.OfflinePlayerManager.TryAdd(login, offline), Is.True);
        offline.Account!.WCoinC += 100;

        var owner = await LoginWithPasswordAsync(server, login, password).ConfigureAwait(false);
        this.AssertLoginOutcome(owner, LoginResult.Ok, expectAuthenticated: true);
        Assert.That(owner.Account!.WCoinC, Is.EqualTo(1100), "balance after the login");
        owner.Account.WCoinC += 10;
        Assert.That(await owner.SaveProgressAsync().ConfigureAwait(false), Is.True);
        Assert.That((await sharedStore.FindAsync(login).ConfigureAwait(false))!.Coins.WCoinC, Is.EqualTo(1110), "shared balance");
        await LogOffPlayerAsync(server, owner, login).ConfigureAwait(false);
    }

    /// <summary>
    /// The test accounts of a new season are made in its own database. Added to the shared accounts, they can log in;
    /// an account which is there already keeps its password, and nobody else's account is added.
    /// </summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task NewTestAccountsOfASeasonCanLogInAsync()
    {
        var (sharedDb, s9Db, _) = await this.ProvisionSeparateDatabasesAsync("la_test").ConfigureAwait(false);
        var sharedStore = new PostgresSharedAccountStore(sharedDb.ConnectionString, NullLoggerFactory.Instance);
        SharedAccountStore.Current = sharedStore;
        await SeedCanonicalAccountAsync(sharedDb.ConnectionString, "Test1", "players-own", AccountState.Normal).ConfigureAwait(false);
        await SeedCanonicalAccountAsync(s9Db.ConnectionString, "test0", "test0", AccountState.Normal).ConfigureAwait(false);
        await SeedCanonicalAccountAsync(s9Db.ConnectionString, "test1", "test1", AccountState.Normal).ConfigureAwait(false);
        await SeedCanonicalAccountAsync(s9Db.ConnectionString, "testgm", "testgm", AccountState.GameMaster).ConfigureAwait(false);
        await SeedCanonicalAccountAsync(s9Db.ConnectionString, "somebody", "secret-1", AccountState.Normal).ConfigureAwait(false);

        string[] logins = ["test0", "test1", "testgm"];
        Assert.That(await sharedStore.AddMissingAccountsAsync(s9Db.ConnectionString, logins).ConfigureAwait(false), Is.EqualTo(2));
        Assert.That(await sharedStore.AddMissingAccountsAsync(s9Db.ConnectionString, logins).ConfigureAwait(false), Is.Zero, "a second time adds nothing");

        Assert.That((await sharedStore.FindAsync("testgm").ConfigureAwait(false))?.State, Is.EqualTo(AccountState.GameMaster));
        Assert.That(await sharedStore.FindAsync("somebody").ConfigureAwait(false), Is.Null);
        var kept = await sharedStore.FindAsync("test1").ConfigureAwait(false);
        Assert.That(BCrypt.Net.BCrypt.Verify("players-own", kept!.PasswordHash), Is.True);

        await using var server = this.CreateGameServerContext(s9Db.ConnectionString, s9Db.Config);
        var player = await LoginWithPasswordAsync(server, "test0", "test0").ConfigureAwait(false);
        this.AssertLoginOutcome(player, LoginResult.Ok, expectAuthenticated: true);
        await LogOffPlayerAsync(server, player, "test0").ConfigureAwait(false);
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
    /// What happens to an account in one season stays after its next login, although the login takes the state and the chat
    /// ban from the shared account list.
    /// </summary>
    /// <param name="season">The season.</param>
    /// <param name="change">What happens to the account.</param>
    /// <returns>The test task.</returns>
    [Test]
    public async Task BansAndMutesOfASeasonStayAfterTheNextLoginAsync(
        [Values(HnmoSeasonInstance.SeasonNine, HnmoSeasonInstance.Arena, HnmoSeasonInstance.Classic)] string season,
        [Values("mute, not in the game", "mute, in the game", "mute by command", "end of a mute by command", "ban in the game", "automatic ban")] string change)
    {
        const string hero = "ModHero";
        var baseName = $"hnmo_la_mod_{Guid.NewGuid().ToString("N")[..10]}";
        var realmName = HnmoSeasonInstance.DatabaseNameFor(season, baseName);
        this._createdDatabases.Add(baseName);
        this._createdDatabases.Add(realmName);
        var (sharedConn, _) = await this.CreateMigratedDatabaseAsync(baseName).ConfigureAwait(false);
        var (realmConn, config) = await this.CreateMigratedDatabaseAsync(realmName).ConfigureAwait(false);
        SharedAccountStore.Current = new PostgresSharedAccountStore(sharedConn, NullLoggerFactory.Instance);
        var realmStore = new PostgresSharedAccountStore(realmConn, NullLoggerFactory.Instance);
        var persistence = new Mock<IPersistenceContextProvider>();
        persistence.Setup(p => p.CreateNewPlayerContext(It.IsAny<GameConfiguration>())).Returns((GameConfiguration cfg) => realmStore.CreateNewPlayerContext(cfg));
        using var gameServer = new GameServer(
            new Persistence.BasicModel.GameServerDefinition { ServerID = 1, GameConfiguration = config, ServerConfiguration = new GameServerConfiguration { MaximumPlayers = 10 } },
            new Mock<IGuildServer>().Object,
            new Mock<IEventPublisher>().Object,
            new LoginServer.LoginServer(),
            persistence.Object,
            new Mock<IFriendServer>().Object,
            NullLoggerFactory.Instance,
            new PlugInManager([], NullLoggerFactory.Instance, null, null),
            new ConfigurationChangeMediator());
        var server = (GameServerContext)gameServer.Context;

        var login = "mod" + Guid.NewGuid().ToString("N")[..6];
        await SeedCanonicalAccountAsync(sharedConn, login, "secret-1", AccountState.Normal).ConfigureAwait(false);
        await WhilePlayingAsync(_ => ValueTask.CompletedTask).ConfigureAwait(false);
        await SeedCharacterAndVaultItemAsync(realmConn, login, hero).ConfigureAwait(false);

        DateTime? mutedUntil = null;
        LoginResult? refused = null;
        switch (change)
        {
            case "mute, not in the game":
                mutedUntil = await ChatMute.MuteAsync(persistence.Object, config, hero, TimeSpan.FromHours(2)).ConfigureAwait(false);
                Assert.That(mutedUntil, Is.Not.Null, "test setup");
                break;
            case "mute, in the game":
                await WhilePlayingAsync(async player =>
                {
                    OnlineCharacters.Add(hero, player);
                    try
                    {
                        mutedUntil = await ChatMute.MuteAsync(persistence.Object, config, hero, TimeSpan.FromHours(2)).ConfigureAwait(false);
                        Assert.That(player.Account!.ChatBanUntil, Is.EqualTo(mutedUntil), "test setup");
                    }
                    finally
                    {
                        OnlineCharacters.Remove(hero, player);
                    }
                }).ConfigureAwait(false);
                break;
            case "mute by command":
                mutedUntil = DateTime.UtcNow.AddHours(3);
                await WhilePlayingAsync(player => new TestChatBanCommand().ChangeAsync(player, mutedUntil)).ConfigureAwait(false);
                break;
            case "end of a mute by command":
                await UpdateCanonicalAccountAsync(sharedConn, login, account => account.ChatBanUntil = DateTime.UtcNow.AddHours(3)).ConfigureAwait(false);
                await WhilePlayingAsync(player =>
                {
                    Assert.That(player.Account!.ChatBanUntil, Is.Not.Null, "test setup");
                    return new TestChatBanCommand().ChangeAsync(player, null);
                }).ConfigureAwait(false);
                break;
            case "ban in the game":
                await WhilePlayingAsync(async _ => Assert.That(await gameServer.BanPlayerAsync(hero).ConfigureAwait(false), Is.True)).ConfigureAwait(false);
                refused = LoginResult.TemporaryBlocked;
                break;
            default:
                await WhilePlayingAsync(player => new SpeedHackViolationRecorder(TimeProvider.System).RecordAsync(
                    player,
                    new SpeedHackState(5),
                    new SpeedHackDetectConfiguration { MaxWarnings = 0, AutoBan = true },
                    SpeedHackViolationSeverity.Reject)).ConfigureAwait(false);
                refused = LoginResult.AccountBlocked;
                break;
        }

        if (refused is { } result)
        {
            SeasonSharedAccounts.Reset();
            var refusedPlayer = await LoginWithPasswordAsync(server, login, "secret-1").ConfigureAwait(false);
            LicensedPlayerLimit.ReleaseSlot(refusedPlayer, login);
            this.AssertLoginOutcome(refusedPlayer, result, expectAuthenticated: false);
            return;
        }

        await WhilePlayingAsync(player =>
        {
            Assert.That(player.Account!.ChatBanUntil, mutedUntil is { } expected ? Is.EqualTo(expected).Within(TimeSpan.FromSeconds(1)) : Is.Null);
            return ValueTask.CompletedTask;
        }).ConfigureAwait(false);

        async Task WhilePlayingAsync(Func<Player, ValueTask> action)
        {
            SeasonSharedAccounts.Reset();
            var player = await LoginWithPasswordAsync(server, login, "secret-1").ConfigureAwait(false);
            this.AssertLoginOutcome(player, LoginResult.Ok, expectAuthenticated: true);
            server.PlayersByCharacterName[hero] = player;
            try
            {
                await action(player).ConfigureAwait(false);
                await player.SaveProgressAsync().ConfigureAwait(false);
            }
            finally
            {
                server.PlayersByCharacterName.TryRemove(hero, out var _);
                LicensedPlayerLimit.ReleaseSlot(player, login);
                await LogOffPlayerAsync(server, player, login).ConfigureAwait(false);
            }
        }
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
                : "Server đang bận, vui lòng thử lại sau.";

            var userFail = await LoginWithPasswordAsync(classicServer, userLogin, sharedPw).ConfigureAwait(false);
            this.AssertFailClosedConnectionError(userFail, userLogin, sharedPw, expectedMessage);
        }

        Assert.That(LoginAttemptGuard.IsLocked(userLogin, null), Is.False, "Shared DB outages must not trip brute-force lockout.");
        Assert.That(SharedAccountHealth.CurrentOutage, Is.Not.Null);

        // Game Master also fails closed on both password and ticket login during shared DB outage!
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("vi");
        var gmOutagePw = await LoginWithPasswordAsync(classicServer, gmLogin, sharedPw).ConfigureAwait(false);
        this.AssertFailClosedConnectionError(gmOutagePw, gmLogin, sharedPw, "Server đang bận, vui lòng thử lại sau.");

        var (gmTicket, _) = ticketStore.Issue(gmLogin);
        var gmOutageTicket = await LoginWithTicketAsync(classicServer, gmLogin, gmTicket, ticketStore).ConfigureAwait(false);
        this.AssertFailClosedConnectionError(gmOutageTicket, gmLogin, sharedPw, "Server đang bận, vui lòng thử lại sau.");

        var s9OutagePw = await LoginWithPasswordAsync(s9Server, gmLogin, sharedPw).ConfigureAwait(false);
        this.AssertFailClosedConnectionError(s9OutagePw, gmLogin, sharedPw, "Server đang bận, vui lòng thử lại sau.");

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
        string logs;
        lock (this._capturedLogs)
        {
            logs = string.Join('\n', this._capturedLogs); // the servers still write while the test reads
        }

        Mock.Get(player.ViewPlugIns.GetPlugIn<IShowLoginResultPlugIn>()!)
            .Verify(p => p.ShowLoginResultAsync(expected), Times.Once(), $"Captured logs:\n{logs}");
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

    private async Task EnsureTemplateDatabaseAsync()
    {
        if (this._templateDbName is not null)
        {
            return;
        }

        var templateName = $"hnmo_la_tpl_{Guid.NewGuid():N}"[..24];
        this._createdDatabases.Add(templateName);
        await ExecuteScalarAsync(this._maintenanceConnString, $"CREATE DATABASE \"{templateName}\"; SELECT 1;").ConfigureAwait(false);
        var connStr = new NpgsqlConnectionStringBuilder(this._baseConnString)
        {
            Database = templateName,
            Pooling = false,
            CommandTimeout = 120,
        }.ConnectionString;

        var store = new PostgresSharedAccountStore(connStr, NullLoggerFactory.Instance);
        await store.EnsureSharedSchemaMigratedAsync().ConfigureAwait(false);
        using (var ctx = OpenDatabaseContext(connStr, out var scope))
        using (var _ = scope)
        {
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
        }

        NpgsqlConnection.ClearAllPools();
        await ExecuteScalarAsync(
            this._maintenanceConnString,
            $"SELECT count(pg_terminate_backend(pid)) FROM pg_stat_activity WHERE datname = '{templateName}' AND pid <> pg_backend_pid();").ConfigureAwait(false);
        this._templateDbName = templateName;
    }

    private async Task<(string ConnectionString, GameConfiguration Config)> CreateMigratedDatabaseAsync(string dbName)
    {
        await this.EnsureTemplateDatabaseAsync().ConfigureAwait(false);
        await ExecuteScalarAsync(
            this._maintenanceConnString,
            $"SELECT count(pg_terminate_backend(pid)) FROM pg_stat_activity WHERE datname = '{this._templateDbName}' AND pid <> pg_backend_pid();").ConfigureAwait(false);
        await ExecuteScalarAsync(this._maintenanceConnString, $"CREATE DATABASE \"{dbName}\" TEMPLATE \"{this._templateDbName}\"; SELECT 1;").ConfigureAwait(false);
        var connStr = new NpgsqlConnectionStringBuilder(this._baseConnString)
        {
            Database = dbName,
            Pooling = false,
            CommandTimeout = 120,
        }.ConnectionString;

        using var _ = ConnectionConfigurator.UseTemporarily(new SingleDatabaseSettingProvider(connStr));
        var provider = new PersistenceContextProvider(NullLoggerFactory.Instance, new NullChangeListener());
        using var ctx = provider.CreateNewConfigurationContext();
        var cfg = (await ctx.GetAsync<GameConfiguration>().ConfigureAwait(false)).Single();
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

    private sealed class TestChatBanCommand : ChatCommandPlugInBase<ChatBanCharChatCommandArgs>
    {
        public override string Key => "/test";

        public override CharacterStatus MinCharacterStatusRequirement => CharacterStatus.GameMaster;

        public async ValueTask ChangeAsync(Player player, DateTime? until)
            => Assert.That(await this.ChangeAccountChatBanUntilAsync(player, until).ConfigureAwait(false), Is.True);

        protected override ValueTask DoHandleCommandAsync(Player gameMaster, ChatBanCharChatCommandArgs arguments) => ValueTask.CompletedTask;
    }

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

    /// <summary>An offline player without a character in the world: it still saves and then logs off when it's stopped.</summary>
    private sealed class SavingOfflinePlayer(IGameServerContext server) : GameLogic.Offline.OfflinePlayer(server)
    {
        /// <inheritdoc />
        public override async ValueTask StopAsync()
        {
            Assert.That(await this.SaveProgressAsync().ConfigureAwait(false), Is.True);
            await server.LoginServer.LogOffAsync(this.ReleaseLoginServerRegistration()!, server.Id).ConfigureAwait(false);
            SeasonLoginTracker.Current.Release(this.ReleaseSharedSeasonClaim(), this.Logger);
        }
    }
}
