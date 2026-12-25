// <copyright file="ConnectionTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework.Tests;

using System.IO;
using HNMO.Interfaces;
using HNMO.Persistence.EntityFramework.AdminAuth;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;

/// <summary>Tests the connections of the contexts (CONN-01 to CONN-24).</summary>
[TestFixture]
[NonParallelizable]
public class ConnectionTests
{
    private const string PlainConnection = "Host=127.0.0.1;Database=hnmo";

    private static readonly Type[] ContextTypes =
    [
        typeof(EntityDataContext), typeof(TypedContext), typeof(AdminPanelContext), typeof(AccountContext),
        typeof(TradeContext), typeof(ConfigurationContext), typeof(GuildContext), typeof(FriendContext),
    ];

    /// <summary>CONN-01 to CONN-04.</summary>
    /// <param name="season">The input.</param>
    /// <param name="expected">The realm.</param>
    /// <param name="isPrimary">Whether it's the first one.</param>
    [TestCase(null, "s6", true)]
    [TestCase("", "s6", true)]
    [TestCase("  S9 ", "s9", false)]
    [TestCase("ARENA", "arena", false)]
    [TestCase("Classic", "classic", false)]
    public void RealmIsNormalized(string? season, string expected, bool isPrimary)
    {
        Assert.That((HnmoSeasonInstance.Normalize(season), HnmoSeasonInstance.IsPrimary(season)), Is.EqualTo((expected, isPrimary)));
        Assert.That(() => HnmoSeasonInstance.Normalize("s7"), Throws.ArgumentException);
    }

    /// <summary>CONN-05 to CONN-10.</summary>
    /// <param name="season">The realm.</param>
    /// <param name="database">The database of the first realm.</param>
    /// <param name="expected">The database of the realm.</param>
    [TestCase("s6", "hnmo", "hnmo")]
    [TestCase("s9", "hnmo", "hnmo_s9")]
    [TestCase("arena", "hnmo", "hnmo_arena")]
    [TestCase("classic", "hnmo", "hnmo_classic")]
    [TestCase("s9", "hnmo_s9", "hnmo_s9")]
    public void RealmHasItsDatabase(string season, string database, string expected)
    {
        Assert.That(HnmoSeasonInstance.DatabaseNameFor(season, database), Is.EqualTo(expected));
        Assert.That(HnmoSeasonInstance.SharedDatabaseName(expected), Is.EqualTo("hnmo"));
    }

    /// <summary>CONN-11 and the logins of CONN-12, with the file which is shipped.</summary>
    /// <param name="season">The realm.</param>
    /// <param name="database">Its database.</param>
    /// <returns>The task.</returns>
    [TestCase("s6", "hnmo")]
    [TestCase("s9", "hnmo_s9")]
    [TestCase("classic", "hnmo_classic")]
    public async Task ShippedFileHasAllConnectionsAsync(string season, string database)
    {
        using var environment = new TestEnvironment();
        var provider = new ConfigFileDatabaseConnectionStringProvider(season: season);
        Assert.That(() => provider.GetConnectionSetting(typeof(AccountContext)), Throws.InvalidOperationException);
        await provider.InitializeAsync().ConfigureAwait(false);
        foreach (var type in ContextTypes)
        {
            Assert.That(Parse(provider, type).Database, Is.EqualTo(type == typeof(AdminPanelContext) ? "hnmo" : database), type.Name);
        }

        Assert.That(() => provider.GetConnectionSetting(typeof(DbContext)), Throws.InvalidOperationException);
        using var usage = ConnectionConfigurator.UseTemporarily(provider);
        (DatabaseRole Role, Type Type, string Name)[] roles =
        [
            (DatabaseRole.Admin, typeof(EntityDataContext), "postgres"),
            (DatabaseRole.Configuration, typeof(ConfigurationContext), "config"),
            (DatabaseRole.Account, typeof(AccountContext), "account"),
            (DatabaseRole.Guild, typeof(GuildContext), "guild"),
            (DatabaseRole.Friend, typeof(FriendContext), "friend"),
        ];
        Assert.That(roles.Select(x => (x.Role, ConnectionConfigurator.GetContextTypeOfRole(x.Role), ConnectionConfigurator.GetRoleName(x.Role))), Is.EqualTo(roles));
        Assert.That(ConnectionConfigurator.GetRolePassword(DatabaseRole.Guild), Is.EqualTo(Parse(provider, typeof(GuildContext)).Password).And.Not.Empty);
        Assert.That(Parse(provider, typeof(TradeContext)).Username, Is.EqualTo("account"));
        Assert.That(() => ConnectionConfigurator.GetContextTypeOfRole((DatabaseRole)9), Throws.InstanceOf<ArgumentOutOfRangeException>());
    }

