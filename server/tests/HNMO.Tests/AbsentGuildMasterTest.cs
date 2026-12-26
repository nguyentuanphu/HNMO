// <copyright file="AbsentGuildMasterTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Collections.Immutable;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.GameplayRules;
using HNMO.GameServer;
using HNMO.Interfaces;
using HNMO.Persistence.BasicModel;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;

/// <summary>
/// Tests for <see cref="AbsentGuildMasterPlugIn"/>: a guild passes to another member when its master is away too long.
/// </summary>
[TestFixture]
public class AbsentGuildMasterTest
{
    private const uint GuildId = 1;
    private static readonly DateTime Start = new(2026, 12, 23, 1, 0, 0, DateTimeKind.Utc);

    private readonly Guid _persistentId = Guid.NewGuid();
    private AbsentGuildMasterStore _store = null!;
    private AbsentGuildMasterPlugIn _plugIn = null!;
    private GuildLimitsPlugIn _limits = null!;
    private Mock<IGuildServer> _guildServer = null!;
    private IGameServerContext _context = null!;
    private List<GuildListEntry> _members = null!;

    /// <summary>Creates a guild with an absent master, an assistant who isn't in the game, and two members who are.</summary>
    [SetUp]
    public async Task SetUpAsync()
    {
        this._store = new AbsentGuildMasterStore();
        this._plugIn = new AbsentGuildMasterPlugIn(this._store);
        this._members =
        [
            Member("Master", GuildPosition.GuildMaster, IGuildServer.OfflineServerId),
            Member("Assistant", GuildPosition.AssistantMaster, IGuildServer.OfflineServerId),
            Member("Strong", GuildPosition.NormalMember, 0),
            Member("Weak", GuildPosition.BattleMaster, 0),
        ];
        this._guildServer = new Mock<IGuildServer>();
        this._guildServer.Setup(s => s.GetPersistentGuildIdAsync(GuildId)).Returns(new ValueTask<Guid?>(this._persistentId));
        this._guildServer.Setup(s => s.GetGuildListAsync(GuildId)).Returns(() => new ValueTask<IImmutableList<GuildListEntry>>(this._members.ToImmutableList()));
        this._guildServer.Setup(s => s.PassLeadershipAsync(GuildId, It.IsAny<string>(), It.IsAny<string>())).Returns(new ValueTask<bool>(true));
        this._context = this.CreateGameServer();
        this._limits = this._context.PlugInManager.GetActivePlugInsOf<IGuildCreatingPlugIn>().OfType<GuildLimitsPlugIn>().First();
        this._limits.Configuration = new GuildLimitsConfiguration { AbsentMasterDays = 10 };
        await this.EnterAsync("Strong", 200).ConfigureAwait(false);
        await this.EnterAsync("Weak", 50).ConfigureAwait(false);
    }

    /// <summary>The rule is off until the host sets days, and then keeps nothing.</summary>
    [Test]
    public async Task NothingHappensUntilTheHostSetsDaysAsync()
    {
        this._limits.Configuration = new GuildLimitsConfiguration();
        await this.RunDaysAsync(0, 40).ConfigureAwait(false);
        this.VerifyPassed(null);
        Assert.That(this._store.Data.Guilds, Is.Empty);
    }

    /// <summary>The days count from the first day on which the rule is on; the member's level must allow to create a guild.</summary>
    [Test]
    public async Task GuildPassesAfterTheDaysAsync()
    {
        await this.RunDaysAsync(0, 10).ConfigureAwait(false);
        this.VerifyPassed(null);

        await this.RunDaysAsync(11, 11).ConfigureAwait(false);
        this.VerifyPassed("Strong");
        Assert.That(this._store.Data.Notices.Keys, Is.EquivalentTo(new[] { "Master", "Assistant" }), "The members in the game have read it.");
        Assert.That(this._store.Data.Notices["Master"], Is.EqualTo(new AbsentGuildMasterData.Notice("Master", "Strong", 10)));
    }

    /// <summary>A master who comes back starts again at zero.</summary>
    [Test]
    public async Task AMasterWhoComesBackKeepsTheGuildAsync()
    {
        await this.RunDaysAsync(0, 8).ConfigureAwait(false);
        this._members[0].ServerId = 3;
        await this.RunDaysAsync(9, 9).ConfigureAwait(false);
        this._members[0].ServerId = IGuildServer.OfflineServerId;
        await this.RunDaysAsync(10, 19).ConfigureAwait(false);
        this.VerifyPassed(null);
        await this.RunDaysAsync(20, 20).ConfigureAwait(false);
        this.VerifyPassed("Strong");
    }

    /// <summary>With one day, a master who left just before midnight still has the whole next day.</summary>
    [Test]
    public async Task OneDayIsAWholeDayAsync()
    {
        this._limits.Configuration = new GuildLimitsConfiguration { AbsentMasterDays = 1 };
        var beforeMidnight = new DateTime(2026, 12, 23, 12, 59, 0, DateTimeKind.Utc); // 23:59 in Sydney
        await this._plugIn.CheckAsync(this._context, beforeMidnight).ConfigureAwait(false);
        await this._plugIn.CheckAsync(this._context, beforeMidnight.AddMinutes(2)).ConfigureAwait(false);
        await this._plugIn.CheckAsync(this._context, beforeMidnight.AddHours(24)).ConfigureAwait(false);
        this.VerifyPassed(null);
        await this._plugIn.CheckAsync(this._context, beforeMidnight.AddHours(24).AddMinutes(2)).ConfigureAwait(false);
        this.VerifyPassed("Strong");
    }

