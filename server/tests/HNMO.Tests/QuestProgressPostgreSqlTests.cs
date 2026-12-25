// <copyright file="QuestProgressPostgreSqlTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Npgsql;
using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Quests;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlayerActions.Quests;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Views;
using HNMO.GameServer.MessageHandler.Quests;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.EntityFramework;
using HNMO.Persistence.EntityFramework.Json;
using HNMO.Persistence.Initialization.CharacterClasses;
using HNMO.PlugIns;

/// <summary>
/// PostgreSQL persistence tests for G1 quest kill-count progress across reconnect and server restart:
/// accept quest, reach 3/10, reload from a fresh <see cref="PersistenceContextProvider"/>, verify 3/10,
/// finish 10/10, extra kill, and hand in once.
/// </summary>
[TestFixture]
[NonParallelizable]
internal class QuestProgressPostgreSqlTests
{
    private const string PostgresBinEnv = "HNMO_TEST_POSTGRES_BIN";
    private const string PostgresConnEnv = "HNMO_TEST_POSTGRES";

    private readonly string _databaseName = "hnmo_quest_progress_" + Guid.NewGuid().ToString("N");
    private string? _ephemeralDataDir;
    private string? _pgCtlPath;
    private IDisposable? _connectionSettings;
    private PersistenceContextProvider _contextProvider = null!;

    /// <summary>Creates a disposable PostgreSQL database with Season 6 initial data, using <c>HNMO_TEST_POSTGRES</c> or an ephemeral cluster via <c>HNMO_TEST_POSTGRES_BIN</c>.</summary>
    /// <returns>A task.</returns>
    [OneTimeSetUp]
    public async Task CreateDatabaseAsync()
    {
        var connectionString = Environment.GetEnvironmentVariable(PostgresConnEnv);
        if (string.IsNullOrWhiteSpace(connectionString) || string.Equals(connectionString.Trim(), "1", StringComparison.Ordinal))
        {
            var binDir = Environment.GetEnvironmentVariable(PostgresBinEnv);
            if (string.IsNullOrWhiteSpace(binDir))
            {
                Assert.Ignore($"Set {PostgresConnEnv} or {PostgresBinEnv} to run the PostgreSQL tests of quest progress.");
            }

            connectionString = await this.StartEphemeralPostgresAsync(binDir).ConfigureAwait(false);
        }

        var server = new NpgsqlConnectionStringBuilder(connectionString);
        var databaseConnection = new NpgsqlConnectionStringBuilder(connectionString)
        {
            Database = this._databaseName,
            CommandTimeout = 120,
        }.ConnectionString;
        this._connectionSettings = ConnectionConfigurator.UseTemporarily(new OneDatabaseSettingProvider(databaseConnection));

        if (!JsonConverterRegistry.Converters.OfType<LocalizedStringJsonConverter>().Any())
        {
            JsonConverterRegistry.RegisterConverter(new LocalizedStringJsonConverter());
        }

        if (!JsonConverterRegistry.Converters.OfType<BinaryAsHexJsonConverter>().Any())
        {
            JsonConverterRegistry.RegisterConverter(new BinaryAsHexJsonConverter());
        }

        var maintenance = new NpgsqlConnectionStringBuilder(connectionString)
        {
            Database = string.IsNullOrEmpty(server.Database) ? "postgres" : server.Database,
        };
        await using (var connection = new NpgsqlConnection(maintenance.ConnectionString))
        {
            await connection.OpenAsync().ConfigureAwait(false);
            await using var create = connection.CreateCommand();
            create.CommandText = $"CREATE DATABASE \"{this._databaseName}\"";
            await create.ExecuteNonQueryAsync().ConfigureAwait(false);
        }

        this._contextProvider = new PersistenceContextProvider(new NullLoggerFactory(), null);
        await this._contextProvider.ApplyAllPendingUpdatesAsync().ConfigureAwait(false);
        await new Persistence.Initialization.VersionSeasonSix.DataInitialization(this._contextProvider, new NullLoggerFactory()).CreateInitialDataAsync(1, true).ConfigureAwait(false);
    }

