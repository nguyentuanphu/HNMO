// <copyright file="DatabaseConnectionLimitsTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Threading;
using HNMO.Interfaces;
using HNMO.Persistence.EntityFramework;
using HNMO.Persistence.EntityFramework.AdminAuth;
using Microsoft.EntityFrameworkCore;
using Npgsql;

/// <summary>
/// Every connection string a server program connects with has a pool size of its own (<see cref="DatabaseConnectionLimits"/>),
/// unless the host set one, so the pools of all programs together stay below the folder's PostgreSQL limit.
/// </summary>
[TestFixture]
public class DatabaseConnectionLimitsTest
{
    /// <summary>The connection strings of the shipped <c>ConnectionSettings.xml</c>, by context.</summary>
    private static readonly (Type Context, string ConnectionString)[] Shipped =
    [
        (typeof(EntityDataContext), "Server=localhost;Port=5432;User Id=postgres;Password=admin;Database=hnmo;Command Timeout=120;"),
        (typeof(AdminPanelContext), "Server=localhost;Port=5432;User Id=postgres;Password=admin;Database=hnmo;Command Timeout=120;"),
        (typeof(TypedContext), "Server=localhost;Port=5432;User Id=postgres;Password=admin;Database=hnmo;Command Timeout=120;"),
        (typeof(ConfigurationContext), "Server=localhost;Port=5432;User Id=config;Password=config;Database=hnmo;Command Timeout=120;"),
        (typeof(AccountContext), "Server=localhost;Port=5432;User Id=account;Password=account;Database=hnmo;Command Timeout=120;"),
        (typeof(TradeContext), "Server=localhost;Port=5432;User Id=account;Password=account;Database=hnmo;Command Timeout=120;"),
        (typeof(FriendContext), "Server=localhost;Port=5432;User Id=friend;Password=friend;Database=hnmo;Command Timeout=120;"),
        (typeof(GuildContext), "Server=localhost;Port=5432;User Id=guild;Password=guild;Database=hnmo;Command Timeout=120;"),
    ];

    /// <summary>Each context's connection string carries the pool size of its kind, and keeps the lock timeout.</summary>
    /// <param name="index">The index in <see cref="Shipped"/>.</param>
    /// <param name="expected">The expected pool size.</param>
    [TestCase(0, 20)]
    [TestCase(1, 20)]
    [TestCase(2, 20)]
    [TestCase(3, 4)]
    [TestCase(4, 12)]
    [TestCase(5, 12)]
    [TestCase(6, 4)]
    [TestCase(7, 4)]
    public void TheConnectionStringCarriesThePoolSize(int index, int expected)
    {
        var (context, connectionString) = Shipped[index];
        var builder = new NpgsqlConnectionStringBuilder(ConnectionConfigurator.Effective(context, connectionString));
        Assert.That(builder.MaxPoolSize, Is.EqualTo(expected), context.Name);
        Assert.That(builder.Options, Does.Contain("lock_timeout"));
        Assert.That(builder.Username, Is.EqualTo(new NpgsqlConnectionStringBuilder(connectionString).Username));
        Assert.That(builder.CommandTimeout, Is.EqualTo(120));
    }

    /// <summary>The connection strings which the program gets through the configurator have the pool size too.</summary>
    [Test]
    public void TheConfiguratorGivesTheCappedConnectionString()
    {
        using var _ = ConnectionConfigurator.UseTemporarily(new ShippedSettingProvider());
        Assert.Multiple(() =>
        {
            Assert.That(new NpgsqlConnectionStringBuilder(ConnectionConfigurator.GetConnectionString<EntityDataContext>()).MaxPoolSize, Is.EqualTo(20));
            Assert.That(new NpgsqlConnectionStringBuilder(PersistenceContextProvider.ResolveConnectionString()!).MaxPoolSize, Is.EqualTo(20));
            Assert.That(new NpgsqlConnectionStringBuilder(ConnectionConfigurator.GetConnectionString<AccountContext>()).MaxPoolSize, Is.EqualTo(12));
            Assert.That(new NpgsqlConnectionStringBuilder(ConnectionConfigurator.GetConnectionString<GuildContext>()).MaxPoolSize, Is.EqualTo(4));
            Assert.That(ConnectionConfigurator.HostSetsPoolSize<EntityDataContext>(), Is.False);
        });
    }