    /// <summary>CONN-13.</summary>
    [Test]
    public void TypedContextsShareTheirConnection()
    {
        Type[] types = [typeof(CastleSiegeDataTypedContext), typeof(PlugInConfigurationTypedContext), typeof(TradeContext)];
        Assert.That(types.Select(ConnectionConfigurator.GetSettingType), Is.EqualTo(new[] { typeof(TypedContext), typeof(TypedContext), typeof(TradeContext) }));
    }

    /// <summary>CONN-14 and CONN-15.</summary>
    /// <param name="programCount">The number of programs.</param>
    /// <param name="isPrimary">Whether it's the first realm.</param>
    /// <param name="expected">The sizes in the order of the contexts.</param>
    [TestCase(1, true, new[] { 30, 30, 30, 20, 20, 5, 5, 5 })]
    [TestCase(3, true, new[] { 30, 30, 30, 20, 20, 5, 5, 5 })]
    [TestCase(3, false, new[] { 30, 30, 5, 20, 20, 5, 5, 5 })]
    [TestCase(4, true, new[] { 20, 20, 20, 12, 12, 4, 4, 4 })]
    [TestCase(4, false, new[] { 20, 20, 4, 12, 12, 4, 4, 4 })]
    public void PoolsHaveTheirSize(int programCount, bool isPrimary, int[] expected)
    {
        Assert.That(ContextTypes.Select(x => ConnectionConfigurator.ShippedPoolSizeFor(x, programCount, isPrimary)), Is.EqualTo(expected));
        Assert.That(ConnectionConfigurator.ShippedPoolSizeFor(typeof(GensMemberTypedContext), programCount, isPrimary), Is.EqualTo(expected[1]));
        Assert.That(DatabaseConnectionLimits.GetProfile(programCount).Shared, Is.EqualTo(programCount > 3 ? 7 : 10));
    }

    /// <summary>CONN-15 and CONN-17: all four programs together.</summary>
    /// <param name="connections">The connections of the server.</param>
    /// <param name="primary">The connections of the first realm.</param>
    /// <param name="secondary">The connections of another realm.</param>
    /// <param name="total">The connections of all.</param>
    [TestCase(300, 51, 55, 216)]
    [TestCase(100, 17, 19, 74)]
    public void ProgramsFitTogether(int connections, int primary, int secondary, int total)
    {
        Assert.That((DatabaseConnectionLimits.ProgramConnectionsFor(connections, true), DatabaseConnectionLimits.ProgramConnectionsFor(connections, false)), Is.EqualTo((primary, secondary)));
        Assert.That(DatabaseConnectionLimits.AllProgramsConnectionsFor(connections), Is.EqualTo(total));
        if (connections == 300)
        {
            Assert.That(connections - DatabaseConnectionLimits.ReservedConnections - total, Is.EqualTo(81).And.GreaterThanOrEqualTo(DatabaseConnectionLimits.MinimumHeadroom));
        }
    }

