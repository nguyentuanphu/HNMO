// <copyright file="WorldViewTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.Tests.RemoteView;

using HNMO.AttributeSystem;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Tests.NPC;
using HNMO.GameLogic.Views.World;
using HNMO.GameServer.RemoteView;
using HNMO.GameServer.RemoteView.World;
using HNMO.Interfaces;
using HNMO.Pathfinding;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests what the client gets to know about the world around the character.</summary>
[TestFixture]
internal class WorldViewTests : ViewTestBase
{
    private IItemSerializer ItemSerializer => this.Player.ViewPlugIns.GetPlugIn<IItemSerializer>()!;

    private IAppearanceSerializer AppearanceSerializer => this.Player.ViewPlugIns.GetPlugIn<IAppearanceSerializer>()!;

    /// <summary>The codes for movement depend on the season and the language.</summary>
    /// <param name="season">The season.</param>
    /// <param name="language">The language.</param>
    /// <param name="walk">The code for a walk.</param>
    /// <param name="instant">The code for an instant move.</param>
    [TestCase(0, ClientLanguage.English, 0x10, 0x11)]
    [TestCase(0, ClientLanguage.Japanese, 0x10, 0x11)]
    [TestCase(6, ClientLanguage.Invariant, 0xD4, 0x15)]
    [TestCase(6, ClientLanguage.English, 0xD4, 0x15)]
    [TestCase(6, ClientLanguage.Japanese, 0x1D, 0xDC)]
    [TestCase(6, ClientLanguage.Vietnamese, 0xD9, 0x15)]
    [TestCase(6, ClientLanguage.Chinese, 0xD9, 0xD7)]
    [TestCase(6, ClientLanguage.Filipino, 0xDD, 0xD6)]
    [TestCase(6, ClientLanguage.Korean, 0xD3, 0xD7)]
    [TestCase(6, ClientLanguage.Thai, 0xD7, 0xD9)]
    [TestCase(106, ClientLanguage.English, 0xD4, 0x15)]
    [TestCase(106, ClientLanguage.Vietnamese, 0xD9, 0x15)]
    public async Task MovementCodesAsync(int season, ClientLanguage language, int walk, int instant)
    {
        this.Player.ClientVersion = new((byte)season, (byte)(season == 0 ? 97 : 3), language);
        var walker = new TestWalker { Id = 0x1234, Position = new(1, 2), WalkTarget = new(3, 4), Rotation = Direction.SouthEast };
        byte[] expected = season switch
        {
            0 or 6 => [0xC1, 8, (byte)walk, 0x12, 0x34, 3, 4, 0x30],
            _ => [0xC1, 10, (byte)walk, 0x12, 0x34, 1, 2, 3, 4, 0x30],
        };
        if (season == 0)
        {
            expected[7] = 3;
            Assert.That((await this.ShowOneAsync<IObjectMovedPlugIn>(x => x.ObjectMovedAsync(walker, MoveType.Walk)).ConfigureAwait(false))[..7], Is.EqualTo(expected[..7]));
        }
        else
        {
            Assert.That(await this.ShowOneAsync<IObjectMovedPlugIn>(x => x.ObjectMovedAsync(walker, MoveType.Walk)).ConfigureAwait(false), Is.EqualTo(expected));
        }

        Assert.That(await this.ShowOneAsync<IObjectMovedPlugIn>(x => x.ObjectMovedAsync(walker, MoveType.Instant)).ConfigureAwait(false), Is.EqualTo((byte[])[0xC1, 8, (byte)instant, 0x12, 0x34, 1, 2, 0]));
    }

    /// <summary>The directions of the steps share bytes, two in each one. The first step is the last one in the list.</summary>
    /// <param name="directions">The directions as the walk lists them.</param>
    /// <param name="expected">The byte with the rotation and the count, and the packed directions.</param>
    [TestCase("", "20")]
    [TestCase("4", "40")]
    [TestCase("41", "11 42 40")]
    [TestCase("416", "62 43 41")]
    [TestCase("4167", "73 43 41")]
    [TestCase("41675", "54 44 41 67")]
    [TestCase("416750", "05 44 41 67")]
    [TestCase("4167502", "26 45 41 67")]
    [TestCase("416750234", "48 46 41 67 50")]
    [TestCase("1111222233334444", "4F 19 11 11 22 22")]
    public async Task WalkStepsAsync(string directions, string expected)
    {
        var walker = new TestWalker
        {
            Id = 0x1234,
            Position = new(1, 2),
            WalkTarget = new(3, 4),
            Rotation = Direction.South,
            WalkingSteps = [.. directions.Select(x => new WalkingStep(default, default, (Direction)(x - '0' + 1)))],
        };
        var bytes = Hex(expected);
        foreach (var (version, head) in new[] { (SeasonSix, "C1 00 D4 12 34 03 04"), (Extended, "C1 00 D4 12 34 01 02 03 04") })
        {
            this.Player.ClientVersion = version;
            byte[] packet = [.. Hex(head), .. bytes];
            var size = bytes.Length == 1 ? 0 : bytes[1] & 0x0F;
            Array.Resize(ref packet, Hex(head).Length + 1 + size);
            packet[1] = (byte)packet.Length;
            var result = await this.ShowOneAsync<IObjectMovedPlugIn>(x =>
            {
                ((ObjectMovedPlugInBase)x).SendWalkDirections = true;
                return x.ObjectMovedAsync(walker, MoveType.Walk);
            }).ConfigureAwait(false);
            Assert.That(result, Is.EqualTo(packet));
        }
    }

