// <copyright file="I301Al4FullSplitMatrixTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Reflection;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using HNMO.ConnectServer;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.CashShop;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.AccountSafety;
using HNMO.GameLogic.PlugIns.ActivityLog;
using HNMO.GameLogic.PlugIns.Community;
using HNMO.GameLogic.PlugIns.Escrow;
using HNMO.GameLogic.PlugIns.EventAlerts;
using HNMO.GameLogic.PlugIns.GiftCodes;
using HNMO.GameLogic.PlugIns.ItemMarket;
using HNMO.GameLogic.PlugIns.JewelBank;
using HNMO.GameLogic.PlugIns.News;
using HNMO.GameLogic.PlugIns.TopUpMilestones;
using HNMO.GameLogic.PlugIns.Vip;
using HNMO.GameLogic.Seasons;
using HNMO.Interfaces;
using HNMO.Network.PlugIns;
using HNMO.Persistence;
using HNMO.Persistence.AdminAuth;
using HNMO.Persistence.EntityFramework;
using HNMO.Persistence.EntityFramework.AdminAuth;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;
using HNMO.Startup;
using HNMO.Web.AdminPanel.API;
using HNMO.Web.AdminPanel.Auth;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.AdminPanel.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Npgsql;

/// <summary>
/// Full-split matrix tests for i301 Slice AL-4:
/// <list type="bullet">
/// <item><c>SkipWorld</c> on <c>Shared</c> mode, <c>EvaluateRealmStartGate</c>, and symmetric 5-DB mapping skipping <see cref="AdminPanelContext"/>.</item>
/// <item><c>hnmo.shared_plugin_setting</c> CRUD and shared-vs-realm ownership isolation (unit + optional real PostgreSQL).</item>
/// <item><see cref="ConnectServer.ExpireStaleGameServers"/> preserving local AllInOne servers while expiring stale remote servers.</item>
/// <item><see cref="SharedCoinCoordinator"/> <c>max_prepared_transactions = 0</c> preflight, 2PC cancel/rollback, and <see cref="RemoteConnectServerStateObserver"/> 404 retry/re-register.</item>
/// </list>
/// </summary>
[TestFixture]
[NonParallelizable]
public class I301Al4FullSplitMatrixTests
{
    private const string TestHostToken = "al4-matrix-host-token";
    private static readonly JsonSerializerOptions WebJson = new(JsonSerializerDefaults.Web);

    private string? _previousToken;
    private string? _previousSplitS6;

    /// <summary>Saves environment state before each test.</summary>
    [SetUp]
    public void SetUp()
    {
        this._previousToken = Environment.GetEnvironmentVariable(HostSetupEndpoints.TokenVariableName);
        this._previousSplitS6 = Environment.GetEnvironmentVariable(HnmoSeasonInstance.SplitSeasonSixDatabaseEnvVar);
    }

    /// <summary>Restores static host mode and environment state after each test.</summary>
    [TearDown]
    public void TearDown()
    {
        Program.HostMode = HnmoHostMode.AllInOne;
        Environment.SetEnvironmentVariable(HostSetupEndpoints.TokenVariableName, this._previousToken);
        Environment.SetEnvironmentVariable(HnmoSeasonInstance.SplitSeasonSixDatabaseEnvVar, this._previousSplitS6);
        SeasonSharedAccounts.Reset();
    }

    /// <summary>
    /// Verifies <see cref="Program.EvaluateRealmStartGate"/> returns <see cref="RealmStartGateAction.SkipWorld"/>
    /// in <see cref="HnmoHostMode.Shared"/> regardless of database status or explicit init flags,
    /// and enforces <c>Proceed</c>/<c>Refuse</c>/<c>Initialize</c> in <see cref="HnmoHostMode.Realm"/>.
    /// </summary>
    /// <param name="mode">Host mode.</param>
    /// <param name="status">Seed status.</param>
    /// <param name="explicitInit">Whether <c>-reinit</c> or <c>--init-world</c> was requested.</param>
    /// <param name="expectedAction">Expected gate action name.</param>
    [TestCase(HnmoHostMode.Shared, WorldDatabaseSeedStatus.DatabaseMissing, false, nameof(RealmStartGateAction.SkipWorld))]
    [TestCase(HnmoHostMode.Shared, WorldDatabaseSeedStatus.Empty, false, nameof(RealmStartGateAction.SkipWorld))]
    [TestCase(HnmoHostMode.Shared, WorldDatabaseSeedStatus.Seeded, false, nameof(RealmStartGateAction.SkipWorld))]
    [TestCase(HnmoHostMode.Shared, WorldDatabaseSeedStatus.DatabaseMissing, true, nameof(RealmStartGateAction.SkipWorld))]
    [TestCase(HnmoHostMode.Shared, WorldDatabaseSeedStatus.Empty, true, nameof(RealmStartGateAction.SkipWorld))]
    [TestCase(HnmoHostMode.Shared, WorldDatabaseSeedStatus.Seeded, true, nameof(RealmStartGateAction.SkipWorld))]
    [TestCase(HnmoHostMode.Realm, WorldDatabaseSeedStatus.DatabaseMissing, false, nameof(RealmStartGateAction.Refuse))]
    [TestCase(HnmoHostMode.Realm, WorldDatabaseSeedStatus.Empty, false, nameof(RealmStartGateAction.Refuse))]
    [TestCase(HnmoHostMode.Realm, WorldDatabaseSeedStatus.Seeded, false, nameof(RealmStartGateAction.Proceed))]
    [TestCase(HnmoHostMode.Realm, WorldDatabaseSeedStatus.DatabaseMissing, true, nameof(RealmStartGateAction.Initialize))]
    [TestCase(HnmoHostMode.Realm, WorldDatabaseSeedStatus.Empty, true, nameof(RealmStartGateAction.Initialize))]
    [TestCase(HnmoHostMode.Realm, WorldDatabaseSeedStatus.Seeded, true, nameof(RealmStartGateAction.Initialize))]
    [TestCase(HnmoHostMode.AllInOne, WorldDatabaseSeedStatus.Seeded, false, nameof(RealmStartGateAction.Proceed))]
    [TestCase(HnmoHostMode.AllInOne, WorldDatabaseSeedStatus.Empty, false, nameof(RealmStartGateAction.Initialize))]
    public void EvaluateRealmStartGate_EnforcesSharedSkipWorldAndRealmFailClosedPolicy(
        HnmoHostMode mode,
        WorldDatabaseSeedStatus status,
        bool explicitInit,
        string expectedAction)
    {
        var action = Program.EvaluateRealmStartGate(status, explicitInit, mode);
        Assert.That(action.ToString(), Is.EqualTo(expectedAction));
    }

