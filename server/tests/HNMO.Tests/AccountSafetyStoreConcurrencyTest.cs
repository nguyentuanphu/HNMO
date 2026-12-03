// <copyright file="AccountSafetyStoreConcurrencyTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.IO;
using System.Text.Json;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.AccountSafety;
using HNMO.Persistence;
using HNMO.Persistence.EntityFramework;

/// <summary>
/// The account safety store on its row backend: a failed write is kept for the retry
/// (<see cref="HnmoFeatureRowSync{T}"/>), and what two independent stores (two processes) on one backend do to each
/// other's changes. The PostgreSQL cases run only with <c>HNMO_TEST_ACCOUNT_SAFETY_PG</c> set to the connection string of
/// a disposable database.
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class AccountSafetyStoreConcurrencyTest
{
    private const string Feature = "test.rowSync";
    private const string Login = "shared1";
    private const string AddressA = "198.51.100.7";
    private static readonly DateTime Now = new(2026, 12, 4, 1, 0, 0, DateTimeKind.Utc);
    private static readonly JsonSerializerOptions Options = new();

    private readonly List<string> _files = new();

    /// <summary>Deletes the state files.</summary>
    [TearDown]
    public void TearDown()
    {
        foreach (var file in this._files)
        {
            File.Delete(file);
        }

        this._files.Clear();
    }

    /// <summary>
    /// A row whose write failed (tracked as dirty) is written by the next save, without another change.
    /// </summary>
    [Test]
    public void ADirtyRowWhoseWriteFailedIsWrittenByTheNextSave()
    {
        var backend = new AccountSafetyTestBackend();
        var sync = new HnmoFeatureRowSync<string>();
        var data = new Dictionary<string, string> { ["a"] = "one" };
        sync.MarkDirty("a");
        backend.FailNext(1);

        Assert.Throws<InvalidOperationException>(() => sync.SaveChanges(backend, Feature, data, Options, useDirtySetOnly: true));
        Assert.That(backend.LoadAll(Feature), Is.Empty);

        Assert.That(sync.SaveChanges(backend, Feature, data, Options, useDirtySetOnly: true), Is.EqualTo(1));
        Assert.That(backend.LoadAll(Feature).Select(r => r.ScopeId), Is.EqualTo(new[] { "a" }));
        Assert.That(sync.SaveChanges(backend, Feature, data, Options, useDirtySetOnly: true), Is.EqualTo(0), "nothing left");
    }

    /// <summary>
    /// The same with a full scan, and a delete whose write failed.
    /// </summary>
    [Test]
    public void AFullScanWhoseWriteFailedIsWrittenByTheNextSave()
    {
        var backend = new AccountSafetyTestBackend();
        var sync = new HnmoFeatureRowSync<string>();
        var data = new Dictionary<string, string> { ["a"] = "one", ["b"] = "two" };
        sync.MarkFullScanPending();
        sync.SaveChanges(backend, Feature, data, Options);

        data["a"] = "changed";
        data.Remove("b");
        sync.MarkFullScanPending();
        backend.FailNext(1);
        Assert.Throws<InvalidOperationException>(() => sync.SaveChanges(backend, Feature, data, Options));

        Assert.That(sync.SaveChanges(backend, Feature, data, Options), Is.EqualTo(2));
        var rows = backend.LoadAll(Feature).ToDictionary(r => r.ScopeId, r => JsonSerializer.Deserialize<string>(r.PayloadJson));
        Assert.That(rows, Is.EqualTo(new Dictionary<string, string?> { ["a"] = "changed" }));
    }

    /// <summary>
    /// Account safety: a login whose save failed is saved by the next save, exactly once, without another login; a
    /// restarted store reads it.
    /// </summary>
    [Test]
    public void AFailedLoginSaveIsRetriedOnce()
    {
        var (file, backend) = this.NewFile();
        var engine = new AccountSafetyEngine(new AccountSafetyConfiguration(), new AccountSafetyStore(file));
        engine.RecordLogin(Login, AddressA, "game", true, Now);
        backend.FailNext(1);
        Assert.Throws<InvalidOperationException>(() => Save(engine));

        Save(engine);
        Save(engine);

        Assert.That(backend.Upserts, Is.EqualTo(1));
        var restarted = new AccountSafetyEngine(new AccountSafetyConfiguration(), new AccountSafetyStore(file));
        Assert.That(restarted.Logins(Login, 10).Select(l => l.Address), Is.EqualTo(new[] { AddressA }));
    }

    /// <summary>
    /// Documents the lost update (FAILS today; see the report): two stores (two processes) open the same backend before
    /// either writes; one records a login, the other locks an item of the same account. The account's row is written as
    /// a whole, so the later write drops the other process's change. Both orders, in memory.
    /// </summary>
    /// <param name="historyFirst">Whether the history write comes first.</param>
    [Explicit("Documents a lost update between two processes on one backend; fails until the store merges or versions its rows.")]
    [TestCase(true)]
    [TestCase(false)]
    public void TwoStoresOnOneBackendKeepEachOthersChanges(bool historyFirst)
    {
        var (file, _) = this.NewFile();
        KeepsEachOthersChanges(file, historyFirst);
    }

    /// <summary>
    /// The retry against a real PostgreSQL database (the failure is injected before the database is called).
    /// </summary>
    [Test]
    public void AFailedLoginSaveIsRetriedOnceOnPostgres()
    {
        var file = this.NewPostgresFile(out var backend);
        var engine = new AccountSafetyEngine(new AccountSafetyConfiguration(), new AccountSafetyStore(file));
        var login = "pg" + Guid.NewGuid().ToString("N")[..8];
        engine.RecordLogin(login, AddressA, "game", true, Now);
        backend.FailNext(1);
        Assert.Throws<InvalidOperationException>(() => Save(engine));
        Save(engine);

        var restarted = new AccountSafetyEngine(new AccountSafetyConfiguration(), new AccountSafetyStore(file));
        Assert.That(restarted.Logins(login, 10).Select(l => l.Address), Is.EqualTo(new[] { AddressA }));
    }

    /// <summary>
    /// The lost update against a real PostgreSQL database (FAILS today; see the report).
    /// </summary>
    /// <param name="historyFirst">Whether the history write comes first.</param>
    [Explicit("Documents a lost update between two processes on one PostgreSQL database; fails until the store merges or versions its rows.")]
    [TestCase(true)]
    [TestCase(false)]
    public void TwoStoresOnOnePostgresDatabaseKeepEachOthersChanges(bool historyFirst)
    {
        var file = this.NewPostgresFile(out _);
        KeepsEachOthersChanges(file, historyFirst);
    }

    private static void KeepsEachOthersChanges(string file, bool historyFirst)
    {
        var configuration = new AccountSafetyConfiguration { UnlockWaitHours = 0 };
        var login = "s" + Guid.NewGuid().ToString("N")[..9];
        var seed = new AccountSafetyEngine(configuration, new AccountSafetyStore(file));
        seed.RecordLogin(login, "192.0.2.1", "game", true, Now.AddHours(-1));
        Save(seed);

        // Both processes start (and read the row) before either writes.
        var realm1 = new AccountSafetyEngine(configuration, new AccountSafetyStore(file));
        var realm2 = new AccountSafetyEngine(configuration, new AccountSafetyStore(file));
        var item = Guid.NewGuid();

        void History()
        {
            realm1.RecordLogin(login, AddressA, "game", true, Now);
            Save(realm1);
        }

        void ItemLock()
        {
            Assert.That(realm2.Lock(login, item, "Kris +7", "Dk", Now), Is.EqualTo(ItemLockResult.Locked));
            Save(realm2);
        }

        if (historyFirst)
        {
            History();
            ItemLock();
        }
        else
        {
            ItemLock();
            History();
        }

        var restarted = new AccountSafetyEngine(configuration, new AccountSafetyStore(file));
        Assert.Multiple(() =>
        {
            Assert.That(restarted.Logins(login, 10).Select(l => l.Address), Is.EqualTo(new[] { AddressA, "192.0.2.1" }), "the history of realm 1");
            Assert.That(restarted.IsLocked(login, item, Now), Is.True, "the item lock of realm 2");
        });
    }

    private static void Save(AccountSafetyEngine engine)
    {
        lock (engine.Store.Lock)
        {
            engine.Store.SaveIfChanged();
        }
    }

    private (string File, AccountSafetyTestBackend Backend) NewFile(IHnmoPlayerStateRowBackend? inner = null)
    {
        var file = Path.Combine(Path.GetTempPath(), $"hnmo-safety-rows-{Guid.NewGuid():N}.json");
        this._files.Add(file);
        var backend = new AccountSafetyTestBackend(inner);
        HnmoPlayerStateRowStoreRegistry.RegisterBackend(HnmoStateStore.ResolveStateFilePath(file)!, backend);
        return (file, backend);
    }

    private string NewPostgresFile(out AccountSafetyTestBackend backend)
    {
        var connectionString = Environment.GetEnvironmentVariable("HNMO_TEST_ACCOUNT_SAFETY_PG");
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            Assert.Ignore("Set HNMO_TEST_ACCOUNT_SAFETY_PG to the connection string of a disposable PostgreSQL database.");
        }

        (var file, backend) = this.NewFile(new PostgresHnmoPlayerStateRowBackend(connectionString!));
        return file;
    }
}
