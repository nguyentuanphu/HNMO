// <copyright file="GuildServerConcurrencyPostgresTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework.Tests;

using System.Threading;
using HNMO.GuildServer;
using HNMO.Interfaces;
using HNMO.Persistence.EntityFramework.Model;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;

/// <summary>Verifies concurrent <see cref="GuildServer"/> mutations serialize cleanly against PostgreSQL.</summary>
[TestFixture]
[NonParallelizable]
public sealed class GuildServerConcurrencyPostgresTests
{
    private readonly Dictionary<string, Guid> _characters = [];
    private string _suffix = null!;
    private TestConnections _connections = null!;
    private PersistenceContextProvider _provider = null!;

    /// <summary>Creates a test database with seeded characters.</summary>
    /// <returns>The task.</returns>
    [SetUp]
    public async Task CreateDatabaseAsync()
    {
        this._suffix = Guid.NewGuid().ToString("N")[..12];
        this._connections = new(TestDatabase.Create().ConnectionString, this._suffix);
        this._provider = new(NullLoggerFactory.Instance);
        using var scope = ConnectionConfigurator.UseTemporarily(this._connections);
        this._characters.Clear();
        await this._provider.ApplyAllPendingUpdatesAsync().ConfigureAwait(false);

        var characterClass = new CharacterClass { Id = Guid.NewGuid() };
        var configuration = new GameConfiguration { Id = Guid.NewGuid() };
        configuration.RawCharacterClasses.Add(characterClass);
        await using var context = new EntityDataContext(new DbContextOptionsBuilder().UseNpgsql(this._connections.GetOwner()).Options);
        context.Add(configuration);
        foreach (var name in new[] { "Master", "M1", "M2", "M3", "M4", "M5" })
        {
            var account = new Account { Id = Guid.NewGuid(), LoginName = name };
            var character = new Character { Id = Guid.NewGuid(), Name = name, RawCharacterClass = characterClass };
            account.RawCharacters.Add(character);
            this._characters[name] = character.Id;
            context.Add(account);
        }

        await context.SaveChangesAsync().ConfigureAwait(false);
    }

    /// <summary>Drops the temporary test database and roles.</summary>
    /// <returns>The task.</returns>
    [TearDown]
    public async Task DeleteDatabaseAsync()
    {
        if (this._connections is null)
        {
            return;
        }

        await PostgresBootstrap.DeleteDatabaseAsync(this._connections.GetOwner(), CancellationToken.None).ConfigureAwait(false);
        await using var connection = new NpgsqlConnection(this._connections.GetOwner("postgres"));
        await connection.OpenAsync().ConfigureAwait(false);
        foreach (var role in new[] { "account", "config", "guild", "friend" })
        {
            await using var cmd = new NpgsqlCommand($"DROP ROLE IF EXISTS {role}_{this._suffix}", connection);
            await cmd.ExecuteNonQueryAsync().ConfigureAwait(false);
        }
    }

    /// <summary>Executes concurrent member adds, score increases, and role changes on PostgreSQL without corrupting the guild context.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ConcurrentGuildMutationsOnPostgresAsync()
    {
        using var scope = ConnectionConfigurator.UseTemporarily(this._connections);
        var server = new GuildServer(new NoOpPublisher(), this._provider, NullLogger<GuildServer>.Instance);
        Assert.That(await server.CreateGuildAsync("Concurrent", "Master", this._characters["Master"], new byte[32], 1).ConfigureAwait(false), Is.True);
        var guildId = await server.GetGuildIdByNameAsync("Concurrent").ConfigureAwait(false);

        var tasks = new List<Task>();
        foreach (var name in new[] { "M1", "M2", "M3", "M4", "M5" })
        {
            tasks.Add(server.CreateGuildMemberAsync(guildId, this._characters[name], name, GuildPosition.NormalMember, 1).AsTask());
            tasks.Add(server.IncreaseGuildScoreAsync(guildId, 5).AsTask());
        }

        await Task.WhenAll(tasks).ConfigureAwait(false);
        await server.ChangeGuildMemberPositionAsync(guildId, this._characters["M1"], GuildPosition.BattleMaster).ConfigureAwait(false);

        var roster = await server.GetGuildListAsync(guildId).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(roster, Has.Count.EqualTo(6));
            Assert.That(roster.First(x => x.PlayerName == "M1").PlayerPosition, Is.EqualTo(GuildPosition.BattleMaster));
        });

        await using var connection = new NpgsqlConnection(this._connections.GetOwner());
        await connection.OpenAsync().ConfigureAwait(false);
        await using var scoreCmd = new NpgsqlCommand("SELECT \"Score\" FROM guild.\"Guild\" WHERE \"Name\" = 'Concurrent'", connection);
        var score = Convert.ToInt32(await scoreCmd.ExecuteScalarAsync().ConfigureAwait(false));
        Assert.That(score, Is.EqualTo(25));
    }

    private sealed class NoOpPublisher : IGuildChangePublisher
    {
        public ValueTask GuildPlayerKickedAsync(string playerName) => default;

        public ValueTask GuildDeletedAsync(uint guildId) => default;

        public ValueTask AssignGuildToPlayerAsync(byte serverId, string characterName, GuildMemberStatus status) => default;

        public ValueTask AllianceCreatedAsync(uint masterGuildId, uint memberGuildId) => default;

        public ValueTask AllianceDisbandedAsync(uint masterGuildId, uint memberGuildId) => default;

        public ValueTask GuildHostilityChangedAsync(uint guildIdA, IReadOnlyList<uint> allianceGuildIdsA, uint guildIdB, IReadOnlyList<uint> allianceGuildIdsB, bool created) => default;
    }
}