    /// <summary>What doesn't walk any more is shown at its position, and what can't walk too.</summary>
    [Test]
    public async Task WalkWithoutTargetAsync()
    {
        this.Player.Rotation = Direction.West;
        this.Player.Position = new(7, 8);
        Assert.That(await this.ShowOneAsync<IObjectMovedPlugIn>(x => x.ObjectMovedAsync(this.Player, MoveType.Walk)).ConfigureAwait(false), Is.EqualTo(Hex("C1 08 D4 02 00 07 08 00")));
        var npc = this.Npc<NonPlayerCharacter>(5, 0x0102, new(9, 10));
        Assert.That(await this.ShowOneAsync<IObjectMovedPlugIn>(x => x.ObjectMovedAsync(npc, MoveType.Walk)).ConfigureAwait(false), Is.EqualTo(Hex("C1 08 D4 01 02 09 0A 20")));
        this.Player.ClientVersion = Classic;
        Assert.That((await this.ShowOneAsync<IObjectMovedPlugIn>(x => x.ObjectMovedAsync(npc, MoveType.Walk)).ConfigureAwait(false))[..7], Is.EqualTo(Hex("C1 08 10 01 02 09 0A")));
    }

    /// <summary>After a teleport, the object appears again and shows a skill.</summary>
    [Test]
    public async Task TeleportOfOthersAsync()
    {
        var (other, _) = await this.EnterOtherAsync("Other").ConfigureAwait(false);
        foreach (var version in new[] { SeasonSix, Extended, Classic })
        {
            this.Player.ClientVersion = version;
            var packets = await this.ShowAsync<IObjectMovedPlugIn>(x => x.ObjectMovedAsync(other, MoveType.Teleport)).ConfigureAwait(false);
            Assert.That(packets.Select(RecordingViews.Read), Is.EqualTo((string[])["12", "19"]));
            var id = Convert.ToHexString([(byte)(other.Id >> 8), (byte)other.Id]);
            var target = Convert.ToHexString([(byte)((other.Id >> 8) | 0x80), (byte)other.Id]);
            Assert.That(packets[1], Is.EqualTo(Hex(version == Classic ? $"C3 08 19 0F {id} {target}" : $"C3 09 19 00 0F {id} {target}")));
            Assert.That(packets[0][version == Extended ? 4 : 5] & 0x80, Is.Zero, "It hasn't just come to the map.");
            packets = await this.ShowAsync<IObjectMovedPlugIn>(x => x.ObjectMovedAsync(this.Npc<Monster>(5, 0x0102, new(9, 10)), MoveType.Teleport)).ConfigureAwait(false);
            Assert.That(packets.Select(RecordingViews.Read), Is.EqualTo((string[])["13", "19"]));
            Assert.That(packets[0][5..7], Is.EqualTo(Hex("01 02")), "It hasn't just come to the map.");
            packets = await this.ShowAsync<IObjectMovedPlugIn>(x => x.ObjectMovedAsync(this.Npc<NonPlayerCharacter>(5, 0x0102, new(9, 10)), MoveType.Teleport)).ConfigureAwait(false);
            Assert.That(packets.Select(RecordingViews.Read), Is.EqualTo((string[])["13"]));
        }
    }

    /// <summary>At most 125 numbers fit into a packet.</summary>
    /// <param name="count">The number of objects.</param>
    /// <param name="lengths">The lengths of the packets.</param>
    [TestCase(0)]
    [TestCase(1, 6)]
    [TestCase(125, 254)]
    [TestCase(126, 254, 6)]
    [TestCase(300, 254, 254, 104)]
    public async Task OutOfScopeAsync(int count, params int[] lengths)
    {
        var objects = Enumerable.Range(1000, count).Select(x => new TestWalker { Id = (ushort)x }).ToList();
        var packets = await this.ShowAsync<IObjectsOutOfScopePlugIn>(x => x.ObjectsOutOfScopeAsync(objects)).ConfigureAwait(false);
        Assert.That(packets.Select(x => (x[0], (int)x[1], x[2], x[3] * 2)), Is.EqualTo(lengths.Select(x => ((byte)0xC1, x, (byte)0x14, x - 4))));
        Assert.That(packets.SelectMany(x => x[4..].Chunk(2)).Select(x => (x[0] << 8) + x[1]), Is.EqualTo(Enumerable.Range(1000, count)));
    }