    /// <summary>A pool size the host set in the connection string wins, in any of Npgsql's spellings.</summary>
    /// <param name="setting">The host's setting.</param>
    [TestCase("Maximum Pool Size=77")]
    [TestCase("MaxPoolSize=77")]
    [TestCase("maximum pool size=77")]
    public void APoolSizeSetByTheHostWins(string setting)
    {
        var connectionString = $"Server=localhost;Port=5432;User Id=account;Password=account;Database=hnmo;{setting};";
        Assert.That(DatabaseConnectionLimits.SetsPoolSize(connectionString), Is.True);
        Assert.That(new NpgsqlConnectionStringBuilder(ConnectionConfigurator.Effective(typeof(AccountContext), connectionString)).MaxPoolSize, Is.EqualTo(77));
        Assert.That(new NpgsqlConnectionStringBuilder(ConnectionConfigurator.Effective(typeof(EntityDataContext), connectionString)).MaxPoolSize, Is.EqualTo(77));
    }

    /// <summary>
    /// The pools of all programs with the shipped settings: Season 6.3 (contexts with the same connection string share
    /// one pool) 75 connections; Season 9 and the Arena the same in their own database, plus the admin panel's pool in
    /// the Season 6.3 database (5), 80 each; each program also the shared database's 10. Together 235, which leaves
    /// at least <see cref="DatabaseConnectionLimits.MinimumHeadroom"/> of the 297 a non-superuser may open.
    /// </summary>
    [Test]
    public void AllProgramsPoolsAddUpToTheModelledConnections()
    {
        var seasonSix = ProgramPools(HnmoSeasonInstance.SeasonSix);
        var seasonNine = ProgramPools(HnmoSeasonInstance.SeasonNine);
        var arena = ProgramPools(HnmoSeasonInstance.Arena);
        var classic = ProgramPools(HnmoSeasonInstance.Classic);
        Assert.That(seasonSix, Has.Count.EqualTo(5), "postgres, config, account, friend, guild");
        Assert.That(seasonNine, Has.Count.EqualTo(6), "the same in hnmo_s9, plus the admin panel's in hnmo");
        Assert.That(seasonNine.Count(p => new NpgsqlConnectionStringBuilder(p).Database == "hnmo"), Is.EqualTo(1));
        Assert.That(arena, Has.Count.EqualTo(6));
        Assert.That(classic, Has.Count.EqualTo(6));

        int Total(IReadOnlyList<string> pools) => pools.Sum(p => new NpgsqlConnectionStringBuilder(p).MaxPoolSize) + DatabaseConnectionLimits.SharedDatabasePoolSize;
        Assert.That(Total(seasonSix), Is.EqualTo(DatabaseConnectionLimits.PrimaryProgramConnections).And.EqualTo(51));
        Assert.That(Total(seasonNine), Is.EqualTo(DatabaseConnectionLimits.SecondaryProgramConnections).And.EqualTo(55));
        Assert.That(Total(arena), Is.EqualTo(DatabaseConnectionLimits.SecondaryProgramConnections));
        Assert.That(Total(classic), Is.EqualTo(DatabaseConnectionLimits.SecondaryProgramConnections));
        var all = Total(seasonSix) + Total(seasonNine) + Total(arena) + Total(classic);
        Assert.That(all, Is.EqualTo(DatabaseConnectionLimits.AllProgramsConnections).And.EqualTo(216));
        Assert.That(
            all,
            Is.LessThanOrEqualTo(DatabaseConnectionLimits.ServerMaxConnections - DatabaseConnectionLimits.ReservedConnections - DatabaseConnectionLimits.MinimumHeadroom));
    }

    /// <summary>The admin panel's pool is the main pool in Season 6.3, and a small one of its own in secondary realms.</summary>
    [Test]
    public void TheAdminPanelsCrossDatabasePoolIsSmall()
    {
        Assert.That(ConnectionConfigurator.ShippedPoolSizeFor(typeof(AdminPanelContext), secondaryProgram: false), Is.EqualTo(20));
        Assert.That(ConnectionConfigurator.ShippedPoolSizeFor(typeof(AdminPanelContext), secondaryProgram: true), Is.EqualTo(4));
        Assert.That(ConnectionConfigurator.ShippedPoolSizeFor(typeof(EntityDataContext), secondaryProgram: true), Is.EqualTo(20));
    }

