// <copyright file="EventExtraPrizePostgreSqlTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Threading;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Npgsql;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.MiniGames;
using HNMO.GameLogic.MiniGames.Doppelganger;
using HNMO.GameLogic.PlugIns.EventRewards;
using HNMO.GameLogic.PlugIns.PeriodicTasks;
using HNMO.GameLogic.Views;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.AdminAuth;
using HNMO.Persistence.EntityFramework;
using HNMO.Persistence.EntityFramework.Json;
using HNMO.PlugIns;
using HNMO.Web.AdminPanel.Operations;

/// <summary>
/// Real PostgreSQL integration tests for <see cref="EventExtraPrizeService"/>, <see cref="EventExtraPrizePlugIn"/>,
/// and <see cref="PlugInConfiguration"/> persistence in both <b>Season 6.3</b> (<c>s6</c>) and <b>Classic 0.97d</b> (<c>classic</c>).
/// Class name matches filename so CI PostgreSQL discovery (<c>FullyQualifiedName~.EventExtraPrizePostgreSqlTests</c>) runs all tests.
/// Set <c>HNMO_TEST_POSTGRES</c> or <c>HNMO_TEST_POSTGRES_BIN</c> to run against a disposable PostgreSQL instance.
/// </summary>
[TestFixture]
[NonParallelizable]
internal sealed class EventExtraPrizePostgreSqlTests
{
    private const byte BlessGroup = 14;
    private const short BlessNumber = 13;
    private const int ExtraZen = 77_000;
    private const int ExtraBlessCount = 2;

    private readonly string _s6DatabaseName = "hnmo_extra_prize_s6_" + Guid.NewGuid().ToString("N");
    private readonly string _classicDatabaseName = "hnmo_extra_prize_classic_" + Guid.NewGuid().ToString("N");
    private EventExtraPrizePgHelper.EphemeralCluster? _cluster;
    private EventExtraPrizePgHelper.DatabaseHandle? _s6Database;
    private EventExtraPrizePgHelper.DatabaseHandle? _classicDatabase;
    private PersistenceContextProvider _s6ContextProvider = null!;
    private PersistenceContextProvider _classicContextProvider = null!;

    /// <summary>Creates disposable Season 6.3 and Classic PostgreSQL databases with initial data and test accounts.</summary>
    /// <returns>A task.</returns>
    [OneTimeSetUp]
    public async Task CreateDatabasesAsync()
    {
        var (baseConnection, cluster) = await EventExtraPrizePgHelper.ResolveOrStartServerAsync().ConfigureAwait(false);
        this._cluster = cluster;

        this._s6Database = await EventExtraPrizePgHelper.CreateSeededDatabaseAsync(
            baseConnection,
            this._s6DatabaseName,
            provider => new Persistence.Initialization.VersionSeasonSix.DataInitialization(provider, new NullLoggerFactory()).CreateInitialDataAsync(1, true)).ConfigureAwait(false);
        this._s6ContextProvider = this._s6Database.Provider;

        this._classicDatabase = await EventExtraPrizePgHelper.CreateSeededDatabaseAsync(
            baseConnection,
            this._classicDatabaseName,
            provider => new Persistence.Initialization.Version097d.DataInitialization(provider, new NullLoggerFactory()).CreateInitialDataAsync(1, true)).ConfigureAwait(false);
        this._classicContextProvider = this._classicDatabase.Provider;
    }

