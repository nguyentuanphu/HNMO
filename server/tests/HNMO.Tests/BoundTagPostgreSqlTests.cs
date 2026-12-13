// <copyright file="BoundTagPostgreSqlTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using Npgsql;
using HNMO.GameLogic.PlayerActions.Items;
using HNMO.GameLogic.PlugIns.GiftCodes;
using HNMO.Interfaces;
using HNMO.Persistence.EntityFramework;
using BasicModel = HNMO.Persistence.BasicModel;

/// <summary>
/// K3 leak closure (#569 part 1) against real PostgreSQL: the bound tags, the saved markers and the source serial of a
/// waiting reward survive a restart (a new store, so nothing is read from a cache), an unbound control stays free, and
/// a database that can't be reached never answers "not bound".
/// Set HNMO_TEST_POSTGRES to a disposable server; each run makes its own database and drops it.
/// </summary>
[TestFixture]
[NonParallelizable]
public class BoundTagPostgreSqlTests
{
    private string _adminConnection = string.Empty;
    private string _connection = string.Empty;
    private string _database = string.Empty;

    /// <summary>Creates a database of this run.</summary>
    /// <returns>A task.</returns>
    [OneTimeSetUp]
    public async Task CreateDatabaseAsync()
    {
        this._adminConnection = Environment.GetEnvironmentVariable("HNMO_TEST_POSTGRES") ?? string.Empty;
        if (string.IsNullOrEmpty(this._adminConnection))
        {
            Assert.Ignore("Set HNMO_TEST_POSTGRES to run the PostgreSQL bound-tag tests.");
        }

        this._database = "bound_tags_" + Guid.NewGuid().ToString("N");
        await using (var connection = new NpgsqlConnection(this._adminConnection))
        {
            await connection.OpenAsync().ConfigureAwait(false);
            await using var command = new NpgsqlCommand($"CREATE DATABASE \"{this._database}\"", connection);
            await command.ExecuteNonQueryAsync().ConfigureAwait(false);
        }

        this._connection = new NpgsqlConnectionStringBuilder(this._adminConnection) { Database = this._database, Pooling = false }.ConnectionString;
    }

    /// <summary>Drops the database of this run.</summary>
    /// <returns>A task.</returns>
    [OneTimeTearDown]
    public async Task DropDatabaseAsync()
    {
        GiftItemRegistry.ResetForTests();
        if (string.IsNullOrEmpty(this._database))
        {
            return;
        }

        await using var connection = new NpgsqlConnection(this._adminConnection);
        await connection.OpenAsync().ConfigureAwait(false);
        await using var command = new NpgsqlCommand($"DROP DATABASE IF EXISTS \"{this._database}\" WITH (FORCE)", connection);
        await command.ExecuteNonQueryAsync().ConfigureAwait(false);
    }

    /// <summary>Each test starts with a fresh store (an empty cache) on the run's database.</summary>
    [SetUp]
    public void UseDatabase()
    {
        GiftItemRegistry.ResetForTests();
        this.Restart();
    }

    /// <summary>Leaves the in-memory store for other fixtures.</summary>
    [TearDown]
    public void Reset() => GiftItemRegistry.ResetForTests();

    /// <summary>
    /// A jewel's binding passed on to the item it upgrades (as <see cref="BoundItemInheritance.BindResults"/> does for
    /// every fixed path) is in the database: a new store after a restart reads it bound. The unbound control stays free.
    /// </summary>
    /// <param name="bound">Whether the source is bound.</param>
    [TestCase(true)]
    [TestCase(false)]
    public void AnInheritedTagSurvivesARestart(bool bound)
    {
        var source = NewItem();
        if (bound)
        {
            Bind(source);
        }

        var result = NewItem();
        BoundItemInheritance.BindResults(BoundItemInheritance.FindBound([source]), [result], "JewelApply");

        this.Restart();
        Assert.That(GiftItemRegistry.IsBound(result.Serial), Is.EqualTo(bound));
        Assert.That(this.CountRows(result.Serial!.Value), Is.EqualTo(bound ? 1 : 0), "an unbound result writes no row");
    }

    /// <summary>
    /// A marker for items handed in over several requests (NPC registration, Muun energy, mount shards, Mu Rummy) is in
    /// the database: it is read after a restart, taken once, and stays taken after another restart.
    /// </summary>
    [Test]
    public void APendingMarkerSurvivesARestartAndIsTakenOnce()
    {
        var source = NewItem();
        var tag = Bind(source);
        var key = BoundItemInheritance.PendingKey("NpcRegistration:236:RegisteredRenas", Guid.NewGuid());
        BoundItemInheritance.AddPending(key, tag, "NpcRegistration");

        this.Restart();
        Assert.That(BoundItemInheritance.TakePending(key)?.GiftId, Is.EqualTo(tag.GiftId));

        this.Restart();
        Assert.That(BoundItemInheritance.TakePending(key), Is.Null, "taken once");
        Assert.That(GiftItemRegistry.GetTag(key)?.UnboundBy, Is.EqualTo("reward-given"), "the marker keeps its trace");
    }

