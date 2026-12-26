// <copyright file="TimedBuffRelogPostgreSqlTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Threading;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.PlayerActions.ItemConsumeActions;
using HNMO.GameLogic.Views;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.EntityFramework;
using HNMO.Persistence.EntityFramework.Json;
using HNMO.Persistence.Initialization.Skills;
using HNMO.PlugIns;

/// <summary>
/// Timed buffs of consumed items (elixirs, seals, scrolls) against a real PostgreSQL database: a player uses the item
/// through the real <see cref="ItemConsumeAction"/>, leaves the game through <see cref="Player.RemoveFromGameAsync"/>
/// and enters it again, on the same server (a relog) and on a new server instance (a restart).
/// Set <c>HNMO_TEST_POSTGRES</c> to the connection string of a disposable PostgreSQL server, with a user which may create
/// databases, to run it. It creates a database with a unique name and drops it afterwards.
/// </summary>
[TestFixture]
[NonParallelizable]
internal class TimedBuffRelogPostgreSqlTests
{
    private readonly string _databaseName = "hnmo_timed_buffs_" + Guid.NewGuid().ToString("N");
    private IDisposable? _connectionSettings;
    private PersistenceContextProvider _contextProvider = null!;
    private GameConfiguration _configuration = null!;

    /// <summary>Creates the database with all migrations and the season 6 data with its test accounts.</summary>
    /// <returns>A task.</returns>
    [OneTimeSetUp]
    public async Task CreateDatabaseAsync()
    {
        var connectionString = Environment.GetEnvironmentVariable("HNMO_TEST_POSTGRES");
        if (string.IsNullOrEmpty(connectionString))
        {
            Assert.Ignore("Set HNMO_TEST_POSTGRES to run the PostgreSQL tests of the timed buffs.");
        }

        var server = new NpgsqlConnectionStringBuilder(connectionString);
        var databaseConnection = $"Server={server.Host};Port={server.Port};User Id={server.Username};Password={server.Password};Database={this._databaseName};Command Timeout=120;";
        this._connectionSettings = ConnectionConfigurator.UseTemporarily(new OneDatabaseSettingProvider(databaseConnection));

        if (!JsonConverterRegistry.Converters.OfType<LocalizedStringJsonConverter>().Any())
        {
            JsonConverterRegistry.RegisterConverter(new LocalizedStringJsonConverter());
        }

        if (!JsonConverterRegistry.Converters.OfType<BinaryAsHexJsonConverter>().Any())
        {
            JsonConverterRegistry.RegisterConverter(new BinaryAsHexJsonConverter());
        }

        var maintenance = new NpgsqlConnectionStringBuilder(connectionString) { Database = "postgres" };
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

        using var context = this._contextProvider.CreateNewContext();
        this._configuration = (await context.GetAsync<GameConfiguration>().ConfigureAwait(false)).Single();
    }

    /// <summary>Drops the database and brings back the previous connection settings.</summary>
    /// <returns>A task.</returns>
    [OneTimeTearDown]
    public async Task DropDatabaseAsync()
    {
        if (this._connectionSettings is null)
        {
            return;
        }

        try
        {
            NpgsqlConnection.ClearAllPools();
            await using var context = new EntityDataContext();
            await context.Database.EnsureDeletedAsync().ConfigureAwait(false);
        }
        finally
        {
            this._connectionSettings.Dispose();
        }
    }

    /// <summary>
    /// An Elixir of Strength (10 days, +50 strength) used before a logout is still active after the login, with its
    /// remaining time, and it still adds its strength.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task AnElixirIsKeptAcrossLogoutAndLoginAsync()
    {
        const string login = "test1";
        var gameContext = this.CreateGameContext(this._contextProvider);
        var player = await EnterAsync(gameContext, login).ConfigureAwait(false);
        var strengthBefore = player.Attributes![Stats.TotalStrength];

        await this.ConsumeAsync(player, 14, 78).ConfigureAwait(false);
        Assert.That(player.Attributes[Stats.TotalStrength], Is.EqualTo(strengthBefore + 50), "the elixir works before the logout");
        Assert.That(player.MagicEffectList.ContainsEffect((short)MagicEffectNumber.ElixirOfStrength), Is.True);

        await player.RemoveFromGameAsync().ConfigureAwait(false);

        var again = await EnterAsync(gameContext, login).ConfigureAwait(false);
        Assert.That(again.MagicEffectList.TryGetEffect((short)MagicEffectNumber.ElixirOfStrength, out var effect), Is.True, "the elixir is still active after the login");
        Assert.That(effect!.TimeLeft, Is.GreaterThan(TimeSpan.FromDays(10) - TimeSpan.FromMinutes(5)).And.LessThanOrEqualTo(TimeSpan.FromDays(10)));
        Assert.That(again.Attributes![Stats.TotalStrength], Is.EqualTo(strengthBefore + 50), "the elixir still adds its strength");
    }