    /// <summary>The place of the character after a change of the map, a failed one and a teleport.</summary>
    /// <param name="season">The season.</param>
    /// <param name="episode">The episode.</param>
    /// <param name="expected">The expected packet with 1 for a change of the map.</param>
    [TestCase(0, 75, "C3 08 1C 01 2A 64 6E 03")]
    [TestCase(0, 97, "C3 08 1C 01 2A 64 6E 03")]
    [TestCase(6, 3, "C3 0F 1C 0F 01 01 2A 64 6E 03 00 00 00 00 00")]
    [TestCase(106, 3, "C3 10 1C 0F 01 01 2A 64 6E 03 00 00 00 00 00 07")]
    public async Task PlaceAsync(int season, int episode, string expected)
    {
        await this.EnterAsync(new((byte)season, (byte)episode, ClientLanguage.English)).ConfigureAwait(false);
        var map = new Model.GameMapDefinition { Id = Guid.NewGuid(), Number = 0x012A, Discriminator = 7 };
        this.Character.CurrentMap = map;
        this.Player.Rotation = Direction.SouthEast;
        var bytes = Hex(expected);
        Assert.That(await this.ShowOneAsync<IMapChangePlugIn>(x => x.MapChangeAsync()).ConfigureAwait(false), Is.EqualTo(bytes));
        bytes[season == 0 ? 3 : 4] = 0;
        Assert.That(await this.ShowOneAsync<IMapChangePlugIn>(x => x.MapChangeFailedAsync()).ConfigureAwait(false), Is.EqualTo(bytes));
        Assert.That(await this.ShowOneAsync<ITeleportPlugIn>(x => x.ShowTeleportedAsync()).ConfigureAwait(false), Is.EqualTo(bytes));
        if (season == 106)
        {
            foreach (var (value, shown) in new[] { (-1, 0), (0, 0), (255, 255), (256, 0) })
            {
                map.Discriminator = value;
                Assert.That((await this.ShowOneAsync<ITeleportPlugIn>(x => x.ShowTeleportedAsync()).ConfigureAwait(false))[15], Is.EqualTo(shown));
            }
        }
    }

    /// <summary>Extended clients get the place to which the player walks.</summary>
    [Test]
    public async Task MapChangeWhileWalkingAsync()
    {
        await this.EnterAsync(Extended).ConfigureAwait(false);
        Assert.That(((ObjectMovedPlugInBase)this.Player.ViewPlugIns.GetPlugIn<IObjectMovedPlugIn>()!).SendWalkDirections, Is.False);
        await this.Player.WalkToAsync(new(102, 110), new WalkingStep[] { new(new(100, 110), new(101, 110), Direction.SouthEast), new(new(101, 110), new(102, 110), Direction.SouthEast) }).ConfigureAwait(false);
        Assert.That(this.Player.WalkTarget, Is.EqualTo(new Point(102, 110)));
        this.Connection.TakePackets();
        HNMO.Network.Packets.ServerToClient.ObjectWalkedExtendedRef walk = await this.ShowOneAsync<IObjectMovedPlugIn>(x => x.ObjectMovedAsync(this.Player, MoveType.Walk)).ConfigureAwait(false);
        Assert.That((walk.TargetX, walk.TargetY, walk.StepCount), Is.EqualTo((102, 110, 0)), "The steps are only sent if that is wanted.");
        var packet = await this.ShowOneAsync<IMapChangePlugIn>(x => x.MapChangeFailedAsync()).ConfigureAwait(false);
        Assert.That(packet[7..9], Is.EqualTo(new byte[] { 102, 110 }));
    }

    /// <summary>Without a character there is no map.</summary>
    [Test]
    public async Task PlaceWithoutCharacterAsync()
    {
        this.Player.ClientVersion = Extended;
        Assert.That(await this.ShowAsync<IMapChangePlugIn>(x => x.MapChangeFailedAsync()).ConfigureAwait(false), Is.Empty);
        this.Player.ClientVersion = SeasonSix;
        Assert.That((await this.ShowOneAsync<ITeleportPlugIn>(x => x.ShowTeleportedAsync()).ConfigureAwait(false))[5..7], Is.EqualTo(Hex("00 00")));
        Assert.That(await this.ShowAsync<IRespawnAfterDeathPlugIn>(x => x.RespawnAsync()).ConfigureAwait(false), Is.Empty);
    }