    /// <summary>Drops the disposable PostgreSQL database and stops any ephemeral cluster.</summary>
    /// <returns>A task.</returns>
    [OneTimeTearDown]
    public async Task DropDatabaseAsync()
    {
        try
        {
            if (this._connectionSettings is not null)
            {
                try
                {
                    NpgsqlConnection.ClearAllPools();
                    await using var context = new EntityDataContext();
                    await context.Database.EnsureDeletedAsync().ConfigureAwait(false);
                }
                finally
                {
                    this._connectionSettings.Dispose();
                    this._connectionSettings = null;
                }
            }
        }
        finally
        {
            NpgsqlConnection.ClearAllPools();
            if (!string.IsNullOrEmpty(this._pgCtlPath) && !string.IsNullOrEmpty(this._ephemeralDataDir))
            {
                try
                {
                    await RunProcessAsync(this._pgCtlPath, $"-D \"{this._ephemeralDataDir}\" -m immediate -w stop", redirectOutput: false, timeoutSeconds: 30).ConfigureAwait(false);
                }
                catch
                {
                    // Best-effort process stop.
                }
            }

            if (!string.IsNullOrEmpty(this._ephemeralDataDir) && Directory.Exists(this._ephemeralDataDir))
            {
                try
                {
                    Directory.Delete(this._ephemeralDataDir, recursive: true);
                }
                catch
                {
                    // Best-effort temp dir removal.
                }
            }
        }
    }