    /// <summary>
    /// A Seal of Ascension (30 minutes) used before a server restart is active on the new server instance.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task ASealIsKeptAcrossAServerRestartAsync()
    {
        const string login = "test2";
        var gameContext = this.CreateGameContext(this._contextProvider);
        var player = await EnterAsync(gameContext, login).ConfigureAwait(false);

        await this.ConsumeAsync(player, 13, 43).ConfigureAwait(false);
        Assert.That(player.MagicEffectList.ContainsEffect((short)MagicEffectNumber.SealAscension), Is.True);
        await player.RemoveFromGameAsync().ConfigureAwait(false);

        var restartedProvider = new PersistenceContextProvider(new NullLoggerFactory(), null);
        var restartedContext = this.CreateGameContext(restartedProvider);
        var again = await EnterAsync(restartedContext, login).ConfigureAwait(false);
        Assert.That(again.MagicEffectList.TryGetEffect((short)MagicEffectNumber.SealAscension, out var effect), Is.True, "the seal is still active after the restart");
        Assert.That(effect!.TimeLeft, Is.GreaterThan(TimeSpan.FromMinutes(25)).And.LessThanOrEqualTo(TimeSpan.FromMinutes(30)));
    }

    /// <summary>
    /// A short skill buff (Greater Defense) is not kept across a logout, as in the classic game.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task AShortSkillBuffIsDroppedAtLogoutAsync()
    {
        const string login = "test3";
        var gameContext = this.CreateGameContext(this._contextProvider);
        var player = await EnterAsync(gameContext, login).ConfigureAwait(false);
        var definition = this._configuration.MagicEffects.Single(e => e.Number == (short)MagicEffectNumber.GreaterDefense);
        var boosts = definition.PowerUpDefinitions
            .Where(d => d.Boost is not null && d.TargetAttribute is not null)
            .Select(d => new MagicEffect.ElementWithTarget(new ConstantElement(10), d.TargetAttribute!))
            .ToArray();
        await player.MagicEffectList.AddEffectAsync(new MagicEffect(TimeSpan.FromMinutes(1), definition, boosts)).ConfigureAwait(false);
        Assert.That(player.MagicEffectList.ContainsEffect((short)MagicEffectNumber.GreaterDefense), Is.True);

        await player.RemoveFromGameAsync().ConfigureAwait(false);

        var again = await EnterAsync(gameContext, login).ConfigureAwait(false);
        Assert.That(again.MagicEffectList.ContainsEffect((short)MagicEffectNumber.GreaterDefense), Is.False, "a skill buff ends at the logout");
        Assert.That(await this.ReadRowsAsync(login).ConfigureAwait(false), Is.Empty, "nothing is saved for a skill buff");
    }

    /// <summary>
    /// The end of a kept effect is an absolute time: logging out and in again, also on restarted servers, neither adds
    /// the effect a second time nor extends it, and the database holds one row for it.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task RelogsAndRestartsNeitherDuplicateNorExtendTheEffectAsync()
    {
        const string login = "test4";
        var player = await EnterAsync(this.CreateGameContext(this._contextProvider), login).ConfigureAwait(false);
        await this.ConsumeAsync(player, 14, 79).ConfigureAwait(false); // Elixir of Agility
        await player.RemoveFromGameAsync().ConfigureAwait(false);
        var savedEnd = (await this.ReadRowsAsync(login).ConfigureAwait(false)).Single().ExpiresAtUtc.AsUtc();

        for (var round = 0; round < 3; round++)
        {
            var provider = round == 0 ? this._contextProvider : new PersistenceContextProvider(new NullLoggerFactory(), null);
            var again = await EnterAsync(this.CreateGameContext(provider), login).ConfigureAwait(false);
            Assert.That(again.MagicEffectList.GetActiveEffectsSnapshot().Count(e => e.Id == (short)MagicEffectNumber.ElixirOfAgility), Is.EqualTo(1), "one effect");
            Assert.That(again.MagicEffectList.TryGetEffect((short)MagicEffectNumber.ElixirOfAgility, out var effect), Is.True);
            Assert.That(DateTime.UtcNow + effect!.TimeLeft, Is.EqualTo(savedEnd).Within(TimeSpan.FromSeconds(2)), "the same end as when it was used");

            Assert.That(await again.SaveProgressAsync().ConfigureAwait(false), Is.True);
            await again.RemoveFromGameAsync().ConfigureAwait(false);
            var rows = await this.ReadRowsAsync(login).ConfigureAwait(false);
            Assert.That(rows, Has.Count.EqualTo(1), "one row");
            Assert.That(rows[0].ExpiresAtUtc.AsUtc(), Is.EqualTo(savedEnd).Within(TimeSpan.FromSeconds(2)), "the saved end doesn't move");
        }
    }