    /// <summary>Drops both disposable databases and stops any ephemeral PostgreSQL cluster.</summary>
    /// <returns>A task.</returns>
    [OneTimeTearDown]
    public async Task DropDatabasesAsync()
    {
        try
        {
            await EventExtraPrizePgHelper.DropDatabaseAsync(this._s6Database).ConfigureAwait(false);
            await EventExtraPrizePgHelper.DropDatabaseAsync(this._classicDatabase).ConfigureAwait(false);
        }
        finally
        {
            await EventExtraPrizePgHelper.StopClusterAsync(this._cluster).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Season 6.3: saves <see cref="BloodCastleStartPlugIn"/> and <see cref="DoppelgangerFeaturePlugIn"/> extra prizes into PostgreSQL,
    /// reloads configuration in a fresh context (preserving Doppelganger references), and verifies end-to-end delivery.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task Season6_SavesSettingsReadsBackAndDeliversForBloodCastleAndDoppelgangerAsync()
    {
        using var scope = this._s6Database!.Activate();
        var bcPrize = new ExtraEventPrize
        {
            Enabled = true,
            Recipients = ExtraEventPrizeRecipients.Winners,
            Zen = ExtraZen,
            Items = [new ExtraEventPrizeItem { Group = BlessGroup, Number = BlessNumber, Count = ExtraBlessCount, Level = 0, ChancePercent = 100 }],
        };
        var dgPrize = new ExtraEventPrize
        {
            Enabled = true,
            Recipients = ExtraEventPrizeRecipients.AllFinishers,
            Zen = 55_000,
        };

        await EventExtraPrizePgHelper.SaveBloodCastleExtraPrizeAsync(this._s6ContextProvider, bcPrize).ConfigureAwait(false);
        await EventExtraPrizePgHelper.SaveDoppelgangerExtraPrizeAsync(this._s6ContextProvider, dgPrize).ConfigureAwait(false);

        this._s6ContextProvider.ResetCache();
        using var dataSource = new GameConfigurationDataSource(NullLogger<GameConfigurationDataSource>.Instance, this._s6ContextProvider);
        var config = (GameConfiguration)await dataSource.GetOwnerAsync().ConfigureAwait(false);
        var manager = EventExtraPrizePgHelper.CreatePlugInManager(config, dataSource);
        var reloadedBc = manager.GetStrategy<MiniGameType, IPeriodicMiniGameStartPlugIn>(MiniGameType.BloodCastle) as BloodCastleStartPlugIn;
        var reloadedDg = new FeaturePlugInContainer(manager).GetPlugIn<DoppelgangerFeaturePlugIn>();

        Assert.Multiple(() =>
        {
            Assert.That(reloadedBc?.Configuration?.ExtraPrize.Enabled, Is.True);
            Assert.That(reloadedBc?.Configuration?.ExtraPrize.Zen, Is.EqualTo(ExtraZen));
            Assert.That(reloadedBc?.Configuration?.ExtraPrize.Items.Single().Count, Is.EqualTo(ExtraBlessCount));
            Assert.That(reloadedDg?.Configuration?.ExtraPrize.Enabled, Is.True);
            Assert.That(reloadedDg?.Configuration?.ExtraPrize.Zen, Is.EqualTo(55_000));
            Assert.That(reloadedDg?.Configuration?.HerdMonsters, Is.Not.Empty, "Saving Doppelganger ExtraPrize must preserve existing monster references.");
        });

        const string winnerLogin = "test4";
        const string loserLogin = "test5";
        var (blessWinnerBefore, _) = await EventExtraPrizePgHelper.ReadBagAsync(this._s6ContextProvider, config, winnerLogin, BlessGroup, BlessNumber).ConfigureAwait(false);
        var (blessLoserBefore, moneyLoserBefore) = await EventExtraPrizePgHelper.ReadBagAsync(this._s6ContextProvider, config, loserLogin, BlessGroup, BlessNumber).ConfigureAwait(false);

        await using var winnerSession = await EventExtraPrizePgHelper.CreateWorldPlayerAsync(this._s6ContextProvider, config, winnerLogin).ConfigureAwait(false);
        var (gameContext, winner) = (winnerSession.GameContext, winnerSession.Player);
        var loser = await EventExtraPrizePgHelper.LoadAdditionalPlayerAsync(gameContext, loserLogin).ConfigureAwait(false);
        var moneyWinnerBefore = winner.Money;

        var bcDef = config.MiniGameDefinitions.First(d => d.Type == MiniGameType.BloodCastle && d.GameLevel == 1);
        var key = new MiniGameMapKey(bcDef.Entrance!.Map!.Number, bcDef.GameLevel, string.Empty);
        var mapInit = new MapInitializer(config, NullLogger<MapInitializer>.Instance, NullDropGenerator.Instance, null)
        {
            PlugInManager = gameContext.PlugInManager,
            PathFinderPool = gameContext.PathFinderPool,
        };

        await using (var bc = new BloodCastleContext(key, bcDef, gameContext, mapInit))
        {
            await EventExtraPrizePgHelper.InvokeNonPublicAsync(bc, "OnGameStartAsync", (ICollection<Player>)[winner, loser]).ConfigureAwait(false);
            typeof(BloodCastleContext).GetField("_winner", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(bc, winner);
            await EventExtraPrizePgHelper.InvokeNonPublicAsync(bc, "GameEndedAsync", (ICollection<Player>)[winner, loser]).ConfigureAwait(false);
        }

        var expectedBaseLoserZen = bcDef.Rewards
            .Where(r => r.RewardType == MiniGameRewardType.Money
                && r.RequiredSuccess.HasFlag(MiniGameSuccessFlags.Loser)
                && r.Rank is null)
            .Sum(r => r.RewardAmount);
        var (blessWinnerAfter, moneyWinnerAfter) = await EventExtraPrizePgHelper.ReadBagAsync(this._s6ContextProvider, config, winnerLogin, BlessGroup, BlessNumber).ConfigureAwait(false);
        var (blessLoserAfter, _) = await EventExtraPrizePgHelper.ReadBagAsync(this._s6ContextProvider, config, loserLogin, BlessGroup, BlessNumber).ConfigureAwait(false);
        var winnerLedgerCount = await EventExtraPrizePgHelper.RowCountAsync(this._s6ContextProvider, config, winnerLogin, EventExtraPrizeService.WaitingRewardKind).ConfigureAwait(false);
        var loserLedgerCount = await EventExtraPrizePgHelper.RowCountAsync(this._s6ContextProvider, config, loserLogin, EventExtraPrizeService.WaitingRewardKind).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(blessWinnerAfter, Is.EqualTo(blessWinnerBefore + ExtraBlessCount));
            Assert.That(moneyWinnerAfter, Is.GreaterThanOrEqualTo(moneyWinnerBefore + ExtraZen));
            Assert.That(winnerLedgerCount, Is.EqualTo(1), "Winner receives one ExtraPrize ledger row.");
            Assert.That(blessLoserAfter, Is.EqualTo(blessLoserBefore));
            Assert.That(loser.Money, Is.EqualTo(moneyLoserBefore + expectedBaseLoserZen), "Loser keeps only existing base BC reward and zero Winners extra prize.");
            Assert.That(loserLedgerCount, Is.Zero, "Loser receives zero ExtraPrize ledger rows.");
        });

        const string dgLogin = "test6";
        var (_, dgMoneyBefore) = await EventExtraPrizePgHelper.ReadBagAsync(this._s6ContextProvider, config, dgLogin, BlessGroup, BlessNumber).ConfigureAwait(false);
        await using var dgSession = await EventExtraPrizePgHelper.CreateWorldPlayerAsync(this._s6ContextProvider, config, dgLogin).ConfigureAwait(false);
        var (dgGameContext, dgPlayer) = (dgSession.GameContext, dgSession.Player);
        var dgDef = config.MiniGameDefinitions.First(d => d.Type == MiniGameType.Doppelganger && d.GameLevel == 1);
        var dgMapInit = new MapInitializer(config, NullLogger<MapInitializer>.Instance, NullDropGenerator.Instance, null)
        {
            PlugInManager = dgGameContext.PlugInManager,
            PathFinderPool = dgGameContext.PathFinderPool,
        };
        await using (var dg = new DoppelgangerContext(new MiniGameMapKey(dgDef.Entrance!.Map!.Number, dgDef.GameLevel, string.Empty), dgDef, dgGameContext, dgMapInit))
        {
            await EventExtraPrizePgHelper.InvokeNonPublicAsync(dg, "GameEndedAsync", (ICollection<Player>)[dgPlayer]).ConfigureAwait(false);
        }

        var (_, dgMoneyAfter) = await EventExtraPrizePgHelper.ReadBagAsync(this._s6ContextProvider, config, dgLogin, BlessGroup, BlessNumber).ConfigureAwait(false);
        Assert.That(dgMoneyAfter, Is.EqualTo(dgMoneyBefore + 55_000));
    }

    /// <summary>Season 6.3: granting the same event end twice writes one queued row and one delivery receipt in PostgreSQL.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task Season6_TwiceTheSameEndDeliversOnceInPostgreSqlAsync()
    {
        using var scope = this._s6Database!.Activate();
        const string login = "test7";
        var config = await EventExtraPrizePgHelper.LoadFreshConfigurationAsync(this._s6ContextProvider).ConfigureAwait(false);
        var (blessBefore, moneyBefore) = await EventExtraPrizePgHelper.ReadBagAsync(this._s6ContextProvider, config, login, BlessGroup, BlessNumber).ConfigureAwait(false);
        await using var session = await EventExtraPrizePgHelper.CreateWorldPlayerAsync(this._s6ContextProvider, config, login).ConfigureAwait(false);
        var (gameContext, player) = (session.GameContext, session.Player);

        var prize = new ExtraEventPrize
        {
            Enabled = true,
            Zen = 33_000,
            Items = [new ExtraEventPrizeItem { Group = BlessGroup, Number = BlessNumber, Count = 1, Level = 0, ChancePercent = 100 }],
        };

        var runId = Guid.NewGuid().ToString("N");
        await EventExtraPrizeService.GrantForEventAsync(gameContext, prize, "bloodcastle-l1", runId, [player], [player], true, "BC 1", "HL 1").ConfigureAwait(false);
        await EventExtraPrizeService.GrantForEventAsync(gameContext, prize, "bloodcastle-l1", runId, [player], [player], true, "BC 1", "HL 1").ConfigureAwait(false);

        var (blessAfter, moneyAfter) = await EventExtraPrizePgHelper.ReadBagAsync(this._s6ContextProvider, config, login, BlessGroup, BlessNumber).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(blessAfter, Is.EqualTo(blessBefore + 1));
            Assert.That(moneyAfter, Is.EqualTo(moneyBefore + 33_000));
        });
        Assert.That(await EventExtraPrizePgHelper.RowCountAsync(this._s6ContextProvider, config, login, EventExtraPrizeService.WaitingRewardKind).ConfigureAwait(false), Is.EqualTo(1));
        Assert.That(await EventExtraPrizePgHelper.RowCountAsync(this._s6ContextProvider, config, login, EventExtraPrizeService.WaitingRewardKind + "-delivery").ConfigureAwait(false), Is.EqualTo(1));
    }

    /// <summary>Season 6.3: a full bag persists pending delivery in PostgreSQL and delivers once when space is freed on login.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task Season6_FullBagKeepsRewardWaitingAndDeliversOnLoginInPostgreSqlAsync()
    {
        using var scope = this._s6Database!.Activate();
        const string login = "test8";
        var config = await EventExtraPrizePgHelper.LoadFreshConfigurationAsync(this._s6ContextProvider).ConfigureAwait(false);
        var (blessBefore, moneyBefore) = await EventExtraPrizePgHelper.ReadBagAsync(this._s6ContextProvider, config, login, BlessGroup, BlessNumber).ConfigureAwait(false);
        await using var session = await EventExtraPrizePgHelper.CreateWorldPlayerAsync(this._s6ContextProvider, config, login).ConfigureAwait(false);
        var (gameContext, player) = (session.GameContext, session.Player);
        var fillers = await EventExtraPrizePgHelper.FillAndSaveBagAsync(player).ConfigureAwait(false);

        var prize = new ExtraEventPrize
        {
            Enabled = true,
            Zen = 44_000,
            Items = [new ExtraEventPrizeItem { Group = BlessGroup, Number = BlessNumber, Count = 2, Level = 0, ChancePercent = 100 }],
        };

        await EventExtraPrizeService.GrantForEventAsync(gameContext, prize, "devilsquare-l1", Guid.NewGuid().ToString("N"), [player], [player], true, "DS 1", "DS 1").ConfigureAwait(false);

        var (blessWhileFull, moneyWhileFull) = await EventExtraPrizePgHelper.ReadBagAsync(this._s6ContextProvider, config, login, BlessGroup, BlessNumber).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(blessWhileFull, Is.EqualTo(blessBefore));
            Assert.That(moneyWhileFull, Is.EqualTo(moneyBefore));
        });
        Assert.That(await EventExtraPrizePgHelper.PendingRowCountAsync(this._s6ContextProvider, config, login, EventExtraPrizeService.WaitingRewardKind).ConfigureAwait(false), Is.EqualTo(1));

        foreach (var filler in fillers.Take(4))
        {
            await player.Inventory!.RemoveItemAsync(filler).ConfigureAwait(false);
            await player.PersistenceContext.DeleteAsync(filler).ConfigureAwait(false);
        }

        Assert.That(await player.SaveProgressAsync().ConfigureAwait(false), Is.True);

        await using var reloadedSession = await EventExtraPrizePgHelper.CreateWorldPlayerAsync(this._s6ContextProvider, config, login).ConfigureAwait(false);
        var reloaded = reloadedSession.Player;
        var deliveryPlugIn = new EventExtraPrizePlugIn();
        await deliveryPlugIn.PlayerStateChangedAsync(reloaded, PlayerState.CharacterSelection, PlayerState.EnteredWorld).ConfigureAwait(false);
        await deliveryPlugIn.PlayerStateChangedAsync(reloaded, PlayerState.CharacterSelection, PlayerState.EnteredWorld).ConfigureAwait(false);

        var (blessAfter, moneyAfter) = await EventExtraPrizePgHelper.ReadBagAsync(this._s6ContextProvider, config, login, BlessGroup, BlessNumber).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(blessAfter, Is.EqualTo(blessBefore + 2));
            Assert.That(moneyAfter, Is.EqualTo(moneyBefore + 44_000));
        });
        Assert.That(await EventExtraPrizePgHelper.PendingRowCountAsync(this._s6ContextProvider, config, login, EventExtraPrizeService.WaitingRewardKind).ConfigureAwait(false), Is.Zero);
    }

    /// <summary>Season 6.3: a server stop between queuing and saving delivery keeps the prize waiting and delivers once on restart.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task Season6_ServerStopBetweenQueuingAndSavingDeliveryStillDeliversOnceOnRestartAsync()
    {
        using var scope = this._s6Database!.Activate();
        const string login = "test9";
        var config = await EventExtraPrizePgHelper.LoadFreshConfigurationAsync(this._s6ContextProvider).ConfigureAwait(false);
        var (blessBefore, moneyBefore) = await EventExtraPrizePgHelper.ReadBagAsync(this._s6ContextProvider, config, login, BlessGroup, BlessNumber).ConfigureAwait(false);
        await using var interruptedHolder = await EventExtraPrizePgHelper.CreateWorldPlayerAsync(this._s6ContextProvider, config, login).ConfigureAwait(false);
        var (gameContext, interruptedSession) = (interruptedHolder.GameContext, interruptedHolder.Player);

        // Server stops between queuing the prize and committing the player's delivery save.
        interruptedSession.DisableSavesForTests();

        var prize = new ExtraEventPrize
        {
            Enabled = true,
            Zen = 66_000,
            Items = [new ExtraEventPrizeItem { Group = BlessGroup, Number = BlessNumber, Count = 1, Level = 0, ChancePercent = 100 }],
        };

        await EventExtraPrizeService.GrantForEventAsync(gameContext, prize, "chaoscastle-l1", Guid.NewGuid().ToString("N"), [interruptedSession], [interruptedSession], true, "CC 1", "HNL 1").ConfigureAwait(false);

        var (blessInterrupted, moneyInterrupted) = await EventExtraPrizePgHelper.ReadBagAsync(this._s6ContextProvider, config, login, BlessGroup, BlessNumber).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(blessInterrupted, Is.EqualTo(blessBefore));
            Assert.That(moneyInterrupted, Is.EqualTo(moneyBefore));
        });
        Assert.That(await EventExtraPrizePgHelper.PendingRowCountAsync(this._s6ContextProvider, config, login, EventExtraPrizeService.WaitingRewardKind).ConfigureAwait(false), Is.EqualTo(1));

        await using var restartedHolder = await EventExtraPrizePgHelper.CreateWorldPlayerAsync(this._s6ContextProvider, config, login).ConfigureAwait(false);
        var restartedSession = restartedHolder.Player;
        var plugIn = new EventExtraPrizePlugIn();
        await plugIn.PlayerStateChangedAsync(restartedSession, PlayerState.CharacterSelection, PlayerState.EnteredWorld).ConfigureAwait(false);

        var (blessAfter, moneyAfter) = await EventExtraPrizePgHelper.ReadBagAsync(this._s6ContextProvider, config, login, BlessGroup, BlessNumber).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(blessAfter, Is.EqualTo(blessBefore + 1));
            Assert.That(moneyAfter, Is.EqualTo(moneyBefore + 66_000));
        });
        Assert.That(await EventExtraPrizePgHelper.RowCountAsync(this._s6ContextProvider, config, login, EventExtraPrizeService.WaitingRewardKind + "-delivery").ConfigureAwait(false), Is.EqualTo(1));
    }

    /// <summary>
    /// Classic (0.97d): saves and delivers active Classic rewards in BloodCastle while suppressing inactive non-Classic items
    /// and keeping post-0.97d mini-games disabled.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task Classic_SavesAndDeliversActiveItemsOnlyWhileSkippingNonClassicItemsAsync()
    {
        using var scope = this._classicDatabase!.Activate();
        var initialConfig = await EventExtraPrizePgHelper.LoadFreshConfigurationAsync(this._classicContextProvider).ConfigureAwait(false);
        var inactiveItem = initialConfig.Items.First(i => !i.IsActive);

        Assert.Multiple(() =>
        {
            Assert.That(initialConfig.MiniGameDefinitions.Where(d => d.Type is MiniGameType.Doppelganger or MiniGameType.ImperialGuardian or MiniGameType.Kanturu).All(d => !d.IsActive), Is.True);
            Assert.That(initialConfig.MiniGameDefinitions.Any(d => d.Type == MiniGameType.BloodCastle && d.IsActive), Is.True);
        });

        var classicPrize = new ExtraEventPrize
        {
            Enabled = true,
            Recipients = ExtraEventPrizeRecipients.Winners,
            Zen = 123_456,
            Items =
            [
                new ExtraEventPrizeItem { Group = BlessGroup, Number = BlessNumber, Count = 1, Level = 0, ChancePercent = 100 },
                new ExtraEventPrizeItem { Group = inactiveItem.Group, Number = inactiveItem.Number, Count = 1, Level = 0, ChancePercent = 100 },
            ],
        };

        await EventExtraPrizePgHelper.SaveBloodCastleExtraPrizeAsync(this._classicContextProvider, classicPrize).ConfigureAwait(false);
        this._classicContextProvider.ResetCache();
        var reloadedConfig = await EventExtraPrizePgHelper.LoadFreshConfigurationAsync(this._classicContextProvider).ConfigureAwait(false);

        const string login = "test4";
        var (blessBefore, _) = await EventExtraPrizePgHelper.ReadBagAsync(this._classicContextProvider, reloadedConfig, login, BlessGroup, BlessNumber).ConfigureAwait(false);
        var (inactiveBefore, _) = await EventExtraPrizePgHelper.ReadBagAsync(this._classicContextProvider, reloadedConfig, login, inactiveItem.Group, inactiveItem.Number).ConfigureAwait(false);
        await using var winnerSession = await EventExtraPrizePgHelper.CreateWorldPlayerAsync(this._classicContextProvider, reloadedConfig, login).ConfigureAwait(false);
        var (gameContext, winner) = (winnerSession.GameContext, winnerSession.Player);
        var moneyBefore = winner.Money;

        var bcDef = reloadedConfig.MiniGameDefinitions.First(d => d.Type == MiniGameType.BloodCastle && d.GameLevel == 1 && d.IsActive);
        var key = new MiniGameMapKey(bcDef.Entrance!.Map!.Number, bcDef.GameLevel, string.Empty);
        var mapInit = new MapInitializer(reloadedConfig, NullLogger<MapInitializer>.Instance, NullDropGenerator.Instance, null)
        {
            PlugInManager = gameContext.PlugInManager,
            PathFinderPool = gameContext.PathFinderPool,
        };

        await using (var bc = new BloodCastleContext(key, bcDef, gameContext, mapInit))
        {
            await EventExtraPrizePgHelper.InvokeNonPublicAsync(bc, "OnGameStartAsync", (ICollection<Player>)[winner]).ConfigureAwait(false);
            typeof(BloodCastleContext).GetField("_winner", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(bc, winner);
            await EventExtraPrizePgHelper.InvokeNonPublicAsync(bc, "GameEndedAsync", (ICollection<Player>)[winner]).ConfigureAwait(false);
        }

        var (blessAfter, moneyAfter) = await EventExtraPrizePgHelper.ReadBagAsync(this._classicContextProvider, reloadedConfig, login, BlessGroup, BlessNumber).ConfigureAwait(false);
        var (inactiveAfter, _) = await EventExtraPrizePgHelper.ReadBagAsync(this._classicContextProvider, reloadedConfig, login, inactiveItem.Group, inactiveItem.Number).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(blessAfter, Is.EqualTo(blessBefore + 1));
            Assert.That(moneyAfter, Is.GreaterThanOrEqualTo(moneyBefore + 123_456));
            Assert.That(inactiveAfter, Is.EqualTo(inactiveBefore), "Inactive non-Classic item must never be rolled or delivered.");
        });
    }
}

