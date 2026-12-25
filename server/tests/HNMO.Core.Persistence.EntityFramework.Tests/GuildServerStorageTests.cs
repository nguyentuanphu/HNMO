// <copyright file="GuildServerStorageTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework.Tests;

using System.Collections.Generic;
using System.Reflection;
using System.Threading;
using HNMO.FriendServer;
using HNMO.GuildServer;
using HNMO.Interfaces;
using HNMO.Persistence.EntityFramework.Model;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;

/// <summary>What the servers of the guilds and friends change is in the database, and a new server finds it there.</summary>
[TestFixture]
[NonParallelizable]
public class GuildServerStorageTests
{
    private const string Guilds =
        """
        SELECT string_agg(g."Name" || ' ' || g."Score" || ' ally:' || coalesce(a."Name", '-') || ' enemy:' || coalesce(h."Name", '-')
            || ' ' || coalesce((SELECT string_agg(c."Name" || '=' || m."Status", ',' ORDER BY c."Name") FROM guild."GuildMember" m JOIN data."Character" c ON c."Id" = m."Id" WHERE m."GuildId" = g."Id"), '-'), '; ' ORDER BY g."Name")
        FROM guild."Guild" g LEFT JOIN guild."Guild" a ON a."Id" = g."AllianceGuildId" LEFT JOIN guild."Guild" h ON h."Id" = g."HostilityId"
        """;

    private readonly Dictionary<string, Guid> _characters = [];
    private string _suffix = null!;
    private TestConnections _connections = null!;
    private PersistenceContextProvider _provider = null!;
    private Changes _changes = null!;

    /// <summary>Creates a database with six characters.</summary>
    /// <returns>The task.</returns>
    [SetUp]
    public async Task CreateDatabaseAsync()
    {
        this._suffix = Guid.NewGuid().ToString("N")[..12];
        this._connections = new(TestDatabase.Create().ConnectionString, this._suffix);
        this._provider = new(NullLoggerFactory.Instance);
        using var scope = ConnectionConfigurator.UseTemporarily(this._connections);
        this._changes = new();
        this._characters.Clear();
        await this._provider.ApplyAllPendingUpdatesAsync().ConfigureAwait(false);
        var characterClass = new CharacterClass { Id = Guid.NewGuid() };
        var configuration = new GameConfiguration { Id = Guid.NewGuid() };
        configuration.RawCharacterClasses.Add(characterClass);
        await using var context = new EntityDataContext(new DbContextOptionsBuilder().UseNpgsql(this._connections.GetOwner()).Options);
        context.Add(configuration);
        foreach (var name in new[] { "Ann", "Ben", "Cid", "Dan", "Eve", "Fay" })
        {
            var account = new Account { Id = Guid.NewGuid(), LoginName = name };
            var character = new Character { Id = Guid.NewGuid(), Name = name, RawCharacterClass = characterClass };
            account.RawCharacters.Add(character);
            this._characters.Add(name, character.Id);
            context.Add(account);
        }

        await context.SaveChangesAsync().ConfigureAwait(false);
    }

    /// <summary>Deletes the database and the logins.</summary>
    /// <returns>The task.</returns>
    [TearDown]
    public async Task DeleteDatabaseAsync()
    {
        if (this._connections is null)
        {
            return;
        }

        await PostgresBootstrap.DeleteDatabaseAsync(this._connections.GetOwner(), CancellationToken.None).ConfigureAwait(false);
        foreach (var role in new[] { "account", "config", "guild", "friend" })
        {
            await this.RunAsync($"DROP ROLE IF EXISTS {role}_{this._suffix}", "postgres").ConfigureAwait(false);
        }
    }