    /// <summary>
    /// Two sessions of the same character which enter the world at the same time (a reconnect racing a stale session)
    /// each get the effect once, with the saved end, and the database keeps one row after both saved.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task TwoSessionsOfTheCharacterKeepOneRowAsync()
    {
        const string login = "test5";
        var player = await EnterAsync(this.CreateGameContext(this._contextProvider), login).ConfigureAwait(false);
        await this.ConsumeAsync(player, 14, 80).ConfigureAwait(false); // Elixir of Health (vitality)
        await player.RemoveFromGameAsync().ConfigureAwait(false);
        var savedEnd = (await this.ReadRowsAsync(login).ConfigureAwait(false)).Single().ExpiresAtUtc.AsUtc();

        var first = await EnterAsync(this.CreateGameContext(this._contextProvider), login).ConfigureAwait(false);
        var second = await EnterAsync(this.CreateGameContext(new PersistenceContextProvider(new NullLoggerFactory(), null)), login).ConfigureAwait(false);
        foreach (var session in new[] { first, second })
        {
            Assert.That(session.MagicEffectList.GetActiveEffectsSnapshot().Count(e => e.Id == (short)MagicEffectNumber.ElixirOfVitality), Is.EqualTo(1));
        }

        await first.RemoveFromGameAsync().ConfigureAwait(false);
        await second.RemoveFromGameAsync().ConfigureAwait(false);
        var rows = await this.ReadRowsAsync(login).ConfigureAwait(false);
        Assert.That(rows, Has.Count.EqualTo(1));
        Assert.That(rows[0].ExpiresAtUtc.AsUtc(), Is.EqualTo(savedEnd).Within(TimeSpan.FromSeconds(2)));
    }

    /// <summary>
    /// An effect whose time ran out while the character was offline isn't given back, and its row is removed.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task AnEffectWhichEndedWhileOfflineIsDroppedAsync()
    {
        const string login = "test6";
        var player = await EnterAsync(this.CreateGameContext(this._contextProvider), login).ConfigureAwait(false);
        await this.ConsumeAsync(player, 14, 72).ConfigureAwait(false); // Scroll of Quickness, 30 minutes
        await player.RemoveFromGameAsync().ConfigureAwait(false);
        Assert.That(await this.ReadRowsAsync(login).ConfigureAwait(false), Has.Count.EqualTo(1));

        // 31 minutes later: the server's clock moved on while the character was offline.
        await using (var connection = new NpgsqlConnection(this.DatabaseConnectionString))
        {
            await connection.OpenAsync().ConfigureAwait(false);
            await using var command = connection.CreateCommand();
            command.CommandText = "UPDATE data.\"CharacterTimedEffect\" SET \"ExpiresAtUtc\" = \"ExpiresAtUtc\" - interval '31 minutes'";
            Assert.That(await command.ExecuteNonQueryAsync().ConfigureAwait(false), Is.GreaterThanOrEqualTo(1));
        }

        var again = await EnterAsync(this.CreateGameContext(new PersistenceContextProvider(new NullLoggerFactory(), null)), login).ConfigureAwait(false);
        Assert.That(again.MagicEffectList.ContainsEffect((short)MagicEffectNumber.ScrollOfQuickness), Is.False, "it ended while offline");
        Assert.That(await again.SaveProgressAsync().ConfigureAwait(false), Is.True);
        Assert.That(await this.ReadRowsAsync(login).ConfigureAwait(false), Is.Empty, "its row is gone");
    }

    /// <summary>
    /// An effect which was replaced while online (a second seal of the same kind) leaves only the row of the new one.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task AReplacedSealLeavesOnlyTheNewRowAsync()
    {
        const string login = "test7";
        var player = await EnterAsync(this.CreateGameContext(this._contextProvider), login).ConfigureAwait(false);
        await this.ConsumeAsync(player, 13, 43).ConfigureAwait(false); // Seal of Ascension
        Assert.That(await player.SaveProgressAsync().ConfigureAwait(false), Is.True);
        await this.ConsumeAsync(player, 13, 44).ConfigureAwait(false); // Seal of Wealth replaces it
        await player.RemoveFromGameAsync().ConfigureAwait(false);

        var rows = await this.ReadRowsAsync(login).ConfigureAwait(false);
        Assert.That(rows.Select(r => r.EffectNumber), Is.EqualTo(new[] { (short)MagicEffectNumber.SealWealth }));

        var again = await EnterAsync(this.CreateGameContext(this._contextProvider), login).ConfigureAwait(false);
        Assert.That(again.MagicEffectList.ContainsEffect((short)MagicEffectNumber.SealWealth), Is.True);
        Assert.That(again.MagicEffectList.ContainsEffect((short)MagicEffectNumber.SealAscension), Is.False);
    }