internal static class EventExtraPrizePgHelper
{
    private const byte FirstBagSlot = 12;
    private static readonly HashSet<int> ReservedPorts = [55432, 55732, 55442, 47406, 8180, 8295];

    public sealed record EphemeralCluster(string PgCtlPath, string DataDir);

    public sealed class DatabaseHandle(string baseConnectionString, string databaseName, PersistenceContextProvider provider)
    {
        public string DatabaseConnectionString { get; } = new NpgsqlConnectionStringBuilder(baseConnectionString)
        {
            Database = databaseName,
            CommandTimeout = 120,
        }.ConnectionString;

        public PersistenceContextProvider Provider => provider;

        public IDisposable Activate() => ConnectionConfigurator.UseTemporarily(new OneDatabaseSettingProvider(this.DatabaseConnectionString));
    }

    public static async Task<(string ConnectionString, EphemeralCluster? Cluster)> ResolveOrStartServerAsync()
    {
        var connectionString = Environment.GetEnvironmentVariable("HNMO_TEST_POSTGRES");
        if (!string.IsNullOrWhiteSpace(connectionString) && !string.Equals(connectionString.Trim(), "1", StringComparison.Ordinal))
        {
            return (connectionString, null);
        }

        var binDir = Environment.GetEnvironmentVariable("HNMO_TEST_POSTGRES_BIN");
        if (string.IsNullOrWhiteSpace(binDir))
        {
            Assert.Ignore("Set HNMO_TEST_POSTGRES or HNMO_TEST_POSTGRES_BIN to run PostgreSQL tests for Extra Event Prizes.");
        }

        var cluster = await StartEphemeralPostgresAsync(binDir!).ConfigureAwait(false);
        return (cluster.ConnectionString, cluster.Cluster);
    }