    /// <summary>The character after its death.</summary>
    /// <param name="season">The season.</param>
    /// <param name="episode">The episode.</param>
    /// <param name="expected">The expected packet.</param>
    [TestCase(0, 75, "C1 14 F3 04 64 6E 05 03 01 01 02 02 0B 00 00 00 0C 00 00 00")]
    [TestCase(0, 97, "C1 16 F3 04 64 6E 05 03 01 01 02 02 04 04 0B 00 00 00 0C 00 00 00")]
    [TestCase(6, 3, "C1 1C F3 04 64 6E 05 03 01 01 02 02 03 03 04 04 00 00 00 00 00 00 00 0B 0C 00 00 00")]
    [TestCase(106, 3, "C1 24 F3 04 64 6E 05 03 01 01 00 00 02 02 00 00 03 03 00 00 04 04 00 00 0B 00 00 00 00 00 00 00 0C 00 00 00")]
    public async Task RespawnAsync(int season, int episode, string expected)
    {
        foreach (var (stat, maximum, value) in new[]
        {
            (Stats.CurrentHealth, Stats.MaximumHealth, 0x0101),
            (Stats.CurrentMana, Stats.MaximumMana, 0x0202),
            (Stats.CurrentShield, Stats.MaximumShield, 0x0303),
            (Stats.CurrentAbility, Stats.MaximumAbility, 0x0404),
        })
        {
            this.SetBase(maximum, 5000);
            this.SetStat(stat, value);
        }

        await this.EnterAsync(new((byte)season, (byte)episode, ClientLanguage.English)).ConfigureAwait(false);
        this.Character.Experience = 11;
        this.Character.Inventory!.Money = 12;
        this.Character.CurrentMap = new Model.GameMapDefinition { Id = Guid.NewGuid(), Number = 5 };
        this.Player.Rotation = Direction.SouthEast;
        Assert.That(await this.ShowOneAsync<IRespawnAfterDeathPlugIn>(x => x.RespawnAsync()).ConfigureAwait(false), Is.EqualTo(Hex(expected)));
    }

    /// <summary>Items on the ground, each one with only the bytes which it needs.</summary>
    /// <param name="season">The season.</param>
    /// <param name="episode">The episode.</param>
    [TestCase(0, 75)]
    [TestCase(0, 97)]
    [TestCase(6, 3)]
    [TestCase(106, 3)]
    public async Task DroppedItemsAsync(int season, int episode)
    {
        this.Player.ClientVersion = new((byte)season, (byte)episode, ClientLanguage.English);
        using var items = new TestItems();
        DroppedItem[] drops =
        [
            new(items.Item(0, 1, 3), new(10, 11), this.World.FirstMap, TimeSpan.FromMinutes(1)) { Id = 0x0102 },
            new(items.Item(0, 2), new(12, 13), this.World.FirstMap, TimeSpan.FromMinutes(1)) { Id = 0x0304 },
        ];
        var data = drops.Select(x =>
        {
            var bytes = new byte[this.ItemSerializer.NeededSpace];
            return bytes[..this.ItemSerializer.SerializeItem(bytes, x.Item)];
        }).ToArray();
        byte[] expected = [0xC2, 0, 0, 0x20, 2, 0x81, 2, 10, 11, .. data[0], 0x83, 4, 12, 13, .. data[1]];
        expected[2] = (byte)expected.Length;
        Assert.That(await this.ShowOneAsync<IShowDroppedItemsPlugIn>(x => x.ShowDroppedItemsAsync(drops, true)).ConfigureAwait(false), Is.EqualTo(expected));
        (expected[5], expected[9 + data[0].Length]) = (1, 3);
        Assert.That(await this.ShowOneAsync<IShowDroppedItemsPlugIn>(x => x.ShowDroppedItemsAsync(drops, false)).ConfigureAwait(false), Is.EqualTo(expected));
    }

    /// <summary>What was taken away from the ground.</summary>
    [Test]
    public async Task DisappearedItemsAsync()
        => Assert.That(await this.ShowOneAsync<IDroppedItemsDisappearedPlugIn>(x => x.DroppedItemsDisappearedAsync([0x0102, 0x8304])).ConfigureAwait(false), Is.EqualTo(Hex("C2 00 09 21 02 01 02 83 04")));

    /// <summary>Money on the ground.</summary>
    /// <param name="season">The season.</param>
    /// <param name="episode">The episode.</param>
    /// <param name="fresh">The expected packet for money which was dropped just now.</param>
    /// <param name="old">The expected packet for other money.</param>
    [TestCase(0, 75, "C2 00 0E 20 01 81 02 0A 0B EF 01 02 03 00", "C2 00 0E 20 01 01 02 0A 0B EF 01 02 03 00")]
    [TestCase(0, 97, "C2 00 15 20 01 81 02 0A 0B 0F 01 02 00 03 E0 00 00 00 00 00 00", "C2 00 15 20 01 01 02 0A 0B 0F 01 02 00 03 E0 00 00 00 00 00 00")]
    [TestCase(6, 3, "C2 00 15 20 01 81 02 0A 0B 0F 01 02 00 03 E0 00 00 00 00 00 00", "C2 00 15 20 01 01 02 0A 0B 0F 01 02 00 03 E0 00 00 00 00 00 00")]
    [TestCase(106, 3, "C1 0C 2F 01 02 01 0A 0B 03 02 01 00", "C1 0C 2F 00 02 01 0A 0B 03 02 01 00")]
    public async Task MoneyAsync(int season, int episode, string fresh, string old)
    {
        this.Player.ClientVersion = new((byte)season, (byte)episode, ClientLanguage.English);
        Assert.That(await this.ShowOneAsync<IShowMoneyDropPlugIn>(x => x.ShowMoneyAsync(0x0102, true, 0x010203, new(10, 11))).ConfigureAwait(false), Is.EqualTo(Hex(fresh)));
        Assert.That(await this.ShowOneAsync<IShowMoneyDropPlugIn>(x => x.ShowMoneyAsync(0x0102, false, 0x010203, new(10, 11))).ConfigureAwait(false), Is.EqualTo(Hex(old)));
    }