    /// <summary>CONN-16.</summary>
    /// <param name="connections">The connections of the server.</param>
    /// <param name="expected">The sizes.</param>
    [TestCase(301, new[] { 30, 20, 12, 10, 7, 5, 4, 1 })]
    [TestCase(300, new[] { 30, 20, 12, 10, 7, 5, 4, 1 })]
    [TestCase(299, new[] { 29, 19, 11, 9, 6, 4, 3, 1 })]
    [TestCase(200, new[] { 19, 13, 7, 6, 4, 3, 2, 1 })]
    [TestCase(150, new[] { 14, 9, 5, 4, 3, 2, 2, 1 })]
    [TestCase(100, new[] { 9, 6, 3, 3, 2, 2, 2, 1 })]
    [TestCase(30, new[] { 2, 2, 2, 2, 2, 2, 2, 1 })]
    public void SmallServersHaveSmallPools(int connections, int[] expected)
        => Assert.That(new[] { 30, 20, 12, 10, 7, 5, 4, 1 }.Select(x => DatabaseConnectionLimits.ScaledPoolSize(x, connections)), Is.EqualTo(expected));

    /// <summary>The numbers of the launcher; a wrong one isn't used.</summary>
    /// <param name="connections">The connections of the server.</param>
    /// <param name="programs">The number of programs.</param>
    /// <param name="expectedConnections">The connections which are used.</param>
    /// <param name="expectedPrograms">The number of programs which is used.</param>
    [TestCase(null, null, 300, 3)]
    [TestCase("4", "1", 4, 1)]
    [TestCase("3", "0", 300, 3)]
    [TestCase("many", "-1", 300, 3)]
    [TestCase("500", "4", 500, 4)]
    public void LauncherPassesNumbers(string? connections, string? programs, int expectedConnections, int expectedPrograms)
    {
        using var environment = new TestEnvironment(("HNMO_DB_MAX_CONNECTIONS", connections), ("HNMO_DB_PROGRAM_COUNT", programs));
        Assert.That((DatabaseConnectionLimits.ServerConnections, DatabaseConnectionLimits.ActiveProgramCount), Is.EqualTo((expectedConnections, expectedPrograms)));
        DatabaseConnectionLimits.DetectedServerConnections = 120;
        Assert.That(DatabaseConnectionLimits.ServerConnections, Is.EqualTo(expectedConnections == 300 ? 120 : expectedConnections));
    }

    /// <summary>CONN-18 and CONN-19.</summary>
    /// <param name="setting">What the host has set.</param>
    /// <param name="poolSize">The size of the pool.</param>
    /// <param name="timeout">The time to wait.</param>
    [TestCase("", 20, 60)]
    [TestCase(";MaxPoolSize=42", 42, 60)]
    [TestCase(";Maximum Pool Size=43", 43, 60)]
    [TestCase(";Timeout=15", 20, 15)]
    [TestCase(";Command Timeout=15", 20, 60)]
    public void HostCanChooseThePool(string setting, int poolSize, int timeout)
    {
        var connection = PlainConnection + setting;
        var withSize = DatabaseConnectionLimits.WithPoolSize(connection, 20);
        var withWait = DatabaseConnectionLimits.WithPoolWait(connection);
        Assert.That((new NpgsqlConnectionStringBuilder(withSize).MaxPoolSize, new NpgsqlConnectionStringBuilder(withWait).Timeout), Is.EqualTo((poolSize, timeout)));
        Assert.That((withSize == connection, withWait == connection), Is.EqualTo((poolSize != 20, timeout != 60)));
        Assert.That(DatabaseConnectionLimits.HasPoolSize(PlainConnection + ";Max Pool Size=5"), Is.True);
    }

    /// <summary>CONN-20.</summary>
    /// <param name="setting">What the host has set.</param>
    /// <param name="milliseconds">The environment variable.</param>
    /// <param name="expected">The options.</param>
    [TestCase("", null, "-c lock_timeout=10000")]
    [TestCase("", "2500", "-c lock_timeout=2500")]
    [TestCase("", "0", null)]
    [TestCase("", "-1", "-c lock_timeout=10000")]
    [TestCase(";Options=-c statement_timeout=30000", "5000", "-c statement_timeout=30000 -c lock_timeout=5000")]
    [TestCase(";Options=-c lock_timeout=1000", "5000", "-c lock_timeout=1000")]
    public void LocksHaveATimeout(string setting, string? milliseconds, string? expected)
    {
        using var environment = new TestEnvironment(("HNMO_DB_LOCK_TIMEOUT_MS", milliseconds));
        Assert.That(new NpgsqlConnectionStringBuilder(ConnectionConfigurator.WithLockTimeout(PlainConnection + setting)).Options, Is.EqualTo(expected));
    }

