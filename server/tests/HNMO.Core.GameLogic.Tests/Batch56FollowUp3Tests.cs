// <copyright file="Batch56FollowUp3Tests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using System.Globalization;
using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.CastleSiege;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Tests.Bridge;
using HNMO.GameLogic.Tests.CastleSiege;
using HNMO.GameLogic.Tests.Players;
using HNMO.GameLogic.Tests.World;
using HNMO.Interfaces;
using HNMO.Persistence.InMemory;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Regression tests for database-backed Castle Siege leader lease behavior and Castle Senior mark submission.</summary>
[TestFixture]
internal class Batch56FollowUp3Tests : CastleSiegeBattleTestBase
{
    [TearDown]
    public void ResetPlayerMessageCulture() => PlayerMessage.Culture = null;

    [Test]
    public async Task MarksAcceptedAtGuardsmanAndCastleSeniorWhileRegisterAndUnregisterRefuseCastleSeniorAsync()
    {
        PlayerMessage.Culture = CultureInfo.InvariantCulture;
        await this.AddGuildAsync("Lions").ConfigureAwait(false);
        await this.GoToAsync(DayOfWeek.Monday, "08:00").ConfigureAwait(false);
        var (master, views) = await this.ComeAsync("Lion", 5).ConfigureAwait(false);

        // Castle Senior NPC refuses guild registration.
        await TalkAsync(master, 216, NpcWindow.CastleSeniorNPC).ConfigureAwait(false);
        Assert.That(master.BackupInventory, Is.Not.Null);
        await this.Siege.RegisterAsync(master).ConfigureAwait(false);
        var regLog = views.TakeLog();
        Assert.Multiple(() =>
        {
            Assert.That(regLog.Any(x => x.Contains(PlayerMessage.CastleSiegeTalkToGuardsman, StringComparison.Ordinal)), Is.True);
            Assert.That(regLog.Select(x => x.Trim()), Does.Contain("siege register Failed"));
        });

        // Guardsman registers the guild cleanly.
        await TalkAsync(master, 224, NpcWindow.CastleSiegeGuardsman).ConfigureAwait(false);
        await this.Siege.RegisterAsync(master).ConfigureAwait(false);
        Assert.That(views.TakeLog(), Is.EqualTo(new[] { "siege register Success Lions" }));

        // Castle Senior NPC refuses guild unregistration.
        await TalkAsync(master, 216, NpcWindow.CastleSeniorNPC).ConfigureAwait(false);
        await this.Siege.UnregisterAsync(master, true).ConfigureAwait(false);
        var unregLog = views.TakeLog();
        Assert.Multiple(() =>
        {
            Assert.That(unregLog.Any(x => x.Contains(PlayerMessage.CastleSiegeTalkToGuardsman, StringComparison.Ordinal)), Is.True);
            Assert.That(unregLog.Select(x => x.Trim()), Does.Contain("siege unregister Failed True"));
        });
        Assert.That(await this.Siege.GetRegistrationsAsync().ConfigureAwait(false), Has.Exactly(1).Items);

        // During RegisterMark, an empty Castle Senior window accepts a Sign of Lord.
        await this.GoToAsync(DayOfWeek.Wednesday, "15:00").ConfigureAwait(false);
        var mark = ModelBuilder.Item(new Model.ItemDefinition { Id = Guid.NewGuid(), Group = 14, Number = 21, Width = 1, Height = 1, Durability = 2 });
        mark.Level = 3;
        mark.Durability = 2;
        Assert.That(await master.Inventory!.AddItemAsync(12, mark).ConfigureAwait(false), Is.True);
        await TalkAsync(master, 216, NpcWindow.CastleSeniorNPC).ConfigureAwait(false);
        Assert.That(master.BackupInventory, Is.Not.Null);

        await this.Siege.RegisterMarkAsync(master, 12).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(views.TakeLog().Where(x => x.StartsWith("siege", StringComparison.Ordinal)), Is.EqualTo(new[] { "siege mark Success Lions 1" }));
            Assert.That(master.Inventory.GetItem(12)?.Durability, Is.EqualTo(1));
        });

        // A non-empty Castle Senior crafting box refuses mark submission.
        var mixerItem = ModelBuilder.Item(new Model.ItemDefinition { Id = Guid.NewGuid(), Group = 14, Number = 13, Width = 1, Height = 1, Durability = 1 });
        Assert.That(await master.TemporaryStorage!.AddItemAsync(0, mixerItem).ConfigureAwait(false), Is.True);
        await this.Siege.RegisterMarkAsync(master, 12).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(views.TakeLog().Where(x => x.StartsWith("siege", StringComparison.Ordinal)), Is.EqualTo(new[] { "siege mark Failed Lions 0" }));
            Assert.That(master.Inventory.GetItem(12)?.Durability, Is.EqualTo(1));
        });

        Assert.That(await master.TemporaryStorage.RemoveItemAsync(mixerItem).ConfigureAwait(false), Is.True);

        // Guardsman still accepts a Sign of Lord.
        await TalkAsync(master, 224, NpcWindow.CastleSiegeGuardsman).ConfigureAwait(false);
        await this.Siege.RegisterMarkAsync(master, 12).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(views.TakeLog().Where(x => x.StartsWith("siege", StringComparison.Ordinal)), Is.EqualTo(new[] { "siege mark Success Lions 2" }));
            Assert.That(master.Inventory.GetItem(12), Is.Null);
        });
        Assert.That((await this.Siege.GetRegistrationsAsync().ConfigureAwait(false)).Single().Marks, Is.EqualTo(2));
    }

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