    /// <summary>
    /// An effect which ends later than one period of the effect timer (int.MaxValue ms, about 24.8 days) keeps its saved
    /// end over relogs: it was cut to 24.8 days when it was given back, and the next save wrote that shorter end.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task AnEffectOfFortyDaysKeepsItsEndOverRelogsAsync()
    {
        const string login = "test8";
        var player = await EnterAsync(this.CreateGameContext(this._contextProvider), login).ConfigureAwait(false);
        await this.ConsumeAsync(player, 14, 78).ConfigureAwait(false); // Elixir of Strength, 10 days
        await player.RemoveFromGameAsync().ConfigureAwait(false);
        var end = DateTime.UtcNow.AddDays(40);
        await this.SetEndAsync(login, end).ConfigureAwait(false);

        for (var relog = 0; relog < 2; relog++)
        {
            var again = await EnterAsync(this.CreateGameContext(new PersistenceContextProvider(new NullLoggerFactory(), null)), login).ConfigureAwait(false);
            Assert.That(again.MagicEffectList.TryGetEffect((short)MagicEffectNumber.ElixirOfStrength, out var effect), Is.True);
            Assert.That(DateTime.UtcNow + effect!.TimeLeft, Is.EqualTo(end).Within(TimeSpan.FromSeconds(5)), "the whole 40 days");
            Assert.That(await again.SaveProgressAsync().ConfigureAwait(false), Is.True);
            await again.RemoveFromGameAsync().ConfigureAwait(false);
            var row = (await this.ReadRowsAsync(login).ConfigureAwait(false)).Single();
            Assert.That(row.ExpiresAtUtc.AsUtc(), Is.EqualTo(end).Within(TimeSpan.FromSeconds(5)), $"still 40 days after relog {relog + 1}");
        }
    }

    /// <summary>
    /// An end in the hour which happens twice when the clocks go back (its first occurrence, in daylight saving time) is
    /// read back as the same instant, although the loaded account has it as local time. It needs a local time zone of
    /// this process with daylight saving time: where the machine's zone has none (the CI runners are in UTC), the test
    /// runs in Sydney's zone (<see cref="LocalTimeZoneScope"/>). The database session's zone doesn't matter: PostgreSQL
    /// gives the time with its offset.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task AnEndInTheRepeatedHourOfTheFallBackIsReadExactlyAsync()
    {
        using var zone = FirstOccurrenceInARepeatedHour(TimeZoneInfo.Local, DateTime.UtcNow) is null
            ? LocalTimeZoneScope.Use(LocalTimeZoneScope.Sydney())
            : null;
        var end = FirstOccurrenceInARepeatedHour(TimeZoneInfo.Local, DateTime.UtcNow)
            ?? throw new InvalidOperationException($"The local zone {TimeZoneInfo.Local.Id} has no repeated hour.");
        TestContext.Out.WriteLine($"Local zone {TimeZoneInfo.Local.Id}; the end is {end:O} (UTC), {end.ToLocalTime():yyyy-MM-dd HH:mm} local, the first of the two.");

        var local = end.ToLocalTime();
        Assert.That(TimeZoneInfo.Local.IsAmbiguousTime(local), Is.True, "the end is in the repeated hour");
        Assert.That(TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(local, DateTimeKind.Unspecified), TimeZoneInfo.Local), Is.Not.EqualTo(end), "a conversion without the occurrence would be wrong");

        const string login = "test9";
        var player = await EnterAsync(this.CreateGameContext(this._contextProvider), login).ConfigureAwait(false);
        await this.ConsumeAsync(player, 14, 78).ConfigureAwait(false); // Elixir of Strength
        await player.RemoveFromGameAsync().ConfigureAwait(false);
        await this.SetEndAsync(login, end).ConfigureAwait(false);

