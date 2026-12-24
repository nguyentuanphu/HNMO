// <copyright file="CastleSiegeHandlerTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.Tests.MessageHandler;

using System.Collections.Immutable;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.CastleSiege;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlayerActions;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Tests.Players;
using HNMO.Interfaces;
using HNMO.Persistence;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests for the packets about the castle siege. The player is the guild master of the owner.</summary>
[TestFixture]
internal class CastleSiegeHandlerTests : HandlerTestBase
{
    private const short Senior = 223;
    private static readonly Guid Owner = Guid.NewGuid();
    private ServerGame? _game;

    private CastleSiegeBattle Battle => CastleSiegePlugIn.GetContext(this._game!)!.Battle;

    /// <summary>Ends the server.</summary>
    /// <returns>The task.</returns>
    [TearDown]
    public async Task EndAsync()
    {
        if (this._game is { } game)
        {
            this._game = null;
            await game.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>Without a siege the questions and the requests of guilds still have an answer.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task WithoutSiegeAsync()
    {
        await this.EnterAsync(SeasonSix).ConfigureAwait(false);
        Assert.That(await this.AskAsync("C1 B2 00", 0xB2).ConfigureAwait(false), Has.Count.EqualTo(1));
        Assert.That(await this.AskAsync("C1 B4", 0xB4).ConfigureAwait(false), Has.Count.EqualTo(1));
        Assert.That(await this.AskAsync("C1 B5", 0xB5).ConfigureAwait(false), Has.Count.EqualTo(1));
        Assert.That(await this.AskAsync("C1 B3 01", 0xB3).ConfigureAwait(false), Is.Empty);
        foreach (var (packet, answer) in new[]
        {
            ("B2 01", "B2 01 00"), ("B2 02 01", "B2 02 00 01"), ("B2 03", "B2 03 02"), ("B2 04 00", "B2 04 00"), ("B2 12 01 01 02", "B2 12 00 01 01 02"),
            ("B9 02", "B9 02 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00"), ("B9 05 00 00 00 00", "B9 05 00"),
        })
        {
            var answers = await this.AskAsync("C1 " + packet, Hex(packet)[0]).ConfigureAwait(false);
            Assert.That(answers, Has.Count.EqualTo(1), packet);
            Assert.That(GetContent(answers[0]).Take(Hex(answer).Length), Is.EqualTo(Hex(answer)), packet);
        }

        Assert.That(await this.AskAsync("C1 B2 1D 00 0A 14 01", 0xB2).ConfigureAwait(false), Is.Empty);
        await this.TalkAsync(Senior).ConfigureAwait(false);
        Assert.That(await this.AskAsync("C1 B3 01", 0xB3).ConfigureAwait(false), Has.Count.EqualTo(1));
        Assert.That(await this.AskAsync("C1 B2 08", 0xB2).ConfigureAwait(false), Is.Empty);
    }

    /// <summary>What everybody can ask, with an answer.</summary>
    /// <param name="packet">The packet.</param>
    /// <param name="answer">The beginning of the answer, after its length.</param>
    /// <returns>The task.</returns>
    [TestCase("B2 00", "B2 00 01")]
    [TestCase("B2 03", "B2 03 00")]
    [TestCase("B4", "B4 01")]
    [TestCase("B5", "B5")]
    [TestCase("B9 02", "B9 02")]
    [TestCase("B9 05 00 00 00 00", "B9 05 00")]
    public async Task QuestionAsync(string packet, string answer)
    {
        await this.BeginAsync().ConfigureAwait(false);
        var answers = await this.AskAsync("C1 " + packet, Hex(packet)[0]).ConfigureAwait(false);
        Assert.That(answers, Has.Count.EqualTo(1));
        Assert.That(GetContent(answers[0]).Take(Hex(answer).Length), Is.EqualTo(Hex(answer)));
    }

    /// <summary>What the owner does at the senior. At another NPC (VP-CS-03), and with a packet which is too short, nothing happens.</summary>
    /// <param name="packet">The packet.</param>
    /// <returns>The task.</returns>
    [TestCase("B2 05 15 01 00 00 01 00 00 00")]
    [TestCase("B2 06 15 01 00 00 01 00 00 00")]
    [TestCase("B2 07 15 01 00 00 01 00 00 00 01 00 00 00 01 00 00 00")]
    [TestCase("B2 08")]
    [TestCase("B2 09 02 00 00 00 03")]
    [TestCase("B2 10 01 00 00 00")]
    [TestCase("B2 1F 01")]
    [TestCase("B3 01")]
    [TestCase("B3 02")]
    public async Task SeniorAsync(string packet)
    {
        await this.BeginAsync().ConfigureAwait(false);
        var code = Hex(packet)[0];
        Assert.That(await this.AskAsync("C1 " + packet, code).ConfigureAwait(false), Is.Empty);
        await this.TalkAsync(200).ConfigureAwait(false);
        Assert.That(await this.AskAsync("C1 " + packet, code).ConfigureAwait(false), Is.Empty);
        await new CloseNpcDialogAction().CloseNpcDialogAsync(this.Player).ConfigureAwait(false);
        await this.TalkAsync(Senior).ConfigureAwait(false);
        if (packet.Length > 5)
        {
            Assert.That(await this.AskAsync("C1 " + packet[..^3], code).ConfigureAwait(false), Is.Empty);
        }

        // Everybody learns a new tax rate, so there is one more packet.
        var answers = await this.AskAsync("C1 " + packet, code).ConfigureAwait(false);
        Assert.That(answers.Where(x => GetContent(x)[1] != 0x1A), Has.Exactly(1).Items);
        Assert.That(answers.Where(x => GetContent(x)[1] == 0x1A).Select(GetContent), Is.EqualTo(packet.StartsWith("B2 09", StringComparison.Ordinal) ? new[] { Hex("B2 1A 02 03") } : []));
    }

    /// <summary>A mark: the slot of the bag begins after the worn items (VP-CS-04).</summary>
    /// <param name="index">The slot of the client.</param>
    /// <param name="count">The number of answers.</param>
    /// <returns>The task.</returns>
    [TestCase("00", 1)]
    [TestCase("F3", 1)]
    [TestCase("F4", 0)]
    [TestCase("FA", 0)]
    [TestCase("", 0)]
    public async Task MarkAsync(string index, int count)
    {
        await this.BeginAsync().ConfigureAwait(false);
        Assert.That(await this.AskAsync($"C1 B2 04 {index}".Trim(), 0xB2).ConfigureAwait(false), Has.Count.EqualTo(count));
    }

    /// <summary>A command on the battlefield. Unknown teams (VP-CS-01) and commands (VP-CS-02) would harm other clients.</summary>
    /// <param name="command">The team, the place and the command.</param>
    /// <param name="isSent">Whether it's sent.</param>
    /// <returns>The task.</returns>
    [TestCase("06 0A 14 02", true)]
    [TestCase("00 0A 14 00", true)]
    [TestCase("07 0A 14 01", false)]
    [TestCase("00 0A 14 03", false)]
    [TestCase("00 0A 14", false)]
    public async Task CommandAsync(string command, bool isSent)
    {
        await this.BeginAsync(CastleSiegeState.Start).ConfigureAwait(false);
        var answers = await this.AskAsync("C1 B2 1D " + command, 0xB2).ConfigureAwait(false);
        Assert.That(answers.Select(x => x[4..]), Is.EqualTo(isSent ? new[] { Hex(command) } : []));
    }

    /// <summary>The registration, for which nobody has to talk to the guardsman, and the explosion which only the server knows.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task RegisterAsync()
    {
        await this.BeginAsync().ConfigureAwait(false);
        Assert.That(await this.AskAsync("C1 B7 04 01 00", 0xB7).ConfigureAwait(false), Is.Empty);
        Assert.That(await this.AskAsync("C1 B2 01", 0xB2).ConfigureAwait(false), Has.Count.EqualTo(1));
        Assert.That(await this.AskAsync("C1 B2 02 01", 0xB2).ConfigureAwait(false), Has.Count.EqualTo(1));
        Assert.That(await this.AskAsync("C1 B2 02", 0xB2).ConfigureAwait(false), Is.Empty);
    }

    /// <summary>The bytes of a gate which is opened at its lever.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task GateAsync()
    {
        await this.BeginAsync(CastleSiegeState.Start, 277, 219).ConfigureAwait(false);
        var gate = this.Battle.Npcs.OfType<CastleSiegeGate>().Single();
        var id = $"{gate.Id >> 8:X2} {gate.Id & 0xFF:X2}";
        await this.Player.MoveAsync(new(100, 100)).ConfigureAwait(false);
        Assert.That(await this.AskAsync($"C1 B2 12 01 {id[..2]}", 0xB2).ConfigureAwait(false), Is.Empty);
        Assert.That(gate.IsOpen, Is.False);
        var answers = await this.AskAsync($"C1 B2 12 01 {id}", 0xB2).ConfigureAwait(false);
        Assert.That((gate.IsOpen, Convert.ToHexString(GetContent(answers.Single()))), Is.EqualTo((false, $"B2120000{gate.Id:X4}")));
        await this.TalkAsync(219).ConfigureAwait(false);
        answers = await this.AskAsync($"C1 B2 12 01 {id}", 0xB2).ConfigureAwait(false);
        Assert.That(gate.IsOpen, Is.True);
        Assert.That(GetContent(answers[^1]), Is.EqualTo(Hex($"B2 12 01 01 {id}")));
        answers = await this.AskAsync($"C1 B2 12 00 {id}", 0xB2).ConfigureAwait(false);
        Assert.That(gate.IsOpen, Is.False);
        Assert.That(GetContent(answers[^1]), Is.EqualTo(Hex($"B2 12 01 00 {id}")));
    }

    /// <summary>The bytes of a shot.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task MachineAsync()
    {
        await this.BeginAsync(CastleSiegeState.Start, 222).ConfigureAwait(false);
        var machine = this.Battle.Npcs.Single();
        var id = $"{machine.Id >> 8:X2} {machine.Id & 0xFF:X2}";
        await this.Player.MoveAsync(new(100, 100)).ConfigureAwait(false);
        Assert.That(await this.AskAsync($"C1 B7 01 {id}", 0xB7).ConfigureAwait(false), Is.Empty);
        await this.TalkAsync(222).ConfigureAwait(false);
        var answers = await this.AskAsync($"C1 B7 01 {id} 01", 0xB7).ConfigureAwait(false);
        Assert.That(GetContent(answers[0]), Is.EqualTo(Hex($"B7 01 01 {id} 02 3C 3D")));
        answers = await this.AskAsync($"C1 B7 01 {id} 02", 0xB7).ConfigureAwait(false);
        Assert.That(GetContent(answers.Single()), Is.EqualTo(Hex($"B7 01 00 {id} 02 00 00")));
    }

    /// <summary>A life stone shows how far it is, and whose side it's on.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task LifeStoneAsync()
    {
        this.World.Configuration.Monsters.Add(new Model.MonsterDefinition { Id = Guid.NewGuid(), Number = 278, Designation = "Stone" });
        await this.BeginAsync(CastleSiegeState.Start).ConfigureAwait(false);
        this.Connection.TakePackets();
        await this.Player.MoveAsync(new(100, 100)).ConfigureAwait(false);
        Assert.That(await this.Battle.SetUpLifeStoneAsync(this.Player).ConfigureAwait(false), Is.True);
        var stone = this.Battle.Npcs.OfType<CastleSiegeLifeStone>().Single();
        var packet = this.Connection.TakePackets().Single(x => x[0] == 0xC2 && x[3] == 0x13);
        Assert.That(packet[5..9], Is.EqualTo(new[] { (byte)((stone.Id >> 8) | 0x80), (byte)stone.Id, (byte)0x81, (byte)0x16 }));
    }

    private static byte[] GetContent(byte[] packet) => packet[0] is 0xC2 or 0xC4 ? packet[3..] : packet[2..];

    private async Task BeginAsync(CastleSiegeState state = CastleSiegeState.RegisterGuild, params short[] npcs)
    {
        var settings = new Model.CastleSiegeConfiguration { Id = Guid.NewGuid(), Enabled = true, CastleSiegeMapDefinition = (Model.GameMapDefinition)this.World.FirstMap.Definition };
        var today = this.World.Clock.UtcNow;
        settings.StateSchedule.Add(new Model.CastleSiegeStateScheduleEntry { Id = Guid.NewGuid(), State = state, DayOfWeek = today.AddDays(-2).DayOfWeek });
        settings.StateSchedule.Add(new Model.CastleSiegeStateScheduleEntry { Id = Guid.NewGuid(), State = CastleSiegeState.Idle2, DayOfWeek = today.AddDays(2).DayOfWeek });
        foreach (var number in npcs)
        {
            var definition = new Model.MonsterDefinition { Id = Guid.NewGuid(), Number = number, Designation = "Npc" };
            settings.NpcDefinitions.Add(new Model.CastleSiegeNpcDefinition { Id = Guid.NewGuid(), MonsterDefinition = definition, InstanceId = 1, SpawnX = 100, SpawnY = 102 });
        }

        settings.GateLifeUpgrades.Add(new Model.CastleSiegeUpgradeDefinition { Id = Guid.NewGuid(), Level = 0, Value = 1000 });
        settings.GateDefenseUpgrades.Add(new Model.CastleSiegeUpgradeDefinition { Id = Guid.NewGuid(), Level = 0, Value = 10 });
        settings.DefenseMachineZones.Add(new Model.CastleSiegeZoneDefinition { Id = Guid.NewGuid(), X1 = 60, X2 = 60, Y1 = 61, Y2 = 61 });
        this.World.Configuration.CastleSiegeConfiguration = settings;
        this.World.ServerConfiguration.Maps.Add(settings.CastleSiegeMapDefinition);
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IPlayerTalkToNpcPlugIn>(new CastleSiegeLeverTalkPlugIn());
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IPlayerTalkToNpcPlugIn>(new CastleSiegeMachineTalkPlugIn());
        using (var context = this.World.PersistenceContextProvider.CreateNewTypedContext(typeof(CastleSiegeData), false, this.World.Configuration))
        {
            var data = context.CreateNew<CastleSiegeData>();
            (data.OwnerGuildId, data.IsOccupied) = (Owner, true);
            var guild = context.CreateNew<CastleSiegeGuild>();
            (guild.GuildId, guild.GuildName, guild.Side, guild.IsAllianceMaster) = (Owner, "Owner", CastleSiegeJoinSide.Defense, true);
            data.Guilds.Add(guild);
            await context.SaveChangesAsync().ConfigureAwait(false);
        }

        var answers = this.World.Servers.Answers;
        answers["GetPersistentGuildIdAsync"] = _ => Owner;
        answers["GetPersistentGuildNameAsync"] = _ => "Owner";
        answers["GetGuildIdAsync"] = _ => 1u;
        answers["GetGuildListAsync"] = _ => ImmutableList<GuildListEntry>.Empty;
        this._game = new ServerGame(this.World);
        await this.Player.DisposeAsync().ConfigureAwait(false);
        this.Connection = new();
        this.Player = new(this._game, this.Connection, SeasonSix, this.World.Random) { Account = this.Account };
        Assert.That(this._game.TryAddPlayer(this.Player), Is.True);
        await this.EnterAsync(SeasonSix).ConfigureAwait(false);
        this.Player.GuildStatus = new(1, GuildPosition.GuildMaster);
        await new CastleSiegePlugIn().ExecuteTaskAsync(this._game).ConfigureAwait(false);
        Assert.That(CastleSiegePlugIn.GetContext(this._game)?.State, Is.EqualTo(state));
    }

    private async Task TalkAsync(short number)
    {
        var definition = new Model.MonsterDefinition { Id = Guid.NewGuid(), NpcWindow = NpcWindow.CastleSiegeGuardsman, Number = number, Designation = "Guard" };
        var npc = CastleSiegePlugIn.GetContext(this.Player.GameContext)?.Battle.Npcs.FirstOrDefault(x => x.Definition.Number == number) ?? new NonPlayerCharacter(new Model.MonsterSpawnArea(), definition, this.Player.CurrentMap!) { Position = this.Player.Position };
        await new TalkNpcAction().TalkToNpcAsync(this.Player, npc).ConfigureAwait(false);
        Assert.That(this.Player.OpenedNpc?.Definition.Number, Is.EqualTo(number));
    }

    /// <summary>Sends a packet. The other packets don't belong to it.</summary>
    private async Task<List<byte[]>> AskAsync(string packet, byte code)
    {
        this.Connection.TakePackets();
        return [.. (await this.SendAsync(packet).ConfigureAwait(false)).Where(x => GetContent(x)[0] == code)];
    }

    private sealed class ServerGame(PlayerWorld world) : GameContext(world.Configuration, world.PersistenceContextProvider, world.PlugInManager, world, RealmKind.SeasonSix, world.Clock), IGameServerContext
    {
        public byte Id => 0;

        public IGuildServer GuildServer => world.GuildServer;

        public ILoginServer LoginServer => ((IGameServerContext)world).LoginServer;

        public IFriendServer FriendServer => ((IGameServerContext)world).FriendServer;

        public IEventPublisher EventPublisher => world.EventPublisher;

        public GameServerConfiguration ServerConfiguration => ((IGameServerContext)world).ServerConfiguration;

        public bool AreGuildsRival(uint guildId, uint otherGuildId) => false;
    }
}
