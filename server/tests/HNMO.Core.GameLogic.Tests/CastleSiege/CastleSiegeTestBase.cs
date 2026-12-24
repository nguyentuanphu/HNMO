// <copyright file="CastleSiegeTestBase.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.CastleSiege;

using System.Collections.Immutable;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.CastleSiege;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlayerActions;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Tests.Bridge;
using HNMO.GameLogic.Tests.Players;
using HNMO.GameLogic.Tests.World;
using HNMO.Interfaces;
using HNMO.Pathfinding;
using HNMO.Persistence;
using Guild = HNMO.DataModel.Entities.Guild;
using Model = HNMO.Persistence.BasicModel;

/// <summary>A server with a castle and some guilds. The time zone is UTC, and the week begins on Sunday, the 4th of January 2026.</summary>
internal abstract class CastleSiegeTestBase : GameContextTestBase
{
    /// <summary>The guardsman who registers guilds.</summary>
    protected const short Guardsman = 224;

    private readonly Dictionary<uint, Guild> _guilds = [];

    /// <summary>Gets the settings.</summary>
    protected Model.CastleSiegeConfiguration Settings { get; private set; } = null!;

    /// <summary>Gets the plug-in.</summary>
    protected CastleSiegePlugIn PlugIn { get; private set; } = null!;

    /// <summary>Gets the siege.</summary>
    protected CastleSiegeContext Siege => CastleSiegePlugIn.GetContext(this.Game)!;

    /// <summary>Gets the map of the castle.</summary>
    protected Model.GameMapDefinition Castle { get; private set; } = null!;

    /// <summary>Gets the hunting zone.</summary>
    protected Model.GameMapDefinition HuntZone { get; private set; } = null!;

    /// <summary>Makes the server.</summary>
    /// <returns>The task.</returns>
    [SetUp]
    public async Task SetUpSiegeAsync()
    {
        this._guilds.Clear();
        this.World.Configuration.MaximumInventoryMoney = 2_000_000_000;
        this.World.Class.BaseAttributeValues.Add(new Model.ConstValueAttribute(100, ModelBuilder.Stored(Stats.MaximumHealth)) { Id = Guid.NewGuid() });
        (this.Castle, this.HuntZone) = (Map(30), Map(31));
        foreach (var map in new[] { this.Castle, this.HuntZone })
        {
            map.SafezoneMap = this.World.SecondMap.Definition;
            map.ExitGates.Add(new Model.ExitGate { Id = Guid.NewGuid(), Map = map, X1 = 100, X2 = 100, Y1 = 100, Y2 = 100, IsSpawnGate = true });
            this.World.Configuration.Maps.Add(map);
        }

        this.World.SecondMap.Definition.ExitGates.Add(new Model.ExitGate { Id = Guid.NewGuid(), Map = this.World.SecondMap.Definition, X1 = 20, X2 = 20, Y1 = 30, Y2 = 30, IsSpawnGate = true });
        this.Settings = CreateSettings(this.Castle, this.HuntZone);
        this.World.Configuration.CastleSiegeConfiguration = this.Settings;
        this.World.ServerConfiguration.Maps.Add(this.Castle);
        this.PlugIn = new();
        await this.ReplaceGameAsync(0).ConfigureAwait(false);
        this.FakeGuildServer();
    }

    /// <summary>Makes the usual timetable.</summary>
    /// <returns>The timetable.</returns>
    protected static List<Model.CastleSiegeStateScheduleEntry> CreateSchedule() =>
    [
        .. new[]
        {
            (CastleSiegeState.Idle1, DayOfWeek.Sunday, 0, 0),
            (CastleSiegeState.RegisterGuild, DayOfWeek.Monday, 0, 0),
            (CastleSiegeState.Idle2, DayOfWeek.Tuesday, 0, 0),
            (CastleSiegeState.RegisterMark, DayOfWeek.Wednesday, 0, 0),
            (CastleSiegeState.Idle3, DayOfWeek.Thursday, 0, 0),
            (CastleSiegeState.Notify, DayOfWeek.Friday, 0, 0),
            (CastleSiegeState.Ready, DayOfWeek.Saturday, 18, 0),
            (CastleSiegeState.Start, DayOfWeek.Saturday, 20, 0),
            (CastleSiegeState.End, DayOfWeek.Saturday, 22, 0),
            (CastleSiegeState.EndCycle, DayOfWeek.Saturday, 22, 5),
        }.Select(x => new Model.CastleSiegeStateScheduleEntry { Id = Guid.NewGuid(), State = x.Item1, DayOfWeek = x.Item2, Hour = (byte)x.Item3, Minute = (byte)x.Item4 }),
    ];