        var again = await EnterAsync(this.CreateGameContext(new PersistenceContextProvider(new NullLoggerFactory(), null)), login).ConfigureAwait(false);
        Assert.That(again.MagicEffectList.TryGetEffect((short)MagicEffectNumber.ElixirOfStrength, out var effect), Is.True);
        Assert.That(DateTime.UtcNow + effect!.TimeLeft, Is.EqualTo(end).Within(TimeSpan.FromSeconds(5)), "not an hour off");
        Assert.That(await again.SaveProgressAsync().ConfigureAwait(false), Is.True);
        await again.RemoveFromGameAsync().ConfigureAwait(false);
        Assert.That((await this.ReadRowsAsync(login).ConfigureAwait(false)).Single().ExpiresAtUtc.AsUtc(), Is.EqualTo(end).Within(TimeSpan.FromSeconds(5)), "and saved again unchanged");
    }

    /// <summary>
    /// Food buffs (e.g. Cherry Blossom Wine) survive logout with remaining duration, and compatible categories
    /// (food buff, seal, elixir) coexist while same-category replacement only replaces its own category.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task FoodBuffsSurviveLogoutAndEnforceCategoryExclusivityAsync()
    {
        const string login = "test10";
        await this.EnsureAccountAsync(login).ConfigureAwait(false);
        var player = await EnterAsync(this.CreateGameContext(this._contextProvider), login).ConfigureAwait(false);
        await this.ConsumeAsync(player, 14, 85).ConfigureAwait(false); // Cherry Blossom Wine
        await this.ConsumeAsync(player, 13, 43).ConfigureAwait(false); // Seal of Ascension
        await this.ConsumeAsync(player, 14, 78).ConfigureAwait(false); // Elixir of Strength
        await player.RemoveFromGameAsync().ConfigureAwait(false);

        var rowsAfterFirstRelog = await this.ReadRowsAsync(login).ConfigureAwait(false);
        Assert.That(rowsAfterFirstRelog, Has.Count.EqualTo(3), "food buff, seal, and elixir all survive logout");
        var wineExpiryAfterFirst = rowsAfterFirstRelog.Single(r => r.EffectNumber == (short)MagicEffectNumber.CherryBlossomWine).ExpiresAtUtc.AsUtc();

        var again = await EnterAsync(this.CreateGameContext(new PersistenceContextProvider(new NullLoggerFactory(), null)), login).ConfigureAwait(false);
        Assert.That(again.MagicEffectList.ContainsEffect((short)MagicEffectNumber.CherryBlossomWine), Is.True);
        Assert.That(again.MagicEffectList.ContainsEffect((short)MagicEffectNumber.SealAscension), Is.True);
        Assert.That(again.MagicEffectList.ContainsEffect((short)MagicEffectNumber.ElixirOfStrength), Is.True);
        Assert.That(again.MagicEffectList.TryGetEffect((short)MagicEffectNumber.CherryBlossomWine, out var wineEffect), Is.True);
        Assert.That(DateTime.UtcNow + wineEffect!.TimeLeft, Is.EqualTo(wineExpiryAfterFirst).Within(TimeSpan.FromSeconds(2)), "food buff expiry survives relog");

        // Replacing Seal of Ascension with Seal of Wealth must keep Cherry Blossom Wine and Elixir of Strength.
        await this.ConsumeAsync(again, 13, 44).ConfigureAwait(false);
        Assert.That(again.MagicEffectList.ContainsEffect((short)MagicEffectNumber.SealAscension), Is.False, "old seal replaced immediately");
        Assert.That(again.MagicEffectList.ContainsEffect((short)MagicEffectNumber.SealWealth), Is.True);

        // Replacing Cherry Blossom Wine with Cherry Blossom Rice Cake must replace only the food buff.
        await this.ConsumeAsync(again, 14, 86).ConfigureAwait(false);
        Assert.That(again.MagicEffectList.ContainsEffect((short)MagicEffectNumber.CherryBlossomWine), Is.False, "old food buff replaced immediately");
        Assert.That(again.MagicEffectList.ContainsEffect((short)MagicEffectNumber.CherryBlossomRiceCake), Is.True);

        await again.RemoveFromGameAsync().ConfigureAwait(false);

        var rowsAfterReplace = await this.ReadRowsAsync(login).ConfigureAwait(false);
        Assert.That(rowsAfterReplace, Has.Count.EqualTo(3));
        Assert.That(rowsAfterReplace.Select(r => r.EffectNumber), Is.EquivalentTo(new[]
        {
            (short)MagicEffectNumber.CherryBlossomRiceCake,
            (short)MagicEffectNumber.SealWealth,
            (short)MagicEffectNumber.ElixirOfStrength,
        }));
    }

    /// <summary>
    /// The end of a time-limited item is saved with the item. It runs while the character is offline: after a restart,
    /// the item which ended meanwhile is gone, also from the database, and the other one keeps its exact end.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task ATimeLimitedItemEndsWhileOfflineAsync()
    {
        const string login = "test13";
        await this.EnsureAccountAsync(login).ConfigureAwait(false);
        var player = await EnterAsync(this.CreateGameContext(this._contextProvider), login).ConfigureAwait(false);
        var short1 = await AddTimedPetAsync(player, 0, DateTime.UtcNow.AddDays(1)).ConfigureAwait(false);
        var longEnd = DateTime.UtcNow.AddDays(7);
        await AddTimedPetAsync(player, 1, longEnd).ConfigureAwait(false);
        await player.RemoveFromGameAsync().ConfigureAwait(false);

        // Two days later.
        await using (var connection = new NpgsqlConnection(this.DatabaseConnectionString))
        {
            await connection.OpenAsync().ConfigureAwait(false);
            await using var command = connection.CreateCommand();
            command.CommandText = "UPDATE data.\"Item\" SET \"ExpiresAtUtc\" = \"ExpiresAtUtc\" - interval '2 days' WHERE \"ExpiresAtUtc\" IS NOT NULL";
            Assert.That(await command.ExecuteNonQueryAsync().ConfigureAwait(false), Is.EqualTo(2));
        }

        for (var round = 0; round < 2; round++)
        {
            var again = await EnterAsync(this.CreateGameContext(new PersistenceContextProvider(new NullLoggerFactory(), null)), login).ConfigureAwait(false);
            var timed = again.Inventory!.Items.Where(i => i.IsTimeLimited()).ToList();
            Assert.That(timed.Select(i => i.Definition!.Number), Is.EqualTo(new short[] { 1 }), "the item which ended is gone");
            Assert.That(timed[0].GetExpiryUtc(), Is.EqualTo(longEnd.AddDays(-2)).Within(TimeSpan.FromSeconds(1)), "no more and no less time");
            await again.RemoveFromGameAsync().ConfigureAwait(false);
        }

        await using (var connection = new NpgsqlConnection(this.DatabaseConnectionString))
        {
            await connection.OpenAsync().ConfigureAwait(false);
            await using var command = connection.CreateCommand();
            command.CommandText = "SELECT count(*) FROM data.\"Item\" WHERE \"Id\" = @id";
            command.Parameters.AddWithValue("id", short1);
            Assert.That(await command.ExecuteScalarAsync().ConfigureAwait(false), Is.EqualTo(0L), "and its row is deleted");
        }
    }

    /// <summary>A boost bought in the cash shop is still a bought one after a restart, with its end.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task ABoughtBoostStaysABoughtOneAsync()
    {
        const string login = "test14";
        await this.EnsureAccountAsync(login).ConfigureAwait(false);
        var player = await EnterAsync(this.CreateGameContext(this._contextProvider), login).ConfigureAwait(false);
        var product = new Persistence.BasicModel.CashShopProduct
        {
            ItemDefinition = player.GameContext.Configuration.Items.Single(i => i.Group == 13 && i.Number == 43),
            Duration = TimeSpan.FromDays(30),
            Quantity = 1,
        };
        Assert.That(await new HNMO.GameLogic.CashShop.TimedEffectProductDelivery().DeliverAsync(player, product).ConfigureAwait(false), Is.EqualTo(HNMO.GameLogic.Views.CashShop.CashShopUseResult.Success));
        var end = DateTime.UtcNow.AddDays(30);
        await player.RemoveFromGameAsync().ConfigureAwait(false);

        var again = await EnterAsync(this.CreateGameContext(new PersistenceContextProvider(new NullLoggerFactory(), null)), login).ConfigureAwait(false);
        Assert.That(again.MagicEffectList.TryGetEffect((short)MagicEffectNumber.SealAscension, out var effect), Is.True);
        Assert.That(effect!.IsPurchased, Is.True);
        Assert.That(DateTime.UtcNow + effect.TimeLeft, Is.EqualTo(end).Within(TimeSpan.FromSeconds(5)));
    }

    /// <summary>
    /// A crash/failed save after consuming a replacement seal leaves PostgreSQL with the pre-consume item and
    /// pre-consume buff state (no item lost without buff, no free buff).
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task FailedSaveAfterConsumeLeavesItemAndPriorBuffConsistentOnRelogAsync()
    {
        const string login = "test11";
        await this.EnsureAccountAsync(login).ConfigureAwait(false);
        var player = await EnterAsync(this.CreateGameContext(this._contextProvider), login).ConfigureAwait(false);
        await this.ConsumeAsync(player, 13, 43).ConfigureAwait(false); // Seal of Ascension
        var wealthDef = player.GameContext.Configuration.Items.First(i => i.Group == 13 && i.Number == 44);
        var wealthItem = player.PersistenceContext.CreateNew<Item>();
        wealthItem.Definition = wealthDef;
        wealthItem.Durability = 1;
        var slot = player.Inventory!.CheckInvSpace(wealthItem) ?? throw new InvalidOperationException("no free slot");
        await player.Inventory.AddItemAsync(slot, wealthItem).ConfigureAwait(false);
        Assert.That(await player.SaveProgressAsync().ConfigureAwait(false), Is.True);

        // Simulate crash/failed commit before SaveChangesAsync completes.
        K4Trace.SaveNotDoneContext.Install(player, () => true);
        await new ItemConsumeAction().HandleConsumeRequestAsync(player, slot, slot, FruitUsage.Undefined).ConfigureAwait(false);
        Assert.That(player.MagicEffectList.ContainsEffect((short)MagicEffectNumber.SealWealth), Is.True, "in-memory effect applied on consume");
        Assert.That(player.Inventory!.Items.Any(i => i.Definition?.Group == 13 && i.Definition?.Number == 44), Is.False, "item consumed from in-memory inventory before save");
        Assert.That(await player.SaveProgressAsync().ConfigureAwait(false), Is.False);

        // Relog from a fresh context: PostgreSQL still has Seal of Ascension and the unconsumed Seal of Wealth item.
        var fresh = await EnterAsync(this.CreateGameContext(new PersistenceContextProvider(new NullLoggerFactory(), null)), login).ConfigureAwait(false);
        Assert.That(fresh.MagicEffectList.ContainsEffect((short)MagicEffectNumber.SealAscension), Is.True);
        Assert.That(fresh.MagicEffectList.ContainsEffect((short)MagicEffectNumber.SealWealth), Is.False);
        Assert.That(fresh.Inventory!.Items.Any(i => i.Definition?.Group == 13 && i.Definition?.Number == 44), Is.True);
        var rows = await this.ReadRowsAsync(login).ConfigureAwait(false);
        Assert.That(rows.Select(r => r.EffectNumber), Is.EqualTo(new[] { (short)MagicEffectNumber.SealAscension }));
    }

    /// <summary>
    /// When a second session replaces a persisted buff and commits, a stale first session consuming a different seal
    /// and saving/logging out cannot overwrite the newer committed buff state or leave two seals in PostgreSQL.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task StaleSessionDoesNotOverwriteNewerCommittedBuffAsync()
    {
        const string login = "test12";
        await this.EnsureAccountAsync(login).ConfigureAwait(false);
        var initial = await EnterAsync(this.CreateGameContext(this._contextProvider), login).ConfigureAwait(false);
        await this.ConsumeAsync(initial, 13, 43).ConfigureAwait(false); // Seal of Ascension
        await initial.RemoveFromGameAsync().ConfigureAwait(false);

        var staleSession = await EnterAsync(this.CreateGameContext(this._contextProvider), login).ConfigureAwait(false);
        var newerSession = await EnterAsync(this.CreateGameContext(new PersistenceContextProvider(new NullLoggerFactory(), null)), login).ConfigureAwait(false);

        // Newer session replaces Seal of Ascension with Seal of Wealth and commits.
        await this.ConsumeAsync(newerSession, 13, 44).ConfigureAwait(false);
        await newerSession.RemoveFromGameAsync().ConfigureAwait(false);

        // Stale session (still holding deleted Seal of Ascension row) consumes Seal of Sustenance so its save really writes.
        // EF concurrency must reject the stale save rather than erasing Seal of Wealth or saving two seals.
        await this.ConsumeAsync(staleSession, 13, 45).ConfigureAwait(false);
        Assert.ThrowsAsync<PersistenceConflictException>(async () => await staleSession.SaveProgressAsync().ConfigureAwait(false));

        var rows = await this.ReadRowsAsync(login).ConfigureAwait(false);
        Assert.That(rows, Has.Count.EqualTo(1), "only one seal row may exist in PostgreSQL");
        Assert.That(rows.Select(r => r.EffectNumber), Is.EqualTo(new[] { (short)MagicEffectNumber.SealWealth }));
    }

    // The middle of the first occurrence of the next repeated local hour (the clocks go back) within two years, as UTC.
    private static DateTime? FirstOccurrenceInARepeatedHour(TimeZoneInfo zone, DateTime utcNow)
    {
        var start = new DateTime(utcNow.Year, utcNow.Month, utcNow.Day, utcNow.Hour, 0, 0, DateTimeKind.Utc).AddHours(1);
        for (var instant = start; instant < utcNow.AddYears(2); instant = instant.AddMinutes(30))
        {
            var local = TimeZoneInfo.ConvertTimeFromUtc(instant, zone);
            if (zone.IsAmbiguousTime(local) && zone.IsDaylightSavingTime(new DateTimeOffset(instant)) && zone.IsAmbiguousTime(local.AddMinutes(-30)))
            {
                return instant;
            }
        }

        return null;
    }

    // Moves the saved end of the character's only kept effect.
    private async Task SetEndAsync(string login, DateTime end)
    {
        Assert.That(await this.ReadRowsAsync(login).ConfigureAwait(false), Has.Count.EqualTo(1));
        await using var connection = new NpgsqlConnection(this.DatabaseConnectionString);
        await connection.OpenAsync().ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            UPDATE data."CharacterTimedEffect" e SET "ExpiresAtUtc" = @end
            FROM data."Character" c JOIN data."Account" a ON a."Id" = c."AccountId"
            WHERE e."CharacterId" = c."Id" AND a."LoginName" = @login
            """;
        command.Parameters.AddWithValue("end", NpgsqlTypes.NpgsqlDbType.TimestampTz, end);
        command.Parameters.AddWithValue("login", login);
        Assert.That(await command.ExecuteNonQueryAsync().ConfigureAwait(false), Is.EqualTo(1));
    }

    private string DatabaseConnectionString
    {
        get
        {
            var server = new NpgsqlConnectionStringBuilder(Environment.GetEnvironmentVariable("HNMO_TEST_POSTGRES"));
            server.Database = this._databaseName;
            return server.ConnectionString;
        }
    }

    // What a fresh context (a restart) reads of the character's kept effects.
    private async Task<IReadOnlyList<CharacterTimedEffect>> ReadRowsAsync(string login)
    {
        using var context = this._contextProvider.CreateNewPlayerContext(this._configuration);
        var account = await context.GetAccountByLoginNameAsync(login).ConfigureAwait(false);
        return account!.Characters.OrderBy(c => c.CharacterSlot).First().TimedEffects.ToList();
    }

    private async Task EnsureAccountAsync(string login)
    {
        using var context = this._contextProvider.CreateNewPlayerContext(this._configuration);
        if (await context.GetAccountByLoginNameAsync(login).ConfigureAwait(false) is not null)
        {
            return;
        }

        var template = await context.GetAccountByLoginNameAsync("test0").ConfigureAwait(false)
            ?? throw new InvalidOperationException("Expected seeded test0 account.");
        var templateCharacter = template.Characters.OrderBy(c => c.CharacterSlot).First();
        var account = context.CreateNew<Account>();
        account.LoginName = login;
        account.PasswordHash = template.PasswordHash;
        account.State = template.State;
        account.Vault = context.CreateNew<ItemStorage>();

        var character = context.CreateNew<Character>();
        character.Name = login;
        character.CharacterSlot = 0;
        character.CreateDate = DateTime.UtcNow.AddDays(-30);
        character.CharacterClass = templateCharacter.CharacterClass;
        character.CurrentMap = templateCharacter.CurrentMap;
        character.PositionX = templateCharacter.PositionX;
        character.PositionY = templateCharacter.PositionY;
        character.Inventory = context.CreateNew<ItemStorage>();
        foreach (var stat in templateCharacter.Attributes)
        {
            // Keep copied characters above OnboardingConfiguration.NewCharacterMaxLevel (10), matching test1..test9,
            // so timed-buff tests start from an empty inventory and without starter-kit buffs.
            var value = stat.Definition == Stats.Level ? Math.Max(stat.Value, 11f) : stat.Value;
            var copy = context.CreateNew<StatAttribute>(stat.Definition, value);
            character.Attributes.Add(copy);
        }

        account.Characters.Add(character);
        await context.SaveChangesAsync().ConfigureAwait(false);
    }

    private static async Task<Guid> AddTimedPetAsync(Player player, short number, DateTime end)
    {
        var pet = player.PersistenceContext.CreateNew<Item>();
        pet.Definition = player.GameContext.Configuration.Items.Single(i => i.Group == 13 && i.Number == number);
        pet.Durability = 1;
        pet.ExpiresAtUtc = end;
        var slot = player.Inventory!.CheckInvSpace(pet) ?? throw new InvalidOperationException("no free slot");
        await player.Inventory.AddItemAsync(slot, pet).ConfigureAwait(false);
        return pet.GetId();
    }

    private static async Task<Player> EnterAsync(IGameContext gameContext, string login)
    {
        var player = new TestPlayer(gameContext);
        player.Account = await player.PersistenceContext.GetAccountByLoginNameAsync(login).ConfigureAwait(false);
        await player.PlayerState.TryAdvanceToAsync(PlayerState.LoginScreen).ConfigureAwait(false);
        await player.PlayerState.TryAdvanceToAsync(PlayerState.Authenticated).ConfigureAwait(false);
        await player.PlayerState.TryAdvanceToAsync(PlayerState.CharacterSelection).ConfigureAwait(false);
        await player.SetSelectedCharacterAsync(player.Account!.Characters.OrderBy(c => c.CharacterSlot).First()).ConfigureAwait(false);
        await player.PlayerState.TryAdvanceToAsync(PlayerState.EnteredWorld).ConfigureAwait(false);
        return player;
    }

    private GameContext CreateGameContext(PersistenceContextProvider provider)
    {
        var mapInitializer = new MapInitializer(this._configuration, new NullLogger<MapInitializer>(), NullDropGenerator.Instance, null);
        var plugInManager = new PlugInManager([], new NullLoggerFactory(), null, null);
        var gameContext = new GameContext(this._configuration, provider, mapInitializer, new NullLoggerFactory(), plugInManager, NullDropGenerator.Instance, new ConfigurationChangeMediator());
        mapInitializer.PlugInManager = gameContext.PlugInManager;
        mapInitializer.PathFinderPool = gameContext.PathFinderPool;
        return gameContext;
    }

    private async Task ConsumeAsync(Player player, byte group, short number)
    {
        var item = player.PersistenceContext.CreateNew<Item>();
        item.Definition = this._configuration.Items.Single(i => i.Group == group && i.Number == number);
        item.Durability = 1;
        var slot = player.Inventory!.CheckInvSpace(item) ?? throw new InvalidOperationException("no free slot");
        Assert.That(await player.Inventory.AddItemAsync(slot, item).ConfigureAwait(false), Is.True);
        await new ItemConsumeAction().HandleConsumeRequestAsync(player, slot, slot, FruitUsage.Undefined).ConfigureAwait(false);
        Assert.That(player.Inventory.GetItem(slot), Is.Null, "the item was used up");
    }

    private sealed class TestPlayer : Player
    {
        public TestPlayer(IGameContext gameContext)
            : base(gameContext)
        {
        }

        protected override ICustomPlugInContainer<IViewPlugIn> CreateViewPlugInContainer() => new MockViewPlugInContainer();
    }

    private sealed class OneDatabaseSettingProvider : IDatabaseConnectionSettingProvider
    {
        private readonly string _connectionString;

        public OneDatabaseSettingProvider(string connectionString)
        {
            this._connectionString = connectionString;
        }

        public Task? Initialization => null;

        public Task InitializeAsync(CancellationToken cancellationToken)
            => cancellationToken.IsCancellationRequested ? Task.FromCanceled(cancellationToken) : Task.CompletedTask;

        public ConnectionSetting GetConnectionSetting<TContextType>()
            where TContextType : DbContext
            => this.GetConnectionSetting(typeof(TContextType));

        public ConnectionSetting GetConnectionSetting(Type contextType)
            => new() { ContextTypeName = contextType.FullName, ConnectionString = this._connectionString, DatabaseEngine = DatabaseEngine.Npgsql };
    }
}

/// <summary>
/// Helpers for the times which a fresh context reads.
/// </summary>
internal static class TimedBuffTestTimes
{
    /// <summary>
    /// Returns the time as UTC; the JSON of a loaded account has the times with the offset of the database session.
    /// </summary>
    /// <param name="value">The time.</param>
    /// <returns>The time as UTC.</returns>
    public static DateTime AsUtc(this DateTime value) => value.Kind == DateTimeKind.Local ? value.ToUniversalTime() : DateTime.SpecifyKind(value, DateTimeKind.Utc);
}
