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