    /// <summary>Invasions, the weather, and the rotation which isn't sent.</summary>
    [Test]
    public async Task SmallViewsAsync()
    {
        Assert.That(await this.ShowOneAsync<IMapEventStateUpdatePlugIn>(x => x.UpdateStateAsync(true, MapEventType.RedDragonInvasion)).ConfigureAwait(false), Is.EqualTo(Hex("C1 05 0B 01 01")));
        Assert.That(await this.ShowOneAsync<IMapEventStateUpdatePlugIn>(x => x.UpdateStateAsync(false, MapEventType.GoldenDragonInvasion)).ConfigureAwait(false), Is.EqualTo(Hex("C1 05 0B 00 03")));
        Assert.That(() => this.ShowAsync<IMapEventStateUpdatePlugIn>(x => x.UpdateStateAsync(true, (MapEventType)9)), Throws.InstanceOf<ArgumentOutOfRangeException>());
        Assert.That(await this.ShowOneAsync<IWeatherStatusUpdatePlugIn>(x => x.ShowWeatherAsync(2, 9)).ConfigureAwait(false), Is.EqualTo(Hex("C1 04 0F 29")));
        Assert.That(await this.ShowAsync<IUpdateRotationPlugIn>(x => x.UpdateRotationAsync()).ConfigureAwait(false), Is.Empty);
    }

    /// <summary>A player who comes into sight.</summary>
    /// <param name="season">The season.</param>
    /// <param name="episode">The episode.</param>
    /// <param name="before">What stands before the appearance.</param>
    /// <param name="after">What stands after it.</param>
    [TestCase(0, 75, "C2 00 20 12 01 92 34 82 8C", "03 4F 74 68 65 72 00 00 00 00 00 82 8C 34")]
    [TestCase(0, 97, "C2 00 24 12 01 92 34 82 8C", "03 4F 74 68 65 72 00 00 00 00 00 82 8C 34")]
    [TestCase(6, 3, "C2 00 2C 12 01 92 34 82 8C", "4F 74 68 65 72 00 00 00 00 00 82 8C 34 03 05 37 38")]
    [TestCase(106, 3, "C2 00 39 12 34 92 82 8C 82 8C 34 00 5A 00 50 00 4F 74 68 65 72 00 00 00 00 00", "03 05 37 38")]
    public async Task NewPlayerAsync(int season, int episode, string before, string after)
    {
        this.SetBase(Stats.AttackSpeed, 90);
        this.SetBase(Stats.MagicSpeed, 80);
        var other = await this.ShownOtherAsync("Other", 0x37, 0x38, 5).ConfigureAwait(false);
        await AddEffectAsync(other, 9, false).ConfigureAwait(false);
        other.SelectedCharacter!.State = HeroState.PlayerKillWarning;
        this.Player.ClientVersion = new((byte)season, (byte)episode, ClientLanguage.English);
        var packet = await this.ShowOneAsync<INewPlayersInScopePlugIn>(x => x.NewPlayersInScopeAsync([other])).ConfigureAwait(false);
        var (first, last) = (Hex(before), Hex(after));
        Assert.That(packet[..first.Length], Is.EqualTo(first));
        Assert.That(packet[^last.Length..], Is.EqualTo(last));
        var appearance = new byte[this.AppearanceSerializer.NeededSpace];
        this.AppearanceSerializer.WriteAppearanceData(appearance, new HNMO.GameServer.RemoteView.Character.CharacterAppearanceDataAdapter(other.SelectedCharacter), false);
        if (episode == 97)
        {
            // It's shorter than its place.
            Array.Resize(ref appearance, 13);
        }

        Assert.That(packet[first.Length..^last.Length], Is.EqualTo(appearance));
        packet = await this.ShowOneAsync<INewPlayersInScopePlugIn>(x => x.NewPlayersInScopeAsync([other], false)).ConfigureAwait(false);
        first[Array.IndexOf(first, (byte)0x92)] = 0x12;
        Assert.That(packet[..first.Length], Is.EqualTo(first), "It was on the map before.");
    }