    /// <summary>
    /// Verifies quest kill progress (3/10) persists across a full <see cref="PersistenceContextProvider"/> reload
    /// (simulating reconnect / server restart), completes at 10/10, and hands in once.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task QuestKillCountPersistsAcrossReconnectAndRestartAndHandsInOnceAsync()
    {
        using var context = this._contextProvider.CreateNewContext();
        var config = (await context.GetAsync<GameConfiguration>().ConfigureAwait(false)).Single();
        using var playerContext = this._contextProvider.CreateNewPlayerContext(config);
        var account = await playerContext.GetAccountByLoginNameAsync("test0", "test0").ConfigureAwait(false);
        Assert.That(account, Is.Not.Null);

        var character = account!.Characters.OrderBy(c => c.CharacterSlot).First();
        var quest = config.Monsters
            .SelectMany(m => m.Quests)
            .First(q => q.RequiredMonsterKills.Count == 1
                        && q.RequiredItems.Count == 0
                        && q.RequiredMonsterKills.First().MinimumNumber == 10
                        && q.Rewards.Any(r => r.RewardType == QuestRewardType.Experience));
        var killReq = quest.RequiredMonsterKills.First();
        var expectedExpReward = quest.Rewards.First(r => r.RewardType == QuestRewardType.Experience).Value;

        var state = playerContext.CreateNew<CharacterQuestState>();
        state.Group = quest.Group;
        state.ActiveQuest = quest;
        var reqState = playerContext.CreateNew<QuestMonsterKillRequirementState>();
        reqState.Requirement = killReq;
        reqState.KillCount = 3;
        state.RequirementStates.Add(reqState);
        character.QuestStates.Add(state);

        await playerContext.SaveChangesAsync().ConfigureAwait(false);

        // Simulate server restart / reconnect with a brand-new PersistenceContextProvider.
        var restartedProvider = new PersistenceContextProvider(new NullLoggerFactory(), null);
        using (var reloadedConfigContext = restartedProvider.CreateNewContext())
        {
            var reloadedConfig = (await reloadedConfigContext.GetAsync<GameConfiguration>().ConfigureAwait(false)).Single();
            using var reloadedContext = restartedProvider.CreateNewPlayerContext(reloadedConfig);
            var reloadedAccount = await reloadedContext.GetAccountByLoginNameAsync("test0", "test0").ConfigureAwait(false);
            var reloadedChar = reloadedAccount!.Characters.OrderBy(c => c.CharacterSlot).First();
            var reloadedState = reloadedChar.QuestStates.Single(s => s.Group == quest.Group);

            Assert.That(reloadedState.ActiveQuest?.Number, Is.EqualTo(quest.Number));
            Assert.That(reloadedState.RequirementStates.Single().KillCount, Is.EqualTo(3));
        }

        // Log the character into a live Player backed by PostgreSQL, finish 10/10 kills + 1 extra kill (capped at 10), and hand in once.
        long expBeforeHandIn;
        await using (var handInContext = await CreateGameContextAsync(restartedProvider).ConfigureAwait(false))
        {
            var player = await LoginFirstCharacterAsync(handInContext, "test0").ConfigureAwait(false);
            try
            {
                var handInQuest = handInContext.Configuration.Monsters
                    .SelectMany(m => m.Quests)
                    .First(q => q.GetId() == quest.GetId());
                var handInKillReq = handInQuest.RequiredMonsterKills.Single();
                var spider = new HNMO.GameLogic.NPC.Monster(
                    new Persistence.BasicModel.MonsterSpawnArea(),
                    handInKillReq.Monster!,
                    player.CurrentMap!,
                    NullDropGenerator.Instance,
                    new HNMO.GameLogic.NPC.BasicMonsterIntelligence(),
                    handInContext.PlugInManager,
                    handInContext.PathFinderPool);
                var killPlugIn = new QuestMonsterKillCountPlugIn();
                for (var k = 0; k < 8; k++)
                {
                    await killPlugIn.AttackableGotKilledAsync(spider, player).ConfigureAwait(false);
                }

                var handInState = player.SelectedCharacter!.QuestStates.Single(s => s.Group == handInQuest.Group);
                Assert.That(handInState.RequirementStates.Single().KillCount, Is.EqualTo(10));

                expBeforeHandIn = player.SelectedCharacter.Experience;
                player.OpenedNpc = new NonPlayerCharacter(new Persistence.BasicModel.MonsterSpawnArea(), handInQuest.QuestGiver!, player.CurrentMap!);
                await new QuestCompletionAction().CompleteQuestAsync(player, handInQuest.Group, handInQuest.Number).ConfigureAwait(false);
                await player.SaveProgressAsync().ConfigureAwait(false);
            }
            finally
            {
                await player.DisconnectAsync().ConfigureAwait(false);
            }
        }

        // Verify persisted completion across another fresh PersistenceContextProvider reload.
        var afterHandInProvider = new PersistenceContextProvider(new NullLoggerFactory(), null);
        using (var reloadRootContext = afterHandInProvider.CreateNewContext())
        {
            var verifyConfig = (await reloadRootContext.GetAsync<GameConfiguration>().ConfigureAwait(false)).Single();
            using var verifyContext = afterHandInProvider.CreateNewPlayerContext(verifyConfig);
            var verifyAccount = await verifyContext.GetAccountByLoginNameAsync("test0").ConfigureAwait(false);
            var verifyChar = verifyAccount!.Characters.OrderBy(c => c.CharacterSlot).First();
            var verifyState = verifyChar.QuestStates.Single(s => s.Group == quest.Group);

            Assert.Multiple(() =>
            {
                Assert.That(verifyState.ActiveQuest, Is.Null);
                Assert.That(verifyState.LastFinishedQuest?.GetId(), Is.EqualTo(quest.GetId()));
                Assert.That(verifyState.RequirementStates, Is.Empty);
                Assert.That(verifyChar.Experience, Is.EqualTo(expBeforeHandIn + expectedExpReward));
            });
        }

        // Duplicate hand-in attempt on a fresh context/provider must be rejected safely with zero extra rewards.
        var duplicateAttemptProvider = new PersistenceContextProvider(new NullLoggerFactory(), null);
        await using (var dupContext = await CreateGameContextAsync(duplicateAttemptProvider).ConfigureAwait(false))
        {
            var dupPlayer = await LoginFirstCharacterAsync(dupContext, "test0").ConfigureAwait(false);
            try
            {
                var dupQuest = dupContext.Configuration.Monsters
                    .SelectMany(m => m.Quests)
                    .First(q => q.GetId() == quest.GetId());
                dupPlayer.OpenedNpc = new NonPlayerCharacter(new Persistence.BasicModel.MonsterSpawnArea(), dupQuest.QuestGiver!, dupPlayer.CurrentMap!);
                await new QuestCompletionAction().CompleteQuestAsync(dupPlayer, dupQuest.Group, dupQuest.Number).ConfigureAwait(false);
                await dupPlayer.SaveProgressAsync().ConfigureAwait(false);
            }
            finally
            {
                await dupPlayer.DisconnectAsync().ConfigureAwait(false);
            }
        }

        var postDuplicateProvider = new PersistenceContextProvider(new NullLoggerFactory(), null);
        using var postDupRootContext = postDuplicateProvider.CreateNewContext();
        var postDupConfig = (await postDupRootContext.GetAsync<GameConfiguration>().ConfigureAwait(false)).Single();
        using var postDupContext = postDuplicateProvider.CreateNewPlayerContext(postDupConfig);
        var postDupAccount = await postDupContext.GetAccountByLoginNameAsync("test0").ConfigureAwait(false);
        var postDupChar = postDupAccount!.Characters.OrderBy(c => c.CharacterSlot).First();
        var postDupState = postDupChar.QuestStates.Single(s => s.Group == quest.Group);

        Assert.Multiple(() =>
        {
            Assert.That(postDupState.ActiveQuest, Is.Null);
            Assert.That(postDupState.LastFinishedQuest?.GetId(), Is.EqualTo(quest.GetId()));
            Assert.That(postDupState.RequirementStates, Is.Empty);
            Assert.That(postDupChar.Experience, Is.EqualTo(expBeforeHandIn + expectedExpReward));
        });
    }