    /// <summary>Gets a time of the week.</summary>
    /// <param name="day">The day.</param>
    /// <param name="time">The time, like 18:30.</param>
    /// <returns>The time.</returns>
    protected static DateTime At(DayOfWeek day, string time) => new DateTime(2026, 1, 4, 0, 0, 0, DateTimeKind.Utc).AddDays((int)day) + TimeSpan.Parse(time, System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>Gives a player a position in a guild.</summary>
    /// <param name="player">The player.</param>
    /// <param name="guildId">The number of the guild.</param>
    /// <param name="position">The position.</param>
    protected static void Join(Player player, uint guildId, GuildPosition position = GuildPosition.GuildMaster) => player.GuildStatus = new(guildId, position);

    /// <summary>Lets a player talk to an NPC.</summary>
    /// <param name="player">The player.</param>
    /// <param name="number">The number of the NPC.</param>
    /// <param name="window">Its window.</param>
    /// <returns>The task.</returns>
    protected static async Task TalkAsync(Player player, short number, NpcWindow window = NpcWindow.CastleSiegeGuardsman)
    {
        var definition = new Model.MonsterDefinition { Id = Guid.NewGuid(), NpcWindow = window, Number = number, Designation = "Guard" };
        await new TalkNpcAction().TalkToNpcAsync(player, new NonPlayerCharacter(new Model.MonsterSpawnArea(), definition, player.CurrentMap!) { Position = player.Position }).ConfigureAwait(false);
        Assert.That(player.OpenedNpc?.Definition.Number, Is.EqualTo(number));
        ((PlayerViews)player.ViewPlugIns).TakeLog();
    }

    /// <summary>Brings a player to a map.</summary>
    /// <param name="player">The player.</param>
    /// <param name="map">The map.</param>
    /// <returns>The task.</returns>
    protected static async Task GoAsync(Player player, GameMapDefinition map)
    {
        Assert.That(await player.WarpToAsync(map.ExitGates.First()).ConfigureAwait(false), Is.True);
        await player.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
        ((PlayerViews)player.ViewPlugIns).TakeLog();
    }

    /// <summary>Begins with another server.</summary>
    /// <param name="serverId">Its number.</param>
    /// <param name="realm">Its kind.</param>
    /// <returns>The task.</returns>
    protected async Task ReplaceGameAsync(byte serverId, RealmKind realm = RealmKind.SeasonSix)
    {
        await this.Game.DisposeAsync().ConfigureAwait(false);
        this.StartGame(serverId, realm);
    }

    /// <summary>Goes on with another server.</summary>
    /// <param name="serverId">Its number.</param>
    /// <param name="realm">Its kind.</param>
    protected void StartGame(byte serverId, RealmKind realm = RealmKind.SeasonSix) => this.Game = new ServerGame(this.World, serverId, realm) { ServerTimeZone = TimeZoneInfo.Utc };

    /// <summary>Lets the siege go on at a time of the week.</summary>
    /// <param name="day">The day.</param>
    /// <param name="time">The time.</param>
    /// <param name="isContinued">Whether the server does something then.</param>
    /// <returns>The task.</returns>
    protected async Task GoToAsync(DayOfWeek day, string time, bool isContinued = true)
    {
        this.World.Clock.Shift += At(day, time) - this.World.Clock.UtcNow;
        if (isContinued)
        {
            await this.PlugIn.ExecuteTaskAsync(this.Game).ConfigureAwait(false);
        }
    }

    /// <summary>Makes a guild with its master and members, whose number is the place in the list, beginning with 1.</summary>
    /// <param name="name">The name.</param>
    /// <param name="members">The number of members.</param>
    /// <param name="level">The level of the master.</param>
    /// <param name="masterLevel">The master level of the master.</param>
    /// <param name="alliance">The leading guild of the alliance.</param>
    /// <returns>The guild.</returns>
    protected async Task<Guild> AddGuildAsync(string name, int members = 20, int level = 400, int masterLevel = 0, Guild? alliance = null)
    {
        using var characters = this.World.PersistenceContextProvider.CreateNewTypedContext(typeof(Character), false, this.World.Configuration);
        var master = characters.CreateNew<Character>();
        master.Name = name + "Master";
        master.Attributes.Add(characters.CreateNew<AttributeSystem.StatAttribute>(ModelBuilder.Stored(Stats.Level), (float)level));
        master.Attributes.Add(characters.CreateNew<AttributeSystem.StatAttribute>(ModelBuilder.Stored(Stats.MasterLevel), (float)masterLevel));
        Assert.That(await characters.SaveChangesAsync().ConfigureAwait(false), Is.True);

        using var context = this.World.PersistenceContextProvider.CreateNewGuildContext();
        var guild = context.CreateNew<Guild>();
        guild.Name = name;
        guild.Logo = [(byte)(this._guilds.Count + 1)];
        for (var i = 0; i < members; i++)
        {
            var member = context.CreateNew<GuildMember>();
            (member.Id, member.GuildId, member.Status) = (i == 0 ? master.Id : Guid.NewGuid(), guild.Id, i == 0 ? GuildPosition.GuildMaster : GuildPosition.NormalMember);
            guild.Members.Add(member);
        }

        if (alliance is not null)
        {
            var leader = (await context.GetByIdAsync<Guild>(alliance.Id).ConfigureAwait(false))!;
            (guild.AllianceGuild, leader.AllianceGuild) = (leader, leader);
            alliance.AllianceGuild = alliance;
        }

        Assert.That(await context.SaveChangesAsync().ConfigureAwait(false), Is.True);
        this._guilds.Add((uint)this._guilds.Count + 1, guild);
        return guild;
    }

    /// <summary>Changes what is stored about the castle.</summary>
    /// <param name="change">The change.</param>
    /// <returns>The task.</returns>
    protected async Task StoreAsync(Action<CastleSiegeData, IContext> change)
    {
        using var context = this.World.PersistenceContextProvider.CreateNewTypedContext(typeof(CastleSiegeData), false, this.World.Configuration);
        change((await context.GetAsync<CastleSiegeData>().ConfigureAwait(false)).FirstOrDefault() ?? context.CreateNew<CastleSiegeData>(), context);
        Assert.That(await context.SaveChangesAsync().ConfigureAwait(false), Is.True);
    }

    /// <summary>Reads what is stored about the castle.</summary>
    /// <returns>The castle.</returns>
    protected async Task<CastleSiegeData> LoadAsync()
    {
        using var context = this.World.PersistenceContextProvider.CreateNewTypedContext(typeof(CastleSiegeData), false, this.World.Configuration);
        return (await context.GetAsync<CastleSiegeData>().ConfigureAwait(false)).Single();
    }

    /// <summary>Lets a player with a level and money come into the world.</summary>
    /// <param name="name">The name.</param>
    /// <param name="guildId">The number of the guild; 0 for none.</param>
    /// <param name="position">The position in it.</param>
    /// <param name="money">The money.</param>
    /// <param name="level">The level.</param>
    /// <returns>The player and what its client is told.</returns>
    protected async Task<(Player Player, PlayerViews Views)> ComeAsync(string name, uint guildId = 0, GuildPosition position = GuildPosition.GuildMaster, int money = 0, int level = 400)
    {
        var player = await this.EnterAsync(name).ConfigureAwait(false);
        player.Attributes!.AddElement(new AttributeSystem.SimpleElement(level - player.Attributes[Stats.Level]), Stats.Level);
        Assert.That(player.TryAddMoney(money), Is.True);
        if (guildId > 0)
        {
            Join(player, guildId, position);
        }

        var views = (PlayerViews)player.ViewPlugIns;
        views.TakeLog();
        return (player, views);
    }

    /// <summary>Registers guilds, one after the other.</summary>
    /// <param name="guilds">The guilds and their marks.</param>
    /// <returns>The task.</returns>
    protected async Task RegisterAsync(params (Guid GuildId, int Marks)[] guilds)
    {
        using var context = this.World.PersistenceContextProvider.CreateNewTypedContext(typeof(CastleSiegeGuildRegistration), false, this.World.Configuration);
        for (var i = 0; i < guilds.Length; i++)
        {
            var registration = context.CreateNew<CastleSiegeGuildRegistration>();
            (registration.GuildId, registration.GuildName, registration.Marks, registration.RegistrationOrder) = (guilds[i].GuildId, $"G{i}", guilds[i].Marks, i + 1);
        }

        await context.SaveChangesAsync().ConfigureAwait(false);
    }

    private static Model.CastleSiegeConfiguration CreateSettings(Model.GameMapDefinition castle, Model.GameMapDefinition huntZone)
    {
        var result = new Model.CastleSiegeConfiguration
        {
            Id = Guid.NewGuid(), Enabled = true, CastleSiegeMapDefinition = castle, LandOfTrialsMapDefinition = huntZone, GateBuyPrice = 9_500_000, StatueBuyPrice = 4_500_000,
        };
        CreateSchedule().ForEach(result.StateSchedule.Add);
        foreach (var (number, instance) in new[] { (CastleSiegeRules.GateNumber, 1), (CastleSiegeRules.GateNumber, 2), (CastleSiegeRules.StatueNumber, 1) })
        {
            result.NpcDefinitions.Add(new Model.CastleSiegeNpcDefinition { Id = Guid.NewGuid(), MonsterDefinition = Npc(number), InstanceId = (byte)instance, SpawnX = 90, SpawnY = 80 });
        }

        foreach (var (upgrades, values) in new (ICollection<CastleSiegeUpgradeDefinition> Upgrades, int[] Values)[]
        {
            (result.GateDefenseUpgrades, [100, 180, 300, 520]), (result.GateLifeUpgrades, [1_900_000, 2_500_000, 3_500_000]),
            (result.StatueDefenseUpgrades, [80, 180, 340, 550]), (result.StatueLifeUpgrades, [1_500_000, 2_200_000, 3_400_000, 5_000_000]), (result.StatueRegenUpgrades, [0, 1, 2, 3]),
        })
        {
            for (byte i = 0; i < values.Length; i++)
            {
                upgrades.Add(new Model.CastleSiegeUpgradeDefinition { Id = Guid.NewGuid(), Level = i, Value = values[i], RequiredZen = i * 1000, RequiredJewelOfGuardianCount = i });
            }
        }

        return result;
    }

    private void FakeGuildServer()
    {
        var answers = this.World.Servers.Answers;
        answers["GetPersistentGuildIdAsync"] = x => this._guilds.GetValueOrDefault((uint)x[0]!)?.Id;
        answers["GetPersistentAllianceMasterGuildIdAsync"] = x => this._guilds.GetValueOrDefault((uint)x[0]!) is { AllianceGuild: Guild master } ? master.Id : null;
        answers["GetPersistentGuildNameAsync"] = x => this._guilds.Values.FirstOrDefault(guild => guild.Id == (Guid)x[0]!)?.Name;
        answers["GetPersistentGuildIdByNameAsync"] = x => this._guilds.Values.FirstOrDefault(guild => guild.Name == (string)x[0]!)?.Id;
        answers["GetPersistentGuildNamesAsync"] = x => this._guilds.Values.Where(guild => ((IEnumerable<Guid>)x[0]!).Contains(guild.Id)).ToDictionary(guild => guild.Id, guild => guild.Name!);
        answers["GetGuildIdAsync"] = x => this._guilds.FirstOrDefault(guild => guild.Value.Id == (Guid)x[0]!).Key;
        answers["GetGuildAsync"] = x => this._guilds.GetValueOrDefault((uint)x[0]!);
        answers["GetGuildListAsync"] = x => ImmutableList.CreateRange(this._guilds[(uint)x[0]!].Members.Select((member, i) => new GuildListEntry { PlayerName = $"M{i}", PlayerPosition = member.Status }));
    }

    private sealed class ServerGame(PlayerWorld world, byte id, RealmKind realm) : GameContext(world.Configuration, world.PersistenceContextProvider, world.PlugInManager, world, realm, world.Clock), IGameServerContext
    {
        public byte Id => id;

        public IGuildServer GuildServer => world.GuildServer;

        public ILoginServer LoginServer => ((IGameServerContext)world).LoginServer;

        public IFriendServer FriendServer => ((IGameServerContext)world).FriendServer;

        public IEventPublisher EventPublisher => world.EventPublisher;

        public GameServerConfiguration ServerConfiguration => ((IGameServerContext)world).ServerConfiguration;

        public bool AreGuildsRival(uint guildId, uint otherGuildId) => false;
    }
}