    /// <summary>CONN-21.</summary>
    /// <param name="setting">What the host has set.</param>
    /// <param name="programs">The number of programs.</param>
    /// <param name="poolSize">The size of the pool.</param>
    [TestCase("", "3", 10)]
    [TestCase("", "4", 7)]
    [TestCase(";Maximum Pool Size=33", "3", 33)]
    public void RealmsShareADatabase(string setting, string programs, int poolSize)
    {
        using var environment = new TestEnvironment(("HNMO_DB_PROGRAM_COUNT", programs));
        var connection = new NpgsqlConnectionStringBuilder(ConnectionConfigurator.SharedDatabaseConnectionString("Host=127.0.0.1;Database=hnmo_arena;Username=postgres" + setting));
        Assert.That((connection.Database, connection.Username, connection.MaxPoolSize, connection.Timeout, connection.Options), Is.EqualTo(("hnmo", "postgres", poolSize, 60, "-c lock_timeout=10000")));
    }

    /// <summary>CONN-22, and that the environment variables have no effect beside the settings of the host.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task HostSetsTheServerAsync()
    {
        using var environment = new TestEnvironment(("DB_HOST", "other"), ("DB_ADMIN_USER", "someone"), ("DB_ADMIN_PW", "secret"));
        var settings = new HostSettings { DatabaseHost = "db.internal", DatabasePort = 5433, DatabaseName = "hnmo", DatabaseUser = "owner_admin" };
        var provider = new ConfigFileDatabaseConnectionStringProvider(() => settings, "s6");
        await provider.InitializeAsync().ConfigureAwait(false);
        foreach (var (type, user) in new[] { (typeof(EntityDataContext), "owner_admin"), (typeof(AccountContext), "account"), (typeof(ConfigurationContext), "config") })
        {
            var connection = Parse(provider, type);
            Assert.That((connection.Host, connection.Port, connection.Database, connection.Username), Is.EqualTo(("db.internal", 5433, "hnmo", user)));
        }

        Assert.That(Parse(provider, typeof(EntityDataContext)).Password, Is.EqualTo("admin"));
        settings.DatabasePassword = "chosen";
        settings.DatabaseHost = null;
        settings.DatabasePort = null;
        await provider.InitializeAsync().ConfigureAwait(false);
        Assert.That((Parse(provider, typeof(EntityDataContext)).Password, Parse(provider, typeof(AccountContext)).Password), Is.EqualTo(("chosen", "account")));
        Assert.That((Parse(provider, typeof(EntityDataContext)).Host, Parse(provider, typeof(EntityDataContext)).Port), Is.EqualTo(("localhost", 5432)));
    }

    /// <summary>Without settings of the host the environment variables replace the default owner.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task EnvironmentSetsTheServerAsync()
    {
        using var environment = new TestEnvironment(("DB_HOST", "other"), ("DB_ADMIN_USER", "someone"), ("DB_ADMIN_PW", "secret"));
        var provider = new ConfigFileDatabaseConnectionStringProvider(season: "s6");
        await provider.InitializeAsync().ConfigureAwait(false);
        var owner = Parse(provider, typeof(EntityDataContext));
        var account = Parse(provider, typeof(AccountContext));
        Assert.That((owner.Host, owner.Username, owner.Password), Is.EqualTo(("other", "someone", "secret")));
        Assert.That((account.Host, account.Username, account.Password), Is.EqualTo(("other", "account", "account")));
        Assert.That(DatabaseConnectionStringHelper.ApplyEnvironmentVariables("Host=a;Username=me;Password=mine"), Is.EqualTo("Host=other;Username=me;Password=mine"));
    }