    /// <summary>
    /// Verifies <see cref="PersistenceContextProvider.CheckWorldSeededAsync(Func{CancellationToken, Task{bool}}, Func{CancellationToken, Task{bool}}, Func{CancellationToken, Task{bool}}, CancellationToken)"/>
    /// drives <see cref="Program.EvaluateRealmStartGate"/> across missing, empty, and seeded databases.
    /// </summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task CheckWorldSeededAsync_FeedsStartGateAcrossSeedStatesAsync()
    {
        var missing = await PersistenceContextProvider.CheckWorldSeededAsync(
            _ => Task.FromResult(false),
            _ => Task.FromResult(false),
            _ => Task.FromResult(false),
            CancellationToken.None).ConfigureAwait(false);

        var emptyExisting = await PersistenceContextProvider.CheckWorldSeededAsync(
            _ => Task.FromResult(true),
            _ => Task.FromResult(true),
            _ => Task.FromResult(false),
            CancellationToken.None).ConfigureAwait(false);

        var provisionedEmpty = await PersistenceContextProvider.CheckWorldSeededAsync(
            _ => Task.FromResult(false),
            _ => Task.FromResult(true),
            _ => Task.FromResult(false),
            CancellationToken.None).ConfigureAwait(false);

        var seeded = await PersistenceContextProvider.CheckWorldSeededAsync(
            _ => Task.FromResult(true),
            _ => Task.FromResult(false),
            _ => Task.FromResult(true),
            CancellationToken.None).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(missing, Is.EqualTo(WorldDatabaseSeedStatus.DatabaseMissing));
            Assert.That(emptyExisting, Is.EqualTo(WorldDatabaseSeedStatus.Empty));
            Assert.That(provisionedEmpty, Is.EqualTo(WorldDatabaseSeedStatus.Empty));
            Assert.That(seeded, Is.EqualTo(WorldDatabaseSeedStatus.Seeded));

            Assert.That(Program.EvaluateRealmStartGate(missing, explicitInitRequested: false, HnmoHostMode.Realm), Is.EqualTo(RealmStartGateAction.Refuse));
            Assert.That(Program.EvaluateRealmStartGate(emptyExisting, explicitInitRequested: false, HnmoHostMode.Realm), Is.EqualTo(RealmStartGateAction.Refuse));
            Assert.That(Program.EvaluateRealmStartGate(provisionedEmpty, explicitInitRequested: true, HnmoHostMode.Realm), Is.EqualTo(RealmStartGateAction.Initialize));
            Assert.That(Program.EvaluateRealmStartGate(seeded, explicitInitRequested: false, HnmoHostMode.Realm), Is.EqualTo(RealmStartGateAction.Proceed));

            Assert.That(Program.EvaluateRealmStartGate(missing, explicitInitRequested: false, HnmoHostMode.Shared), Is.EqualTo(RealmStartGateAction.SkipWorld));
            Assert.That(Program.EvaluateRealmStartGate(seeded, explicitInitRequested: true, HnmoHostMode.Shared), Is.EqualTo(RealmStartGateAction.SkipWorld));
        });
    }

    /// <summary>
    /// Verifies <see cref="HnmoHostMode.Shared"/> suppresses game server startup across all four seasons and registers
    /// only <see cref="ConnectServerContainer"/> as a hosted server container.
    /// </summary>
    [Test]
    public void SharedHostMode_NeverStartsPlayableRealmsAndSkipsGameAndChatContainers()
    {
        var allEnabled = new HostSettings
        {
            StandaloneSharedHostMode = true,
            SeasonSixEnabled = true,
            SeasonNineEnabled = true,
            ArenaEnabled = true,
            ClassicEnabled = true,
        };

        var sharedServices = new ServiceCollection();
        Program.RegisterHostedServerContainers(sharedServices, HnmoHostMode.Shared);
        var sharedHosted = sharedServices.Where(s => s.ServiceType == typeof(IHostedService)).ToList();

        var realmServices = new ServiceCollection();
        Program.RegisterHostedServerContainers(realmServices, HnmoHostMode.Realm, "http://127.0.0.1:8095", TestHostToken);
        var realmHosted = realmServices.Where(s => s.ServiceType == typeof(IHostedService)).ToList();

        Assert.Throws<InvalidOperationException>(() =>
            Program.RegisterHostedServerContainers(new ServiceCollection(), HnmoHostMode.Realm, "http://127.0.0.1:8095", null));

        Assert.Multiple(() =>
        {
            foreach (var season in new[] { HnmoSeasonInstance.SeasonSix, HnmoSeasonInstance.SeasonNine, HnmoSeasonInstance.Arena, HnmoSeasonInstance.Classic })
            {
                Assert.That(
                    Program.ShouldStartGameServersForCurrentSeason(allEnabled, season, isHubLinked: true, hostMode: HnmoHostMode.Shared),
                    Is.False,
                    $"Shared mode must never start game servers for {season}");
            }

            Assert.That(sharedHosted, Has.Count.EqualTo(1));
            Assert.That(sharedHosted.Any(s => s.ImplementationType == typeof(ChatServerContainer)), Is.False);
            Assert.That(realmHosted, Has.Count.EqualTo(2));
            Assert.That(realmHosted.Any(s => s.ImplementationType == typeof(ChatServerContainer)), Is.True);
        });
    }

    /// <summary>
    /// Verifies symmetric 5-database mapping (<c>hnmo</c>, <c>hnmo_s6</c>, <c>hnmo_s9</c>, <c>hnmo_arena</c>, <c>hnmo_classic</c>)
    /// across <see cref="HnmoSeasonInstance"/>, <see cref="ConfigFileDatabaseConnectionStringProvider"/>, and
    /// <see cref="ConnectionConfigurator.SharedDatabaseConnectionString(string, bool)"/>, while skipping <see cref="AdminPanelContext"/>.
    /// </summary>
    [Test]
    public void SymmetricFiveDatabaseMapping_MapsRealmsSymmetricallyAndSkipsAdminPanelContext()
    {
        var allFourSettings = new HostSettings
        {
            StandaloneSharedHostMode = true,
            DatabaseName = "hnmo",
            SeasonSixEnabled = true,
            SeasonNineEnabled = true,
            ArenaEnabled = true,
            ClassicEnabled = true,
        };

        var required = HnmoSeasonInstance.RequiredDatabasesFor(allFourSettings);
        Assert.That(required, Is.EqualTo(new[] { "hnmo", "hnmo_s6", "hnmo_s9", "hnmo_arena", "hnmo_classic" }));

        const string baseConn = "Host=localhost;Port=5432;Database=hnmo;Username=postgres;Password=admin";
        var expectedRealmDbs = new (string Season, string ExpectedDb)[]
        {
            (HnmoSeasonInstance.SeasonSix, "hnmo_s6"),
            (HnmoSeasonInstance.SeasonNine, "hnmo_s9"),
            (HnmoSeasonInstance.Arena, "hnmo_arena"),
            (HnmoSeasonInstance.Classic, "hnmo_classic"),
        };

        Assert.Multiple(() =>
        {
            foreach (var (season, expectedDb) in expectedRealmDbs)
            {
                Assert.That(HnmoSeasonInstance.ResolveRealmDatabaseName(season, "hnmo", standaloneSharedHost: true), Is.EqualTo(expectedDb));
                var mappedConn = ConfigFileDatabaseConnectionStringProvider.SeasonConnectionString(season, baseConn, splitSeasonSix: true);
                var mappedDb = new NpgsqlConnectionStringBuilder(mappedConn).Database;
                Assert.That(mappedDb, Is.EqualTo(expectedDb));

                var roundTrippedShared = new NpgsqlConnectionStringBuilder(
                    ConnectionConfigurator.SharedDatabaseConnectionString(mappedConn, hostSetsPoolSize: false)).Database;
                Assert.That(roundTrippedShared, Is.EqualTo("hnmo"));
                Assert.That(ConnectionConfigurator.RequiresPreparedTransactionsPreflight(season, splitSeasonSix: true, standaloneSharedHost: true), Is.True);
            }
        });

        // Exercise ConfigFileDatabaseConnectionStringProvider directly with HNMO_SPLIT_S6_DB=1:
        // gameplay contexts map to *_s6 while AdminPanelContext stays on the base shared database.
        Environment.SetEnvironmentVariable(HnmoSeasonInstance.SplitSeasonSixDatabaseEnvVar, "1");
        var provider = new ConfigFileDatabaseConnectionStringProvider();
        var adminDb = new NpgsqlConnectionStringBuilder(provider.GetConnectionSetting<AdminPanelContext>().ConnectionString).Database!;
        var baseDb = HnmoSeasonInstance.SharedDatabaseName(adminDb);

        Assert.Multiple(() =>
        {
            Assert.That(adminDb, Is.EqualTo(baseDb), "AdminPanelContext must never be split onto a realm database.");

            var splitContexts = new[]
            {
                typeof(EntityDataContext),
                typeof(TypedContext),
                typeof(ConfigurationContext),
                typeof(AccountContext),
                typeof(TradeContext),
                typeof(FriendContext),
                typeof(GuildContext),
            };

            foreach (var contextType in splitContexts)
            {
                var db = new NpgsqlConnectionStringBuilder(provider.GetConnectionSetting(contextType).ConnectionString).Database;
                Assert.That(db, Is.EqualTo($"{baseDb}_s6"), $"{contextType.Name} must map to {baseDb}_s6 in split S6 mode.");
            }
        });

        // Verify ConfigFileDatabaseConnectionStringProvider's internal ApplySeason helper skips AdminPanelContext
        // even when invoked with split settings, and never splits AdminPanelContext for any season.
        var applySeason = typeof(ConfigFileDatabaseConnectionStringProvider).GetMethod(
            "ApplySeason",
            BindingFlags.NonPublic | BindingFlags.Static);
        Assert.That(applySeason, Is.Not.Null);

        var adminSetting = new ConnectionSetting
        {
            ContextTypeName = typeof(AdminPanelContext).FullName,
            ConnectionString = baseConn,
        };
        applySeason!.Invoke(null, [adminSetting, typeof(AdminPanelContext)]);
        Assert.That(new NpgsqlConnectionStringBuilder(adminSetting.ConnectionString).Database, Is.EqualTo("hnmo"));
    }

    /// <summary>
    /// Verifies AN-2 <see cref="HnmoSeasonInstance.UsesSeparateSharedDatabase"/> vs
    /// <see cref="ConnectionConfigurator.RequiresPreparedTransactionsPreflight"/> matrix across
    /// all four seasons, split-S6, and standalone Shared Host flags.
    /// </summary>
    /// <param name="season">Season key.</param>
    /// <param name="splitS6">Whether split Season 6.3 DB is enabled.</param>
    /// <param name="standaloneSharedHost">Whether standalone Shared Host mode is enabled.</param>
    /// <param name="expectedSeparate">Expected <see cref="HnmoSeasonInstance.UsesSeparateSharedDatabase"/> result.</param>
    /// <param name="expectedPreflight">Expected <see cref="ConnectionConfigurator.RequiresPreparedTransactionsPreflight"/> result.</param>
    [TestCase("s6", false, false, false, false)]
    [TestCase("s6", true, false, true, true)]
    [TestCase("s6", false, true, false, false)]
    [TestCase("s6", true, true, true, true)]
    [TestCase("s9", false, false, true, false)]
    [TestCase("s9", false, true, true, true)]
    [TestCase("arena", false, false, true, false)]
    [TestCase("arena", false, true, true, true)]
    [TestCase("classic", false, false, true, false)]
    [TestCase("classic", false, true, true, true)]
    public void UsesSeparateSharedDatabaseAndPreflight_MatchesAn2Matrix(
        string season,
        bool splitS6,
        bool standaloneSharedHost,
        bool expectedSeparate,
        bool expectedPreflight)
    {
        Assert.Multiple(() =>
        {
            Assert.That(HnmoSeasonInstance.UsesSeparateSharedDatabase(season, splitS6), Is.EqualTo(expectedSeparate));
            Assert.That(ConnectionConfigurator.RequiresPreparedTransactionsPreflight(season, splitS6, standaloneSharedHost), Is.EqualTo(expectedPreflight));
        });
    }

    /// <summary>
    /// Verifies AN-2 <see cref="SharedCoinRealm.SharedHostRealmId"/> (<c>"shared"</c>), same-DB
    /// <see cref="SharedPersistenceResolver.IsSeparateProvider"/> skipping 2PC, and topology-aware purge gating.
    /// </summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task SharedHostRealmIdAndSameDatabaseSkipTwoPhaseSeparationAndGatePurgeAsync()
    {
        var previousOverride = SharedCoinRealm.DefaultRealmOverride;
        var previousRealmEnv = Environment.GetEnvironmentVariable(SharedCoinRealm.EnvironmentVariableName);
        var previousHostMode = Environment.GetEnvironmentVariable(HnmoHostModeParser.EnvironmentVariableName);
        var previousSeason = Environment.GetEnvironmentVariable(HnmoSeasonInstance.EnvironmentVariableName);
        var previousSplit = Environment.GetEnvironmentVariable(HnmoSeasonInstance.SplitSeasonSixDatabaseEnvVar);
        try
        {
            Environment.SetEnvironmentVariable(SharedCoinRealm.EnvironmentVariableName, null);
            Environment.SetEnvironmentVariable(HnmoSeasonInstance.EnvironmentVariableName, HnmoSeasonInstance.SeasonSix);
            Environment.SetEnvironmentVariable(HnmoHostModeParser.EnvironmentVariableName, "shared");
            SharedCoinRealm.DefaultRealmOverride = null;
            var resolvedFromEnv = SharedCoinRealm.Current;

            Environment.SetEnvironmentVariable(HnmoHostModeParser.EnvironmentVariableName, "allinone");
            SharedCoinRealm.DefaultRealmOverride = SharedCoinRealm.SharedHostRealmId;
            var resolvedFromOverride = SharedCoinRealm.Current;

            SharedCoinRealm.DefaultRealmOverride = null;
            var resolvedS6 = SharedCoinRealm.Current;

            var realmPersistence = new InMemoryPersistenceContextProvider();
            var sameDbStore = new PostgresSharedAccountStore(
                "Host=127.0.0.1;Port=5432;Database=hnmo;Username=postgres;Password=admin",
                NullLoggerFactory.Instance,
                isSeparateDatabase: false);
            var separateDbStore = new PostgresSharedAccountStore(
                "Host=127.0.0.1;Port=5432;Database=hnmo;Username=postgres;Password=admin",
                NullLoggerFactory.Instance,
                isSeparateDatabase: true);

            var login = new Mock<ILoginServer>();
            login.Setup(l => l.GetSnapshotAsync()).ReturnsAsync(new Dictionary<string, byte>());
            var caller = new Mock<IAdminOperationContext>();
            caller.Setup(c => c.GetActorAsync(It.IsAny<CancellationToken>()))
                .Returns(() => ValueTask.FromResult(new AdminActor("al4-admin", "al4-tester", "panel", [AdminRoles.Administrator])));
            var executor = new AdminOperationExecutor(
                caller.Object,
                Mock.Of<IAdminAuditRepository>(),
                new AdminWriteSettings { ReadOnly = false },
                NullLogger<AdminOperationExecutor>.Instance,
                new AdminAuditSettings());
            var ops = new AccountWriteOperations(realmPersistence, null, login.Object, executor, null);

            Environment.SetEnvironmentVariable(HnmoSeasonInstance.SplitSeasonSixDatabaseEnvVar, "1");
            Environment.SetEnvironmentVariable(HnmoHostModeParser.EnvironmentVariableName, "realm");
            var splitPurgeEx = Assert.ThrowsAsync<AdminOperationException>(async () =>
                await ops.PermanentlyDeleteAccountAsync("alice", CancellationToken.None).ConfigureAwait(false));

            Environment.SetEnvironmentVariable(HnmoSeasonInstance.SplitSeasonSixDatabaseEnvVar, "0");
            Environment.SetEnvironmentVariable(HnmoHostModeParser.EnvironmentVariableName, "shared");
            var sharedPurgeEx = Assert.ThrowsAsync<AdminOperationException>(async () =>
                await ops.PurgeExpiredDeletedAccountsAsync(CancellationToken.None).ConfigureAwait(false));

            Assert.Multiple(() =>
            {
                Assert.That(SharedCoinRealm.SharedHostRealmId, Is.EqualTo("shared"));
                Assert.That(resolvedFromEnv, Is.EqualTo("shared"));
                Assert.That(resolvedFromOverride, Is.EqualTo("shared"));
                Assert.That(resolvedS6, Is.EqualTo("s6"));

                Assert.That(sameDbStore.IsSeparateDatabase, Is.False);
                Assert.That(SharedPersistenceResolver.IsSeparateProvider(realmPersistence, sameDbStore), Is.False, "Same-DB provider must skip 2PC separation.");
                Assert.That(separateDbStore.IsSeparateDatabase, Is.True);
                Assert.That(SharedPersistenceResolver.IsSeparateProvider(realmPersistence, separateDbStore), Is.True);

                Assert.That(splitPurgeEx!.Message, Does.Contain("split Season 6.3 database"));
                Assert.That(sharedPurgeEx!.Message, Does.Contain("standalone Shared Host"));
            });
        }
        finally
        {
            SharedCoinRealm.DefaultRealmOverride = previousOverride;
            Environment.SetEnvironmentVariable(SharedCoinRealm.EnvironmentVariableName, previousRealmEnv);
            Environment.SetEnvironmentVariable(HnmoHostModeParser.EnvironmentVariableName, previousHostMode);
            Environment.SetEnvironmentVariable(HnmoSeasonInstance.EnvironmentVariableName, previousSeason);
            Environment.SetEnvironmentVariable(HnmoSeasonInstance.SplitSeasonSixDatabaseEnvVar, previousSplit);
        }
    }

    /// <summary>
    /// Verifies <see cref="SharedPlugInSettingsCatalog"/> 11-GUID membership, <see cref="InMemorySharedPlugInSettingsStore"/>
    /// CRUD, <see cref="SharedPlugInSettingsRegistry.UseTemporarily"/> isolation, and shared-vs-realm account/coin isolation
    /// across separate shared and realm persistence contexts.
    /// </summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task SharedPlugInSettingAndAccountOwnership_IsolatesSharedFromRealmContextsAsync()
    {
        var expectedSharedIds = new[]
        {
            SharedPlugInSettingsCatalog.GameNamePlugInId,
            SharedPlugInSettingsCatalog.WebsitePlugInId,
            SharedPlugInSettingsCatalog.NewsPlugInId,
            SharedPlugInSettingsCatalog.BankTopUpPlugInId,
            SharedPlugInSettingsCatalog.TopUpMilestonesPlugInId,
            SharedPlugInSettingsCatalog.VipPlugInId,
            SharedPlugInSettingsCatalog.ActivityLogPlugInId,
            SharedPlugInSettingsCatalog.CommunityPlugInId,
            SharedPlugInSettingsCatalog.AccountSafetyPlugInId,
            SharedPlugInSettingsCatalog.GiftCodesPlugInId,
            SharedPlugInSettingsCatalog.EventAlertsPlugInId,
        };

        var perRealmTypes = new[]
        {
            typeof(MarketPlugIn),
            typeof(EscrowContractsPlugIn),
            typeof(JewelBankPlugIn),
            typeof(CashShopFeaturePlugIn),
        };

        Assert.Multiple(() =>
        {
            Assert.That(SharedPlugInSettingsCatalog.TypeIds, Has.Count.EqualTo(11));
            foreach (var id in expectedSharedIds)
            {
                Assert.That(SharedPlugInSettingsCatalog.IsShared(id), Is.True, $"Missing shared GUID {id}");
            }

            foreach (var realmType in perRealmTypes)
            {
                Assert.That(SharedPlugInSettingsCatalog.IsShared(realmType), Is.False, realmType.Name);
            }
        });

        var sharedStore = new InMemorySharedPlugInSettingsStore();
        var t0 = new DateTime(2026, 12, 20, 4, 0, 0, DateTimeKind.Utc);
        await sharedStore.UpsertAsync(new SharedPlugInSettingRecord(SharedPlugInSettingsCatalog.VipPlugInId, true, "{\"tier\":2}", t0)).ConfigureAwait(false);
        await sharedStore.UpsertAsync(new SharedPlugInSettingRecord(SharedPlugInSettingsCatalog.GiftCodesPlugInId, false, null, t0.AddMinutes(1))).ConfigureAwait(false);

        using (SharedPlugInSettingsRegistry.UseTemporarily(sharedStore))
        {
            Assert.That(SharedPlugInSettingsRegistry.Current, Is.SameAs(sharedStore));
            var all = await sharedStore.GetAllAsync().ConfigureAwait(false);
            Assert.That(all, Has.Count.EqualTo(2));

            await sharedStore.UpsertAsync(new SharedPlugInSettingRecord(SharedPlugInSettingsCatalog.VipPlugInId, true, "{\"tier\":3}", t0.AddMinutes(2))).ConfigureAwait(false);
            var updated = await sharedStore.GetAsync(SharedPlugInSettingsCatalog.VipPlugInId).ConfigureAwait(false);
            Assert.That(updated?.CustomConfiguration, Is.EqualTo("{\"tier\":3}"));

            Assert.That(await sharedStore.DeleteAsync(SharedPlugInSettingsCatalog.GiftCodesPlugInId).ConfigureAwait(false), Is.True);
            Assert.That(await sharedStore.GetAsync(SharedPlugInSettingsCatalog.GiftCodesPlugInId).ConfigureAwait(false), Is.Null);
        }

        Assert.That(SharedPlugInSettingsRegistry.Current, Is.Null);

        // Shared-vs-realm account/coin ownership isolation across separate providers:
        var sharedBackend = new InMemoryPersistenceContextProvider();
        var realmBackend = new InMemoryPersistenceContextProvider();
        var sharedProvider = new TestSharedPersistenceProvider(sharedBackend);

        var login = new Mock<ILoginServer>();
        login.Setup(l => l.GetSnapshotAsync()).ReturnsAsync(new Dictionary<string, byte>());
        var caller = new Mock<IAdminOperationContext>();
        caller.Setup(c => c.GetActorAsync(It.IsAny<CancellationToken>()))
            .Returns(() => ValueTask.FromResult(new AdminActor("al4-admin", "al4-tester", "panel", [AdminRoles.Administrator])));
        var executor = new AdminOperationExecutor(
            caller.Object,
            Mock.Of<IAdminAuditRepository>(),
            new AdminWriteSettings { ReadOnly = false },
            NullLogger<AdminOperationExecutor>.Instance,
            new AdminAuditSettings());

        var accountOps = new AccountWriteOperations(realmBackend, null, login.Object, executor, sharedProvider);
        var created = await accountOps.CreateAsync("al4shared", "Pass1234", "al4@example.test", CancellationToken.None).ConfigureAwait(false);
        Assert.That(created["status"]?.GetValue<string>(), Is.EqualTo("created"));

        var coinService = CashShopCoinService.CreateSharedOnly(sharedProvider);
        var (grantStatus, _) = await coinService.GrantAsync("al4shared", CashShopCoinType.WCoinC, 750, "al4-test", "ref-al4-1", "al4-admin").ConfigureAwait(false);
        Assert.That(grantStatus, Is.EqualTo(CashShopCoinGrantStatus.Created));

        using var sharedCheck = sharedBackend.CreateNewPlayerContext(null!);
        using var realmCheck = realmBackend.CreateNewPlayerContext(null!);
        var sharedFound = await sharedCheck.GetAccountByLoginNameAsync("al4shared").ConfigureAwait(false);
        var realmFound = await realmCheck.GetAccountByLoginNameAsync("al4shared").ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(sharedFound, Is.Not.Null);
            Assert.That(realmFound, Is.Null, "Shared account write must not leak into realm DB.");
        });
    }

    /// <summary>
    /// Verifies <see cref="PostgresBootstrap.EnsureSharedSchemaAsync(string, Microsoft.Extensions.Logging.ILogger, CancellationToken)"/>
    /// and <see cref="PostgresSharedPlugInSettingsStore"/> full CRUD against real PostgreSQL when <c>HNMO_TEST_POSTGRES</c> is set;
    /// otherwise skips cleanly.
    /// </summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task PostgresSharedPlugInSettingStore_CrudAndBootstrapOnRealPostgresAsync()
    {
        var baseConn = ResolvePostgresTestConnectionString();
        if (baseConn is null)
        {
            Assert.Ignore("Set HNMO_TEST_POSTGRES to a PostgreSQL connection string to run real-PostgreSQL hnmo.shared_plugin_setting CRUD tests.");
            return;
        }

        var dbName = $"hnmo_al4_pis_{Guid.NewGuid():N}"[..24];
        await ExecSqlAsync(BuildMaintenanceConn(baseConn), $"CREATE DATABASE \"{dbName}\"").ConfigureAwait(false);
        var dbConn = new NpgsqlConnectionStringBuilder(baseConn) { Database = dbName }.ConnectionString;

        try
        {
            PostgresBootstrap.ResetCacheForTests();
            await PostgresBootstrap.EnsureSharedSchemaAsync(dbConn, NullLogger.Instance, CancellationToken.None).ConfigureAwait(false);

            var store = new PostgresSharedPlugInSettingsStore(dbConn);
            var id1 = SharedPlugInSettingsCatalog.GameNamePlugInId;
            var id2 = SharedPlugInSettingsCatalog.WebsitePlugInId;
            var t1 = new DateTime(2026, 12, 20, 5, 0, 0, DateTimeKind.Utc);
            var t2 = t1.AddMinutes(3);

            Assert.That(await store.GetAsync(id1).ConfigureAwait(false), Is.Null);
            Assert.That(await store.DeleteAsync(id1).ConfigureAwait(false), Is.False);

            await store.UpsertAsync(new SharedPlugInSettingRecord(id1, true, "{\"gameName\":\"Alpha\"}", t1)).ConfigureAwait(false);
            await store.UpsertAsync(new SharedPlugInSettingRecord(id2, false, null, t1)).ConfigureAwait(false);
            await store.UpsertAsync(new SharedPlugInSettingRecord(id1, false, "{\"gameName\":\"Beta\"}", t2)).ConfigureAwait(false);

            var all = await store.GetAllAsync().ConfigureAwait(false);
            var loaded1 = await store.GetAsync(id1).ConfigureAwait(false);
            var loaded2 = await store.GetAsync(id2).ConfigureAwait(false);

            Assert.Multiple(() =>
            {
                Assert.That(all.Select(r => r.TypeId), Is.EquivalentTo(new[] { id1, id2 }));
                Assert.That(loaded1, Is.Not.Null);
                Assert.That(loaded1!.IsActive, Is.False);
                Assert.That(loaded1.CustomConfiguration, Is.EqualTo("{\"gameName\":\"Beta\"}"));
                Assert.That(loaded1.UpdatedUtc.Kind, Is.EqualTo(DateTimeKind.Utc));
                Assert.That(loaded2, Is.Not.Null);
                Assert.That(loaded2!.CustomConfiguration, Is.Null);
            });

            Assert.That(await store.DeleteAsync(id1).ConfigureAwait(false), Is.True);
            Assert.That(await store.DeleteAsync(id1).ConfigureAwait(false), Is.False);
            Assert.That(await store.GetAsync(id1).ConfigureAwait(false), Is.Null);
            Assert.That((await store.GetAllAsync().ConfigureAwait(false)).Select(r => r.TypeId), Is.EqualTo(new[] { id2 }));
        }
        finally
        {
            PostgresBootstrap.ResetCacheForTests();
            NpgsqlConnection.ClearAllPools();
            await ExecSqlAsync(BuildMaintenanceConn(baseConn), $"DROP DATABASE IF EXISTS \"{dbName}\" WITH (FORCE)").ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Verifies <see cref="ConnectServer.ExpireStaleGameServers"/> leaves local AllInOne game servers untouched
    /// while expiring stale remote servers across <c>s6</c>/<c>s9</c>/<c>arena</c>/<c>classic</c> and keeping renewed remote servers alive.
    /// </summary>
    [Test]
    public void ConnectServerExpireStaleGameServers_KeepsLocalAndRenewedRemoteWhileExpiringStaleRemote()
    {
        var connectServer = CreateConnectServer();

        // Local in-process AllInOne GameServer (registered via IGameServerStateObserver, NOT IRemoteConnectServerRegistry).
        connectServer.RegisterGameServer(new ServerInfo(1, "Local AllInOne S6", 4, 100), new IPEndPoint(IPAddress.Loopback, 55901));

        // Remote standalone realm GameServers across s6/s9/arena/classic.
        IRemoteConnectServerRegistry registry = connectServer;
        registry.Register(new ConnectServerRegisterRequest(10, "Split S6", 2, 100, "203.0.113.10", 55910));
        registry.Register(new ConnectServerRegisterRequest(100, "Split S9", 5, 100, "203.0.113.10", 56000));
        registry.Register(new ConnectServerRegisterRequest(200, "Split Arena", 3, 100, "203.0.113.10", 56100));
        registry.Register(new ConnectServerRegisterRequest(300, "Split Classic", 1, 100, "203.0.113.10", 56200));

        var baseUtc = connectServer.GetLastSeenUtc(10)!.Value;

        // Renew s9 at +25s; leave s6, arena, classic without heartbeat.
        Assert.That(connectServer.RecordHeartbeat(100, 12, baseUtc.AddSeconds(25)), Is.True);

        // Non-positive TTL is a no-op.
        Assert.That(connectServer.ExpireStaleGameServers(TimeSpan.Zero, baseUtc.AddHours(2)), Is.EqualTo(0));
        Assert.That(connectServer.ExpireStaleGameServers(TimeSpan.FromSeconds(-1), baseUtc.AddHours(2)), Is.EqualTo(0));

        // At +40s with 30s TTL: s6 (10), arena (200), classic (300) expire; local (1) and renewed s9 (100) stay.
        var expiredFirst = connectServer.ExpireStaleGameServers(TimeSpan.FromSeconds(30), baseUtc.AddSeconds(40));
        Assert.Multiple(() =>
        {
            Assert.That(expiredFirst, Is.EqualTo(3));
            Assert.That(connectServer.ConnectInfos.ContainsKey(1), Is.True, "Local AllInOne server must never expire.");
            Assert.That(connectServer.ConnectInfos.ContainsKey(100), Is.True, "Renewed remote s9 server must remain.");
            Assert.That(connectServer.ConnectInfos.ContainsKey(10), Is.False);
            Assert.That(connectServer.ConnectInfos.ContainsKey(200), Is.False);
            Assert.That(connectServer.ConnectInfos.ContainsKey(300), Is.False);
        });

        // At +120s: s9 (100) expires too, while local (1) remains untouched forever.
        var expiredSecond = connectServer.ExpireStaleGameServers(TimeSpan.FromSeconds(30), baseUtc.AddSeconds(120));
        Assert.Multiple(() =>
        {
            Assert.That(expiredSecond, Is.EqualTo(1));
            Assert.That(connectServer.ConnectInfos.ContainsKey(1), Is.True);
            Assert.That(connectServer.ConnectInfos.ContainsKey(100), Is.False);
            Assert.That(connectServer.RegisteredGameServers.Select(s => s.ServerId), Is.EqualTo(new ushort[] { 1 }));
        });
    }

    /// <summary>
    /// Verifies <see cref="ConnectionConfigurator.EnsurePreparedTransactionsSupportedAsync(string, Func{string, CancellationToken, Task{int?}}, Microsoft.Extensions.Logging.ILogger?, CancellationToken)"/>
    /// fails closed when <c>max_prepared_transactions = 0</c>, and verifies <see cref="SharedCoinCoordinator.ExecuteAsync"/>
    /// rolls back canonical prepared state on cancellation without mutating balances.
    /// </summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task SharedCoinCoordinator_PreflightZeroAndCancelRollbackUnitChecksAsync()
    {
        var ex = Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await ConnectionConfigurator.EnsurePreparedTransactionsSupportedAsync(
                "Host=localhost;Database=hnmo",
                (_, _) => Task.FromResult<int?>(0),
                NullLogger.Instance,
                CancellationToken.None).ConfigureAwait(false));
        Assert.That(ex!.Message, Does.Contain("max_prepared_transactions = 0"));

        Assert.That(
            await ConnectionConfigurator.EnsurePreparedTransactionsSupportedAsync(
                "Host=localhost;Database=hnmo",
                (_, _) => Task.FromResult<int?>(16),
                NullLogger.Instance,
                CancellationToken.None).ConfigureAwait(false),
            Is.EqualTo(16));

        // 2PC cancel/rollback when local commit throws OperationCanceledException before writing a receipt.
        var provider = new InMemoryPersistenceContextProvider();
        using var setup = provider.CreateNewContext();
        var config = setup.CreateNew<GameConfiguration>();
        await setup.SaveChangesAsync().ConfigureAwait(false);

        using var backing = provider.CreateNewPlayerContext(config);
        var account = backing.CreateNew<Account>();
        account.LoginName = "al4cancel";
        account.PasswordHash = "x";
        account.Vault = backing.CreateNew<ItemStorage>();
        account.WCoinC = 200;
        await backing.SaveChangesAsync().ConfigureAwait(false);

        var canonical = new Mock<ICoordinatedSharedCoinStore>();
        var preparedSet = new HashSet<string>(StringComparer.Ordinal);
        using var cts = new CancellationTokenSource();
        var verifyUncanceled = false;
        var rollbackUncanceled = false;

        canonical.Setup(s => s.BeginPreparedCoinChangeAsync("al4cancel", It.IsAny<CoinBalances>(), It.IsAny<string>(), It.IsAny<long>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((string _, CoinBalances _, string gid, long _, CancellationToken _) =>
            {
                preparedSet.Add(gid);
                return new PreparedCoinTransaction(gid, new CoinBalances(200, 0, 0), new CoinBalances(150, 0, 0), Mock.Of<IAsyncDisposable>());
            });
        canonical.Setup(s => s.RollbackPreparedAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Callback((string gid, CancellationToken ct) =>
            {
                rollbackUncanceled = !ct.IsCancellationRequested;
                preparedSet.Remove(gid);
            })
            .Returns(ValueTask.CompletedTask);

        var failingLocal = new Mock<IPlayerContext>();
        failingLocal.Setup(c => c.SaveChangesWithAssetOperationAsync(It.IsAny<AssetOperationRequest>(), It.IsAny<CancellationToken>()))
            .Returns<AssetOperationRequest, CancellationToken>((_, _) =>
            {
                cts.Cancel();
                throw new OperationCanceledException(cts.Token);
            });

        var verifyLocal = new Mock<IPlayerContext>();
        verifyLocal.Setup(c => c.GetAssetOperationAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .Callback((Guid _, CancellationToken ct) => verifyUncanceled = !ct.IsCancellationRequested)
            .ReturnsAsync((AssetOperation?)null);

        var result = await SharedCoinCoordinator.ExecuteAsync(
            canonical.Object,
            failingLocal.Object,
            () => verifyLocal.Object,
            account,
            Guid.NewGuid(),
            new CoinBalances(-50, 0, 0),
            "market-buy",
            "website",
            "al4-cancel-hash",
            "s6",
            cancellationToken: cts.Token).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(result.Outcome, Is.EqualTo(SharedCoinCommitOutcome.Refused));
            Assert.That(account.WCoinC, Is.EqualTo(200));
            Assert.That(verifyUncanceled, Is.True);
            Assert.That(rollbackUncanceled, Is.True);
            Assert.That(preparedSet, Is.Empty);
        });
    }

    /// <summary>
    /// Runs <see cref="ConnectionConfigurator.EnsurePreparedTransactionsSupportedAsync(string, CancellationToken)"/> and
    /// real PostgreSQL 2PC cancel/rollback verification when <c>HNMO_TEST_POSTGRES</c> is configured; skips cleanly otherwise.
    /// </summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task SharedCoinCoordinator_RealPostgresPreflightAndTwoPhaseCancelRollbackAsync()
    {
        var baseConn = ResolvePostgresTestConnectionString();
        if (baseConn is null)
        {
            Assert.Ignore("Set HNMO_TEST_POSTGRES to a PostgreSQL connection string to run real-PostgreSQL 2PC preflight and cancel/rollback tests.");
            return;
        }

        var detected = await ConnectionConfigurator.DetectPreparedTransactionsAsync(baseConn, CancellationToken.None).ConfigureAwait(false);
        Assert.That(detected, Is.Not.Null);
        if (detected == 0)
        {
            Assert.ThrowsAsync<InvalidOperationException>(async () =>
                await ConnectionConfigurator.EnsurePreparedTransactionsSupportedAsync(baseConn, CancellationToken.None).ConfigureAwait(false));
            return;
        }

        Assert.That(
            await ConnectionConfigurator.EnsurePreparedTransactionsSupportedAsync(baseConn, CancellationToken.None).ConfigureAwait(false),
            Is.EqualTo(detected));

        var canonicalDb = $"hnmo_al4_2pc_c_{Guid.NewGuid():N}"[..24];
        await ExecSqlAsync(BuildMaintenanceConn(baseConn), $"CREATE DATABASE \"{canonicalDb}\"").ConfigureAwait(false);
        var canonicalConn = new NpgsqlConnectionStringBuilder(baseConn) { Database = canonicalDb }.ConnectionString;

        try
        {
            HNMO.PlugIns.JsonConverterRegistry.RegisterConverter(new HNMO.Persistence.EntityFramework.Json.BinaryAsHexJsonConverter());
            var canonSettings = new ExplicitConnectionProvider(canonicalConn);
            using (ConnectionConfigurator.UseTemporarily(canonSettings))
            {
                var canonProvider = new PersistenceContextProvider(new NullLoggerFactory(), null);
                using (await canonProvider.ReCreateDatabaseAsync().ConfigureAwait(false))
                {
                }
            }

            const string login = "al4cancel";
            await using (var conn = new NpgsqlConnection(canonicalConn))
            {
                await conn.OpenAsync().ConfigureAwait(false);
                await using var cmd = conn.CreateCommand();
                cmd.CommandText = """
                    INSERT INTO data."Account" ("Id", "LoginName", "PasswordHash", "SecurityCode", "EMail", "RegistrationDate", "State", "TimeZone", "IsVaultExtended", "IsTemplate", "IsBot", "IsNetworkObservationActive", "VaultPassword", "WCoinC", "WCoinP", "GoblinPoints")
                    VALUES (@id, @login, 'x', '', '', now(), 0, 0, false, false, false, false, '', 150, 0, 0);
                    """;
                cmd.Parameters.AddWithValue("id", GuidV7.NewGuid());
                cmd.Parameters.AddWithValue("login", login);
                await cmd.ExecuteNonQueryAsync().ConfigureAwait(false);
            }

            var store = new PostgresSharedAccountStore(canonicalConn);
            var memProvider = new InMemoryPersistenceContextProvider();
            using var setup = memProvider.CreateNewContext();
            var config = setup.CreateNew<GameConfiguration>();
            await setup.SaveChangesAsync().ConfigureAwait(false);
            using var backing = memProvider.CreateNewPlayerContext(config);
            var localAcc = backing.CreateNew<Account>();
            localAcc.LoginName = login;
            localAcc.PasswordHash = "x";
            localAcc.Vault = backing.CreateNew<ItemStorage>();
            localAcc.WCoinC = 150;
            await backing.SaveChangesAsync().ConfigureAwait(false);

            using var cts = new CancellationTokenSource();
            var localFailing = new Mock<IPlayerContext>();
            localFailing.Setup(c => c.SaveChangesWithAssetOperationAsync(It.IsAny<AssetOperationRequest>(), It.IsAny<CancellationToken>()))
                .Returns<AssetOperationRequest, CancellationToken>((_, _) =>
                {
                    cts.Cancel();
                    throw new OperationCanceledException(cts.Token);
                });
            var verifyEmpty = new Mock<IPlayerContext>();
            verifyEmpty.Setup(c => c.GetAssetOperationAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync((AssetOperation?)null);

            var opId = Guid.NewGuid();
            var result = await SharedCoinCoordinator.ExecuteAsync(
                store,
                localFailing.Object,
                () => verifyEmpty.Object,
                localAcc,
                opId,
                new CoinBalances(-60, 0, 0),
                "shared-coin-spend",
                "game",
                "pg-cancel-hash",
                "s6",
                cancellationToken: cts.Token).ConfigureAwait(false);

            var preparedRemaining = await store.ListPreparedTransactionsAsync("s6").ConfigureAwait(false);
            var sharedAccount = await store.FindAsync(login).ConfigureAwait(false);

            Assert.Multiple(() =>
            {
                Assert.That(result.Outcome, Is.EqualTo(SharedCoinCommitOutcome.Refused));
                Assert.That(preparedRemaining, Is.Empty, "Prepared transaction must be rolled back on cancellation.");
                Assert.That(sharedAccount?.Coins.WCoinC, Is.EqualTo(150), "Canonical balance must remain unchanged.");
                Assert.That(localAcc.WCoinC, Is.EqualTo(150));
            });
        }
        finally
        {
            NpgsqlConnection.ClearAllPools();
            await ExecSqlAsync(BuildMaintenanceConn(baseConn), $"DROP DATABASE IF EXISTS \"{canonicalDb}\" WITH (FORCE)").ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Verifies <see cref="RemoteConnectServerStateObserver"/> retries registration on a 404 heartbeat end-to-end
    /// against <see cref="InternalConnectServerController"/> and <see cref="ConnectServer"/> after lease expiration.
    /// </summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task RemoteConnectServerStateObserver_ReRegistersOn404AfterLeaseExpirationAsync()
    {
        Environment.SetEnvironmentVariable(HostSetupEndpoints.TokenVariableName, TestHostToken);
        var connectServer = CreateConnectServer();
        var recordedPaths = new ConcurrentQueue<string>();
        var handler = new InProcessControllerHandler(connectServer, recordedPaths);

        await using var observer = new RemoteConnectServerStateObserver(
            new Uri("http://127.0.0.1:5095"),
            TestHostToken,
            NullLogger<RemoteConnectServerStateObserver>.Instance,
            handler,
            requestTimeout: TimeSpan.FromSeconds(2),
            heartbeatInterval: TimeSpan.FromSeconds(30));

        observer.RegisterGameServer(new ServerInfo(100, "Split S9", 7, 150), new IPEndPoint(IPAddress.Parse("203.0.113.20"), 56000));
        Assert.That(await WaitForAsync(() => connectServer.ConnectInfos.ContainsKey(100), TimeSpan.FromSeconds(2)).ConfigureAwait(false), Is.True);

        // Drain the initial registration and verify a normal heartbeat succeeds (NeedsRegistration == false).
        observer.CurrentConnectionsChanged(100, 12);
        Assert.That(
            await WaitForAsync(
                () => connectServer.CurrentGameServerConnections == 12
                    && recordedPaths.Contains("/internal/connect-server/heartbeat"),
                TimeSpan.FromSeconds(2)).ConfigureAwait(false),
            Is.True);

        // Simulate Shared Host losing / expiring the remote entry so the next heartbeat returns 404.
        var lastSeen = connectServer.GetLastSeenUtc(100)!.Value;
        Assert.That(connectServer.ExpireStaleGameServers(TimeSpan.FromSeconds(30), lastSeen.AddSeconds(45)), Is.EqualTo(1));
        Assert.That(connectServer.ConnectInfos.ContainsKey(100), Is.False);

        // Sending heartbeats now gets 404 from /heartbeat and must immediately issue /register, restoring the server on ConnectServer.
        await observer.SendHeartbeatsAsync().ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(connectServer.ConnectInfos.ContainsKey(100), Is.True);
            Assert.That(connectServer.CurrentGameServerConnections, Is.EqualTo(12));
            Assert.That(recordedPaths.Count(p => p == "/internal/connect-server/heartbeat"), Is.GreaterThanOrEqualTo(2));
            Assert.That(recordedPaths.Count(p => p == "/internal/connect-server/register"), Is.EqualTo(2));
        });
    }

    /// <summary>
    /// Verifies AN-3/AN-6 <see cref="SplitSeasonSixMigrator"/> predicates: <c>CashShopCoinGrant</c>
    /// matches both <c>vipdaily:%</c> and <c>vip-daily:%</c>, shared-only tables are excluded,
    /// and <see cref="SplitSeasonSixMigrator.EvaluateSkipConditions"/> preserves idempotent skip branches.
    /// </summary>
    [Test]
    public void SplitSeasonSixMigrator_FilterPredicatesAndSkipMatrixMatchPolicy()
    {
        var coinFilter = SplitSeasonSixMigrator.BuildCopyFilterSql("data", "CashShopCoinGrant");
        var pfsFilter = SplitSeasonSixMigrator.BuildCopyFilterSql("hnmo", "player_feature_state");

        Assert.Multiple(() =>
        {
            Assert.That(
                coinFilter,
                Is.EqualTo("""WHERE "AppliedAt" IS NULL AND ("Reference" LIKE 'vipdaily:%' OR "Reference" LIKE 'vip-daily:s6:%')"""));
            Assert.That(pfsFilter, Does.StartWith("WHERE feature NOT IN ("));
            Assert.That(pfsFilter, Does.Contain("'accounts.softDelete'"));

            Assert.That(SplitSeasonSixMigrator.StatusCopyCommitted, Is.EqualTo("copy_committed"));
            Assert.That(
                SplitSeasonSixMigrator.EvaluateSkipConditions(false, true, true, null),
                Is.EqualTo(SplitSkipReason.SplitDisabled));
            Assert.That(
                SplitSeasonSixMigrator.EvaluateSkipConditions(true, false, true, null),
                Is.EqualTo(SplitSkipReason.NotSeasonSixRealm));
            Assert.That(
                SplitSeasonSixMigrator.EvaluateSkipConditions(true, true, false, null),
                Is.EqualTo(SplitSkipReason.NoLegacyWorld));
            Assert.That(
                SplitSeasonSixMigrator.EvaluateSkipConditions(true, true, true, SplitSeasonSixMigrator.StatusCompleted),
                Is.EqualTo(SplitSkipReason.AlreadyCompleted));
            Assert.That(
                SplitSeasonSixMigrator.EvaluateSkipConditions(true, true, true, SplitSeasonSixMigrator.StatusCopyCommitted),
                Is.EqualTo(SplitSkipReason.None));
            Assert.That(
                SplitSeasonSixMigrator.EvaluateSkipConditions(true, true, true, null),
                Is.EqualTo(SplitSkipReason.None));

            Assert.That(SplitSeasonSixMigrator.EvaluateReplicationRolePrivilege(false, 140000, true), Is.False);
            Assert.That(SplitSeasonSixMigrator.EvaluateReplicationRolePrivilege(false, 150000, true), Is.True);
            Assert.That(
                SplitSeasonSixMigrator.FindColumnMismatch(
                    [("Id", "uuid", "uuid"), ("Amount", "int4", "integer")],
                    [("Id", "uuid", "uuid"), ("Amount", "int8", "bigint")]),
                Does.Contain("Amount").And.Contain("int4").And.Contain("int8"));

            Assert.That(SplitSeasonSixMigrator.ShouldCopyTable("hnmo", "shared_plugin_setting", true), Is.False);
            Assert.That(SplitSeasonSixMigrator.ShouldCopyTable("hnmo", "hnmo_split_migration", true), Is.False);
            Assert.That(SplitSeasonSixMigrator.ShouldCopyTable("admin", "AdminUser", true), Is.False);
            Assert.That(SplitSeasonSixMigrator.ShouldCopyTable("data", "HnmoArenaAccount", true), Is.False);
            Assert.That(SplitSeasonSixMigrator.ShouldCopyTable("data", "Account", true), Is.True);
            Assert.That(SplitSeasonSixMigrator.ShouldCopyTable("hnmo", "player_feature_state", true), Is.True);
            Assert.That(SplitSeasonSixMigrator.ShouldCopyTable("hnmo", "chat_log", true), Is.True);
            Assert.That(SplitSeasonSixMigrator.ShouldCopyTable("hnmo", "chat_log", false), Is.False);
        });
    }

    /// <summary>
    /// Verifies AN-6 scoped <see cref="RemoteConnectServerStateObserver"/> instances across distinct
    /// <c>(Realm, ClientKey)</c> scopes (<c>s6</c>/<c>s6.e3</c> and <c>classic</c>/<c>s0.e97</c>) do not collide
    /// on <c>ServerId = 1</c> and preserve their scope when re-registering after a 404 heartbeat.
    /// </summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task RemoteConnectServerStateObserver_ScopedRealmsDoNotCollideOnSameServerIdAndPreserveScopeOn404Async()
    {
        Environment.SetEnvironmentVariable(HostSetupEndpoints.TokenVariableName, TestHostToken);
        var connectServer = CreateConnectServer();
        var recordedPaths = new ConcurrentQueue<string>();
        var handler = new InProcessControllerHandler(connectServer, recordedPaths);

        await using var s6Observer = new RemoteConnectServerStateObserver(
            new Uri("http://127.0.0.1:5095"),
            TestHostToken,
            NullLogger<RemoteConnectServerStateObserver>.Instance,
            handler,
            requestTimeout: TimeSpan.FromSeconds(2),
            heartbeatInterval: TimeSpan.FromSeconds(30),
            realm: "s6",
            clientKey: ConnectServerClientKeys.Format(6, 3));

        await using var classicObserver = new RemoteConnectServerStateObserver(
            new Uri("http://127.0.0.1:5095"),
            TestHostToken,
            NullLogger<RemoteConnectServerStateObserver>.Instance,
            handler,
            requestTimeout: TimeSpan.FromSeconds(2),
            heartbeatInterval: TimeSpan.FromSeconds(30),
            realm: "classic",
            clientKey: ConnectServerClientKeys.Format(0, 97));

        s6Observer.RegisterGameServer(new ServerInfo(1, "Split S6", 3, 100), new IPEndPoint(IPAddress.Parse("203.0.113.11"), 55901));
        Assert.That(await WaitForAsync(() => connectServer.ConnectInfos.Count == 1, TimeSpan.FromSeconds(2)).ConfigureAwait(false), Is.True);
        var s6Slot = connectServer.RegisteredGameServers.Single().ServerId;

        classicObserver.RegisterGameServer(new ServerInfo(1, "Split Classic", 5, 100), new IPEndPoint(IPAddress.Parse("203.0.113.12"), 56201));
        Assert.That(await WaitForAsync(() => connectServer.ConnectInfos.Count == 2, TimeSpan.FromSeconds(2)).ConfigureAwait(false), Is.True);
        var classicSlot = connectServer.RegisteredGameServers.Select(s => s.ServerId).Single(id => id != s6Slot);
        Assert.That(s6Slot, Is.Not.EqualTo(classicSlot));

        s6Observer.CurrentConnectionsChanged(1, 14);
        classicObserver.CurrentConnectionsChanged(1, 9);
        Assert.That(
            await WaitForAsync(
                () => connectServer.RegisteredGameServers.Sum(s => s.CurrentConnections) == 23,
                TimeSpan.FromSeconds(2)).ConfigureAwait(false),
            Is.True);

        // Renew only classicSlot, then expire s6Slot.
        var s6Seen = connectServer.GetLastSeenUtc(s6Slot)!.Value;
        Assert.That(connectServer.RecordHeartbeat(classicSlot, 9, s6Seen.AddSeconds(25)), Is.True);
        Assert.That(connectServer.ExpireStaleGameServers(TimeSpan.FromSeconds(30), s6Seen.AddSeconds(40)), Is.EqualTo(1));
        Assert.That(connectServer.ConnectInfos.ContainsKey(s6Slot), Is.False);
        Assert.That(connectServer.ConnectInfos.ContainsKey(classicSlot), Is.True);

        // Sending heartbeats on s6Observer hits 404 and re-registers without overwriting classicSlot.
        await s6Observer.SendHeartbeatsAsync().ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(connectServer.ConnectInfos, Has.Count.EqualTo(2));
            Assert.That(connectServer.ConnectInfos.ContainsKey(classicSlot), Is.True);
            Assert.That(connectServer.RegisteredGameServers.Sum(s => s.CurrentConnections), Is.EqualTo(23));
        });

        classicObserver.UnregisterGameServer(1);
        Assert.That(await WaitForAsync(() => connectServer.ConnectInfos.Count == 1, TimeSpan.FromSeconds(2)).ConfigureAwait(false), Is.True);
        Assert.That(connectServer.ConnectInfos.ContainsKey(classicSlot), Is.False);
    }

    /// <summary>
    /// Verifies <see cref="RemoteConnectServerStateObserver"/> monotonic <c>Generation</c> tracking prevents
    /// queued stale heartbeats from an older registration generation from reviving an unregistered slot,
    /// while preserving a subsequent re-registration generation cleanly.
    /// </summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task RemoteConnectServerStateObserver_MonotonicGenerationIgnoresStaleHeartbeatAfterUnregisterAsync()
    {
        Environment.SetEnvironmentVariable(HostSetupEndpoints.TokenVariableName, TestHostToken);
        var connectServer = CreateConnectServer();
        var recordedPaths = new ConcurrentQueue<string>();
        var handler = new InProcessControllerHandler(connectServer, recordedPaths);

        await using var observer = new RemoteConnectServerStateObserver(
            new Uri("http://127.0.0.1:5095"),
            TestHostToken,
            NullLogger<RemoteConnectServerStateObserver>.Instance,
            handler,
            requestTimeout: TimeSpan.FromSeconds(2),
            heartbeatInterval: TimeSpan.FromSeconds(30),
            realm: "s9",
            clientKey: ConnectServerClientKeys.Format(106, 3));

        observer.RegisterGameServer(new ServerInfo(1, "Split S9", 2, 100), new IPEndPoint(IPAddress.Parse("203.0.113.20"), 56000));
        observer.CurrentConnectionsChanged(1, 7);
        observer.UnregisterGameServer(1);
        await observer.SendHeartbeatsAsync().ConfigureAwait(false);
        Assert.That(connectServer.ConnectInfos, Is.Empty, "Unregistered server must stay removed after draining stale heartbeats.");

        observer.RegisterGameServer(new ServerInfo(1, "Split S9 Gen2", 11, 100), new IPEndPoint(IPAddress.Parse("203.0.113.20"), 56000));
        await observer.SendHeartbeatsAsync().ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(connectServer.ConnectInfos, Has.Count.EqualTo(1));
            Assert.That(connectServer.CurrentGameServerConnections, Is.EqualTo(11));
        });
    }

    /// <summary>
    /// Verifies durable <see cref="MarketPendingPurchase"/> reservations survive store reopen and reconcile
    /// cleanly across uncertain (<see langword="null"/>), confirmed (<see langword="true"/>), and rolled-back (<see langword="false"/>) outcomes.
    /// </summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task MarketPendingPurchase_RoundTripsAndReconcilesAcrossFinalizeAndRestoreAsync()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"hnmo-al4-mkt-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var statePath = Path.Combine(tempDir, "hnmo-state.json");
            var cfg = new MarketConfiguration { FileName = statePath };
            var item = new MarketItemSnapshot
            {
                Group = 0,
                Number = 19,
                Level = 13,
                Durability = 255,
                Skill = true,
                Luck = true,
                OptionLevel = 4,
                ExcellentOptions = 3,
                NameEn = "Sword of Archangel",
                NameVi = "Kiem Thien Su",
            };

            var engine = new MarketEngine(cfg, MarketStore.Open(statePath), enabled: true);
            var now = DateTime.UtcNow;
            Assert.That(engine.CreateListing("seller1", "Knight", item, MarketCurrency.WCoinC, 500, now, out var l1), Is.EqualTo(MarketListResult.Success));
            Assert.That(engine.CreateListing("seller1", "Knight", item, MarketCurrency.WCoinC, 800, now, out var l2), Is.EqualTo(MarketListResult.Success));

            var claim1 = engine.TryClaimForBuy("buyer1", l1!.Id, now);
            var claim2 = engine.TryClaimForBuy("buyer2", l2!.Id, now);
            var attempt1 = Guid.NewGuid();
            var attempt2 = Guid.NewGuid();

            engine.RecordPendingPurchase(attempt1, "buyer1", claim1, "website", $"market-buy:{l1!.Id}:{attempt1:N}", now);
            engine.RecordPendingPurchase(attempt2, "buyer2", claim2, "website", $"market-buy:{l2!.Id}:{attempt2:N}", now);

            // Reopen from disk to prove MarketPendingPurchase state is durably persisted.
            var reopened = new MarketEngine(cfg, MarketStore.Open(statePath), enabled: true);
            IReadOnlyList<MarketPendingPurchase> pending = reopened.ListPendingPurchases();
            Assert.That(pending, Has.Count.EqualTo(2));

            Assert.That(await reopened.ReconcilePendingPurchaseAsync(attempt1, (_, _) => Task.FromResult<bool?>(null), "reconcile", now).ConfigureAwait(false), Is.False);
            Assert.That(await reopened.ReconcilePendingPurchaseAsync(attempt1, (_, _) => Task.FromResult<bool?>(true), "reconcile", now).ConfigureAwait(false), Is.True);
            Assert.That(await reopened.ReconcilePendingPurchaseAsync(attempt2, (_, _) => Task.FromResult<bool?>(false), "reconcile", now).ConfigureAwait(false), Is.True);

            Assert.Multiple(() =>
            {
                Assert.That(reopened.PeekDeliveries("buyer1"), Has.Count.EqualTo(1));
                Assert.That(reopened.Store.Read(d => d.Listings.Any(l => l.Id == l2.Id)), Is.True);
                Assert.That(reopened.ListPendingPurchases(), Is.Empty);
            });
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    private static string? ResolvePostgresTestConnectionString()
    {
        var raw = Environment.GetEnvironmentVariable("HNMO_TEST_POSTGRES");
        return string.IsNullOrWhiteSpace(raw) || raw == "1" ? null : raw;
    }

    private static string BuildMaintenanceConn(string baseConn)
        => new NpgsqlConnectionStringBuilder(baseConn) { Database = "postgres" }.ConnectionString;

    private static async Task ExecSqlAsync(string connectionString, string sql)
    {
        await using var conn = new NpgsqlConnection(connectionString);
        await conn.OpenAsync().ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        await cmd.ExecuteNonQueryAsync().ConfigureAwait(false);
    }

    private static async Task<bool> WaitForAsync(Func<bool> condition, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            if (condition())
            {
                return true;
            }

            await Task.Delay(15).ConfigureAwait(false);
        }

        return condition();
    }

    private static ConnectServer CreateConnectServer()
    {
        var client = new Mock<IGameClientVersion>();
        client.SetupGet(c => c.Season).Returns((byte)6);
        client.SetupGet(c => c.Episode).Returns((byte)3);
        client.SetupGet(c => c.Description).Returns("Test");

        var settings = new Mock<IConnectServerSettings>();
        settings.SetupGet(s => s.ClientListenerPort).Returns(0);
        settings.SetupGet(s => s.ServerId).Returns(1);
        settings.SetupGet(s => s.ListenerBacklog).Returns(10);
        settings.SetupGet(s => s.Timeout).Returns(TimeSpan.FromMinutes(5));
        settings.SetupGet(s => s.MaximumReceiveSize).Returns(255);
        settings.SetupGet(s => s.Client).Returns(client.Object);
        settings.SetupGet(s => s.ConfigurationId).Returns(Guid.NewGuid());

        return new ConnectServer(settings.Object, new NullLoggerFactory());
    }

    private sealed class TestSharedPersistenceProvider(InMemoryPersistenceContextProvider inner) : ISharedPersistenceContextProvider
    {
        public IPlayerContext CreateNewPlayerContext(GameConfiguration gameConfiguration)
            => inner.CreateNewPlayerContext(gameConfiguration);

        public IPlayerContext CreateSharedPlayerContext(GameConfiguration? gameConfiguration)
            => inner.CreateNewPlayerContext(gameConfiguration!);
    }

    private sealed class ExplicitConnectionProvider(string connectionString) : IDatabaseConnectionSettingProvider
    {
        public Task? Initialization => Task.CompletedTask;

        public Task InitializeAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public ConnectionSetting GetConnectionSetting<TContextType>()
            where TContextType : Microsoft.EntityFrameworkCore.DbContext => this.GetConnectionSetting(typeof(TContextType));

        public ConnectionSetting GetConnectionSetting(Type contextType) => new()
        {
            ContextTypeName = contextType.FullName,
            DatabaseEngine = DatabaseEngine.Npgsql,
            ConnectionString = connectionString,
        };
    }

    private sealed class InProcessControllerHandler(IRemoteConnectServerRegistry registry, ConcurrentQueue<string> recordedPaths) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var httpContext = new DefaultHttpContext();
            httpContext.Connection.RemoteIpAddress = IPAddress.Loopback;
            httpContext.Request.Host = new HostString("127.0.0.1", 5095);
            if (request.Headers.TryGetValues(HostSetupEndpoints.TokenHeaderName, out var tokens))
            {
                httpContext.Request.Headers[HostSetupEndpoints.TokenHeaderName] = tokens.FirstOrDefault();
            }

            var controller = new InternalConnectServerController(registry)
            {
                ControllerContext = new ControllerContext { HttpContext = httpContext },
            };

            var body = request.Content is not null
                ? await request.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false)
                : string.Empty;
            var path = request.RequestUri?.AbsolutePath ?? string.Empty;
            recordedPaths.Enqueue(path);

            IActionResult result = path switch
            {
                "/internal/connect-server/register" => controller.Register(JsonSerializer.Deserialize<ConnectServerRegisterRequest>(body, WebJson)),
                "/internal/connect-server/heartbeat" => controller.Heartbeat(JsonSerializer.Deserialize<ConnectServerHeartbeatRequest>(body, WebJson)),
                "/internal/connect-server/unregister" => controller.Unregister(JsonSerializer.Deserialize<ConnectServerUnregisterRequest>(body, WebJson)),
                _ => new NotFoundResult(),
            };

            var status = result switch
            {
                OkObjectResult => HttpStatusCode.OK,
                NotFoundObjectResult or NotFoundResult => HttpStatusCode.NotFound,
                BadRequestObjectResult => HttpStatusCode.BadRequest,
                StatusCodeResult sc => (HttpStatusCode)sc.StatusCode,
                ObjectResult obj when obj.StatusCode.HasValue => (HttpStatusCode)obj.StatusCode.Value,
                _ => HttpStatusCode.InternalServerError,
            };
            var payload = result is ObjectResult { Value: not null } ok ? ok.Value : new { };
            return new HttpResponseMessage(status)
            {
                Content = JsonContent.Create(payload),
            };
        }
    }
}