    public static async Task<DatabaseHandle> CreateSeededDatabaseAsync(
        string baseConnectionString,
        string databaseName,
        Func<PersistenceContextProvider, Task> seedAsync)
    {
        if (!JsonConverterRegistry.Converters.OfType<LocalizedStringJsonConverter>().Any())
        {
            JsonConverterRegistry.RegisterConverter(new LocalizedStringJsonConverter());
        }

        if (!JsonConverterRegistry.Converters.OfType<BinaryAsHexJsonConverter>().Any())
        {
            JsonConverterRegistry.RegisterConverter(new BinaryAsHexJsonConverter());
        }

        var server = new NpgsqlConnectionStringBuilder(baseConnectionString);
        var maintenance = new NpgsqlConnectionStringBuilder(baseConnectionString)
        {
            Database = string.IsNullOrEmpty(server.Database) ? "postgres" : server.Database,
        };
        await using (var connection = new NpgsqlConnection(maintenance.ConnectionString))
        {
            await connection.OpenAsync().ConfigureAwait(false);
            await using var create = connection.CreateCommand();
            create.CommandText = $"CREATE DATABASE \"{databaseName}\"";
            await create.ExecuteNonQueryAsync().ConfigureAwait(false);
        }

        var provider = new PersistenceContextProvider(new NullLoggerFactory(), null);
        var handle = new DatabaseHandle(baseConnectionString, databaseName, provider);
        using (handle.Activate())
        {
            await provider.ApplyAllPendingUpdatesAsync().ConfigureAwait(false);
            await seedAsync(provider).ConfigureAwait(false);
            provider.ResetCache();
        }

        return handle;
    }

