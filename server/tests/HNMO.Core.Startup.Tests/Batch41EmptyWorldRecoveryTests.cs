// <copyright file="Batch41EmptyWorldRecoveryTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Startup.Tests;

using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.Persistence.Initialization.Updates;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

/// <summary>Tests for Batch #41 interrupted first-start empty-world recovery in <see cref="DatabasePreparation"/>.</summary>
[TestFixture]
internal class Batch41EmptyWorldRecoveryTests
{
    /// <summary>An interrupted first start (GameConfiguration present, no ConfigurationUpdateState, zero accounts) rebuilds cleanly.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task RebuildsInterruptedFirstStartWhenZeroAccountsExistAsync()
    {
        var db = new FakeDatabase();
        using (var context = db.CreateNewContext())
        {
            context.CreateNew<GameConfiguration>();
            await context.SaveChangesAsync().ConfigureAwait(false);
        }

        var initializer = new FakeInitialization(db, "season6");
        await PrepareAsync(db, initializer).ConfigureAwait(false);

        Assert.That(db.Calls, Is.EqualTo(new[] { "update", "recreate", "season6 servers=3 accounts=False" }));
        using var verify = db.CreateNewContext();
        var hasState = (await verify.GetAsync<ConfigurationUpdateState>().ConfigureAwait(false)).Any();
        var serverCount = (await verify.GetAsync<GameServerDefinition>().ConfigureAwait(false)).Count();
        Assert.Multiple(() =>
        {
            Assert.That(hasState, Is.True);
            Assert.That(serverCount, Is.EqualTo(2));
        });
    }

    /// <summary>When ConfigurationUpdateState is missing and player accounts exist, startup refuses destructive rebuild in EN and VI.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task RefusesRebuildWhenAccountsExistAsync()
    {
        var db = new FakeDatabase();
        using (var context = db.CreateNewContext())
        {
            context.CreateNew<GameConfiguration>();
            context.CreateNew<Account>().LoginName = "existing";
            await context.SaveChangesAsync().ConfigureAwait(false);
        }

        var initializer = new FakeInitialization(db, "season6");
        var ex = Assert.ThrowsAsync<StartupCancelledException>(() => PrepareAsync(db, initializer));
        Assert.Multiple(() =>
        {
            Assert.That(ex!.Message, Does.Contain("ConfigurationUpdateState").And.Contain("accounts already exist"));
            Assert.That(ex.Message, Does.Contain("tài khoản người chơi"));
            Assert.That(db.Calls, Is.EqualTo(new[] { "update" }));
        });
    }

    /// <summary>Partial game rows without GameConfiguration still fail cleanly without recreating.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task RefusesRebuildWhenGameConfigurationMissingAndPartialRowsExistAsync()
    {
        var db = new FakeDatabase();
        using (var context = db.CreateNewContext())
        {
            context.CreateNew<GameServerConfiguration>();
            await context.SaveChangesAsync().ConfigureAwait(false);
        }

        var initializer = new FakeInitialization(db, "season6");
        var ex = Assert.ThrowsAsync<StartupCancelledException>(() => PrepareAsync(db, initializer));
        Assert.Multiple(() =>
        {
            Assert.That(ex!.Message, Does.Contain("GameConfiguration is empty").And.Contain("GameConfiguration trống"));
            Assert.That(db.Calls, Is.EqualTo(new[] { "update" }));
        });
    }

    private static async Task PrepareAsync(FakeDatabase db, FakeInitialization initializer)
    {
        using var services = new ServiceCollection().BuildServiceProvider();
        var updates = new DataUpdateService(db, new PlugInManager(null, NullLoggerFactory.Instance, services, null));
        await new DatabasePreparation(db, new("s6"), new([], _ => null), [initializer], updates, new TestLogger<DatabasePreparation>(), new JumpingTime())
            .PrepareAsync().ConfigureAwait(false);
    }
}
