// <copyright file="AccountSafetyStoreConcurrencyTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.IO;
using System.Text.Json;
using System.Threading;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.AccountSafety;
using HNMO.Persistence;
using HNMO.Persistence.EntityFramework;

/// <summary>
/// The account safety store on its row backend: a failed write is kept for the retry
/// (<see cref="HnmoFeatureRowSync{T}"/>), and what two independent stores (two processes) on one backend do to each
/// other's changes (none is lost: append-only logins, versioned account rows). The PostgreSQL cases run only with <c>HNMO_TEST_POSTGRES</c> (or
/// <c>HNMO_TEST_ACCOUNT_SAFETY_PG</c>) set to the connection string of a disposable database.
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class AccountSafetyStoreConcurrencyTest
{
    private const string Feature = "test.rowSync";
    private const string Login = "shared1";
    private const string AddressA = "198.51.100.7";
    private const string AddressB = "203.0.113.9";
    private const string SeedAddress = "192.0.2.1";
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
    /// Two stores (two processes) open the same backend before either writes; one records a login, the other locks an
    /// item of the same account. Both changes are kept, in both orders, and a restarted store reads them.
    /// </summary>
    /// <param name="postgres">Whether on PostgreSQL (else in memory).</param>
    /// <param name="historyFirst">Whether the history write comes first.</param>
    [Test]
    public void TwoStoresOnOneBackendKeepEachOthersChanges([Values] bool postgres, [Values] bool historyFirst)
    {
        var file = this.NewBackend(postgres, out _);
        var login = NewLogin();
        Seed(file, login);

        // Both processes start (and read the row) before either writes.
        var realm1 = NewEngine(file);
        var realm2 = NewEngine(file);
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

        var restarted = NewEngine(file);
        Assert.Multiple(() =>
        {
            Assert.That(restarted.Logins(login, 10).Select(l => l.Address), Is.EqualTo(new[] { AddressA, SeedAddress }), "the history of realm 1");
            Assert.That(restarted.IsLocked(login, item, Now), Is.True, "the item lock of realm 2");
        });
    }

    /// <summary>
    /// Both processes change the account and both read it before the other commits: process 1 has read the latest row
    /// when process 2 commits a login and an item lock (right before process 1's commit). Process 1's versioned write is
    /// refused, it reads again, re-applies its own change and commits; nothing of process 2 is lost.
    /// </summary>
    /// <param name="postgres">Whether on PostgreSQL (else in memory).</param>
    [Test]
    public void AWriteBuiltOnAnOldVersionIsAppliedAgainOnTheLatest([Values] bool postgres)
    {
        var file = this.NewBackend(postgres, out var backend);
        var login = NewLogin();
        Seed(file, login);
        var realm1 = NewEngine(file);
        var realm2 = NewEngine(file);
        var item1 = Guid.NewGuid();
        var item2 = Guid.NewGuid();

        Assert.That(realm1.Lock(login, item1, "Kris +7", "Dk", Now), Is.EqualTo(ItemLockResult.Locked));
        realm1.RecordLogin(login, AddressA, "game", true, Now);
        Assert.That(realm2.Lock(login, item2, "Blade +9", "Bk", Now.AddSeconds(1)), Is.EqualTo(ItemLockResult.Locked));
        realm2.RecordLogin(login, AddressB, "website", true, Now.AddSeconds(1));
        backend.BeforeNextCommit = () => Save(realm2);
        Save(realm1);

        Assert.That(backend.Conflicts, Is.EqualTo(1), "realm 1's first write was refused");
        var restarted = NewEngine(file);
        Assert.Multiple(() =>
        {
            Assert.That(restarted.Logins(login, 10).Select(l => l.Address), Is.EqualTo(new[] { AddressB, AddressA, SeedAddress }));
            Assert.That(restarted.Locks(login, Now).Select(l => l.ItemId), Is.EquivalentTo(new[] { item1, item2 }));
            Assert.That(restarted.Baseline(login)?.Address, Is.EqualTo(AddressB), "realm 2's website login moved the baseline");
            Assert.That(realm1.Locks(login, Now).Select(l => l.ItemId), Is.EquivalentTo(new[] { item1, item2 }), "realm 1 sees the merged account after its save");
        });
    }

    /// <summary>
    /// A process with an old copy never brings back what another process removed: realm 2 removes a lock, realm 1
    /// (which still has the lock in its copy) then records a trade and a wrong second password.
    /// </summary>
    /// <param name="postgres">Whether on PostgreSQL (else in memory).</param>
    [Test]
    public void AnOldCopyDoesNotBringBackARemovedLock([Values] bool postgres)
    {
        var file = this.NewBackend(postgres, out _);
        var login = NewLogin();
        var item = Guid.NewGuid();
        var seed = NewEngine(file);
        seed.Lock(login, item, "Kris +7", "Dk", Now);
        Save(seed);

        var realm1 = NewEngine(file);
        var realm2 = NewEngine(file);
        Assert.That(realm2.RemoveLock(login, item), Is.True);
        Save(realm2);
        realm1.RecordTrade(login, new SafetyTradeEntry { Character = "Dk", Partner = "Elf" }, Now);
        Assert.That(realm1.CheckPin(login, AccountSafetyEngine.HashPin("1234"), "1111", Now).Result, Is.EqualTo(PinCheckResult.Wrong));
        Save(realm1);

        var restarted = NewEngine(file);
        Assert.Multiple(() =>
        {
            Assert.That(restarted.IsLocked(login, item, Now), Is.False, "the removed lock stays removed");
            Assert.That(restarted.Trades(login, 10).Select(t => t.Partner), Is.EqualTo(new[] { "Elf" }));
            Assert.That(restarted.Store.Find(login, refresh: true)?.WrongTries, Is.EqualTo(1));
        });
    }

    /// <summary>
    /// Wrong second passwords counted by two processes add up (the count is re-applied, not copied).
    /// </summary>
    /// <param name="postgres">Whether on PostgreSQL (else in memory).</param>
    [Test]
    public void WrongTriesOfTwoProcessesAddUp([Values] bool postgres)
    {
        var file = this.NewBackend(postgres, out _);
        var login = NewLogin();
        Seed(file, login);
        var pin = AccountSafetyEngine.HashPin("1234");
        var realm1 = NewEngine(file, new AccountSafetyConfiguration { MaxWrongTries = 5 });
        var realm2 = NewEngine(file, new AccountSafetyConfiguration { MaxWrongTries = 5 });
        realm1.CheckPin(login, pin, "1111", Now);
        realm2.CheckPin(login, pin, "2222", Now);
        Save(realm2);
        Save(realm1);

        Assert.That(NewEngine(file).Store.Find(login, refresh: true)?.WrongTries, Is.EqualTo(2));
    }

    /// <summary>
    /// The backend fails before the commit while another process writes: the retry (without a new login) writes the
    /// login exactly once and keeps the other process's lock.
    /// </summary>
    /// <param name="postgres">Whether on PostgreSQL (else in memory).</param>
    [Test]
    public void AFailedSaveIsRetriedOnceWithoutLosingTheOtherProcess([Values] bool postgres)
    {
        var file = this.NewBackend(postgres, out var backend);
        var login = NewLogin();
        Seed(file, login);
        var realm1 = NewEngine(file);
        var realm2 = NewEngine(file);
        var item = Guid.NewGuid();

        realm1.RecordLogin(login, AddressA, "game", true, Now);
        backend.FailNext(1);
        Assert.Throws<InvalidOperationException>(() => Save(realm1));
        Assert.That(realm2.Lock(login, item, "Kris +7", "Dk", Now), Is.EqualTo(ItemLockResult.Locked));
        Save(realm2);

        Save(realm1);
        Save(realm1);

        var restarted = NewEngine(file);
        Assert.Multiple(() =>
        {
            Assert.That(restarted.Logins(login, 10).Select(l => l.Address), Is.EqualTo(new[] { AddressA, SeedAddress }), "recorded exactly once");
            Assert.That(restarted.IsLocked(login, item, Now), Is.True);
            Assert.That(backend.Failures, Is.EqualTo(1));
        });
    }

    /// <summary>
    /// Two processes record logins and change item locks at the same time on threads, for many rounds: every login of
    /// both is kept (append-only) and the locks end as the last operations left them.
    /// </summary>
    /// <param name="postgres">Whether on PostgreSQL (else in memory).</param>
    [Test]
    public void ConcurrentLoginsAndLockChangesAreAllKept([Values] bool postgres)
    {
        const int rounds = 25;
        var file = this.NewBackend(postgres, out _);
        var login = NewLogin();
        Seed(file, login);
        var configuration = new AccountSafetyConfiguration { UnlockWaitHours = 0, MaxLockedItems = 100 };
        var realm1 = NewEngine(file, configuration);
        var realm2 = NewEngine(file, configuration);
        var kept = Enumerable.Range(0, rounds).Select(_ => Guid.NewGuid()).ToList();
        var removed = Guid.NewGuid();
        using var start = new ManualResetEventSlim(false);

        void Process(AccountSafetyEngine engine, int process)
        {
            start.Wait();
            for (var i = 0; i < rounds; i++)
            {
                var at = Now.AddSeconds(i);
                engine.RecordLogin(login, $"10.0.{process}.{i}", "game", true, at);
                if (process == 1)
                {
                    engine.Lock(login, kept[i], "item " + i, "Dk", at);
                }
                else
                {
                    engine.Lock(login, removed, "gone", "Dk", at);
                    engine.Unlock(login, removed, at);
                }

                SaveWithRetry(engine);
            }
        }

        var t1 = Task.Run(() => Process(realm1, 1));
        var t2 = Task.Run(() => Process(realm2, 2));
        start.Set();
        Assert.That(Task.WaitAll(new[] { t1, t2 }, TimeSpan.FromMinutes(2)), Is.True);

        var restarted = NewEngine(file, configuration);
        var addresses = restarted.Logins(login, 1000).Select(l => l.Address).ToList();
        Assert.Multiple(() =>
        {
            Assert.That(addresses, Has.Count.EqualTo((2 * rounds) + 1), "every login, once");
            Assert.That(addresses.Distinct().Count(), Is.EqualTo(addresses.Count));
            Assert.That(restarted.Locks(login, Now.AddDays(1)).Select(l => l.ItemId), Is.EquivalentTo(kept), "all of realm 1's locks; realm 2's lock unlocked");
        });
    }

    /// <summary>
    /// An account row of the old format (its logins inside the row) is read with its logins; the first save moves them to
    /// login rows (once, also when two processes do it), and nothing is lost.
    /// </summary>
    /// <param name="postgres">Whether on PostgreSQL (else in memory).</param>
    [Test]
    public void AnOldWholeRowIsReadAndItsLoginsMoveToRows([Values] bool postgres)
    {
        var file = this.NewBackend(postgres, out var backend);
        var login = NewLogin();
        var item = Guid.NewGuid();
        var old = new SafetyAccountRecord
        {
            Logins =
            {
                new SafetyLoginEntry { AtUtc = Now.AddHours(-1), Address = "192.0.2.2", Source = "game", Success = true },
                new SafetyLoginEntry { AtUtc = Now.AddHours(-2), Address = "192.0.2.1", Source = "website", Success = false },
            },
            Locks = { new SafetyItemLock { ItemId = item, Description = "Kris +7", LockedAtUtc = Now.AddHours(-3) } },
            WrongTries = 2,
        };
        backend.UpsertBatch([new HnmoFeatureRow("accountSafety.account", login, JsonSerializer.Serialize(old), Now)], []);

        var realm1 = NewEngine(file);
        var realm2 = NewEngine(file);
        Assert.That(realm1.Logins(login, 10).Select(l => l.Address), Is.EqualTo(new[] { "192.0.2.2", "192.0.2.1" }), "read as it is");
        realm1.RecordLogin(login, AddressA, "game", true, Now);
        realm2.Lock(login, Guid.NewGuid(), "Blade", "Bk", Now);
        Save(realm2);
        Save(realm1);

        var restarted = NewEngine(file);
        var row = backend.FindVersioned("accountSafety.account", login)!;
        Assert.Multiple(() =>
        {
            Assert.That(restarted.Logins(login, 10).Select(l => l.Address), Is.EqualTo(new[] { AddressA, "192.0.2.2", "192.0.2.1" }));
            Assert.That(restarted.Locks(login, Now), Has.Count.EqualTo(2));
            Assert.That(restarted.Store.Find(login)?.WrongTries, Is.EqualTo(2));
            Assert.That(JsonSerializer.Deserialize<SafetyAccountRecord>(row.Row.PayloadJson)!.Logins, Is.Empty, "the account row no longer holds logins");
            Assert.That(backend.LoadScopeRows("accountSafety.login", login + "|"), Has.Count.EqualTo(3));
        });
    }

    private static string NewLogin() => "s" + Guid.NewGuid().ToString("N")[..9];

    private static AccountSafetyEngine NewEngine(string file, AccountSafetyConfiguration? configuration = null) =>
        new(configuration ?? new AccountSafetyConfiguration { UnlockWaitHours = 0 }, new AccountSafetyStore(file));

    private static void Seed(string file, string login)
    {
        var seed = NewEngine(file);
        seed.RecordLogin(login, SeedAddress, "game", true, Now.AddHours(-1));
        Save(seed);
    }

    private static void SaveWithRetry(AccountSafetyEngine engine)
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                Save(engine);
                return;
            }
            catch (InvalidOperationException) when (attempt < 10)
            {
                // Conflicts kept coming: the changes stay pending; the next save writes them.
            }
        }
    }

    private static void Save(AccountSafetyEngine engine)
    {
        lock (engine.Store.Lock)
        {
            engine.Store.SaveIfChanged();
        }
    }

    private string NewBackend(bool postgres, out AccountSafetyTestBackend backend)
    {
        if (postgres)
        {
            return this.NewPostgresFile(out backend);
        }

        (var file, backend) = this.NewFile();
        return file;
    }

    private (string File, AccountSafetyTestBackend Backend) NewFile(IHnmoVersionedRowBackend? inner = null)
    {
        var file = Path.Combine(Path.GetTempPath(), $"hnmo-safety-rows-{Guid.NewGuid():N}.json");
        this._files.Add(file);
        var backend = new AccountSafetyTestBackend(inner);
        HnmoPlayerStateRowStoreRegistry.RegisterBackend(HnmoStateStore.ResolveStateFilePath(file)!, backend);
        return (file, backend);
    }

    private string NewPostgresFile(out AccountSafetyTestBackend backend)
    {
        var connectionString = Environment.GetEnvironmentVariable("HNMO_TEST_ACCOUNT_SAFETY_PG")
            ?? Environment.GetEnvironmentVariable("HNMO_TEST_POSTGRES");
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            Assert.Ignore("Set HNMO_TEST_POSTGRES to the connection string of a disposable PostgreSQL database.");
        }

        (var file, backend) = this.NewFile(new PostgresHnmoPlayerStateRowBackend(connectionString!));
        return file;
    }
}