    public static async Task DropDatabaseAsync(DatabaseHandle? handle)
    {
        if (handle is null)
        {
            return;
        }

        try
        {
            using (handle.Activate())
            {
                NpgsqlConnection.ClearAllPools();
                await using var context = new EntityDataContext();
                await context.Database.EnsureDeletedAsync().ConfigureAwait(false);
            }
        }
        catch
        {
            // Continue cleanup so remaining databases and ephemeral cluster still tear down.
        }
    }

    public static async Task StopClusterAsync(EphemeralCluster? cluster)
    {
        if (cluster is null)
        {
            return;
        }

        NpgsqlConnection.ClearAllPools();
        try
        {
            await RunProcessAsync(cluster.PgCtlPath, $"-D \"{cluster.DataDir}\" -m fast -w stop", redirectOutput: false, timeoutSeconds: 30).ConfigureAwait(false);
        }
        catch
        {
            // Best-effort process stop.
        }

        if (Directory.Exists(cluster.DataDir))
        {
            try
            {
                Directory.Delete(cluster.DataDir, recursive: true);
            }
            catch
            {
                // Best-effort temp directory cleanup.
            }
        }
    }

    private static int FindCleanLoopbackPort()
    {
        for (var attempt = 0; attempt < 25; attempt++)
        {
            using var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            var port = ((IPEndPoint)listener.LocalEndpoint).Port;
            if (!ReservedPorts.Contains(port))
            {
                return port;
            }
        }

        throw new InvalidOperationException("Could not find an unreserved loopback port for ephemeral PostgreSQL.");
    }