    /// <summary>A player with the shape of a monster.</summary>
    /// <param name="season">The season.</param>
    /// <param name="episode">The episode.</param>
    /// <param name="length">The length of the packet.</param>
    /// <param name="before">What stands before the appearance.</param>
    /// <param name="after">What stands after it.</param>
    [TestCase(0, 75, 24, "C2 00 18 45 01 92 34 82 8C 74 00 53 6B 65 6C 65 74 6F 6E 00 00 82 8C 30", "")]
    [TestCase(0, 97, 24, "C2 00 18 45 01 92 34 82 8C 74 00 53 6B 65 6C 65 74 6F 6E 00 00 82 8C 30", "")]
    [TestCase(6, 3, 45, "C2 00 2D 45 01 92 34 82 8C 01 74 53 6B 65 6C 65 74 6F 6E 00 00 82 8C 30", "02 05 09")]
    [TestCase(106, 3, 54, "C2 00 36 45 01 92 34 82 8C 01 74 53 6B 65 6C 65 74 6F 6E 00 00 82 8C 30", "02 05 09")]
    public async Task TransformedPlayerAsync(int season, int episode, int length, string before, string after)
    {
        var other = await this.ShownOtherAsync("Skeleton", 5, 9).ConfigureAwait(false);
        other.Attributes!.AddElement(new SimpleElement(372, AggregateType.AddRaw), Stats.TransformationSkin);
        this.Player.ClientVersion = new((byte)season, (byte)episode, ClientLanguage.English);
        var packet = await this.ShowOneAsync<INewPlayersInScopePlugIn>(x => x.NewPlayersInScopeAsync([other])).ConfigureAwait(false);
        var (first, last) = (Hex(before), Hex(after));
        Assert.That(packet, Has.Length.EqualTo(length));
        Assert.That(packet[..first.Length], Is.EqualTo(first));
        Assert.That(packet[^last.Length..], Is.EqualTo(last));
        if (season > 0)
        {
            var appearance = new byte[this.AppearanceSerializer.NeededSpace];
            this.AppearanceSerializer.WriteAppearanceData(appearance, new HNMO.GameServer.RemoteView.Character.CharacterAppearanceDataAdapter(other.SelectedCharacter!), false);
            Assert.That(packet[first.Length..^last.Length], Is.EqualTo(appearance));
        }
    }

    /// <summary>Only old clients always see the own character as one who has just come to the map.</summary>
    /// <param name="season">The season.</param>
    /// <param name="episode">The episode.</param>
    /// <param name="expected">The number.</param>
    [TestCase(0, 75, "82 00")]
    [TestCase(0, 97, "82 00")]
    [TestCase(6, 3, "02 00")]
    [TestCase(106, 3, "00 02")]
    public async Task OwnCharacterAsync(int season, int episode, string expected)
    {
        await this.EnterAsync(new((byte)season, (byte)episode, ClientLanguage.English)).ConfigureAwait(false);
        var packet = await this.ShowOneAsync<INewPlayersInScopePlugIn>(x => x.NewPlayersInScopeAsync([this.Player], false)).ConfigureAwait(false);
        var start = season == 106 ? 4 : 5;
        Assert.That(packet[start..(start + 2)], Is.EqualTo(Hex(expected)));
    }

    /// <summary>Shops and guilds follow after all players. Who has no character isn't shown.</summary>
    [Test]
    public async Task DetailsOfPlayersAsync()
    {
        var first = await this.ShownOtherAsync("First").ConfigureAwait(false);
        var second = await this.ShownOtherAsync("Second").ConfigureAwait(false);
        second.SelectedCharacter!.StoreName = "Second";
        var nobody = (await this.World.LogInAsync().ConfigureAwait(false)).Player;
        foreach (var version in new[] { SeasonSix, Extended, Classic })
        {
            this.Player.ClientVersion = version;
            first.GuildStatus = null;
            second.ShopStorage!.StoreOpen = false;
            Assert.That(await ReadAsync().ConfigureAwait(false), Is.EqualTo((string[])["12", "12"]));
            first.GuildStatus = new(3, GuildPosition.NormalMember);
            second.ShopStorage!.StoreOpen = true;
            Assert.That(await ReadAsync().ConfigureAwait(false), Is.EqualTo(version == Classic ? ["12", "12", "guild First True"] : (string[])["12", "12", "shops Second", "guild First True"]));
        }

        async Task<IEnumerable<string>> ReadAsync()
            => (await this.ShowAsync<INewPlayersInScopePlugIn>(x => x.NewPlayersInScopeAsync([first, nobody, second], false)).ConfigureAwait(false)).Select(ReadOne);

        static string ReadOne(byte[] packet) => RecordingViews.Read(packet) is "3F" ? $"shops {System.Text.Encoding.UTF8.GetString(packet.AsSpan(8)).TrimEnd('\0')}" : RecordingViews.Read(packet);
    }