    /// <summary>A setting of one character counts, and an empty one is none.</summary>
    /// <param name="value">The host, the name of the database, the user and the password.</param>
    /// <param name="hasSettings">Whether the host has settings, and not only environment variables.</param>
    /// <param name="expected">The values of the owner.</param>
    /// <returns>The task.</returns>
    [TestCase("a", true, "a a a a")]
    [TestCase("", true, "localhost hnmo postgres admin")]
    [TestCase("a", false, "a hnmo a a")]
    [TestCase("", false, "localhost hnmo postgres admin")]
    public async Task ShortSettingsAsync(string value, bool hasSettings, string expected)
    {
        using var environment = hasSettings ? new TestEnvironment() : new TestEnvironment(("DB_HOST", value), ("DB_ADMIN_USER", value), ("DB_ADMIN_PW", value));
        var settings = hasSettings ? new HostSettings { DatabaseHost = value, DatabaseName = value, DatabaseUser = value, DatabasePassword = value } : null;
        var provider = new ConfigFileDatabaseConnectionStringProvider(() => settings, "s6");
        await provider.InitializeAsync().ConfigureAwait(false);
        var owner = Parse(provider, typeof(EntityDataContext));
        Assert.That($"{owner.Host} {owner.Database} {owner.Username} {owner.Password}", Is.EqualTo(expected));
    }