    private static async Task<(string ConnectionString, EphemeralCluster Cluster)> StartEphemeralPostgresAsync(string binDir)
    {
        var initDb = Path.Combine(binDir, OperatingSystem.IsWindows() ? "initdb.exe" : "initdb");
        var pgCtl = Path.Combine(binDir, OperatingSystem.IsWindows() ? "pg_ctl.exe" : "pg_ctl");
        if (!File.Exists(initDb) || !File.Exists(pgCtl))
        {
            Assert.Ignore($"HNMO_TEST_POSTGRES_BIN does not contain initdb/pg_ctl: {binDir}");
        }

        var port = FindCleanLoopbackPort();
        var dataDir = Path.Combine(Path.GetTempPath(), $"hnmo-pg-extra-prize-{Guid.NewGuid():N}");
        var logFile = Path.Combine(dataDir, "postgres.log");
        Directory.CreateDirectory(dataDir);

        await RunProcessAsync(initDb, $"-D \"{dataDir}\" -U postgres -A trust -E UTF8 --no-locale", redirectOutput: true, timeoutSeconds: 180).ConfigureAwait(false);
        try
        {
            await RunProcessAsync(pgCtl, $"-D \"{dataDir}\" -l \"{logFile}\" -w -t 120 -o \"-p {port} -h 127.0.0.1\" start", redirectOutput: false, timeoutSeconds: 180).ConfigureAwait(false);
        }
        catch
        {
            await StopClusterAsync(new EphemeralCluster(pgCtl, dataDir)).ConfigureAwait(false);
            throw;
        }

        return ($"Host=127.0.0.1;Port={port};Username=postgres;Password=postgres;Database=postgres", new EphemeralCluster(pgCtl, dataDir));
    }