    /// <summary>
    /// Verifies leveled item-quest hand-in and duplicate hand-in idempotency against real PostgreSQL:
    /// wrong-level items remain untouched, one matching item is consumed and rewarded once, and duplicate
    /// hand-in rejects without extra reward or item consumption.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task QuestItemHandInAndDuplicateRejectionPersistsAcrossRestartAsync()
    {
        var loginName = $"qi{Guid.NewGuid():N}"[..10];
        Guid questId;

        using (var seedRootContext = this._contextProvider.CreateNewContext())
        {
            var config = (await seedRootContext.GetAsync<GameConfiguration>().ConfigureAwait(false)).Single();
            var quest = config.Monsters
                .SelectMany(m => m.Quests)
                .First(q => q.Group == QuestConstants.LegacyQuestGroup
                            && q.Number == 3
                            && q.QualifiedCharacter?.Number == (byte)CharacterClassNumber.BladeKnight);
            questId = quest.GetId();

            using var setupContext = this._contextProvider.CreateNewPlayerContext(config);
            var account = setupContext.CreateNew<Account>();
            account.LoginName = loginName;

            var character = setupContext.CreateNew<Character>();
            character.Name = $"Pg_{Guid.NewGuid():N}"[..10];
            character.CharacterClass = quest.QualifiedCharacter!;
            var startMap = config.Maps.First(m => m.Number == 0);
            character.CurrentMap = startMap;
            var spawnGate = startMap.ExitGates.FirstOrDefault(g => g.IsSpawnGate);
            character.PositionX = spawnGate?.X1 ?? 135;
            character.PositionY = spawnGate?.Y1 ?? 130;
            character.Inventory = setupContext.CreateNew<ItemStorage>();

            foreach (var attrDef in character.CharacterClass.StatAttributes)
            {
                character.Attributes.Add(setupContext.CreateNew<StatAttribute>(attrDef.Attribute!, attrDef.BaseValue));
            }

            var questState = setupContext.CreateNew<CharacterQuestState>();
            questState.Group = quest.Group;
            questState.ActiveQuest = quest;
            character.QuestStates.Add(questState);

            var swordDef = config.Items.First(i => i.Group == 14 && i.Number == 24);
            var wrongLevelSword = setupContext.CreateNew<Item>();
            wrongLevelSword.Definition = swordDef;
            wrongLevelSword.Level = 0;
            wrongLevelSword.Durability = 1;
            wrongLevelSword.ItemSlot = 12;

            var matchingSword1 = setupContext.CreateNew<Item>();
            matchingSword1.Definition = swordDef;
            matchingSword1.Level = 1;
            matchingSword1.Durability = 1;
            matchingSword1.ItemSlot = 14;

            var matchingSword2 = setupContext.CreateNew<Item>();
            matchingSword2.Definition = swordDef;
            matchingSword2.Level = 1;
            matchingSword2.Durability = 1;
            matchingSword2.ItemSlot = 16;

            character.Inventory.Items.Add(wrongLevelSword);
            character.Inventory.Items.Add(matchingSword1);
            character.Inventory.Items.Add(matchingSword2);

            account.Characters.Add(character);
            await setupContext.SaveChangesAsync().ConfigureAwait(false);
        }

        // Hand in once on a fresh PersistenceContextProvider.
        var handInProvider = new PersistenceContextProvider(new NullLoggerFactory(), null);
        await using (var handInContext = await CreateGameContextAsync(handInProvider).ConfigureAwait(false))
        {
            var player = await LoginFirstCharacterAsync(handInContext, loginName).ConfigureAwait(false);
            try
            {
                var quest = handInContext.Configuration.Monsters.SelectMany(m => m.Quests).First(q => q.GetId() == questId);
                player.OpenedNpc = new NonPlayerCharacter(new Persistence.BasicModel.MonsterSpawnArea(), quest.QuestGiver!, player.CurrentMap!);
                await new QuestCompletionAction().CompleteQuestAsync(player, quest.Group, quest.Number).ConfigureAwait(false);
                await player.SaveProgressAsync().ConfigureAwait(false);
            }
            finally
            {
                await player.DisconnectAsync().ConfigureAwait(false);
            }
        }

        // Duplicate hand-in attempt on another fresh PersistenceContextProvider.
        var duplicateProvider = new PersistenceContextProvider(new NullLoggerFactory(), null);
        await using (var dupContext = await CreateGameContextAsync(duplicateProvider).ConfigureAwait(false))
        {
            var dupPlayer = await LoginFirstCharacterAsync(dupContext, loginName).ConfigureAwait(false);
            try
            {
                var quest = dupContext.Configuration.Monsters.SelectMany(m => m.Quests).First(q => q.GetId() == questId);
                dupPlayer.OpenedNpc = new NonPlayerCharacter(new Persistence.BasicModel.MonsterSpawnArea(), quest.QuestGiver!, dupPlayer.CurrentMap!);
                await new QuestCompletionAction().CompleteQuestAsync(dupPlayer, quest.Group, quest.Number).ConfigureAwait(false);
                await dupPlayer.SaveProgressAsync().ConfigureAwait(false);
            }
            finally
            {
                await dupPlayer.DisconnectAsync().ConfigureAwait(false);
            }
        }

        var verifyProvider = new PersistenceContextProvider(new NullLoggerFactory(), null);
        using var checkRootContext = verifyProvider.CreateNewContext();
        var verifyConfig = (await checkRootContext.GetAsync<GameConfiguration>().ConfigureAwait(false)).Single();
        using var verifyContext = verifyProvider.CreateNewPlayerContext(verifyConfig);
        var verifyAccount = await verifyContext.GetAccountByLoginNameAsync(loginName).ConfigureAwait(false);
        var verifyChar = verifyAccount!.Characters.Single();
        var verifyState = verifyChar.QuestStates.Single(s => s.Group == QuestConstants.LegacyQuestGroup);

        Assert.Multiple(() =>
        {
            var brokenSwords = verifyChar.Inventory!.Items.Where(i => i.Definition?.Group == 14 && i.Definition.Number == 24).ToList();
            Assert.That(verifyState.ActiveQuest, Is.Null);
            Assert.That(verifyState.LastFinishedQuest?.GetId(), Is.EqualTo(questId));
            Assert.That(brokenSwords, Has.Count.EqualTo(2));
            Assert.That(brokenSwords.Count(i => i.Level == 0), Is.EqualTo(1));
            Assert.That(brokenSwords.Count(i => i.Level == 1), Is.EqualTo(1));
            var comboAttr = verifyChar.Attributes.Single(a => Equals(a.Definition, Stats.IsSkillComboAvailable));
            Assert.That(comboAttr.Value, Is.EqualTo(1));
        });
    }