    /// <summary>Members, their positions and the score of a guild stay, until the master leaves.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task MembersAsync()
    {
        using var scope = ConnectionConfigurator.UseTemporarily(this._connections);
        var server = this.CreateServer();
        var wolves = await this.CreateGuildAsync(server, "Wolves", "Ann").ConfigureAwait(false);
        foreach (var name in new[] { "Ben", "Cid" })
        {
            await server.CreateGuildMemberAsync(wolves, this._characters[name], name, GuildPosition.NormalMember, 1).ConfigureAwait(false);
        }

        await server.IncreaseGuildScoreAsync(wolves, 5).ConfigureAwait(false);
        await server.ChangeGuildMemberPositionAsync(wolves, this._characters["Ben"], GuildPosition.BattleMaster).ConfigureAwait(false);
        await this.CheckAsync("Wolves 5 ally:- enemy:- Ann=2,Ben=3,Cid=1").ConfigureAwait(false);
        await server.KickMemberAsync(wolves, "Cid").ConfigureAwait(false);
        await this.CheckAsync("Wolves 5 ally:- enemy:- Ann=2,Ben=3").ConfigureAwait(false);

        server = this.CreateServer();
        await server.PlayerEnteredGameAsync(this._characters["Ben"], "Ben", 2).ConfigureAwait(false);
        wolves = await server.GetGuildIdByNameAsync("Wolves").ConfigureAwait(false);
        Assert.That(
            (await server.GetGuildListAsync(wolves).ConfigureAwait(false)).Select(x => (x.PlayerName, x.PlayerPosition, x.ServerId)),
            Is.EqualTo(new[] { ("Ann", GuildPosition.GuildMaster, GuildServer.OfflineServerId), ("Ben", GuildPosition.BattleMaster, (byte)2) }));
        await server.KickMemberAsync(wolves, "Ann").ConfigureAwait(false);
        await this.CheckAsync(null).ConfigureAwait(false);
        Assert.That(await this.RunAsync("SELECT count(*)::text FROM guild.\"GuildMember\"").ConfigureAwait(false), Is.EqualTo("0"));
    }

    /// <summary>Alliances stay in the order of their guilds. One which has only a single guild left ends.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task AlliancesAsync()
    {
        using var scope = ConnectionConfigurator.UseTemporarily(this._connections);
        var server = this.CreateServer();
        var (main, first, second) = (await this.CreateGuildAsync(server, "Main", "Ann").ConfigureAwait(false), await this.CreateGuildAsync(server, "First", "Ben").ConfigureAwait(false), await this.CreateGuildAsync(server, "Second", "Cid").ConfigureAwait(false));
        Assert.That(await server.CreateAllianceAsync(main, first).ConfigureAwait(false), Is.EqualTo(AllianceCreationResult.Success));
        Assert.That(await server.CreateAllianceAsync(main, second).ConfigureAwait(false), Is.EqualTo(AllianceCreationResult.Success));
        await this.CheckAsync("First 0 ally:Main enemy:- Ben=2; Main 0 ally:Main enemy:- Ann=2; Second 0 ally:Main enemy:- Cid=2").ConfigureAwait(false);

        // The new server loads the guild of the alliance which it needs first, and with it the others.
        server = this.CreateServer();
        await server.PlayerEnteredGameAsync(this._characters["Ben"], "Ben", 1).ConfigureAwait(false);
        first = await server.GetGuildIdByNameAsync("First").ConfigureAwait(false);
        var guilds = await server.GetAllianceGuildsAsync(first).ConfigureAwait(false);
        Assert.That(guilds.Select(x => (x.GuildName, x.MemberCount)), Is.EqualTo(new[] { ("Main", 1), ("First", 1), ("Second", 1) }), "The main guild is the first, also if it was loaded later.");
        (main, second) = (guilds[0].Id, guilds[2].Id);
        Assert.That(main, Is.GreaterThan(first));

        Assert.That(await server.RemoveAllianceAsync(second).ConfigureAwait(false), Is.True);
        await this.CheckAsync("First 0 ally:Main enemy:- Ben=2; Main 0 ally:Main enemy:- Ann=2; Second 0 ally:- enemy:- Cid=2").ConfigureAwait(false);
        Assert.That(await server.RemoveAllianceAsync(first).ConfigureAwait(false), Is.True);
        await this.CheckAsync("First 0 ally:- enemy:- Ben=2; Main 0 ally:- enemy:- Ann=2; Second 0 ally:- enemy:- Cid=2").ConfigureAwait(false);

        await server.CreateAllianceAsync(second, main).ConfigureAwait(false);
        await server.CreateAllianceAsync(second, first).ConfigureAwait(false);
        await this.CheckAsync("First 0 ally:Second enemy:- Ben=2; Main 0 ally:Second enemy:- Ann=2; Second 0 ally:Second enemy:- Cid=2").ConfigureAwait(false);
        Assert.That(await server.DisbandAllianceAsync(second).ConfigureAwait(false), Is.True);
        await this.CheckAsync("First 0 ally:- enemy:- Ben=2; Main 0 ally:- enemy:- Ann=2; Second 0 ally:- enemy:- Cid=2").ConfigureAwait(false);

        await server.CreateAllianceAsync(main, first).ConfigureAwait(false);
        await server.CreateAllianceAsync(main, second).ConfigureAwait(false);
        await server.KickMemberAsync(first, "Ben").ConfigureAwait(false);
        await this.CheckAsync("Main 0 ally:Main enemy:- Ann=2; Second 0 ally:Main enemy:- Cid=2").ConfigureAwait(false);
        await server.KickMemberAsync(main, "Ann").ConfigureAwait(false);
        await this.CheckAsync("Second 0 ally:- enemy:- Cid=2").ConfigureAwait(false);
    }