    private static async Task RunProcessAsync(string fileName, string arguments, bool redirectOutput = true, int timeoutSeconds = 180)
    {
        using var process = new Process
        {
            StartInfo = new ProcessStartInfo
            {
                FileName = fileName,
                Arguments = arguments,
                RedirectStandardOutput = redirectOutput,
                RedirectStandardError = redirectOutput,
                UseShellExecute = false,
                CreateNoWindow = true,
            },
        };
        process.Start();
        var stdOutTask = redirectOutput ? process.StandardOutput.ReadToEndAsync() : Task.FromResult(string.Empty);
        var stdErrTask = redirectOutput ? process.StandardError.ReadToEndAsync() : Task.FromResult(string.Empty);
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(timeoutSeconds));
        try
        {
            await process.WaitForExitAsync(cts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            try
            {
                if (!process.HasExited)
                {
                    process.Kill(entireProcessTree: true);
                }
            }
            catch
            {
                // Best-effort kill on timeout.
            }

            throw;
        }

        var stdOut = await stdOutTask.ConfigureAwait(false);
        var stdErr = await stdErrTask.ConfigureAwait(false);
        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException($"{Path.GetFileName(fileName)} exited {process.ExitCode}: {stdOut}\n{stdErr}");
        }
    }

    public static async Task<GameConfiguration> LoadFreshConfigurationAsync(PersistenceContextProvider provider)
    {
        using var context = provider.CreateNewConfigurationContext();
        return (await context.GetAsync<GameConfiguration>().ConfigureAwait(false)).Single();
    }

    public static PlugInManager CreatePlugInManager(GameConfiguration config, IDataSource<GameConfiguration> dataSource) =>
        new(config.PlugInConfigurations, new NullLoggerFactory(), null, new ByDataSourceReferenceHandler(dataSource));

    public static async Task SaveBloodCastleExtraPrizeAsync(PersistenceContextProvider provider, ExtraEventPrize prize)
    {
        using var dataSource = new GameConfigurationDataSource(NullLogger<GameConfigurationDataSource>.Instance, provider);
        var config = (GameConfiguration)await dataSource.GetOwnerAsync().ConfigureAwait(false);
        var plugInManager = CreatePlugInManager(config, dataSource);
        var ops = CreateWriteOps(provider, dataSource, plugInManager);

        var refs = new ByDataSourceReferenceHandler(dataSource);
        var row = config.PlugInConfigurations.First(c => c.TypeId == typeof(BloodCastleStartPlugIn).GUID);
        var settings = row.GetConfiguration<BloodCastleStartConfiguration>(refs) ?? BloodCastleStartConfiguration.Default;
        settings.ExtraPrize = prize;
        var holder = new PlugInConfiguration();
        holder.SetConfiguration(settings, refs);
        await ApplyPanelSaveAsync(ops, typeof(BloodCastleStartPlugIn).GUID, settings, holder.CustomConfiguration!).ConfigureAwait(false);
    }

    public static async Task SaveDoppelgangerExtraPrizeAsync(PersistenceContextProvider provider, ExtraEventPrize prize)
    {
        using var dataSource = new GameConfigurationDataSource(NullLogger<GameConfigurationDataSource>.Instance, provider);
        var config = (GameConfiguration)await dataSource.GetOwnerAsync().ConfigureAwait(false);
        var plugInManager = CreatePlugInManager(config, dataSource);
        var ops = CreateWriteOps(provider, dataSource, plugInManager);

        var refs = new ByDataSourceReferenceHandler(dataSource);
        var row = config.PlugInConfigurations.First(c => c.TypeId == typeof(DoppelgangerFeaturePlugIn).GUID);
        var settings = row.GetConfiguration<DoppelgangerEventDefinition>(refs) ?? DoppelgangerEventDefinition.CreateDefault(config);
        settings.ExtraPrize = prize;
        var holder = new PlugInConfiguration();
        holder.SetConfiguration(settings, refs);
        await ApplyPanelSaveAsync(ops, typeof(DoppelgangerFeaturePlugIn).GUID, settings, holder.CustomConfiguration!).ConfigureAwait(false);
    }

    public static async Task<WorldSession> CreateWorldPlayerAsync(PersistenceContextProvider provider, GameConfiguration _, string login)
    {
        var dataSource = new GameConfigurationDataSource(NullLogger<GameConfigurationDataSource>.Instance, provider);
        var config = (GameConfiguration)await dataSource.GetOwnerAsync().ConfigureAwait(false);
        var mapInitializer = new MapInitializer(config, new NullLogger<MapInitializer>(), NullDropGenerator.Instance, null);
        var plugInManager = CreatePlugInManager(config, dataSource);
        var gameContext = new GameContext(config, provider, mapInitializer, new NullLoggerFactory(), plugInManager, NullDropGenerator.Instance, new ConfigurationChangeMediator());
        mapInitializer.PlugInManager = gameContext.PlugInManager;
        mapInitializer.PathFinderPool = gameContext.PathFinderPool;

        var player = await LoadAdditionalPlayerAsync(gameContext, login).ConfigureAwait(false);
        return new WorldSession(gameContext, player, dataSource);
    }

    public sealed class WorldSession(GameContext gameContext, Player player, IDisposable dataSource) : IAsyncDisposable
    {
        public GameContext GameContext => gameContext;

        public Player Player => player;

        public async ValueTask DisposeAsync()
        {
            await gameContext.DisposeAsync().ConfigureAwait(false);
            dataSource.Dispose();
        }
    }

    public static async Task<Player> LoadAdditionalPlayerAsync(GameContext gameContext, string login)
    {
        var player = new TestPlayer(gameContext);
        player.Account = await player.PersistenceContext.GetAccountByLoginNameAsync(login).ConfigureAwait(false);
        await player.PlayerState.TryAdvanceToAsync(PlayerState.LoginScreen).ConfigureAwait(false);
        await player.PlayerState.TryAdvanceToAsync(PlayerState.Authenticated).ConfigureAwait(false);
        await player.PlayerState.TryAdvanceToAsync(PlayerState.CharacterSelection).ConfigureAwait(false);
        await player.SetSelectedCharacterAsync(player.Account!.Characters.OrderBy(c => c.CharacterSlot).First()).ConfigureAwait(false);
        return player;
    }

    public static async Task<(int ItemCount, long Money)> ReadBagAsync(PersistenceContextProvider provider, GameConfiguration config, string login, int group, int number)
    {
        using var context = provider.CreateNewPlayerContext(config);
        var character = (await context.GetAccountByLoginNameAsync(login).ConfigureAwait(false))!.Characters.OrderBy(c => c.CharacterSlot).First();
        var count = character.Inventory!.Items.Count(i => i.Definition?.Group == group && i.Definition.Number == number);
        return (count, character.Inventory.Money);
    }

    public static async Task<int> RowCountAsync(PersistenceContextProvider provider, GameConfiguration config, string login, string kind)
    {
        using var context = provider.CreateNewPlayerContext(config);
        var accountId = await context.GetAccountIdByLoginNameAsync(login).ConfigureAwait(false);
        return (await context.GetAsync<AssetOperation>().ConfigureAwait(false)).Count(r => r.AccountId == accountId && r.Kind == kind);
    }

    public static async Task<int> PendingRowCountAsync(PersistenceContextProvider provider, GameConfiguration config, string login, string kind)
    {
        using var context = provider.CreateNewPlayerContext(config);
        var accountId = await context.GetAccountIdByLoginNameAsync(login).ConfigureAwait(false);
        return (await context.GetAsync<AssetOperation>().ConfigureAwait(false)).Count(r => r.AccountId == accountId && r.Kind == kind && r.PendingCount > 0);
    }

    public static async Task<List<Item>> FillAndSaveBagAsync(Player player)
    {
        var filler = player.GameContext.Configuration.Items.First(d => d.Group == 14 && d.Number == 0 && d.IsActive);
        var added = new List<Item>();
        for (var slot = FirstBagSlot; slot < FirstBagSlot + 64; slot++)
        {
            if (player.Inventory!.GetItem((byte)slot) is not null)
            {
                continue;
            }

            var item = player.PersistenceContext.CreateNew<Item>();
            item.Definition = filler;
            item.Durability = 1;
            item.ItemSlot = (byte)slot;
            await player.Inventory.AddItemAsync((byte)slot, item).ConfigureAwait(false);
            added.Add(item);
        }

        Assert.That(await player.SaveProgressAsync().ConfigureAwait(false), Is.True);
        return added;
    }

    public static ValueTask InvokeNonPublicAsync(object instance, string methodName, params object[] args)
    {
        var method = instance.GetType().GetMethod(methodName, BindingFlags.Instance | BindingFlags.NonPublic)
            ?? throw new MissingMethodException(instance.GetType().Name, methodName);
        return (ValueTask)method.Invoke(instance, args)!;
    }

    private static PluginWriteOperations CreateWriteOps(PersistenceContextProvider provider, IDataSource<GameConfiguration> dataSource, PlugInManager plugInManager)
    {
        var caller = new Mock<IAdminOperationContext>();
        caller.Setup(c => c.GetActorAsync(It.IsAny<CancellationToken>()))
            .Returns(() => ValueTask.FromResult(new AdminActor("test-admin-id", "tester", "panel", [AdminRoles.Administrator])));
        var executor = new AdminOperationExecutor(caller.Object, Mock.Of<IAdminAuditRepository>(), new AdminWriteSettings { ReadOnly = false }, NullLogger<AdminOperationExecutor>.Instance, new AdminAuditSettings());
        return new PluginWriteOperations(provider, dataSource, plugInManager, executor, new AdminChangeConfirmation(TimeProvider.System), new AdminWriteSettings { ReadOnly = false });
    }

    private static async Task ApplyPanelSaveAsync(PluginWriteOperations ops, Guid plugInId, object configuration, string json)
    {
        var preview = await ops.ReplaceFromPanelAsync(plugInId, configuration, json, false, null, default).ConfigureAwait(false);
        var token = preview["confirmationToken"]?.GetValue<string>();
        if (!string.IsNullOrEmpty(token))
        {
            await ops.ReplaceFromPanelAsync(plugInId, configuration, json, true, token, default).ConfigureAwait(false);
        }
    }

    private sealed class TestPlayer(IGameContext gameContext) : Player(gameContext)
    {
        protected override ICustomPlugInContainer<IViewPlugIn> CreateViewPlugInContainer() => new MockViewPlugInContainer();
    }

    private sealed class OneDatabaseSettingProvider(string connectionString) : IDatabaseConnectionSettingProvider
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
}