    /// <summary>
    /// The finished quests of a character are still known after a restart.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task FinishedQuestsAreKnownAfterARestartAsync()
    {
        const short group = 1;
        using (var context = this._contextProvider.CreateNewContext())
        {
            var config = (await context.GetAsync<GameConfiguration>().ConfigureAwait(false)).Single();
            using var playerContext = this._contextProvider.CreateNewPlayerContext(config);
            var account = await playerContext.GetAccountByLoginNameAsync("test1").ConfigureAwait(false);
            var state = playerContext.CreateNew<CharacterQuestState>();
            state.Group = group;
            account!.Characters.OrderBy(c => c.CharacterSlot).First().QuestStates.Add(state);
            state.SetFinished(FindQuest(config, 77));
            state.SetFinished(FindQuest(config, 80));
            await playerContext.SaveChangesAsync().ConfigureAwait(false);
        }

        var restartedProvider = new PersistenceContextProvider(new NullLoggerFactory(), null);
        using var restartedContext = restartedProvider.CreateNewContext();
        var restartedConfig = (await restartedContext.GetAsync<GameConfiguration>().ConfigureAwait(false)).Single();
        using var restartedPlayerContext = restartedProvider.CreateNewPlayerContext(restartedConfig);
        var restartedAccount = await restartedPlayerContext.GetAccountByLoginNameAsync("test1").ConfigureAwait(false);
        var restartedState = restartedAccount!.Characters.OrderBy(c => c.CharacterSlot).First().QuestStates.Single(s => s.Group == group);
        Assert.Multiple(() =>
        {
            Assert.That(restartedState.LastFinishedQuest?.Number, Is.EqualTo(80));
            Assert.That(restartedState.HasFinishedForGood(FindQuest(restartedConfig, 77)), Is.True);
            Assert.That(restartedState.HasFinishedForGood(FindQuest(restartedConfig, 74)), Is.False);
        });

        static QuestDefinition FindQuest(GameConfiguration config, short number)
            => config.Monsters.SelectMany(m => m.Quests).First(q => q.Group == group && q.Number == number);
    }

