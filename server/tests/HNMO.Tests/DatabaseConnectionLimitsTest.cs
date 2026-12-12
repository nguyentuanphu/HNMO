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
    [TestCase(0, 30)]
    [TestCase(1, 30)]
    [TestCase(2, 30)]
    [TestCase(3, 5)]
    [TestCase(4, 20)]
    [TestCase(5, 20)]
    [TestCase(6, 5)]
    [TestCase(7, 5)]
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
            Assert.That(new NpgsqlConnectionStringBuilder(ConnectionConfigurator.GetConnectionString<EntityDataContext>()).MaxPoolSize, Is.EqualTo(30));
            Assert.That(new NpgsqlConnectionStringBuilder(PersistenceContextProvider.ResolveConnectionString()!).MaxPoolSize, Is.EqualTo(30));
            Assert.That(new NpgsqlConnectionStringBuilder(ConnectionConfigurator.GetConnectionString<AccountContext>()).MaxPoolSize, Is.EqualTo(20));
            Assert.That(new NpgsqlConnectionStringBuilder(ConnectionConfigurator.GetConnectionString<GuildContext>()).MaxPoolSize, Is.EqualTo(5));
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
    /// The distinct pools of one program with the shipped settings (contexts with the same connection string share one),
    /// plus the shared database's, stay at <see cref="DatabaseConnectionLimits.PerProgramConnections"/>; three programs
    /// stay well below the folder's PostgreSQL limit.
    /// </summary>
    [Test]
    public void OneProgramsPoolsAddUpToThePerProgramConnections()
    {
        var pools = Shipped.Select(s => ConnectionConfigurator.Effective(s.Context, s.ConnectionString)).Distinct().ToList();
        Assert.That(pools, Has.Count.EqualTo(5), "postgres, config, account, friend, guild");
        var total = pools.Sum(p => new NpgsqlConnectionStringBuilder(p).MaxPoolSize) + DatabaseConnectionLimits.SharedDatabasePoolSize;
        Assert.That(total, Is.EqualTo(DatabaseConnectionLimits.PerProgramConnections));
        Assert.That(
            DatabaseConnectionLimits.ProgramsPerServer * total,
            Is.LessThanOrEqualTo(DatabaseConnectionLimits.ServerMaxConnections - DatabaseConnectionLimits.ReservedConnections - 50));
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