    /// <summary>
    /// A waiting reward keeps only the serial of its bound source. Delivered after a restart, its items are bound; a
    /// reward without a source serial gives free items.
    /// </summary>
    /// <param name="bound">Whether the reward was made from a bound item.</param>
    /// <returns>A task.</returns>
    [TestCase(true)]
    [TestCase(false)]
    public async Task AWaitingRewardIsBoundAfterARestartAsync(bool bound)
    {
        var source = NewItem();
        var tag = bound ? Bind(source) : null;
        var reward = new GiftCodeOwedReward { Reference = "leftover-cb:test", Items = [new GiftCodeItem { Group = 14, Number = 13 }], BoundSourceSerial = tag?.Serial };
        var json = System.Text.Json.JsonSerializer.Serialize(reward);

        this.Restart();
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        player.GameContext.Configuration.Items.Add(new BasicModel.ItemDefinition { Name = "Jewel of Bless", Group = 14, Number = 13, Width = 1, Height = 1, Durability = 1 });
        var delivered = await GiftCodeRewards.GiveGoodsAsync(player, System.Text.Json.JsonSerializer.Deserialize<GiftCodeOwedReward>(json)!).ConfigureAwait(false);

        Assert.That(delivered, Is.True);
        var made = player.Inventory!.Items.Single(i => i.Definition is { Group: 14, Number: 13 });
        this.Restart();
        Assert.That(GiftItemRegistry.IsBound(made.Serial), Is.EqualTo(bound));
    }

    /// <summary>A tag written by another process is seen once the cache time is over, not later.</summary>
    [Test]
    public void ABindingFromAnotherProcessIsSeenAfterTheCacheTime()
    {
        var item = NewItem();
        var gameServer = new PostgresGiftItemStore(this._connection) { CacheTime = TimeSpan.Zero };
        GiftItemRegistry.Configure(gameServer);
        Assert.That(GiftItemRegistry.IsBound(item.Serial), Is.False, "not bound yet; the store remembers the miss");

        new PostgresGiftItemStore(this._connection).Upsert(new GiftItemTag(item.Serial!.Value, true, true, Guid.NewGuid(), "AccountEditor", "host", "test", DateTimeOffset.UtcNow));

        Assert.That(GiftItemRegistry.IsBound(item.Serial), Is.True);
    }

    /// <summary>S1 / N17: a miss is never cached, so a cross-process bind of an already-checked item is seen immediately even with default CacheTime.</summary>
    [Test]
    public void ABindingFromAnotherProcessIsSeenImmediatelyWithDefaultCacheTime()
    {
        var item = NewItem();
        var gameServer = new PostgresGiftItemStore(this._connection);
        GiftItemRegistry.Configure(gameServer);
        Assert.That(GiftItemRegistry.IsBound(item.Serial), Is.False, "not bound yet");

        new PostgresGiftItemStore(this._connection).Upsert(new GiftItemTag(item.Serial!.Value, true, true, Guid.NewGuid(), "AccountEditor", "host", "test", DateTimeOffset.UtcNow));

        Assert.That(GiftItemRegistry.IsBound(item.Serial), Is.True, "must not return stale cached miss");
    }

    /// <summary>
    /// A database that can't be reached is never read as "not bound": the check throws, so the move that asked is not
    /// done.
    /// </summary>
    [Test]
    public void AnUnreachableDatabaseIsNotReadAsUnbound()
    {
        var unreachable = new NpgsqlConnectionStringBuilder(this._connection) { Port = 1, Timeout = 2 }.ConnectionString;
        GiftItemRegistry.Configure(new PostgresGiftItemStore(unreachable));

        Assert.That(() => GiftItemRegistry.IsBound(Guid.NewGuid()), Throws.InstanceOf<Exception>());
    }

    private static BasicModel.Item NewItem() => new() { Definition = new BasicModel.ItemDefinition { Width = 1, Height = 1 }, Durability = 1, Serial = Guid.NewGuid() };

    private static GiftItemTag Bind(BasicModel.Item item)
    {
        var tag = new GiftItemTag(item.Serial!.Value, IsGift: true, IsBound: true, GiftId: Guid.NewGuid(), Source: "GiftBox", GrantedBy: "host", Reason: "test", CreatedAtUtc: DateTimeOffset.UtcNow);
        GiftItemRegistry.Register(tag);
        return tag;
    }

    // A new store has an empty cache: it reads only what is in the database, like the game server after a restart.
    private void Restart() => GiftItemRegistry.Configure(new PostgresGiftItemStore(this._connection));

    private long CountRows(Guid serial)
    {
        using var connection = new NpgsqlConnection(this._connection);
        connection.Open();
        using var command = new NpgsqlCommand("SELECT count(*) FROM data.\"GiftItemTag\" WHERE \"Serial\" = @s", connection);
        command.Parameters.AddWithValue("s", serial);
        return (long)command.ExecuteScalar()!;
    }
}