    private static async ValueTask<GameContext> CreateGameContextAsync(PersistenceContextProvider provider)
    {
        using var configContext = provider.CreateNewContext();
        var config = (await configContext.GetAsync<GameConfiguration>().ConfigureAwait(false)).Single();
        config.RecoveryInterval = int.MaxValue;
        var plugInManager = new PlugInManager(null, NullLoggerFactory.Instance, null, null);
        plugInManager.DiscoverAndRegisterPlugInsOf<IViewPlugIn>();
        var mapInitializer = new MapInitializer(config, NullLogger<MapInitializer>.Instance, NullDropGenerator.Instance, null);
        var gameContext = new GameContext(
            config,
            provider,
            mapInitializer,
            NullLoggerFactory.Instance,
            plugInManager,
            NullDropGenerator.Instance,
            new ConfigurationChangeMediator());
        mapInitializer.PlugInManager = gameContext.PlugInManager;
        mapInitializer.PathFinderPool = gameContext.PathFinderPool;
        return gameContext;
    }

    private static async ValueTask<Player> LoginFirstCharacterAsync(GameContext gameContext, string loginName)
    {
        var player = new PgTestPlayer(gameContext);
        var account = await player.PersistenceContext.GetAccountByLoginNameAsync(loginName).ConfigureAwait(false);
        Assert.That(account, Is.Not.Null);
        player.Account = account;
        var character = account!.Characters.OrderBy(c => c.CharacterSlot).First();
        await player.PlayerState.TryAdvanceToAsync(PlayerState.LoginScreen).ConfigureAwait(false);
        await player.PlayerState.TryAdvanceToAsync(PlayerState.Authenticated).ConfigureAwait(false);
        await player.PlayerState.TryAdvanceToAsync(PlayerState.CharacterSelection).ConfigureAwait(false);
        await player.SetSelectedCharacterAsync(character).ConfigureAwait(false);
        return player;
    }

