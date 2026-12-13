// <copyright file="OnboardingClaimLockTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.IO;
using System.Threading;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.Onboarding;
using HNMO.Persistence;

/// <summary>
/// The claims of the starter kit are database round trips: they're made without the store's lock, which every player of
/// the process needs. And without the lock, logins at the same time still give one kit, also on a store in memory.
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class OnboardingClaimLockTests
{
    private static readonly DateTime Now = new(2026, 12, 12, 0, 0, 0, DateTimeKind.Utc);
    private readonly List<string> _files = new();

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
    /// No claim (account, money, kit; at the login and at the character's creation) is written while the store's lock
    /// is held.
    /// </summary>
    /// <param name="perAccount">Whether the kit is per account (then the account is claimed).</param>
    [TestCase(false)]
    [TestCase(true)]
    public void ClaimsAreMadeWithoutTheStoresLock(bool perAccount)
    {
        var backend = new WatchingBackend();
        var file = Path.Combine(Path.GetTempPath(), $"hnmo-onboarding-lock-{Guid.NewGuid():N}.json");
        this._files.Add(file);
        HnmoPlayerStateRowStoreRegistry.RegisterBackend(HnmoStateStore.ResolveStateFilePath(file)!, backend);
        var configuration = new OnboardingConfiguration();
        configuration.StarterKit.PerAccount = perAccount;
        var store = new OnboardingStore(file, Now);
        backend.Store = store;
        var engine = new OnboardingEngine(configuration, store);

        engine.CharacterCreated("created", "acc-a", "Created", Now);
        engine.See("created", "acc-a", "Created", Now, 1, Now);
        Assert.That(engine.TakeStarterKit("created", "acc-a", 4, Now), Is.Not.Null);
        engine.See("login", "acc-b", "Login", Now, 1, Now);
        Assert.That(engine.TakeStarterKit("login", "acc-b", 4, Now), Is.Not.Null);

        Assert.That(backend.Claims, Is.EqualTo(4), "the claims were written");
        Assert.That(backend.ClaimsUnderTheLock, Is.Zero, "none of them under the store's lock");
    }

    /// <summary>
    /// Many logins of the same new character at the same time on one store in memory give one kit.
    /// </summary>
    [Test]
    public void ConcurrentLoginsOnAStoreInMemoryGiveOneKit()
    {
        var engine = new OnboardingEngine(new OnboardingConfiguration(), new OnboardingStore(null, Now));
        engine.See("c", "acc", "C", Now, 1, Now);
        var given = 0;
        using var start = new Barrier(16);
        Task.WaitAll(Enumerable.Range(0, 16).Select(_ => Task.Run(() =>
        {
            start.SignalAndWait();
            if (engine.TakeStarterKit("c", "acc", 4, Now) is not null)
            {
                Interlocked.Increment(ref given);
            }
        })).ToArray());

        Assert.That(given, Is.EqualTo(1));
        Assert.That(engine.Owed("c").Count(o => o.Kind == "kit"), Is.EqualTo(1));
    }

    private sealed class WatchingBackend : IHnmoVersionedRowBackend
    {
        private readonly InMemoryHnmoPlayerStateRowBackend _inner = new();
        private int _claims;
        private int _claimsUnderTheLock;

        public OnboardingStore? Store { get; set; }

        public int Claims => Volatile.Read(ref this._claims);

        public int ClaimsUnderTheLock => Volatile.Read(ref this._claimsUnderTheLock);

        public void EnsureSchema() => this._inner.EnsureSchema();

        public IReadOnlyList<HnmoFeatureRow> LoadAll(string feature) => this._inner.LoadAll(feature);

        public void UpsertBatch(IReadOnlyList<HnmoFeatureRow> upserts, IReadOnlyList<(string Feature, string ScopeId)> deletes) => this._inner.UpsertBatch(upserts, deletes);

        public int ArchiveExpired(DateTime cutoffUtc, string? feature = null) => this._inner.ArchiveExpired(cutoffUtc, feature);

        public int CountRows(string? feature = null) => this._inner.CountRows(feature);

        public int CountArchivedRows(string? feature = null) => this._inner.CountArchivedRows(feature);

        public IReadOnlyList<HnmoVersionedRow> LoadAllVersioned(string feature) => this._inner.LoadAllVersioned(feature);

        public HnmoVersionedRow? FindVersioned(string feature, string scopeId) => this._inner.FindVersioned(feature, scopeId);

        public IReadOnlyList<HnmoFeatureRow> LoadScopeRows(string feature, string scopePrefix) => this._inner.LoadScopeRows(feature, scopePrefix);

        public bool TryCommit(HnmoVersionedWrite? write, IReadOnlyList<HnmoFeatureRow> appends, IReadOnlyList<(string Feature, string ScopeId)> deletes)
            => this.TryCommit(write, appends, deletes, []);

        public bool TryCommit(
            HnmoVersionedWrite? write,
            IReadOnlyList<HnmoFeatureRow> appends,
            IReadOnlyList<(string Feature, string ScopeId)> deletes,
            IReadOnlyList<HnmoFeatureRow> upserts)
        {
            if (write?.Row.Feature == "onboarding.claim")
            {
                Interlocked.Increment(ref this._claims);
                if (this.Store is { } store && Monitor.IsEntered(store.Lock))
                {
                    Interlocked.Increment(ref this._claimsUnderTheLock);
                }
            }

            return this._inner.TryCommit(write, appends, deletes, upserts);
        }
    }
}