    /// <summary>Files of older versions can still be read.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task OlderFilesAreReadAsync()
    {
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            var path = Path.Combine(folder.FullName, "old.xml");
            await File.WriteAllTextAsync(path, """
                <ConnectionSettings xmlns="http://example.org/ConnectionSettings"><Connections>
                <ConnectionSetting><ContextTypeName>HNMO.Persistence.EntityFramework.TypedContext^1</ContextTypeName><ConnectionString>Host=typed;MaxPoolSize=8</ConnectionString><DatabaseEngine>Npgsql</DatabaseEngine></ConnectionSetting>
                <ConnectionSetting><ContextTypeName>HNMO.Persistence.EntityFramework.GuildContext, HNMO.Persistence.EntityFramework</ContextTypeName><ConnectionString>Host=guild</ConnectionString><DatabaseEngine>Npgsql</DatabaseEngine></ConnectionSetting>
                <ConnectionSetting><ContextTypeName>Unknown</ContextTypeName><ConnectionString>Host=unknown</ConnectionString><DatabaseEngine>Npgsql</DatabaseEngine></ConnectionSetting>
                </Connections></ConnectionSettings>
                """).ConfigureAwait(false);
            using var environment = new TestEnvironment();
            var provider = new ConfigFileDatabaseConnectionStringProvider(season: "s6", path: path);
            await provider.InitializeAsync().ConfigureAwait(false);
            Assert.That((Parse(provider, typeof(TypedContext)).Host, Parse(provider, typeof(GuildContext)).Host), Is.EqualTo(("typed", "guild")));
            using var usage = ConnectionConfigurator.UseTemporarily(provider);
            Assert.That((ConnectionConfigurator.HostSetsPoolSize<TypedContext>(), ConnectionConfigurator.HostSetsPoolSize<GuildContext>()), Is.EqualTo((true, false)));
            provider.GetConnectionSetting(typeof(GuildContext)).DatabaseEngine = (DatabaseEngine)1;
            Assert.That(() => ConnectionConfigurator.GetOptions(typeof(GuildContext)), Throws.InstanceOf<NotImplementedException>());
        }
        finally
        {
            folder.Delete(true);
        }
    }

    /// <summary>A context gets the connection with everything which was added to it.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task OptionsHaveTheConnectionAsync()
    {
        using var environment = new TestEnvironment(("HNMO_DB_MAX_CONNECTIONS", "200"));
        var provider = new ConfigFileDatabaseConnectionStringProvider(season: "s9");
        await provider.InitializeAsync().ConfigureAwait(false);
        Assert.That(() => ConnectionConfigurator.GetOptions(typeof(TradeContext)), Throws.InvalidOperationException);
        using (ConnectionConfigurator.UseTemporarily(provider))
        {
            await using var context = new TradeContext(ConnectionConfigurator.GetOptions(typeof(TradeContext)));
            var connection = new NpgsqlConnectionStringBuilder(context.Database.GetConnectionString());
            Assert.That((connection.Database, connection.MaxPoolSize, connection.Timeout, connection.CommandTimeout, connection.Options), Is.EqualTo(("hnmo_s9", 13, 60, 120, "-c lock_timeout=10000")));
            Assert.That(new NpgsqlConnectionStringBuilder(ConnectionConfigurator.SharedDatabaseConnectionString()).Database, Is.EqualTo("hnmo"));
            Assert.That(() => ConnectionConfigurator.LogPoolConfiguration(NullLogger.Instance), Throws.Nothing);
        }

        Assert.That(() => ConnectionConfigurator.GetRoleName(DatabaseRole.Admin), Throws.InvalidOperationException);
    }

    /// <summary>CONN-24.</summary>
    /// <param name="state">The state of the error.</param>
    /// <param name="expected">Whether it's the timeout of a lock.</param>
    [TestCase("55P03", true)]
    [TestCase("40P01", false)]
    [TestCase("23505", false)]
    public void LockTimeoutIsFound(string state, bool expected)
    {
        var exception = new PostgresException("text", "ERROR", "ERROR", state);
        Assert.That(ConnectionConfigurator.IsLockTimeout(exception), Is.EqualTo(expected));
        Assert.That(ConnectionConfigurator.IsLockTimeout(new InvalidOperationException("text", new DbUpdateException("text", exception))), Is.EqualTo(expected));
        Assert.That(ConnectionConfigurator.IsLockTimeout(null), Is.False);
    }

    /// <summary>The server tells its connections, also when the database doesn't exist yet.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ServerTellsItsConnectionsAsync()
    {
        if (Environment.GetEnvironmentVariable("HNMO_TEST_POSTGRES") is not { Length: > 0 } server)
        {
            Assert.Ignore("HNMO_TEST_POSTGRES isn't set.");
            return;
        }

        using var environment = new TestEnvironment();
        var provider = new FixedProvider(new NpgsqlConnectionStringBuilder(server) { Database = "hnmo_missing" }.ConnectionString);
        using var usage = ConnectionConfigurator.UseTemporarily(provider);
        await ConnectionConfigurator.DetectServerConnectionsAsync(NullLogger.Instance).ConfigureAwait(false);
        Assert.That(DatabaseConnectionLimits.DetectedServerConnections, Is.GreaterThan(3));

        DatabaseConnectionLimits.DetectedServerConnections = null;
        Environment.SetEnvironmentVariable("HNMO_DB_MAX_CONNECTIONS", "150");
        await ConnectionConfigurator.DetectServerConnectionsAsync(NullLogger.Instance).ConfigureAwait(false);
        Assert.That(DatabaseConnectionLimits.DetectedServerConnections, Is.Null, "The number of the launcher counts.");

        Environment.SetEnvironmentVariable("HNMO_DB_MAX_CONNECTIONS", null);
        provider.ConnectionString = "Host=127.0.0.1;Port=1;Username=nobody";
        await ConnectionConfigurator.DetectServerConnectionsAsync(NullLogger.Instance).ConfigureAwait(false);
        Assert.That(DatabaseConnectionLimits.ServerConnections, Is.EqualTo(300));
    }

    private static NpgsqlConnectionStringBuilder Parse(IDatabaseConnectionSettingProvider provider, Type type) => new(provider.GetConnectionSetting(type).ConnectionString);

    private sealed class FixedProvider(string connectionString) : IDatabaseConnectionSettingProvider
    {
        public string ConnectionString { get; set; } = connectionString;

        public Task InitializeAsync(System.Threading.CancellationToken cancellationToken = default) => Task.CompletedTask;

        public ConnectionSetting GetConnectionSetting(Type contextType) => new() { ConnectionString = this.ConnectionString };
    }
}
