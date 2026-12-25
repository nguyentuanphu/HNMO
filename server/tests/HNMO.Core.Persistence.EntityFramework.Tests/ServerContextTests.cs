// <copyright file="ServerContextTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework.Tests;

using System.Collections.Generic;
using HNMO.Interfaces;
using HNMO.Persistence.EntityFramework.Model;
using Microsoft.Extensions.Logging.Abstractions;
using Friend = HNMO.Interfaces.Friend;
using Guild = HNMO.Persistence.EntityFramework.Model.Guild;

/// <summary>Tests the contexts for guilds, friends and the configuration with a real database.</summary>
[TestFixture]
public class ServerContextTests
{
    private readonly Dictionary<string, Guid> _characters = [];
    private TestDatabase _database = null!;
    private CacheAwareRepositoryProvider _provider = null!;
    private Guid _firstConfiguration;

    /// <summary>Creates a database with four characters.</summary>
    /// <returns>The task.</returns>
    [SetUp]
    public async Task CreateDatabaseAsync()
    {
        this._database = await TestDatabase.CreateAsync().ConfigureAwait(false);
        this._provider = new(() => new EntityDataContext(this._database.Options), () => new ConfigurationContext(this._database.Options));
        this._firstConfiguration = GuidV7.NewGuid();
        var configuration = new GameConfiguration { Id = this._firstConfiguration };
        var characterClass = new CharacterClass { Id = Guid.NewGuid() };
        configuration.RawCharacterClasses.Add(characterClass);
        var account = new Account { Id = Guid.NewGuid(), LoginName = "test" };
        this._characters.Clear();
        foreach (var name in new[] { "Alpha", "Beta", "Gamma", "Delta" })
        {
            var character = new Character { Id = Guid.NewGuid(), Name = name, RawCharacterClass = characterClass };
            account.RawCharacters.Add(character);
            this._characters.Add(name, character.Id);
        }

        await using var context = new EntityDataContext(this._database.Options);
        context.AddRange(new GameConfiguration { Id = Guid.Parse("ffffffff-ffff-7fff-bfff-ffffffffffff") }, configuration, account);
        await context.SaveChangesAsync().ConfigureAwait(false);
    }

