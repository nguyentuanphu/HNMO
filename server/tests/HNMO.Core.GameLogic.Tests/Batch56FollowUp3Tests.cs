// <copyright file="Batch56FollowUp3Tests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using System.Threading;
using HNMO.GameLogic.CastleSiege;
using HNMO.GameLogic.Tests.Bridge;
using HNMO.GameLogic.Tests.CastleSiege;
using HNMO.GameLogic.Tests.Players;
using HNMO.GameLogic.Tests.World;
using HNMO.Interfaces;
using HNMO.Persistence.InMemory;

/// <summary>Regression tests for database-backed Castle Siege leader lease behavior through <see cref="CastleSiegeContext"/>.</summary>
[TestFixture]
internal class Batch56FollowUp3Tests : CastleSiegeBattleTestBase
{
    [Test]
    public async Task TwoContextsWithDatabaseLeaseTransferLeadershipWhenConnectionDropsAsync()
    {
        var previousFactory = CastleSiegeContext.LeaderLeaseFactory;
        var sharedLock = new SimulatedDatabaseLock();
        var created = new List<FakeDatabaseLeaderLease>();
        try
        {
            CastleSiegeContext.LeaderLeaseFactory = _ =>
            {
                var lease = new FakeDatabaseLeaderLease(sharedLock);
                created.Add(lease);
                return lease;
            };

            var world1 = new PlayerWorld { PersistenceContextProvider = new InMemoryPersistenceContextProvider() };
            var world2 = new PlayerWorld { PersistenceContextProvider = new InMemoryPersistenceContextProvider() };
            world1.Configuration.CastleSiegeConfiguration = this.Settings;
            world2.Configuration.CastleSiegeConfiguration = this.Settings;
            world1.ServerConfiguration.Maps.Add(this.Castle);
            world2.ServerConfiguration.Maps.Add(this.Castle);

            await using var game1 = new ServerGame(world1, 0, RealmKind.SeasonSix) { ServerTimeZone = TimeZoneInfo.Utc };
            await using var game2 = new ServerGame(world2, 0, RealmKind.SeasonSix) { ServerTimeZone = TimeZoneInfo.Utc };
            var context1 = new CastleSiegeContext(game1);
            var context2 = new CastleSiegeContext(game2);
            var lease1 = created[0];
            var lease2 = created[1];

            Assert.Multiple(() =>
            {
                Assert.That(context1.IsDeciding, Is.True);
                Assert.That(context2.IsDeciding, Is.False);
            });

            await context2.UpdateAsync().ConfigureAwait(false);
            Assert.That(context2.IsDeciding, Is.False);

            // Simulate an immediate DB connection drop on node 1.
            lease1.SimulateConnectionDrop(raiseEvent: true);
            Assert.That(context1.IsDeciding, Is.False);

            // Node 2 takes over cleanly on its next update, and node 1 cannot steal it back.
            await context2.UpdateAsync().ConfigureAwait(false);
            await context1.UpdateAsync().ConfigureAwait(false);
            Assert.Multiple(() =>
            {
                Assert.That(context2.IsDeciding, Is.True);
                Assert.That(context1.IsDeciding, Is.False);
            });

            // Simulate a silent drop where IsHeld flips to false without LeaseLost firing.
            lease2.SimulateConnectionDrop(raiseEvent: false);
            Assert.That(context2.IsDeciding, Is.False);

            await context1.UpdateAsync().ConfigureAwait(false);
            Assert.That(context1.IsDeciding, Is.True);

            // Simulate a silent backend termination where cached IsHeld stays true until TryAcquire probes the session.
            lease1.SimulateSilentStaleSession();
            await context1.UpdateAsync().ConfigureAwait(false);
            Assert.That(context1.IsDeciding, Is.False);

            await context2.UpdateAsync().ConfigureAwait(false);
            Assert.Multiple(() =>
            {
                Assert.That(context2.IsDeciding, Is.True);
                Assert.That(context1.IsDeciding, Is.False);
            });
        }
        finally
        {
            CastleSiegeContext.LeaderLeaseFactory = previousFactory;
            foreach (var lease in created)
            {
                lease.Dispose();
            }
        }
    }

    private sealed class SimulatedDatabaseLock
    {
        private readonly Lock _lock = new();
        private FakeDatabaseLeaderLease? _owner;

        public bool TryAcquire(FakeDatabaseLeaderLease candidate)
        {
            lock (this._lock)
            {
                if (this._owner is null || ReferenceEquals(this._owner, candidate))
                {
                    this._owner = candidate;
                    return true;
                }

                return false;
            }
        }

        public void Release(FakeDatabaseLeaderLease candidate)
        {
            lock (this._lock)
            {
                if (ReferenceEquals(this._owner, candidate))
                {
                    this._owner = null;
                }
            }
        }
    }

    private sealed class FakeDatabaseLeaderLease(SimulatedDatabaseLock sharedLock) : ICastleSiegeLeaderLease
    {
        private bool _isHeld;
        private bool _sessionDead;

        public event Action? LeaseLost;

        public bool IsHeld => this._isHeld;

        public bool TryAcquire()
        {
            if (this._isHeld)
            {
                if (this._sessionDead)
                {
                    this._isHeld = false;
                    this._sessionDead = false;
                    sharedLock.Release(this);
                    return false;
                }

                return true;
            }

            if (sharedLock.TryAcquire(this))
            {
                this._isHeld = true;
                this._sessionDead = false;
                return true;
            }

            return false;
        }

        public void Release()
        {
            this._isHeld = false;
            this._sessionDead = false;
            sharedLock.Release(this);
        }

        public void SimulateConnectionDrop(bool raiseEvent)
        {
            this._isHeld = false;
            this._sessionDead = false;
            sharedLock.Release(this);
            if (raiseEvent)
            {
                this.LeaseLost?.Invoke();
            }
        }

        public void SimulateSilentStaleSession()
        {
            this._sessionDead = true;
            sharedLock.Release(this);
        }

        public void Dispose() => this.Release();
    }
}