    /// <summary>Weeks without the server count as one day only.</summary>
    [Test]
    public async Task DaysWithoutTheServerDontCountAsync()
    {
        await this.RunDaysAsync(0, 2).ConfigureAwait(false);
        await this.RunDaysAsync(60, 66).ConfigureAwait(false);
        this.VerifyPassed(null);
    }

    /// <summary>The assistant comes first when it was in the game in these days, even while it's not in the game now.</summary>
    [Test]
    public async Task TheAssistantComesFirstAsync()
    {
        await this.RunDaysAsync(0, 4).ConfigureAwait(false);
        this._store.Seen(this._persistentId, "Assistant", 300);
        await this.RunDaysAsync(5, 11).ConfigureAwait(false);
        this.VerifyPassed("Assistant");
    }

    /// <summary>Without a member who may lead a guild, the master stays.</summary>
    [Test]
    public async Task WithoutASuccessorTheMasterStaysAsync()
    {
        this._limits.Configuration!.MinimumCreateLevel = 300;
        await this.RunDaysAsync(0, 30).ConfigureAwait(false);
        this.VerifyPassed(null);
    }

    /// <summary>The day changes at midnight in the server's configured time zone, not always Sydney time.</summary>
    [Test]
    public async Task DayFollowsServerTimeZoneAsync()
    {
        this._limits.Configuration = new GuildLimitsConfiguration { AbsentMasterDays = 1 };
        this._context.ServerTimeZone = TimeZoneInfo.Utc;
        // 13:01 UTC is already the next day in Sydney (+11), but still the same day in UTC.
        await this._plugIn.CheckAsync(this._context, new DateTime(2026, 12, 23, 12, 59, 0, DateTimeKind.Utc)).ConfigureAwait(false);
        await this._plugIn.CheckAsync(this._context, new DateTime(2026, 12, 23, 13, 1, 0, DateTimeKind.Utc)).ConfigureAwait(false);
        Assert.That(this._store.Data.RunDays, Is.EqualTo(1));
        this.VerifyPassed(null);

        // Passing UTC midnight counts the new day.
        await this._plugIn.CheckAsync(this._context, new DateTime(2026, 12, 24, 0, 1, 0, DateTimeKind.Utc)).ConfigureAwait(false);
        Assert.That(this._store.Data.RunDays, Is.EqualTo(2));
        this.VerifyPassed(null);

        await this._plugIn.CheckAsync(this._context, new DateTime(2026, 12, 25, 0, 1, 0, DateTimeKind.Utc)).ConfigureAwait(false);
        Assert.That(this._store.Data.RunDays, Is.EqualTo(3));
        this.VerifyPassed("Strong");
    }

    private static GuildListEntry Member(string name, GuildPosition position, byte serverId)
        => new() { PlayerName = name, PlayerPosition = position, ServerId = serverId };

    private async Task RunDaysAsync(int first, int last)
    {
        for (var day = first; day <= last; day++)
        {
            await this._plugIn.CheckAsync(this._context, Start.AddDays(day)).ConfigureAwait(false);
        }
    }

    private void VerifyPassed(string? successor)
    {
        if (successor is null)
        {
            this._guildServer.Verify(s => s.PassLeadershipAsync(It.IsAny<uint>(), It.IsAny<string>(), It.IsAny<string>()), Times.Never);
            return;
        }

        this._guildServer.Verify(s => s.PassLeadershipAsync(GuildId, "Master", successor), Times.Once);
    }

    private async Task EnterAsync(string name, int level)
    {
        var player = await PlayerTestHelper.CreatePlayerAsync(this._context).ConfigureAwait(false);
        player.SelectedCharacter!.Name = name;
        player.Attributes![Stats.Level] = level;
        player.GuildStatus = new GuildMemberStatus(GuildId, GuildPosition.NormalMember);
        await this._context.AddPlayerAsync(player).ConfigureAwait(false);
    }

    private IGameServerContext CreateGameServer()
    {
        var gameConfiguration = new GameConfiguration();
        gameConfiguration.Maps.Add(new GameMapDefinition());
        var mapInitializer = new MapInitializer(gameConfiguration, new NullLogger<MapInitializer>(), NullDropGenerator.Instance, null);

        var gameServer = new GameServerContext(
            new GameServerDefinition { GameConfiguration = gameConfiguration, ServerConfiguration = new HNMO.DataModel.Configuration.GameServerConfiguration() },
            this._guildServer.Object,
            new Mock<IEventPublisher>().Object,
            new Mock<ILoginServer>().Object,
            new Mock<IFriendServer>().Object,
            new InMemoryPersistenceContextProvider(),
            mapInitializer,
            new NullLoggerFactory(),
            new PlugInManager(new List<HNMO.PlugIns.PlugInConfiguration>(), new NullLoggerFactory(), null, null),
            NullDropGenerator.Instance,
            new ConfigurationChangeMediator());
        mapInitializer.PlugInManager = gameServer.PlugInManager;
        mapInitializer.PathFinderPool = gameServer.PathFinderPool;
        return gameServer;
    }
}