    /// <summary>Deletes the database.</summary>
    /// <returns>The task.</returns>
    [TearDown]
    public async Task DeleteDatabaseAsync()
    {
        if (this._database is { } database)
        {
            await database.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>A friendship is asked for, accepted and deleted. Each direction is one of its own.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task FriendsAsync()
    {
        var (alpha, beta) = (this._characters["Alpha"], this._characters["Beta"]);
        using (var context = this.CreateFriendContext())
        {
            Assert.That(await context.CharacterExistsAsync("Alpha").ConfigureAwait(false), Is.True);
            Assert.That(await context.CharacterExistsAsync("alpha").ConfigureAwait(false), Is.False);
            var request = await context.CreateNewFriendAsync("Alpha", "Beta").ConfigureAwait(false);
            Assert.That((request.CharacterId, request.FriendId, request.Accepted, request.RequestOpen), Is.EqualTo((alpha, beta, false, true)));
            var accepted = await context.CreateNewFriendAsync("Alpha", "Gamma").ConfigureAwait(false);
            (accepted.RequestOpen, accepted.Accepted) = (false, true);
            await context.CreateNewFriendAsync("Beta", "Alpha").ConfigureAwait(false);
            Assert.That(await context.SaveChangesAsync().ConfigureAwait(false), Is.True);
            var unknown = await context.CreateNewFriendAsync("Alpha", "beta").ConfigureAwait(false);
            Assert.That((unknown.CharacterId, unknown.FriendId), Is.EqualTo((alpha, Guid.Empty)));
        }

        using var other = this.CreateFriendContext();
        Assert.That(
            (await other.GetFriendsAsync(alpha).ConfigureAwait(false)).Select(x => (x.CharacterName, x.FriendName, x.CharacterId, x.FriendId, x.Accepted, x.RequestOpen)),
            Is.EquivalentTo(new[] { ("Alpha", "Beta", alpha, beta, false, true), ("Alpha", "Gamma", alpha, this._characters["Gamma"], true, false) }));
        Assert.That((await other.GetFriendsAsync(alpha).ConfigureAwait(false)).Select(x => x.Id), Has.None.EqualTo(Guid.Empty));
        Assert.That(await other.GetFriendNamesAsync(alpha).ConfigureAwait(false), Is.EquivalentTo(new[] { "Beta", "Gamma" }));
        Assert.That(await other.GetFriendNamesAsync(this._characters["Gamma"]).ConfigureAwait(false), Is.Empty);
        Assert.That(await other.GetOpenFriendRequesterNamesAsync(beta).ConfigureAwait(false), Is.EqualTo(new[] { "Alpha" }));
        Assert.That(await other.GetOpenFriendRequesterNamesAsync(this._characters["Gamma"]).ConfigureAwait(false), Is.Empty);
        Assert.That(await other.GetFriendByNamesAsync("Gamma", "Alpha").ConfigureAwait(false), Is.Null);
        Assert.That(await other.GetFriendByNamesAsync("Alpha", "beta").ConfigureAwait(false), Is.Null);

        var friend = (await other.GetFriendByNamesAsync("Alpha", "Beta").ConfigureAwait(false))!;
        (friend.Accepted, friend.RequestOpen) = (true, false);
        await other.DeleteAsync("Beta", "Alpha").ConfigureAwait(false);
        await other.DeleteAsync("Delta", "Alpha").ConfigureAwait(false);
        await other.SaveChangesAsync().ConfigureAwait(false);
        Assert.That(await this._database.GetTextAsync("""SELECT string_agg("Accepted" || ':' || "RequestOpen", ',') FROM friend."Friend" """).ConfigureAwait(false), Is.EqualTo("true:false,true:false"));
    }

    /// <summary>The names of guilds and members are found.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task GuildNamesAsync()
    {
        var (upper, lower, empty) = (CreateGuild("STARS"), CreateGuild("stars"), CreateGuild("Empty"));
        this.AddMember(upper, "Alpha", GuildPosition.GuildMaster);
        this.AddMember(upper, "Beta", GuildPosition.BattleMaster);
        this.AddMember(lower, "Gamma", GuildPosition.GuildMaster);
        await this.StoreAsync(upper, lower, empty).ConfigureAwait(false);
        using var context = this.CreateGuildContext();
        Assert.That(await context.GuildWithNameExistsAsync("sTARS").ConfigureAwait(false), Is.True);
        Assert.That(await context.GuildWithNameExistsAsync("star").ConfigureAwait(false), Is.False);
        Assert.That(await context.GetPersistentGuildIdByNameAsync("stars").ConfigureAwait(false), Is.EqualTo(lower.Id));
        Assert.That(await context.GetPersistentGuildIdByNameAsync("STARS").ConfigureAwait(false), Is.EqualTo(upper.Id));
        Assert.That(await context.GetPersistentGuildIdByNameAsync("EMPTY").ConfigureAwait(false), Is.EqualTo(empty.Id));
        Assert.That(await context.GetPersistentGuildIdByNameAsync("star").ConfigureAwait(false), Is.Null);
        Assert.That(await context.GetPersistentGuildNamesAsync([upper.Id, empty.Id, Guid.NewGuid()]).ConfigureAwait(false), Is.EquivalentTo(new Dictionary<Guid, string> { [upper.Id] = "STARS", [empty.Id] = "Empty" }));
        Assert.That(await context.GetMemberNamesAsync(upper.Id).ConfigureAwait(false), Is.EquivalentTo(new Dictionary<Guid, string> { [this._characters["Alpha"]] = "Alpha", [this._characters["Beta"]] = "Beta" }));
        Assert.That(await context.GetGuildMasterNamesAsync([upper.Id, empty.Id]).ConfigureAwait(false), Is.EquivalentTo(new Dictionary<Guid, string> { [upper.Id] = "Alpha" }));
        Assert.That(await context.GetGuildMembershipAsync("Beta").ConfigureAwait(false), Is.EqualTo(new GuildMembership(upper.Id, "STARS", GuildPosition.BattleMaster)));
        Assert.That(await context.GetGuildMembershipAsync("beta").ConfigureAwait(false), Is.Null);
        Assert.That(await context.GetGuildMembershipAsync("Delta").ConfigureAwait(false), Is.Null);
    }

    /// <summary>Guilds are loaded with their members, and with the leading guild of their alliance, also if it leads itself.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task AlliancesAsync()
    {
        var (master, ally, enemy) = (CreateGuild("Master"), CreateGuild("Ally"), CreateGuild("a%b_c"));
        this.AddMember(ally, "Beta", GuildPosition.GuildMaster);
        await this.StoreAsync(master, ally, enemy).ConfigureAwait(false);
        await using (var database = new GuildContext(this._database.Options))
        {
            foreach (var guild in database.Set<Guild>().Where(x => x.Id != enemy.Id))
            {
                guild.AllianceGuildId = master.Id;
                guild.HostilityId = enemy.Id;
            }

            await database.SaveChangesAsync().ConfigureAwait(false);
        }

        using var context = this.CreateGuildContext();
        var alliance = (await context.GetAlliancesAsync(master.Id).ConfigureAwait(false)).ToDictionary(x => x.Name!);
        Assert.That(alliance.Keys, Is.EquivalentTo(new[] { "Master", "Ally" }));
        Assert.That((alliance["Ally"].AllianceGuild, alliance["Master"].AllianceGuild), Is.EqualTo((alliance["Master"], alliance["Master"])));
        Assert.That(alliance["Ally"].Hostility, Is.SameAs(alliance["Master"].Hostility).And.Not.Null);
        Assert.That(alliance["Ally"].Members.Single().Id, Is.EqualTo(this._characters["Beta"]));
        Assert.That(await context.GetAlliancesAsync(ally.Id).ConfigureAwait(false), Is.Empty);
        Assert.That(await context.GetAllianceMasterIdsAsync().ConfigureAwait(false), Is.EqualTo(new[] { master.Id }));
        Assert.That(await context.GetGuildStatisticsAsync().ConfigureAwait(false), Is.EqualTo(new GuildStatistics(3, 1)));
        Assert.That(context.HasChanges, Is.False);

        // The changes of a loaded guild are stored, and its members go with it.
        alliance["Ally"].Notice = "news";
        await context.SaveChangesAsync().ConfigureAwait(false);
        Assert.That(await this._database.GetTextAsync("""SELECT "Notice" FROM guild."Guild" WHERE "Name" = 'Ally'""").ConfigureAwait(false), Is.EqualTo("news"));
        await context.DeleteAsync(alliance["Ally"]).ConfigureAwait(false);
        await context.SaveChangesAsync().ConfigureAwait(false);
        Assert.That(await this._database.GetTextAsync("""SELECT (SELECT count(*) FROM guild."Guild") || ':' || (SELECT count(*) FROM guild."GuildMember")""").ConfigureAwait(false), Is.EqualTo("2:0"));
    }

    /// <summary>A part of the guilds is found by a part of the name. The characters <c>%</c> and <c>_</c> mean themselves.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task GuildsAreSearchedAsync()
    {
        await this.StoreAsync(CreateGuild("Dark"), CreateGuild("Ark"), CreateGuild("Park"), CreateGuild("Zoo%"), CreateGuild("Bo_c")).ConfigureAwait(false);
        using var context = this.CreateGuildContext();
        Assert.That(GetNames(await context.GetGuildsOrderedByNameAsync(1, 3).ConfigureAwait(false)), Is.EqualTo(new[] { "Bo_c", "Dark", "Park" }));
        Assert.That(GetNames(await context.SearchGuildsAsync("ARK", 0, 9).ConfigureAwait(false)), Is.EqualTo(new[] { "Ark", "Dark", "Park" }));
        Assert.That(GetNames(await context.SearchGuildsAsync("ark", 1, 1).ConfigureAwait(false)), Is.EqualTo(new[] { "Dark" }));
        Assert.That(GetNames(await context.SearchGuildsAsync("%", 0, 9).ConfigureAwait(false)), Is.EqualTo(new[] { "Zoo%" }));
        Assert.That(GetNames(await context.SearchGuildsAsync("_", 0, 9).ConfigureAwait(false)), Is.EqualTo(new[] { "Bo_c" }));
        Assert.That((await context.CountGuildsAsync("ARK").ConfigureAwait(false), await context.CountGuildsAsync(string.Empty).ConfigureAwait(false), await context.CountGuildsAsync("x").ConfigureAwait(false)), Is.EqualTo((3, 5, 0)));

        static IEnumerable<string?> GetNames(IEnumerable<HNMO.DataModel.Entities.Guild> guilds) => guilds.Select(x => x.Name);
    }

    /// <summary>The context of the configuration finds the first one, and loads it from the database.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ConfigurationIsReadAsync()
    {
        using var context = new GameConfigurationContext(new(this._database.Options), this._provider, NullLogger<GameConfigurationContext>.Instance);
        Assert.That(await context.GetDefaultGameConfigurationIdAsync().ConfigureAwait(false), Is.EqualTo(this._firstConfiguration));
        var configuration = await ((IContext)context).GetByIdAsync<HNMO.DataModel.Configuration.GameConfiguration>(this._firstConfiguration).ConfigureAwait(false);
        Assert.That(configuration!.CharacterClasses, Has.Count.EqualTo(1));
        configuration.MaximumLevel = 5;
        Assert.That(context.HasChanges, Is.False);
        await using (var database = new EntityDataContext(this._database.Options))
        {
            await Microsoft.EntityFrameworkCore.RelationalDatabaseFacadeExtensions.ExecuteSqlRawAsync(database.Database, """TRUNCATE config."GameConfiguration" CASCADE""").ConfigureAwait(false);
        }

        Assert.That(await context.GetDefaultGameConfigurationIdAsync().ConfigureAwait(false), Is.Null);
    }

    private static Guild CreateGuild(string name) => new() { Id = Guid.NewGuid(), Name = name };

    private void AddMember(Guild guild, string name, GuildPosition position) => guild.RawMembers.Add(new() { Id = this._characters[name], Status = position });

    private async Task StoreAsync(params Guild[] guilds)
    {
        await using var context = new GuildContext(this._database.Options);
        context.AddRange(guilds);
        await context.SaveChangesAsync().ConfigureAwait(false);
    }

    private GuildServerContext CreateGuildContext() => new(new(this._database.Options), this._provider, NullLogger<GuildServerContext>.Instance);

    private FriendServerContext CreateFriendContext() => new(new(this._database.Options), this._provider, NullLogger<FriendServerContext>.Instance);
}
