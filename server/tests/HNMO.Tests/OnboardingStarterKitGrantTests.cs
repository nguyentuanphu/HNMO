// <copyright file="OnboardingStarterKitGrantTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.IO;
using System.Threading;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.Missions;
using HNMO.GameLogic.PlugIns.Onboarding;
using HNMO.Persistence;
using HNMO.Persistence.EntityFramework;
using Npgsql;

/// <summary>
/// The starter kit is handed out exactly once per character (and, when it's per account, once per account), also by two
/// game server processes on one database: two <see cref="OnboardingStore"/>s on one row backend, each read before the
/// other handed anything out, as two processes are. Concurrent logins, a reconnect to the other process and a restart
/// give no second kit. The PostgreSQL cases need <c>HNMO_TEST_POSTGRES</c>, the connection string of a disposable
/// PostgreSQL server with a user which may create databases: they create a database with a unique name and drop it
/// afterwards, and never touch another database of that server.
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class OnboardingStarterKitGrantTests
{
    private const int Characters = 24;
    private static readonly DateTime Activated = new(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime Now = Activated.AddDays(1);

    private readonly List<string> _files = new();
    private readonly string _databaseName = "hnmo_onboarding_kit_" + Guid.NewGuid().ToString("N");
    private string _run = string.Empty;
    private string? _maintenanceConnection;
    private PostgresHnmoPlayerStateRowBackend? _postgres;

    /// <summary>Creates the PostgreSQL database, when <c>HNMO_TEST_POSTGRES</c> is set.</summary>
    [OneTimeSetUp]
    public void CreateDatabase()
    {
        var connectionString = Environment.GetEnvironmentVariable("HNMO_TEST_POSTGRES");
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            return;
        }

        this._maintenanceConnection = new NpgsqlConnectionStringBuilder(connectionString) { Database = "postgres" }.ConnectionString;
        using (var connection = new NpgsqlConnection(this._maintenanceConnection))
        {
            connection.Open();
            using var create = connection.CreateCommand();
            create.CommandText = $"CREATE DATABASE \"{this._databaseName}\"";
            create.ExecuteNonQuery();
        }

        this._postgres = new PostgresHnmoPlayerStateRowBackend(new NpgsqlConnectionStringBuilder(connectionString) { Database = this._databaseName }.ConnectionString);
    }

    /// <summary>Drops the PostgreSQL database again.</summary>
    [OneTimeTearDown]
    public void DropDatabase()
    {
        if (this._maintenanceConnection is null)
        {
            return;
        }

        NpgsqlConnection.ClearAllPools();
        using var connection = new NpgsqlConnection(this._maintenanceConnection);
        connection.Open();
        using var drop = connection.CreateCommand();
        drop.CommandText = $"DROP DATABASE IF EXISTS \"{this._databaseName}\" WITH (FORCE)";
        drop.ExecuteNonQuery();
    }

    /// <summary>Gives the test its own ids.</summary>
    [SetUp]
    public void NewRun() => this._run = Guid.NewGuid().ToString("N")[..8] + "-";

    /// <summary>Deletes the state files.</summary>
    [TearDown]
    public void DeleteFiles()
    {
        foreach (var file in this._files)
        {
            File.Delete(file);
        }

        this._files.Clear();
    }

    /// <summary>
    /// Two processes see the same new characters log in at the same moment: each character gets exactly one kit.
    /// </summary>
    /// <param name="postgres">Whether the rows are kept in PostgreSQL (else in memory).</param>
    [TestCase(false)]
    [TestCase(true)]
    public void ConcurrentLoginsOnTwoProcessesGiveEachCharacterOneKit(bool postgres)
    {
        var file = this.NewFile(postgres);
        var configuration = new OnboardingConfiguration();
        var processA = new OnboardingEngine(configuration, new OnboardingStore(file, Activated));
        var processB = new OnboardingEngine(configuration, new OnboardingStore(file, Activated));

        var given = new int[Characters];
        using var start = new Barrier(2 * Characters);
        var logins = Enumerable.Range(0, Characters)
            .SelectMany(i => new[] { processA, processB }.Select(engine => Task.Run(() =>
            {
                start.SignalAndWait();
                if (Login(engine, $"c{i}", $"acc{i}") is not null)
                {
                    Interlocked.Increment(ref given[i]);
                }
            })))
            .ToArray();
        Task.WaitAll(logins);

        Assert.That(given, Is.All.EqualTo(1), "one kit per character, whichever process won");
    }

    /// <summary>
    /// The same process sees the same character log in twice at the same moment (two connections): one kit.
    /// </summary>
    /// <param name="postgres">Whether the rows are kept in PostgreSQL (else in memory).</param>
    [TestCase(false)]
    [TestCase(true)]
    public void ConcurrentLoginsOnOneProcessGiveOneKit(bool postgres)
    {
        var engine = new OnboardingEngine(new OnboardingConfiguration(), new OnboardingStore(this.NewFile(postgres), Activated));
        var given = 0;
        using var start = new Barrier(8);
        Task.WaitAll(Enumerable.Range(0, 8).Select(_ => Task.Run(() =>
        {
            start.SignalAndWait();
            if (Login(engine, "c1", "acc1") is not null)
            {
                Interlocked.Increment(ref given);
            }
        })).ToArray());

        Assert.That(given, Is.EqualTo(1));
    }

    /// <summary>
    /// A character gets its kit on one process, then reconnects to the other process (which read its data before), logs
    /// in again on the first one, and logs in after a restart: no second kit.
    /// </summary>
    /// <param name="postgres">Whether the rows are kept in PostgreSQL (else in memory).</param>
    [TestCase(false)]
    [TestCase(true)]
    public void AReconnectOrARestartGivesNoSecondKit(bool postgres)
    {
        var file = this.NewFile(postgres);
        var configuration = new OnboardingConfiguration();
        var processA = new OnboardingEngine(configuration, new OnboardingStore(file, Activated));
        var processB = new OnboardingEngine(configuration, new OnboardingStore(file, Activated));

        Assert.That(Login(processA, "c1", "acc1"), Is.Not.Null, "the first login gets the kit");
        Save(processA);

        Assert.That(Login(processB, "c1", "acc1"), Is.Null, "reconnect to the other process");
        Assert.That(Login(processA, "c1", "acc1"), Is.Null, "reconnect to the same process");
        Save(processB);

        var restarted = new OnboardingEngine(configuration, new OnboardingStore(file, Activated));
        Assert.That(Login(restarted, "c1", "acc1"), Is.Null, "after a restart");
        Assert.That(processA.Owed(this._run + "c1").Count(r => r.Kind == "kit") + processB.Owed(this._run + "c1").Count(r => r.Kind == "kit"), Is.EqualTo(1));
    }

    /// <summary>
    /// A kit per account: two new characters of one account log in on two processes at the same moment; one of them gets
    /// the kit.
    /// </summary>
    /// <param name="postgres">Whether the rows are kept in PostgreSQL (else in memory).</param>
    [TestCase(false)]
    [TestCase(true)]
    public void AKitPerAccountGoesToOneCharacterAcrossProcesses(bool postgres)
    {
        var file = this.NewFile(postgres);
        var configuration = new OnboardingConfiguration { StarterKit = { PerAccount = true } };
        var processA = new OnboardingEngine(configuration, new OnboardingStore(file, Activated));
        var processB = new OnboardingEngine(configuration, new OnboardingStore(file, Activated));

        var given = new int[Characters];
        using var start = new Barrier(2 * Characters);
        Task.WaitAll(Enumerable.Range(0, Characters)
            .SelectMany(i => new[] { (processA, "a"), (processB, "b") }.Select(p => Task.Run(() =>
            {
                start.SignalAndWait();
                if (Login(p.Item1, $"c{i}{p.Item2}", $"acc{i}") is not null)
                {
                    Interlocked.Increment(ref given[i]);
                }
            })))
            .ToArray());

        Assert.That(given, Is.All.EqualTo(1), "one kit per account");
    }

    /// <summary>
    /// Zen and coins once per account (the default): two new characters of one account log in on two processes at the
    /// same moment; both get the items, one of them the money.
    /// </summary>
    /// <param name="postgres">Whether the rows are kept in PostgreSQL (else in memory).</param>
    [TestCase(false)]
    [TestCase(true)]
    public void TheMoneyOfTheKitIsPaidOncePerAccountAcrossProcesses(bool postgres)
    {
        var file = this.NewFile(postgres);
        var configuration = new OnboardingConfiguration();
        Assume.That(configuration.StarterKit.MoneyPerAccount && !configuration.StarterKit.PerAccount && configuration.StarterKit.Zen > 0, "the defaults");
        var processA = new OnboardingEngine(configuration, new OnboardingStore(file, Activated));
        var processB = new OnboardingEngine(configuration, new OnboardingStore(file, Activated));

        var kits = new OnboardingOwedReward?[Characters, 2];
        using var start = new Barrier(2 * Characters);
        Task.WaitAll(Enumerable.Range(0, Characters)
            .SelectMany(i => new[] { (processA, 0), (processB, 1) }.Select(p => Task.Run(() =>
            {
                start.SignalAndWait();
                kits[i, p.Item2] = Login(p.Item1, $"c{i}-{p.Item2}", $"acc{i}");
            })))
            .ToArray());

        for (var i = 0; i < Characters; i++)
        {
            Assert.That(kits[i, 0], Is.Not.Null, "items for every character");
            Assert.That(kits[i, 1], Is.Not.Null, "items for every character");
            Assert.That((kits[i, 0]!.Zen > 0 ? 1 : 0) + (kits[i, 1]!.Zen > 0 ? 1 : 0), Is.EqualTo(1), $"the zen of account {i} once");
        }
    }

    /// <summary>
    /// A gift of the guide is given once per account also when the second process doesn't know the first character.
    /// </summary>
    /// <param name="postgres">Whether the rows are kept in PostgreSQL (else in memory).</param>
    [TestCase(false)]
    [TestCase(true)]
    public void AGiftOfTheGuideIsGivenOncePerAccountAcrossProcesses(bool postgres)
    {
        var file = this.NewFile(postgres);
        var configuration = new OnboardingConfiguration
        {
            Steps = [new OnboardingStep { Id = "kill", Kind = OnboardingStepKind.KillMonsters, Target = 1, Reward = new MissionReward { Coins = 5 } }],
        };
        var login = this._run + "guide";
        var gifts = Enumerable.Range(0, 2).Select(i => new OnboardingEngine(configuration, new OnboardingStore(file, Activated))).ToList()
            .Select((engine, i) =>
            {
                var character = $"{this._run}guide-{i}";
                engine.See(character, login, character, Activated.AddDays(1), 1, Activated.AddDays(1));
                engine.Report(character, OnboardingStepKind.KillMonsters, 1, null, Activated.AddDays(1));
                return engine.TakeOwed(character).Count;
            }).ToList();

        Assert.That(gifts, Is.EqualTo(new[] { 2, 0 }), "the step and the final gift, once");
    }

    /// <summary>
    /// If the process crashes after <see cref="OnboardingEngine.TakeStarterKit"/> claims the kit and before
    /// <see cref="OnboardingStore.SaveIfChanged"/> runs, a restarted process still sees the owed reward and does not
    /// duplicate it on the next login.
    /// </summary>
    /// <param name="postgres">Whether the rows are kept in PostgreSQL (else in memory).</param>
    [TestCase(false)]
    [TestCase(true)]
    public void CrashBetweenClaimAndSaveDoesNotLoseStarterKitReward(bool postgres)
    {
        var file = this.NewFile(postgres);
        var configuration = new OnboardingConfiguration();
        var processA = new OnboardingEngine(configuration, new OnboardingStore(file, Activated));
        var claimed = this.Login(processA, "crash-char", "crash-acc");
        Assert.That(claimed, Is.Not.Null);

        // Simulate crash before Save(processA): open a fresh store on the same backend.
        var processB = new OnboardingEngine(configuration, new OnboardingStore(file, Activated));
        var characterId = this._run + "crash-char";
        Assert.That(processB.Owed(characterId).Count(o => o.Kind == "kit"), Is.EqualTo(1), "owed reward survived crash before Save()");

        var secondLogin = this.Login(processB, "crash-char", "crash-acc");
        Assert.That(secondLogin, Is.Null, "second login must not re-claim the kit");
        Assert.That(processB.Owed(characterId).Count(o => o.Kind == "kit"), Is.EqualTo(1), "owed reward must not be duplicated");
    }

    /// <summary>
    /// When an <c>onboarding.owed</c> row already exists in the database before <see cref="OnboardingEngine.TakeStarterKit"/>
    /// runs, a crash before <see cref="OnboardingStore.SaveIfChanged"/> still preserves both the pre-existing reward and
    /// the newly claimed starter kit reward.
    /// </summary>
    /// <param name="postgres">Whether the rows are kept in PostgreSQL (else in memory).</param>
    [TestCase(false)]
    [TestCase(true)]
    public void CrashBetweenClaimAndSaveWithPreExistingOwedRowDoesNotLoseStarterKitReward(bool postgres)
    {
        var file = this.NewFile(postgres);
        var configuration = new OnboardingConfiguration();
        var processA = new OnboardingEngine(configuration, new OnboardingStore(file, Activated));
        var characterId = this._run + "preowed-char";
        var login = this._run + "preowed-acc";
        processA.See(characterId, login, characterId, Now, 1, Now);
        processA.Check(characterId, new OnboardingFacts(10, 0, 0, 0, false, 0, 0, false, 0), Now);
        Save(processA);
        var preExistingCount = processA.Owed(characterId).Count;
        Assert.That(preExistingCount, Is.GreaterThan(0), "pre-existing owed row saved to backend");

        var claimed = processA.TakeStarterKit(characterId, login, 0, Now);
        Assert.That(claimed, Is.Not.Null);

        // Simulate crash before Save(processA): open a fresh store on the same backend.
        var processB = new OnboardingEngine(configuration, new OnboardingStore(file, Activated));
        Assert.That(processB.Owed(characterId).Count(o => o.Kind == "kit"), Is.EqualTo(1), "starter kit owed reward survived crash despite pre-existing owed row");
        Assert.That(processB.Owed(characterId).Count, Is.EqualTo(preExistingCount + 1), "pre-existing owed rewards preserved");
    }

    private OnboardingOwedReward? Login(OnboardingEngine engine, string characterId, string login)
    {
        // The rows of all tests share the database: the ids of a test are its own.
        characterId = this._run + characterId;
        login = this._run + login;
        engine.See(characterId, login, characterId, Now, 1, Now);
        return engine.TakeStarterKit(characterId, login, 0, Now);
    }

    private static void Save(OnboardingEngine engine)
    {
        lock (engine.Store.Lock)
        {
            engine.Store.SaveIfChanged();
        }
    }

    private string NewFile(bool postgres)
    {
        IHnmoPlayerStateRowBackend backend;
        if (postgres)
        {
            if (this._postgres is null)
            {
                Assert.Ignore("Set HNMO_TEST_POSTGRES to run the PostgreSQL cases of the starter kit grant.");
            }

            backend = this._postgres!;
        }
        else
        {
            backend = new InMemoryHnmoPlayerStateRowBackend();
        }

        var file = Path.Combine(Path.GetTempPath(), $"hnmo-onboarding-kit-{Guid.NewGuid():N}.json");
        this._files.Add(file);
        HnmoPlayerStateRowStoreRegistry.RegisterBackend(HnmoStateStore.ResolveStateFilePath(file)!, backend);
        return file;
    }
}