    /// <summary>Monsters which somebody summoned come after all others.</summary>
    /// <param name="season">The season.</param>
    /// <param name="episode">The episode.</param>
    /// <param name="npcs">The expected packet of the others.</param>
    /// <param name="summoned">The expected packet of the summoned monsters.</param>
    [TestCase(0, 75, "C2 00 17 13 02 81 01 96 01 01 02 01 02 20 81 03 2C 00 03 04 03 04 20", "C2 00 18 1F 01 81 02 96 02 64 6E 64 6E 20 45 6C 66 50 6C 61 79 65 72 00")]
    [TestCase(0, 97, "C2 00 1D 13 02 81 01 96 00 01 00 01 02 01 02 20 00 81 03 2C 00 00 00 03 04 03 04 20 00", null)]
    [TestCase(6, 3, "C2 00 19 13 02 81 01 00 96 01 02 01 02 20 00 81 03 01 2C 03 04 03 04 20 00", "C2 00 1E 1F 01 81 02 00 96 64 6E 64 6E 20 45 6C 66 50 6C 61 79 65 72 00 01 38 00 00 00 00")]
    [TestCase(106, 3, "C2 00 19 13 02 81 01 00 96 01 02 01 02 20 00 81 03 01 2C 03 04 03 04 20 00", "C2 00 1E 1F 01 81 02 00 96 64 6E 64 6E 20 45 6C 66 50 6C 61 79 65 72 00 01 38 00 00 00 00")]
    public async Task NewNpcsAsync(int season, int episode, string npcs, string? summoned)
    {
        var owner = await this.ShownOtherAsync("ElfPlayer").ConfigureAwait(false);
        var poisoned = this.Npc<Monster>(150, 0x0101, new(1, 2));
        await AddEffectAsync(poisoned, 0x37).ConfigureAwait(false);
        var summon = this.Npc<Monster>(150, 0x0102, new(100, 110), owner);
        await AddEffectAsync(summon, 0x38).ConfigureAwait(false);
        this.Player.ClientVersion = new((byte)season, (byte)episode, ClientLanguage.English);
        var packets = await this.ShowAsync<INewNpcsInScopePlugIn>(x => x.NewNpcsInScopeAsync([summon, poisoned, this.Npc<NonPlayerCharacter>(300, 0x0103, new(3, 4))])).ConfigureAwait(false);
        Assert.That(packets, Has.Count.EqualTo(2));
        Assert.That(Convert.ToHexString(packets[0]), Is.EqualTo(npcs.Replace(" ", string.Empty, StringComparison.Ordinal)));
        if (summoned is not null)
        {
            Assert.That(Convert.ToHexString(packets[1]), Is.EqualTo(summoned.Replace(" ", string.Empty, StringComparison.Ordinal)));
        }
        else
        {
            HNMO.Network.Packets.ServerToClient.AddSummonedMonstersToScope095Ref packet = packets[1];
            var entry = packet[0];
            Assert.That((packets[1].Length, packet.MonsterCount, entry.Id, entry.TypeNumber, entry.IsPoisoned, entry.IsIced), Is.EqualTo((25, (byte)1, (ushort)0x8102, (byte)150, false, true)));
            Assert.That((entry.CurrentPositionX, entry.CurrentPositionY, entry.TargetPositionX, entry.TargetPositionY, entry.Rotation, entry.OwnerCharacterName), Is.EqualTo(((byte)100, (byte)110, (byte)100, (byte)110, (byte)2, "ElfPlayer")));
        }

        Assert.That((await this.ShowAsync<INewNpcsInScopePlugIn>(x => x.NewNpcsInScopeAsync([summon], false)).ConfigureAwait(false)).Single()[5..7], Is.EqualTo(Hex("01 02")));
        Assert.That(await this.ShowAsync<INewNpcsInScopePlugIn>(x => x.NewNpcsInScopeAsync([])).ConfigureAwait(false), Is.Empty);
    }

    /// <summary>Old clients know four effects by marks. An effect without a positive number is never shown.</summary>
    /// <param name="episode">The episode.</param>
    /// <param name="number">The number of the effect.</param>
    [Test]
    public async Task EffectMarksAsync([Values(75, 97)] int episode, [Values(0, 1, 2, 3, 0x37, 0x38)] int number)
    {
        var other = await this.ShownOtherAsync("Other").ConfigureAwait(false);
        var npc = this.Npc<Monster>(150, 0x0101, new(1, 2));
        var summoned = this.Npc<Monster>(150, 0x0102, new(100, 110), other);
        foreach (var target in new IAttackable[] { other, npc, summoned })
        {
            await AddEffectAsync(target, (short)number).ConfigureAwait(false);
        }

        this.Player.ClientVersion = new(0, (byte)episode, ClientLanguage.English);
        var players = await this.ShowOneAsync<INewPlayersInScopePlugIn>(x => x.NewPlayersInScopeAsync([other])).ConfigureAwait(false);
        var npcs = await this.ShowAsync<INewNpcsInScopePlugIn>(x => x.NewNpcsInScopeAsync([npc, summoned])).ConfigureAwait(false);
        (bool, bool, bool, bool)[] marks;
        if (episode == 75)
        {
            var x = ((HNMO.Network.Packets.ServerToClient.AddCharactersToScope075Ref)players)[0];
            var y = ((HNMO.Network.Packets.ServerToClient.AddNpcsToScope075Ref)npcs[0])[0];
            var z = ((HNMO.Network.Packets.ServerToClient.AddSummonedMonstersToScope075Ref)npcs[1])[0];
            marks = [(x.IsDamageBuffed, x.IsDefenseBuffed, x.IsPoisoned, x.IsIced), (y.IsDamageBuffed, y.IsDefenseBuffed, y.IsPoisoned, y.IsIced), (z.IsDamageBuffed, z.IsDefenseBuffed, z.IsPoisoned, z.IsIced)];
        }
        else
        {
            var x = ((HNMO.Network.Packets.ServerToClient.AddCharactersToScope095Ref)players)[0];
            var y = ((HNMO.Network.Packets.ServerToClient.AddNpcsToScope095Ref)npcs[0])[0];
            var z = ((HNMO.Network.Packets.ServerToClient.AddSummonedMonstersToScope095Ref)npcs[1])[0];
            marks = [(x.IsDamageBuffed, x.IsDefenseBuffed, x.IsPoisoned, x.IsIced), (y.IsDamageBuffed, y.IsDefenseBuffed, y.IsPoisoned, y.IsIced), (z.IsDamageBuffed, z.IsDefenseBuffed, z.IsPoisoned, z.IsIced)];
        }

        Assert.That(marks, Is.All.EqualTo((number == 1, number == 2, number == 0x37, number == 0x38)));
        this.Player.ClientVersion = SeasonSix;
        players = await this.ShowOneAsync<INewPlayersInScopePlugIn>(x => x.NewPlayersInScopeAsync([other])).ConfigureAwait(false);
        Assert.That(players[^1], Is.EqualTo(number > 0 ? number : 0), "The last number, or that there is none.");
    }

