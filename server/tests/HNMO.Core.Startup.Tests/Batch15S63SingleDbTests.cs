// <copyright file="Batch15S63SingleDbTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Startup.Tests;

using System.Diagnostics;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.CashShop;
using HNMO.Network.Packets;
using HNMO.Network.Packets.ClientToServer;
using HNMO.Persistence;
using HNMO.Persistence.EntityFramework;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using static HNMO.Startup.Tests.JourneySteps;

/// <summary>Verifies single-database Season 6.3 realms avoid two-phase coin commits and self-deadlock.</summary>
[TestFixture]
[NonParallelizable]
internal sealed class Batch15S63SingleDbTests
{
    [SetUp]
    public void SetUp() => SharedAccountStore.Current = null;

    [TearDown]
    public void TearDown() => SharedAccountStore.Current = null;

    /// <summary>Decides whether coordinated two-phase shared coin commits should be enabled.</summary>
    [Test]
    public void ShouldUseCoordinatedSharedStoreDistinguishesSingleAndSeparateDatabases()
    {
        var emptyConfig = new ConfigurationBuilder().Build();
        var s6 = new RealmProfile("s6");
        var s9 = new RealmProfile("s9");

        const string RealmDb = "Host=127.0.0.1;Port=5432;Database=hnmo;Username=u;Password=p";
        const string SameDbVariant = "Host=127.0.0.1;Database=HNMO;Username=other;Password=pw;Pooling=false";
        const string SeparateDb = "Host=127.0.0.1;Port=5432;Database=hnmo_shared;Username=u;Password=p";

        Assert.That(RealmServices.ShouldUseCoordinatedSharedStore(s6, emptyConfig, RealmDb, RealmDb), Is.False);
        Assert.That(RealmServices.ShouldUseCoordinatedSharedStore(s6, emptyConfig, SameDbVariant, RealmDb), Is.False);
        Assert.That(RealmServices.ShouldUseCoordinatedSharedStore(s6, emptyConfig, SeparateDb, RealmDb), Is.True);
        Assert.That(RealmServices.ShouldUseCoordinatedSharedStore(s6, emptyConfig, SeparateDb, null), Is.False, "Default s6 without explicit connection string stays single-DB.");

        Assert.That(RealmServices.ShouldUseCoordinatedSharedStore(s9, emptyConfig, SameDbVariant, RealmDb), Is.False);
        Assert.That(RealmServices.ShouldUseCoordinatedSharedStore(s9, emptyConfig, SeparateDb, RealmDb), Is.True);

        var sameFlagConfig = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["SharedAccountStore:SameDatabase"] = "true",
                ["SharedAccountStore:ConnectionString"] = SeparateDb,
            })
            .Build();
        Assert.That(RealmServices.ShouldUseCoordinatedSharedStore(s9, sameFlagConfig, SeparateDb, RealmDb), Is.False);
        Assert.That(RealmServices.ShouldUseCoordinatedSharedStore(s6, sameFlagConfig, SeparateDb, RealmDb), Is.False);
    }

    /// <summary>S6.3 without an explicit separate shared DB resolves no <see cref="ISharedAccountStore"/> outside demo mode.</summary>
    [Test]
    public void RealmServicesSkipsSharedStoreForSeasonSixSingleDb()
    {
        var config = new ConfigurationBuilder().Build();
        var options = new StartupOptions([], _ => null);
        var services = new ServiceCollection();
        services.AddRealm(new RealmProfile("s6"), [], options, config, new HostExtensions());

        using var sp = services.BuildServiceProvider();
        Assert.That(sp.GetService<ISharedAccountStore>(), Is.Null);
    }

    /// <summary>Explicit <c>SharedAccountStore:SameDatabase=true</c> disables coordinated store registration even when a connection string is provided.</summary>
    [Test]
    public void RealmServicesHonorsSameDatabaseFlag()
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["SharedAccountStore:SameDatabase"] = "true",
                ["SharedAccountStore:ConnectionString"] = "Host=127.0.0.1;Database=hnmo;Username=u;Password=p",
            })
            .Build();
        var options = new StartupOptions([], _ => null);
        var services = new ServiceCollection();
        services.AddRealm(new RealmProfile("s9"), [], options, config, new HostExtensions());

        using var sp = services.BuildServiceProvider();
        Assert.That(sp.GetService<ISharedAccountStore>(), Is.Null);
    }

    /// <summary>On a real PostgreSQL S6.3 single-DB realm, saving a +5 coin change completes quickly with zero prepared transactions and keeps saving enabled.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task S63SingleDbCoinSaveCompletesWithoutPreparedXactAsync()
    {
        await using var database = await TestRealmDatabase.CreateAsync("s6").ConfigureAwait(false);
        var offset = RunningRealm.FindPortOffset();
        var extensions = new TestExtensions(_ => new PlayableContent()) { DatabasePortOffset = offset };

        await using var realm = await RunningRealm.StartAsync("s6", extensions, offset, database.ConnectionSettings, args: "-autostart").ConfigureAwait(false);
        Assert.That(realm.Services.GetService<ISharedAccountStore>(), Is.Null);
        Assert.That(SharedAccountStore.Current, Is.Null);

        await using (var client = await ConnectAsync(realm, 45901, "10404").ConfigureAwait(false))
        {
            Assert.That(await client.LogInAsync("test0").ConfigureAwait(false), Is.EqualTo(1), "The login");
            await client.Connection.SendCreateCharacterAsync("CoinTest", CharacterClassNumber.DarkKnight).ConfigureAwait(false);
            Assert.That((await client.WaitForAsync("F301").ConfigureAwait(false))[4], Is.EqualTo(1), "The new character");
            await client.EnterAsync("CoinTest").ConfigureAwait(false);
            var player = await GetPlayerAsync(realm, "CoinTest").ConfigureAwait(false);

            Assert.That(player.Account!.TryChangeCoins(CashShopCoinType.WCoinC, 5, out var delta), Is.True);
            Assert.That(delta, Is.EqualTo(5));

            var watch = Stopwatch.StartNew();
            var firstSaved = await player.SaveProgressAsync().ConfigureAwait(false);
            watch.Stop();

            Assert.That(firstSaved, Is.True);
            Assert.That(watch.Elapsed, Is.LessThan(TimeSpan.FromSeconds(1)), "Single-DB coin save must not self-deadlock.");
            Assert.That(player.SavesDisabled, Is.False);

            var preparedCount = Convert.ToInt64(
                await database.ExecuteAsync("SELECT count(*) FROM pg_prepared_xacts WHERE database = current_database()").ConfigureAwait(false),
                System.Globalization.CultureInfo.InvariantCulture);
            Assert.That(preparedCount, Is.Zero);

            Assert.That(await player.SaveProgressAsync().ConfigureAwait(false), Is.True);
            var storedCoins = Convert.ToInt32(
                await database.ExecuteAsync("""SELECT "WCoinC" FROM data."Account" WHERE "LoginName" = 'test0'""").ConfigureAwait(false),
                System.Globalization.CultureInfo.InvariantCulture);
            Assert.That(storedCoins, Is.EqualTo(5));

            await LeaveAsync(client, realm, "CoinTest").ConfigureAwait(false);
        }

        Assert.That(await realm.EndAsync().ConfigureAwait(false), Is.Zero);
    }
}