    /// <summary>
    /// A wait of 60 seconds for a connection of the pool (Npgsql's <c>Timeout</c>, 15 seconds by default), unless the
    /// host set one; the command timeout is a different setting.
    /// </summary>
    [Test]
    public void ThePoolWaitIsSixtySecondsUnlessTheHostSetsOne()
    {
        foreach (var (context, connectionString) in Shipped)
        {
            Assert.That(new NpgsqlConnectionStringBuilder(ConnectionConfigurator.Effective(context, connectionString)).Timeout, Is.EqualTo(60), context.Name);
        }

        var hostSet = "Server=localhost;Port=5432;User Id=account;Password=account;Database=hnmo;timeout=7;Command Timeout=120;";
        Assert.That(new NpgsqlConnectionStringBuilder(ConnectionConfigurator.Effective(typeof(AccountContext), hostSet)).Timeout, Is.EqualTo(7));
        Assert.That(new NpgsqlConnectionStringBuilder(ConnectionConfigurator.Effective(typeof(AccountContext), hostSet)).CommandTimeout, Is.EqualTo(120));
    }

    /// <summary>
    /// When the launcher started PostgreSQL with fewer connections (a computer whose system limits don't allow 300),
    /// it passes the value, and the pools are smaller to fit.
    /// </summary>
    [Test]
    [NonParallelizable]
    public void ThePoolsFitTheConnectionsTheLauncherStartedWith()
    {
        var before = Environment.GetEnvironmentVariable(DatabaseConnectionLimits.MaxConnectionsVariableName);
        try
        {
            Environment.SetEnvironmentVariable(DatabaseConnectionLimits.MaxConnectionsVariableName, "150");
            Assert.That(PoolSizeOf(typeof(EntityDataContext)), Is.EqualTo(9));
            Assert.That(PoolSizeOf(typeof(AccountContext)), Is.EqualTo(5));
            Assert.That(PoolSizeOf(typeof(GuildContext)), Is.EqualTo(2));
            Assert.That(DatabaseConnectionLimits.PoolSize(DatabaseConnectionLimits.SharedDatabasePoolSize), Is.EqualTo(3));

            Environment.SetEnvironmentVariable(DatabaseConnectionLimits.MaxConnectionsVariableName, "100");
            Assert.That(PoolSizeOf(typeof(EntityDataContext)), Is.EqualTo(6));
            Assert.That(PoolSizeOf(typeof(ConfigurationContext)), Is.EqualTo(2), "config, friend and guild keep 2");
            Assert.That(DatabaseConnectionLimits.AllProgramsConnectionsFor(100), Is.LessThan(100 - DatabaseConnectionLimits.ReservedConnections));

            Environment.SetEnvironmentVariable(DatabaseConnectionLimits.MaxConnectionsVariableName, "300");
            Assert.That(PoolSizeOf(typeof(EntityDataContext)), Is.EqualTo(20));
        }
        finally
        {
            Environment.SetEnvironmentVariable(DatabaseConnectionLimits.MaxConnectionsVariableName, before);
        }

        static int PoolSizeOf(Type context)
            => new NpgsqlConnectionStringBuilder(ConnectionConfigurator.Effective(context, Shipped.First(s => s.Context == context).ConnectionString)).MaxPoolSize;
    }

    /// <summary>
    /// The launcher's value wins; without it, the value the program read from PostgreSQL at its start; without both,
    /// the pools for 300.
    /// </summary>
    [Test]
    [NonParallelizable]
    public void TheLaunchersValueWinsOverTheOneTheServerRead()
    {
        var before = Environment.GetEnvironmentVariable(DatabaseConnectionLimits.MaxConnectionsVariableName);
        try
        {
            Environment.SetEnvironmentVariable(DatabaseConnectionLimits.MaxConnectionsVariableName, null);
            DatabaseConnectionLimits.DetectedServerConnections = null;
            Assert.That(DatabaseConnectionLimits.ServerConnections, Is.EqualTo(300));

            DatabaseConnectionLimits.DetectedServerConnections = 100;
            Assert.That(DatabaseConnectionLimits.ServerConnections, Is.EqualTo(100));
            Assert.That(DatabaseConnectionLimits.PoolSize(DatabaseConnectionLimits.MainPoolSize), Is.EqualTo(6));
            Assert.That(DatabaseConnectionLimits.LauncherPassedServerConnections, Is.False);

            Environment.SetEnvironmentVariable(DatabaseConnectionLimits.MaxConnectionsVariableName, "200");
            Assert.That(DatabaseConnectionLimits.ServerConnections, Is.EqualTo(200));
            Assert.That(DatabaseConnectionLimits.LauncherPassedServerConnections, Is.True);
        }
        finally
        {
            DatabaseConnectionLimits.DetectedServerConnections = null;
            Environment.SetEnvironmentVariable(DatabaseConnectionLimits.MaxConnectionsVariableName, before);
        }
    }