    /// <summary>The packet with summoned monsters has place for five effects of each one, and is always as long as that.</summary>
    [Test]
    public async Task EffectsOfSummonedMonstersAsync()
    {
        var owner = await this.ShownOtherAsync("ElfPlayer").ConfigureAwait(false);
        var (first, second) = (this.Npc<Monster>(150, 0x0102, new(100, 110), owner), this.Npc<Monster>(151, 0x0103, new(101, 111), owner));
        var packet = await ShowAsync(first).ConfigureAwait(false);
        Assert.That(packet, Is.EqualTo(Hex("C2 00 1E 1F 01 81 02 00 96 64 6E 64 6E 20 45 6C 66 50 6C 61 79 65 72 00 00 00 00 00 00 00")));
        for (short i = 1; i <= 6; i++)
        {
            await AddEffectAsync(first, i).ConfigureAwait(false);
        }

        packet = await ShowAsync(first, second).ConfigureAwait(false);
        Assert.That((packet.Length, packet[24]), Is.EqualTo((55, (byte)6)));
        Assert.That(packet[25..35], Is.EqualTo(Hex("01 02 03 04 05 06 81 03 00 97")), "The second one follows at once.");
        Assert.That(packet[50..], Is.EqualTo(Hex("00 00 00 00 00")));
        Assert.That(() => ShowAsync(first), Throws.Exception);
        Assert.That(this.Connection.TakePackets(), Is.Empty);

        Task<byte[]> ShowAsync(params NonPlayerCharacter[] monsters) => this.ShowOneAsync<INewNpcsInScopePlugIn>(x => x.NewNpcsInScopeAsync(monsters));
    }

    private static ValueTask AddEffectAsync(IAttackable target, short number, bool isVisible = true)
        => target.MagicEffectList.AddEffectAsync(new(new Model.MagicEffectDefinition { Id = Guid.NewGuid(), Number = number, InformObservers = isVisible }, TimeSpan.FromMinutes(1), []));

    private async Task<(Player Player, GameLogic.Tests.Players.PlayerViews Views)> EnterOtherAsync(string name)
    {
        var character = this.World.Character(130, 140);
        character.Name = name;
        return await this.World.EnterAsync(character).ConfigureAwait(false);
    }

    private async Task<Player> ShownOtherAsync(string name, params short[] effects)
    {
        var (other, _) = await this.EnterOtherAsync(name).ConfigureAwait(false);
        (other.Id, other.Rotation) = (0x1234, Direction.SouthEast);
        foreach (var effect in effects)
        {
            await AddEffectAsync(other, effect).ConfigureAwait(false);
        }

        return other;
    }

    private T Npc<T>(short number, ushort id, Point position, ICombatant? owner = null)
        where T : NonPlayerCharacter
    {
        var definition = MonsterAttributeTests.CreateDefinition((Stats.Level, 10), (Stats.MaximumHealth, 1000));
        definition.Number = number;
        var area = new Model.MonsterSpawnArea { X1 = position.X, X2 = position.X, Y1 = position.Y, Y2 = position.Y };
        var result = typeof(T) == typeof(Monster)
            ? new Monster(area, definition, this.World.FirstMap, RealmKind.SeasonSix, clock: this.World.Clock, randomizer: this.World.Random) { SummonedBy = owner }
            : new NonPlayerCharacter(area, definition, this.World.FirstMap);
        (result.Id, result.Position, result.Rotation) = (id, position, Direction.South);
        return (T)result;
    }

    private sealed class TestWalker : ISupportWalk, IRotatable
    {
        public ushort Id { get; set; }

        public GameMap? CurrentMap => null;

        public Point Position { get; set; }

        public Direction Rotation { get; set; }

        public bool IsWalking => this.WalkTarget != default;

        public Point WalkTarget { get; init; }

        public IReadOnlyList<WalkingStep> WalkingSteps { get; init; } = [];

        public ValueTask WalkToAsync(Point target, ReadOnlyMemory<WalkingStep> steps) => throw new NotSupportedException();
    }
}