    private sealed class PgTestPlayer(IGameContext gameContext) : Player(gameContext)
    {
        protected override ICustomPlugInContainer<IViewPlugIn> CreateViewPlugInContainer() => new MockViewPlugInContainer();
    }

    private static int FindFreeLoopbackPort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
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

    private async Task<string> StartEphemeralPostgresAsync(string binDir)
    {
        var initDb = Path.Combine(binDir, OperatingSystem.IsWindows() ? "initdb.exe" : "initdb");
        var pgCtl = Path.Combine(binDir, OperatingSystem.IsWindows() ? "pg_ctl.exe" : "pg_ctl");
        if (!File.Exists(initDb) || !File.Exists(pgCtl))
        {
            Assert.Ignore($"{PostgresBinEnv} does not contain initdb/pg_ctl: {binDir}");
        }

        var port = FindFreeLoopbackPort();
        var dataDir = Path.Combine(Path.GetTempPath(), $"hnmo-pg-quest-{Guid.NewGuid():N}");
        var logFile = Path.Combine(dataDir, "postgres.log");
        Directory.CreateDirectory(dataDir);
        this._ephemeralDataDir = dataDir;
        this._pgCtlPath = pgCtl;

        await RunProcessAsync(initDb, $"-D \"{dataDir}\" -U postgres -A trust -E UTF8 --no-locale", redirectOutput: true, timeoutSeconds: 180).ConfigureAwait(false);
        try
        {
            await RunProcessAsync(pgCtl, $"-D \"{dataDir}\" -l \"{logFile}\" -w -t 120 -o \"-p {port} -h 127.0.0.1\" start", redirectOutput: false, timeoutSeconds: 180).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            try
            {
                await RunProcessAsync(pgCtl, $"-D \"{dataDir}\" -m immediate -w stop", redirectOutput: false, timeoutSeconds: 30).ConfigureAwait(false);
            }
            catch
            {
                // Best-effort cleanup if postmaster started before timeout.
            }

            if (File.Exists(logFile))
            {
                await using var stream = new FileStream(logFile, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                using var reader = new StreamReader(stream);
                var pgLog = await reader.ReadToEndAsync().ConfigureAwait(false);
                throw new InvalidOperationException($"{ex.Message}\nPostgreSQL log:\n{pgLog}", ex);
            }

            throw;
        }

        return $"Host=127.0.0.1;Port={port};Username=postgres;Password=postgres;Database=postgres";
    }

    private sealed class OneDatabaseSettingProvider(string connectionString) : IDatabaseConnectionSettingProvider
    {
        public Task Initialization { get; } = Task.CompletedTask;

        public ConnectionSetting GetConnectionSetting<TContextType>()
            where TContextType : Microsoft.EntityFrameworkCore.DbContext
            => new() { ContextTypeName = typeof(TContextType).FullName, ConnectionString = connectionString, DatabaseEngine = DatabaseEngine.Npgsql };

        public ConnectionSetting GetConnectionSetting(Type contextType)
            => new() { ContextTypeName = contextType.FullName, ConnectionString = connectionString, DatabaseEngine = DatabaseEngine.Npgsql };

        public Task InitializeAsync(System.Threading.CancellationToken cancellationToken) => Task.CompletedTask;

        public bool IsConfigurationChanged(Type contextType, ConnectionSetting currentSetting) => false;
    }
}