    /// <summary>
    /// The shared database's connection string: the shared database, its pool of 10 and the 60 s pool wait, each unless
    /// the host set it.
    /// </summary>
    [Test]
    public void TheSharedDatabaseHasItsPoolAndThePoolWait()
    {
        var owner = Shipped[0].ConnectionString;
        var shared = new NpgsqlConnectionStringBuilder(ConnectionConfigurator.SharedDatabaseConnectionString(owner, hostSetsPoolSize: false));
        Assert.That(shared.Database, Is.EqualTo(HnmoSeasonInstance.SharedDatabaseName("hnmo")));
        Assert.That(shared.MaxPoolSize, Is.EqualTo(DatabaseConnectionLimits.SharedDatabasePoolSize));
        Assert.That(shared.Timeout, Is.EqualTo(60));
        Assert.That(shared.CommandTimeout, Is.EqualTo(120));

        var hostSet = new NpgsqlConnectionStringBuilder(ConnectionConfigurator.SharedDatabaseConnectionString(owner + "Timeout=9;Maximum Pool Size=44;", hostSetsPoolSize: true));
        Assert.That(hostSet.Timeout, Is.EqualTo(9));
        Assert.That(hostSet.MaxPoolSize, Is.EqualTo(44));
    }

    /// <summary>The launcher enables prepared transactions so Season 9 and Arena can coordinate shared-coin saves.</summary>
    [Test]
    public void TheDatabasePreparedTransactionsSettingIsEnabled()
    {
        Assert.That(DatabaseConnectionLimits.ServerMaxPreparedTransactions, Is.EqualTo(64));
        Assert.That(DatabaseConnectionLimits.PreparedTransactionsStartSettings, Is.EqualTo("-c max_prepared_transactions=64"));
        Assert.That(DatabaseConnectionLimits.PreparedTransactionsSettingsFor(0), Is.EqualTo("-c max_prepared_transactions=0").And.Not.EqualTo(DatabaseConnectionLimits.PreparedTransactionsStartSettings));
        Assert.Throws<ArgumentOutOfRangeException>(() => DatabaseConnectionLimits.PreparedTransactionsSettingsFor(-1));
    }

    /// <summary>The distinct pools (connection strings) a program of the season opens with the shipped settings.</summary>
    private static IReadOnlyList<string> ProgramPools(string season)
    {
        var secondary = season != HnmoSeasonInstance.SeasonSix;
        return Shipped
            .Select(s =>
            {
                var connectionString = secondary && s.Context != typeof(AdminPanelContext)
                    ? ConfigFileDatabaseConnectionStringProvider.SeasonConnectionString(season, s.ConnectionString)
                    : s.ConnectionString;
                return DatabaseConnectionLimits.WithPoolSize(connectionString, ConnectionConfigurator.ShippedPoolSizeFor(s.Context, secondary));
            })
            .Distinct()
            .ToList();
    }

    private sealed class ShippedSettingProvider : IDatabaseConnectionSettingProvider
    {
        public Task? Initialization => null;

        public Task InitializeAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public ConnectionSetting GetConnectionSetting<TContextType>()
            where TContextType : DbContext
            => this.GetConnectionSetting(typeof(TContextType));

        public ConnectionSetting GetConnectionSetting(Type contextType)
            => new()
            {
                ContextTypeName = contextType.FullName,
                ConnectionString = Shipped.First(s => s.Context == contextType).ConnectionString,
                DatabaseEngine = DatabaseEngine.Npgsql,
            };
    }
}
