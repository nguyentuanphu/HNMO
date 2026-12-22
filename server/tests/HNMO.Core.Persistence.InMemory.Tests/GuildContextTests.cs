// <copyright file="GuildContextTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.InMemory.Tests;

using HNMO.DataModel.Entities;
using HNMO.Interfaces;
using Guild = HNMO.DataModel.Entities.Guild;

/// <summary>Tests the guilds in memory (section 5.5 and INM-14).</summary>
/// <remarks>INM-14 calls a method <c>CreateGuildAsync</c> of the context, which the contract doesn't have. The guild server creates the guild with its two objects, and so do the tests.</remarks>
[TestFixture]
internal class GuildContextTests
{
    private InMemoryPersistenceContextProvider _provider = null!;
    private IGuildServerContext _context = null!;

    /// <summary>Creates an empty context.</summary>
    [SetUp]
    public void SetUp()
    {
        this._provider = new InMemoryPersistenceContextProvider();
        this._context = this._provider.CreateNewGuildContext();
    }

    /// <summary>Removes the context.</summary>
    [TearDown]
    public void TearDown() => this._context.Dispose();

    /// <summary>INM-14: a guild is found by its name.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task Inm14GuildIsFoundByItsNameAsync()
    {
        var guild = this.CreateGuild("Vanguard", "masterName");
        Assert.That(guild.Members.Single().Status, Is.EqualTo(GuildPosition.GuildMaster));
        Assert.That(await this._context.GuildWithNameExistsAsync("vanguard").ConfigureAwait(false), Is.True);
        Assert.That(await this._context.GuildWithNameExistsAsync("Vanguar").ConfigureAwait(false), Is.False);
        Assert.That(await this._context.GetPersistentGuildIdByNameAsync("vanguard").ConfigureAwait(false), Is.EqualTo(guild.Id));
        Assert.That(await this._context.GetPersistentGuildIdByNameAsync("Vanguard").ConfigureAwait(false), Is.EqualTo(guild.Id));
        Assert.That(await this._context.GetPersistentGuildIdByNameAsync("Missing").ConfigureAwait(false), Is.Null);
    }

    /// <summary>The exact name comes first, then the first one with other letters.</summary>
    /// <param name="name">The name.</param>
    /// <param name="expected">The expected guild.</param>
    /// <returns>The task.</returns>
    [TestCase("wolves", 1)]
    [TestCase("WOLVES", 0)]
    public async Task ExactNameComesFirstAsync(string name, int expected)
    {
        var guilds = new[] { this.CreateGuild("Wolves", "a"), this.CreateGuild("wolves", "b") };
        Assert.That(await this._context.GetPersistentGuildIdByNameAsync(name).ConfigureAwait(false), Is.EqualTo(guilds[expected].Id));
    }

    /// <summary>The names of guilds, members and masters.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task NamesAreFoundByTheIdentifiersAsync()
    {
        var first = this.CreateGuild("First", "FirstMaster", "Member");
        var second = this.CreateGuild("Second", "SecondMaster");
        this.CreateGuild("Third", "ThirdMaster");
        var ids = new[] { first.Id, second.Id, Guid.NewGuid() };
        Assert.That(
            await this._context.GetPersistentGuildNamesAsync(ids).ConfigureAwait(false),
            Is.EquivalentTo(new Dictionary<Guid, string> { [first.Id] = "First", [second.Id] = "Second" }));
        Assert.That(
            await this._context.GetGuildMasterNamesAsync(ids).ConfigureAwait(false),
            Is.EquivalentTo(new Dictionary<Guid, string> { [first.Id] = "FirstMaster", [second.Id] = "SecondMaster" }));
        Assert.That((await this._context.GetMemberNamesAsync(first.Id).ConfigureAwait(false)).Values, Is.EquivalentTo(new[] { "FirstMaster", "Member" }));
        Assert.That((await this._context.GetMemberNamesAsync(first.Id).ConfigureAwait(false)).Keys, Is.EquivalentTo(first.Members.Select(x => x.Id)));
        Assert.That(await this._context.GetMemberNamesAsync(Guid.NewGuid()).ConfigureAwait(false), Is.Empty);
    }

