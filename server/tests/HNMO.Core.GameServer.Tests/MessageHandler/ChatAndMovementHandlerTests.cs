// <copyright file="ChatAndMovementHandlerTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.Tests.MessageHandler;

using System.Reflection;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Tests.Players;
using HNMO.GameServer.MessageHandler;
using HNMO.GameServer.RemoteView;
using HNMO.Pathfinding;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests the packets with which a player writes and moves.</summary>
[TestFixture]
internal class ChatAndMovementHandlerTests : HandlerTestBase
{
    private static readonly byte[] Codes = [0x10, 0x11, 0x15, 0x1C, 0xD4];

    /// <summary>VD-COLLIDE-TOP: the version of the client decides which handler gets a packet.</summary>
    /// <param name="season">The season.</param>
    /// <param name="episode">The episode.</param>
    /// <param name="areMovesActive">Whether the moves without a walk are active, which are off by default.</param>
    /// <param name="handlers">The names of the handlers for each code.</param>
    [TestCase(0, 75, false, "CharacterWalkHandlerPlugIn075,,HitHandlerPlugIn075,WarpGateHandler075PlugIn,")]
    [TestCase(0, 95, false, "CharacterWalkHandlerPlugIn075,,HitHandlerPlugIn075,WarpGateHandler075PlugIn,")]
    [TestCase(0, 97, false, "CharacterWalkHandlerPlugIn075,,HitHandlerPlugIn075,WarpGateHandler075PlugIn,")]
    [TestCase(6, 3, false, "CharacterWalkHandlerPlugIn075,HitHandlerPlugIn,HitHandlerPlugIn075,WarpGateHandlerPlugIn,CharacterWalkHandlerPlugIn")]
    [TestCase(106, 3, false, "CharacterWalkHandlerPlugIn075,HitHandlerPlugIn,HitHandlerPlugIn075,WarpGateHandlerPlugIn,CharacterWalkHandlerPlugIn")]
    [TestCase(0, 75, true, "CharacterWalkHandlerPlugIn075,CharacterMoveHandlerPlugIn075,HitHandlerPlugIn075,WarpGateHandler075PlugIn,")]
    [TestCase(0, 95, true, "CharacterWalkHandlerPlugIn075,,HitHandlerPlugIn075,WarpGateHandler075PlugIn,")]
    [TestCase(0, 97, true, "CharacterWalkHandlerPlugIn075,,CharacterMoveHandlerPlugIn,WarpGateHandler075PlugIn,")]
    [TestCase(6, 3, true, "CharacterWalkHandlerPlugIn075,HitHandlerPlugIn,CharacterMoveHandlerPlugIn,WarpGateHandlerPlugIn,CharacterWalkHandlerPlugIn")]
    [TestCase(106, 3, true, "CharacterWalkHandlerPlugIn075,HitHandlerPlugIn,CharacterMoveHandlerPlugIn,WarpGateHandlerPlugIn,CharacterWalkHandlerPlugIn")]
    public void Versions(byte season, byte episode, bool areMovesActive, string handlers)
    {
        this.SetMoves(areMovesActive);
        this.Player.ClientVersion = new(season, episode, ClientLanguage.English);
        var container = (MainPacketHandlerPlugInContainer)typeof(RemotePlayer).GetProperty("MainPacketHandler", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(this.Player)!;
        Assert.That(string.Join(',', Codes.Select(x => container[x]?.GetType().Name)), Is.EqualTo(handlers));
    }

    /// <summary>VP-WALK-01: without directions, the client says where it has stopped.</summary>
    [Test]
    public async Task StopAsync()
    {
        this.SetMoves(false);
        await this.EnterAsync(SeasonSix).ConfigureAwait(false);
        await this.SendAsync("C1 D4 64 6E").ConfigureAwait(false);
        Assert.That(this.Player.Rotation, Is.Not.EqualTo(Direction.NorthEast));
        await this.SendAsync("C1 D4 64 6E 30").ConfigureAwait(false);
        Assert.That((this.Player.Rotation, this.Player.Position), Is.EqualTo((Direction.SouthEast, new Point(100, 110))));
        await this.SendAsync("C1 D4 65 6E 50").ConfigureAwait(false);
        Assert.That(this.Player.Rotation, Is.EqualTo(Direction.NorthEast));

        var place = this.Player.Position;
        await this.SendAsync($"C1 D4 {place.X:X2} {place.Y:X2} 03 34 50").ConfigureAwait(false);
        Assert.That(this.Player.IsWalking, Is.True);
        await this.SendAsync($"C1 D4 {place.X:X2} {place.Y:X2} 30").ConfigureAwait(false);
        Assert.That(this.Player.IsWalking, Is.False);
    }

    /// <summary>VP-WALK-02: the directions are in halves of bytes, the first one in the upper half.</summary>
    /// <param name="packet">The packet.</param>
    /// <param name="target">The end of the walk; <c>null</c> for none.</param>
    [TestCase("C1 D4 64 6E 02 15", "100/109 100/110")]
    [TestCase("C1 D4 64 6E 03 34 50", "101/110 102/111 102/112")]
    [TestCase("C1 10 64 6E 01 00", "99/109")]
    [TestCase("C1 D4 64 6E 08 01 23 45 67", "99/109 99/108 100/107 101/107 102/108 102/109 101/110 100/110")]
    [TestCase("C1 D4 64 6E 02 A3", "100/110 101/110")]
    [TestCase("C1 D4 80 80 0F 15", null)]
    [TestCase("C1 D4 64 6E 03 34", null)]
    [TestCase("C1 D4 64 6E 00 34", null)]
    public async Task WalkAsync(string packet, string? target)
    {
        await this.EnterAsync(SeasonSix).ConfigureAwait(false);
        await this.Connection.ReceiveAsync([.. Hex(packet)[..1], (byte)(Hex(packet).Length + 1), .. Hex(packet)[1..]]).ConfigureAwait(false);
        if (target is null)
        {
            Assert.That(this.Player.IsWalking, Is.False);
            await this.WaitAsync().ConfigureAwait(false);
            Assert.That(this.Connection.TakePackets().Select(CodeOf), Is.EqualTo(new[] { "15" }), "The client is put back.");
            return;
        }

        var steps = target.Split(' ').Select(x => x.Split('/')).Select(x => new Point(byte.Parse(x[0], null), byte.Parse(x[1], null))).ToList();
        Assert.That(this.Player.WalkTarget, Is.EqualTo(steps[^1]));
        var path = new List<Point>();
        for (var i = 0; i < 400 && this.Player.IsWalking; i++)
        {
            if (path.Count == 0 || path[^1] != this.Player.Position)
            {
                path.Add(this.Player.Position);
            }

            this.World.Clock.Advance(16);
            await Task.Delay(1).ConfigureAwait(false);
        }

        Assert.That(this.Player.Position, Is.EqualTo(steps[^1]));
        Assert.That(path.Where(x => x != new Point(100, 110)), Is.SubsetOf(steps));
    }

    /// <summary>Nobody can jump, whether the handler is active or not.</summary>
    [Test]
    public async Task JumpAsync()
    {
        this.SetMoves(true);
        await this.EnterAsync(SeasonSix).ConfigureAwait(false);
        Assert.That(await this.SendAsync("C1 15 0A").ConfigureAwait(false), Is.Empty);
        var packets = await this.SendAsync("C1 15 0A 14").ConfigureAwait(false);
        Assert.That(packets.Select(CodeOf), Is.EqualTo(new[] { "15" }));
        Assert.That(packets[0][5..7], Is.EqualTo(new byte[] { 100, 110 }));
    }

    /// <summary>VP-ANIM-01: the others see the animation, and some of them are poses in which the character rests.</summary>
    /// <param name="animation">The number of the animation.</param>
    /// <param name="pose">The pose.</param>
    [TestCase(0x80, CharacterPose.Sitting)]
    [TestCase(0x6C, CharacterPose.Sitting)]
    [TestCase(0x81, CharacterPose.Leaning)]
    [TestCase(0x6D, CharacterPose.Leaning)]
    [TestCase(0x82, CharacterPose.Hanging)]
    [TestCase(0x6E, CharacterPose.Hanging)]
    [TestCase(0x7F, CharacterPose.Standing)]
    public async Task AnimationAsync(int animation, CharacterPose pose)
    {
        this.SetStat(Stats.IsResting, 0);
        await this.EnterAsync(SeasonSix).ConfigureAwait(false);
        var (other, views) = await this.World.EnterAsync(this.World.Character(101, 110)).ConfigureAwait(false);
        await this.WaitAsync().ConfigureAwait(false);
        this.Connection.TakePackets();
        await this.SendAsync("C1 18 04").ConfigureAwait(false);
        this.Character.Pose = CharacterPose.Hanging;
        Assert.That(this.Player.Rotation, Is.Not.EqualTo(Direction.South));
        views.TakeLog();
        Assert.That(await this.SendAsync($"C1 18 02 {animation:X2}").ConfigureAwait(false), Is.Empty);
        Assert.That((this.Player.Rotation, this.Character.Pose, this.Player.Attributes![Stats.IsResting]), Is.EqualTo((Direction.South, pose, pose == CharacterPose.Standing ? 0f : 1f)));
        Assert.That(views.TakeLog(), Has.Length.EqualTo(1));
        await other.DisposeAsync().ConfigureAwait(false);
    }

    /// <summary>VP-GATE-02: only a gate of the own map can be entered.</summary>
    /// <param name="version">The version of the client.</param>
    /// <param name="packet">The packet.</param>
    /// <param name="isThere">Whether the player gets through.</param>
    /// <param name="problems">How much is logged.</param>
    [TestCase(6, "C3 1C 00 2100 00 00", true, 0)]
    [TestCase(6, "C3 1C 00 2101 00 00", false, 1)]
    [TestCase(6, "C3 1C 00 0F27 00 00", false, 1)]
    [TestCase(6, "C3 1C 00 2100 00", false, 0)]
    [TestCase(6, "C1 1C 00 2100 00 00", false, 1)]
    [TestCase(6, "C3 1C 00 0000 00 00", false, 0)]
    [TestCase(0, "C3 1C 21 00 00", true, 0)]
    [TestCase(0, "C3 1C 22 00 00", false, 1)]
    [TestCase(0, "C3 1C 21 00", false, 0)]
    public async Task GateAsync(int version, string packet, bool isThere, int problems)
    {
        this.World.FirstMap.Definition.EnterGates.Add(new Model.EnterGate { Id = Guid.NewGuid(), Number = 0x21, X1 = 98, X2 = 102, Y1 = 108, Y2 = 112, TargetGate = PlayerWorld.Gate(this.World.SecondMap, 60, 60, 60, 60) });
        await this.EnterAsync(version == 0 ? Classic : SeasonSix).ConfigureAwait(false);
        await this.SendAsync(packet).ConfigureAwait(false);
        await this.Player.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
        Assert.That(this.Player.CurrentMap, Is.SameAs(isThere ? this.World.SecondMap : this.World.FirstMap));
        Assert.That(this.Problems, Has.Count.EqualTo(problems));
        this.Problems.Clear();
    }

    /// <summary>Without a number of a gate the wizard teleports itself.</summary>
    /// <param name="version">The version of the client.</param>
    /// <param name="packet">The packet.</param>
    [TestCase(6, "C3 1C 00 0000 67 6E")]
    [TestCase(0, "C3 1C 00 67 6E")]
    public async Task TeleportAsync(int version, string packet)
    {
        await this.EnterAsync(version == 0 ? Classic : SeasonSix).ConfigureAwait(false);
        var skill = new Model.Skill { Id = Guid.NewGuid(), Number = 6, Name = "Teleport", SkillType = SkillType.Other, Range = 6 };
        this.World.Configuration.Skills.Add(skill);
        this.Player.SkillList!.Learn(skill);
        await this.SendAsync(packet).ConfigureAwait(false);
        Assert.That(this.Player.Position, Is.EqualTo(new Point(103, 110)));
        this.Problems.Clear();
    }

    /// <summary>The list of warps. The player is told if there is no such place.</summary>
    /// <param name="packet">The packet.</param>
    /// <param name="isThere">Whether the player warps.</param>
    /// <param name="message">What the player is told.</param>
    [TestCase("C1 8E 02 00000000 0201", true, "")]
    [TestCase("C1 8E 02 00000000 0202", false, "514")]
    [TestCase("C1 8E 02 00000000 02", false, "")]
    public async Task WarpAsync(string packet, bool isThere, string message)
    {
        this.World.Configuration.WarpList.Add(new Model.WarpInfo { Id = Guid.NewGuid(), Index = 0x102, Name = "There", Gate = PlayerWorld.Gate(this.World.SecondMap, 60, 60, 60, 60) });
        await this.EnterAsync(SeasonSix).ConfigureAwait(false);
        var packets = await this.SendAsync(packet).ConfigureAwait(false);
        await this.Player.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
        Assert.That(this.Player.CurrentMap, Is.SameAs(isThere ? this.World.SecondMap : this.World.FirstMap));
        if (!isThere)
        {
            Assert.That(string.Concat(packets.Select(System.Text.Encoding.UTF8.GetString)), message.Length == 0 ? Is.Empty : Does.Contain(message));
        }
    }

    /// <summary>A hit needs a target on the map which can be attacked.</summary>
    /// <param name="packet">The packet.</param>
    /// <param name="problems">How much is logged.</param>
    /// <param name="isShown">Whether the others see it.</param>
    [TestCase("C1 11 0304 78 02", 0, true)]
    [TestCase("C1 15 0304 78 02", 0, true)]
    [TestCase("C1 11 0305 78 02", 1, false)]
    [TestCase("C1 11 0304 78", 0, false)]
    public async Task HitAsync(string packet, int problems, bool isShown)
    {
        this.SetMoves(false);
        await this.EnterAsync(SeasonSix).ConfigureAwait(false);
        var definition = HNMO.GameLogic.Tests.NPC.MonsterAttributeTests.CreateDefinition((Stats.Level, 10), (Stats.MaximumHealth, 1000));
        var monster = new GameLogic.NPC.Monster(new Model.MonsterSpawnArea { X1 = 101, X2 = 101, Y1 = 110, Y2 = 110 }, definition, this.World.FirstMap, RealmKind.SeasonSix, clock: this.World.Clock, randomizer: this.World.Random);
        await monster.SpawnAsync().ConfigureAwait(false);
        await this.WaitAsync().ConfigureAwait(false);
        this.Player.Rotation = Direction.North;
        await this.SendAsync(packet.Replace("0304", $"{monster.Id:X4}", StringComparison.Ordinal).Replace("0305", $"{monster.Id + 9:X4}", StringComparison.Ordinal)).ConfigureAwait(false);
        Assert.That(this.Player.Rotation, Is.EqualTo(isShown ? Direction.South : Direction.North));
        Assert.That(this.Problems, Has.Count.EqualTo(problems));
        this.Problems.Clear();
    }

    /// <summary>Messages for all and for one player. Both kinds together have a limit.</summary>
    [Test]
    public async Task ChatAsync()
    {
        await this.EnterAsync(SeasonSix).ConfigureAwait(false);
        var character = this.World.Character(101, 110);
        character.Name = "Friend";
        var (other, views) = await this.World.EnterAsync(character).ConfigureAwait(false);
        this.World.Players.Add(other);
        await this.WaitAsync().ConfigureAwait(false);
        views.TakeLog();
        await this.SendAsync($"C1 00 {Text("X", 9)}").ConfigureAwait(false);
        Assert.That(views.TakeLog(), Is.Empty);
        await this.SendAsync($"C1 00 {Text("X", 10)} {Text("hello", 6)}").ConfigureAwait(false);
        await this.SendAsync($"C1 02 {Text("Friend", 10)} {Text("psst", 4)}").ConfigureAwait(false);
        var log = string.Join('|', views.TakeLog());
        Assert.That(log, Does.Contain("hello").And.Contain("psst"));
        for (var i = 0; i < 30; i++)
        {
            await this.Connection.ReceiveAsync(Hex($"C1 0F {(i % 2) * 2:X2} {Text("Friend", 10)} {Text("ab", 2)}")).ConfigureAwait(false);
        }

        await this.WaitAsync().ConfigureAwait(false);
        Assert.That(string.Join('|', views.TakeLog()).Split("ab").Length - 1, Is.InRange(14, 17));
        for (var i = 0; i < 30; i++)
        {
            await this.Connection.ReceiveAsync(Hex($"C1 0F 00 {Text("X", 10)} {Text("cd", 2)}")).ConfigureAwait(false);
        }

        await this.WaitAsync().ConfigureAwait(false);
        Assert.That(string.Join('|', views.TakeLog()).Split("cd").Length - 1, Is.LessThan(5));
        await other.DisposeAsync().ConfigureAwait(false);
    }

    private void SetMoves(bool areActive)
    {
        foreach (var type in new[] { typeof(CharacterMoveHandlerPlugIn), typeof(CharacterMoveHandlerPlugIn075) })
        {
            if (areActive)
            {
                this.World.PlugInManager.ActivatePlugIn(type.GUID);
            }
            else
            {
                this.World.PlugInManager.DeactivatePlugIn(type.GUID);
            }
        }
    }
}