    /// <summary>Both guilds of a rivalry have each other, and none has when it ends.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task RivalriesAsync()
    {
        using var scope = ConnectionConfigurator.UseTemporarily(this._connections);
        var server = this.CreateServer();
        var (red, blue) = (await this.CreateGuildAsync(server, "Red", "Ann").ConfigureAwait(false), await this.CreateGuildAsync(server, "Blue", "Ben").ConfigureAwait(false));
        Assert.That(await server.SetHostilityAsync(red, blue, true).ConfigureAwait(false), Is.True);
        await this.CheckAsync("Blue 0 ally:- enemy:Red Ben=2; Red 0 ally:- enemy:Blue Ann=2").ConfigureAwait(false);

        server = this.CreateServer();
        await server.PlayerEnteredGameAsync(this._characters["Ann"], "Ann", 1).ConfigureAwait(false);
        await server.PlayerEnteredGameAsync(this._characters["Ben"], "Ben", 1).ConfigureAwait(false);
        (red, blue) = (await server.GetGuildIdByNameAsync("Red").ConfigureAwait(false), await server.GetGuildIdByNameAsync("Blue").ConfigureAwait(false));
        Assert.That(await server.GetGuildRelationshipAsync(red, blue).ConfigureAwait(false), Is.EqualTo(GuildRelationship.Rival));
        Assert.That(await server.SetHostilityAsync(blue, red, false).ConfigureAwait(false), Is.True);
        await this.CheckAsync("Blue 0 ally:- enemy:- Ben=2; Red 0 ally:- enemy:- Ann=2").ConfigureAwait(false);

        Assert.That(await server.SetHostilityAsync(blue, red, true).ConfigureAwait(false), Is.True);
        await server.KickMemberAsync(red, "Ann").ConfigureAwait(false);
        await this.CheckAsync("Blue 0 ally:- enemy:- Ben=2").ConfigureAwait(false);
    }