    /// <summary>The membership is found by the exact name of the character.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task MembershipNeedsTheExactNameAsync()
    {
        this.CreateGuild("First", "Master", "Member");
        var membership = await this._context.GetGuildMembershipAsync("Member").ConfigureAwait(false);
        Assert.That((membership!.GuildName, membership.Position), Is.EqualTo(("First", GuildPosition.NormalMember)));
        Assert.That(await this._context.GetGuildMembershipAsync("member").ConfigureAwait(false), Is.Null);
        this._context.CreateNew<Character>().Name = "Alone";
        Assert.That(await this._context.GetGuildMembershipAsync("Alone").ConfigureAwait(false), Is.Null);
    }

    /// <summary>The search ignores upper and lower case and is ordered by the name; the pages don't overlap.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task SearchIsOrderedByTheNameAsync()
    {
        foreach (var name in new[] { "Wolfpack", "Alpha", "awolf", "BlueWOLF", "Beta" })
        {
            this.CreateGuild(name, name + "M");
        }

        Assert.That(await NamesAsync(this._context.SearchGuildsAsync("wolf", 0, 10)).ConfigureAwait(false), Is.EqualTo(new[] { "awolf", "BlueWOLF", "Wolfpack" }));
        Assert.That(await NamesAsync(this._context.SearchGuildsAsync("wolf", 1, 1)).ConfigureAwait(false), Is.EqualTo(new[] { "BlueWOLF" }));
        Assert.That(await NamesAsync(this._context.GetGuildsOrderedByNameAsync(0, 3)).ConfigureAwait(false), Is.EqualTo(new[] { "Alpha", "awolf", "Beta" }));
        Assert.That(await NamesAsync(this._context.GetGuildsOrderedByNameAsync(3, 3)).ConfigureAwait(false), Is.EqualTo(new[] { "BlueWOLF", "Wolfpack" }));
        Assert.That(await this._context.CountGuildsAsync("WOLF").ConfigureAwait(false), Is.EqualTo(3));
        Assert.That(await this._context.CountGuildsAsync("x").ConfigureAwait(false), Is.Zero);
        Assert.That(await this._context.CountGuildsAsync(string.Empty).ConfigureAwait(false), Is.EqualTo(5));
    }

    /// <summary>The search compares by the rules of the language, the count by the characters (section 5.5).</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task SearchAndCountCompareDifferentlyAsync()
    {
        this.CreateGuild("Caf\u00e9", "Master");
        Assert.That(await NamesAsync(this._context.SearchGuildsAsync("cafe\u0301", 0, 10)).ConfigureAwait(false), Has.Count.EqualTo(1));
        Assert.That(await this._context.CountGuildsAsync("cafe\u0301").ConfigureAwait(false), Is.Zero);
    }

    /// <summary>The guilds of an alliance and the numbers of all guilds.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task AlliancesAreCountedOnceAsync()
    {
        var master = this.CreateGuild("Leader", "a");
        var member = this.CreateGuild("Follower", "b");
        var otherMaster = this.CreateGuild("OtherLeader", "c");
        this.CreateGuild("Alone", "d");
        master.AllianceGuild = master;
        member.AllianceGuild = master;
        otherMaster.AllianceGuild = otherMaster;
        Assert.That(await this._context.GetAlliancesAsync(master.Id).ConfigureAwait(false), Is.EqualTo(new[] { master, member }));
        Assert.That(await this._context.GetAlliancesAsync(member.Id).ConfigureAwait(false), Is.Empty);
        Assert.That(await this._context.GetAllianceMasterIdsAsync().ConfigureAwait(false), Is.EquivalentTo(new[] { master.Id, otherMaster.Id }));
        var statistics = await this._context.GetGuildStatisticsAsync().ConfigureAwait(false);
        Assert.That((statistics.GuildCount, statistics.AllianceCount), Is.EqualTo((4, 2)));
    }

    private static async Task<List<string?>> NamesAsync(ValueTask<IEnumerable<Guild>> guilds) => (await guilds.ConfigureAwait(false)).Select(x => x.Name).ToList();

    private Guild CreateGuild(string name, params string[] members)
    {
        var guild = this._context.CreateNew<Guild>();
        guild.Name = name;
        foreach (var memberName in members)
        {
            var character = this._context.CreateNew<Character>();
            character.Name = memberName;
            var member = this._context.CreateNew<GuildMember>(character.Id);
            Assert.That(member.Id, Is.EqualTo(character.Id));
            member.GuildId = guild.Id;
            member.Status = guild.Members.Count == 0 ? GuildPosition.GuildMaster : GuildPosition.NormalMember;
            guild.Members.Add(member);
        }

        return guild;
    }
}