    /// <summary>Requests, friendships and their end stay.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task FriendsAsync()
    {
        using var scope = ConnectionConfigurator.UseTemporarily(this._connections);
        const string Friends =
            """SELECT string_agg(c."Name" || '>' || f."Name" || ' ' || r."Accepted" || ' ' || r."RequestOpen", '; ' ORDER BY c."Name", f."Name") FROM friend."Friend" r JOIN data."Character" c ON c."Id" = r."CharacterId" JOIN data."Character" f ON f."Id" = r."FriendId" """;
        var server = new FriendServer(new Notifier(), DispatchProxy.Create<IChatServer, NoChat>(), this._provider, NullLogger<FriendServer>.Instance);
        Assert.That(await server.FriendRequestAsync("Ann", "Ben").ConfigureAwait(false), Is.True);
        Assert.That(await server.FriendRequestAsync("Ann", "Cid").ConfigureAwait(false), Is.True);
        Assert.That(await this.RunAsync(Friends).ConfigureAwait(false), Is.EqualTo("Ann>Ben false true; Ann>Cid false true"));
        await server.FriendResponseAsync("Ben", "Ann", true).ConfigureAwait(false);
        await server.FriendResponseAsync("Cid", "Ann", false).ConfigureAwait(false);
        Assert.That(await this.RunAsync(Friends).ConfigureAwait(false), Is.EqualTo("Ann>Ben true false; Ann>Cid false false; Ben>Ann true false"));
        await server.DeleteFriendAsync("Ben", "Ann").ConfigureAwait(false);
        Assert.That(await this.RunAsync(Friends).ConfigureAwait(false), Is.EqualTo("Ann>Cid false false"));
    }

    private GuildServer CreateServer() => new(this._changes, this._provider, NullLogger<GuildServer>.Instance);

    private async Task<uint> CreateGuildAsync(GuildServer server, string name, string master)
    {
        Assert.That(await server.CreateGuildAsync(name, master, this._characters[master], new byte[32], 1).ConfigureAwait(false), Is.True);
        return await server.GetGuildIdByNameAsync(name).ConfigureAwait(false);
    }

    private async Task CheckAsync(string? expected) => Assert.That(await this.RunAsync(Guilds).ConfigureAwait(false), Is.EqualTo(expected));

    private async Task<string?> RunAsync(string text, string? database = null)
    {
        await using var connection = new NpgsqlConnection(this._connections.GetOwner(database));
        await connection.OpenAsync().ConfigureAwait(false);
#pragma warning disable CA2100 // The text comes from the tests.
        await using var command = new NpgsqlCommand(text, connection);
#pragma warning restore CA2100
        return await command.ExecuteScalarAsync().ConfigureAwait(false) as string;
    }

    private sealed class Changes : IGuildChangePublisher
    {
        public ValueTask GuildPlayerKickedAsync(string playerName) => default;

        public ValueTask GuildDeletedAsync(uint guildId) => default;

        public ValueTask AssignGuildToPlayerAsync(byte serverId, string characterName, GuildMemberStatus status) => default;

        public ValueTask AllianceCreatedAsync(uint masterGuildId, uint memberGuildId) => default;

        public ValueTask AllianceDisbandedAsync(uint masterGuildId, uint memberGuildId) => default;

        public ValueTask GuildHostilityChangedAsync(uint guildIdA, IReadOnlyList<uint> allianceGuildIdsA, uint guildIdB, IReadOnlyList<uint> allianceGuildIdsB, bool created) => default;
    }

    private sealed class Notifier : IFriendNotifier
    {
        public ValueTask ForwardLetterAsync(HNMO.Interfaces.LetterHeader letter) => default;

        public ValueTask FriendRequestAsync(string requester, string receiver, int serverId) => default;

        public ValueTask InitializeMessengerAsync(int serverId, MessengerInitializationData initializationData) => default;

        public ValueTask FriendOnlineStateChangedAsync(int serverId, string player, string friend, int friendServerId) => default;

        public ValueTask ChatRoomCreatedAsync(int serverId, ChatServerAuthenticationInfo playerAuthenticationInfo, string friendName) => default;
    }

    /// <summary>Nothing here needs a chat.</summary>
    private class NoChat : DispatchProxy
    {
        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) => throw new NotSupportedException();
    }
}
