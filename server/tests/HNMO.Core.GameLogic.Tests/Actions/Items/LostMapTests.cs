// <copyright file="LostMapTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.Actions.Items;

using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlayerActions.Items;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Tests.Bridge;
using HNMO.GameLogic.Tests.Players;
using HNMO.Pathfinding;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests for the gates to Kalima which a lost map opens.</summary>
[TestFixture]
internal sealed class LostMapTests : ActionTestBase
{
    private static readonly Point Target = new(110, 110);
    private GameMap _kalima = null!;

    /// <summary>Lets the game know the plug-in, one map of Kalima and its gate.</summary>
    [SetUp]
    public void SetUpKalima()
    {
        this.World.PlugInManager.RegisterPlugIn<IItemDropPlugIn, LostMapDroppedPlugIn>();
        this._kalima = this.AddKalima(29);
        this.AddGateKind(157);
    }

    /// <summary>ITEM-DROP-KALIMA-001 of the vectors: the gate stands for 60 seconds, and the lost map is used up.</summary>
    [Test]
    public async Task VectorAsync()
    {
        Assert.That(await this.DropAsync(6).ConfigureAwait(false), Is.EqualTo(new[] { $"dropped {Bag} True" }));
        Assert.That(this.Player.Inventory!.Items, Is.Empty);
        var gate = this.Gate()!;
        Assert.That((gate.Definition.Number, gate.Target.Map?.Number, gate.Position, gate.Owner), Is.EqualTo(((short)157, (short?)29, Target, this.Player)));
        await this.WaitAsync(59.5).ConfigureAwait(false);
        Assert.That(this.Gate(), Is.SameAs(gate));
        await this.WaitAsync(0.5).ConfigureAwait(false);
        Assert.That(this.Gate, Is.Null.After(2000, 5));
        Assert.That(this.Player.CurrentMap, Is.SameAs(this.World.FirstMap));
    }

    /// <summary>Each level has its own gate and its own map.</summary>
    /// <param name="level">The level.</param>
    /// <param name="map">The number of the map.</param>
    [TestCase(1, 24)]
    [TestCase(2, 25)]
    [TestCase(3, 26)]
    [TestCase(4, 27)]
    [TestCase(5, 28)]
    [TestCase(7, 36)]
    public async Task LevelAsync(int level, int map)
    {
        this.AddKalima((short)map);
        this.AddGateKind((short)(151 + level));
        await this.DropAsync(level).ConfigureAwait(false);
        Assert.That((this.Gate()?.Definition.Number, this.Gate()?.Target.Map?.Number), Is.EqualTo(((short?)(151 + level), (short?)map)));
        Assert.That(this.Gate()!.SpawnArea.Quantity, Is.EqualTo(1));
        Assert.That((KalimaGate.IsKalimaMap(map), KalimaGate.IsKalimaMap(map + 20)), Is.EqualTo((true, false)));
    }

    /// <summary>The owner and the party go through it as soon as they are near it, nobody else.</summary>
    /// <param name="who">Who comes near it.</param>
    /// <param name="distance">How far away it is then.</param>
    /// <param name="goes">Whether the gate takes the player.</param>
    [TestCase("owner", 2, true)]
    [TestCase("owner", 3, false)]
    [TestCase("member", 2, true)]
    [TestCase("member", 3, false)]
    [TestCase("stranger", 0, false)]
    [TestCase("member who is too weak", 0, false)]
    [TestCase("late member", 0, true)]
    public async Task PassAsync(string who, int distance, bool goes)
    {
        var (other, _) = await this.EnterAsync("B").ConfigureAwait(false);
        await using var gone = other.ConfigureAwait(false);
        await other.MoveAsync(new(200, 200)).ConfigureAwait(false);
        if (who.StartsWith("member", StringComparison.Ordinal))
        {
            this.World.PartyManager.CreateParty(this.Player, other);
        }

        await this.DropAsync(6).ConfigureAwait(false);
        if (who == "member who is too weak")
        {
            ((Model.GameMapDefinition)this._kalima.Definition).MapRequirements.Add(ModelBuilder.Requirement(Stats.Level, 1000));
        }

        if (who == "late member")
        {
            this.World.PartyManager.CreateParty(this.Player, other);
        }

        var player = who == "owner" ? this.Player : other;
        await player.MoveAsync(new((byte)(Target.X + distance), Target.Y)).ConfigureAwait(false);
        Assert.That(player.CurrentMap, Is.SameAs(this.World.FirstMap));
        await this.WaitAsync(1).ConfigureAwait(false);
        await Task.Delay(50).ConfigureAwait(false);
        await player.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
        Assert.That(player.CurrentMap, Is.SameAs(goes ? this._kalima : this.World.FirstMap));
        Assert.That(this.Gate(), Is.Not.Null);
    }

    /// <summary>When the map ends, the gate takes nobody any more.</summary>
    [Test]
    public async Task EndAsync()
    {
        await this.DropAsync(6).ConfigureAwait(false);
        this.Gate()!.Dispose();
        await this.Player.MoveAsync(Target).ConfigureAwait(false);
        await this.WaitAsync(2).ConfigureAwait(false);
        await this.Player.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
        Assert.That(this.Player.CurrentMap, Is.SameAs(this.World.FirstMap));
    }

    /// <summary>The gate closes when the owner dies or leaves the game.</summary>
    /// <param name="isDead">Whether the owner dies.</param>
    [Test]
    public async Task OwnerGoneAsync([Values] bool isDead)
    {
        await this.DropAsync(6).ConfigureAwait(false);
        await this.WaitAsync(1).ConfigureAwait(false);
        Assert.That(this.Gate(), Is.Not.Null);
        await (isDead ? this.KillAsync() : this.Player.DisconnectAsync().AsTask()).ConfigureAwait(false);
        await this.WaitAsync(1).ConfigureAwait(false);
        Assert.That(this.Gate, Is.Null.After(2000, 5));
    }

    /// <summary>The reasons why the gate stays closed. The lost map isn't used up then.</summary>
    /// <param name="reason">The reason.</param>
    /// <param name="level">The level of the lost map.</param>
    /// <param name="message">What the player is told.</param>
    [TestCase("level", 0, "This lost map isn't valid.")]
    [TestCase("level", 8, "This lost map isn't valid.")]
    [TestCase("inside", 6, "You can't open a gate to Kalima inside Kalima.")]
    [TestCase("safe player", 6, "You can't open a gate to Kalima in a safe zone.")]
    [TestCase("safe target", 6, "You can't open a gate to Kalima in a safe zone.")]
    [TestCase("too weak", 6, "Your level is too low to enter this map.")]
    [TestCase("too weak and safe", 6, "Your level is too low to enter this map.")]
    [TestCase("nothing", 5, "This NPC leads nowhere.")]
    [TestCase("no map", 5, "There is no way into Kalima for you.")]
    [TestCase("no entrance", 6, "There is no way into Kalima for you.")]
    [TestCase("no gate", 6, "This NPC leads nowhere.")]
    public async Task RefuseAsync(string reason, int level, string message)
    {
        var target = Target;
        switch (reason)
        {
            case "inside":
                await this.Player.WarpToAsync(PlayerWorld.Gate(this._kalima, 100, 100, 100, 100)).ConfigureAwait(false);
                await this.Player.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
                break;
            case "safe player":
                await this.Player.MoveAsync(new(5, 100)).ConfigureAwait(false);
                break;
            case "safe target":
                target = new(5, 100);
                break;
            case "too weak" or "too weak and safe":
                ((Model.GameMapDefinition)this._kalima.Definition).MapRequirements.Add(ModelBuilder.Requirement(Stats.Level, 1000));
                target = reason == "too weak" ? target : new(5, 100);
                break;
            case "no map":
                this.AddGateKind(156);
                break;
            case "no entrance":
                this._kalima.Definition.ExitGates.Clear();
                break;
            case "no gate":
                this.World.Configuration.Monsters.Clear();
                break;
        }

        Assert.That(await this.DropAsync(level, target).ConfigureAwait(false), Is.EqualTo(new[] { $"BlueNormal: {message}", $"dropped {Bag} False" }));
        Assert.That(this.Player.Inventory!.GetItem(Bag)?.Level, Is.EqualTo(level));
        Assert.That(this.Player.CurrentMap!.GetObjects().OfType<GateNpc>(), Is.Empty);
    }

    /// <summary>One of several lost maps is used, the others stay.</summary>
    /// <param name="amount">How many there are.</param>
    [TestCase(2)]
    [TestCase(3)]
    public async Task StackAsync(int amount)
    {
        Assert.That(await this.DropAsync(6, amount: amount).ConfigureAwait(false), Is.EqualTo(new[] { $"durability {amount - 1} by use", $"dropped {Bag} False" }));
        Assert.That((this.Player.Inventory!.GetItem(Bag)?.Durability, this.Gate() is null), Is.EqualTo((amount - 1d, false)));
    }

    /// <summary>Another item simply lies on the ground.</summary>
    /// <param name="group">The group.</param>
    /// <param name="number">The number.</param>
    [TestCase(14, 29)]
    [TestCase(13, 28)]
    public async Task OtherItemAsync(int group, int number)
    {
        this.World.Configuration.ItemDropDuration = TimeSpan.FromSeconds(60);
        Assert.That(await this.DropAsync(6, group: group, number: number).ConfigureAwait(false), Is.EqualTo(new[] { $"dropped {Bag} True" }));
        Assert.That((this.Gate(), this.World.FirstMap.GetObjects().OfType<DroppedItem>().Count()), Is.EqualTo(((GateNpc?)null, 1)));
    }

    private GateNpc? Gate() => this.World.FirstMap.GetObjects().OfType<GateNpc>().SingleOrDefault();

    private GameMap AddKalima(short number)
    {
        var definition = new Model.GameMapDefinition { Id = Guid.NewGuid(), Number = number, TerrainData = this.World.FirstMap.Definition.TerrainData, ExpMultiplier = 1 };
        var map = new GameMap(definition, logger: this.World.Logger);
        this.World.AddMap(map);
        this.World.Configuration.Maps.Add(definition);
        var entrance = PlayerWorld.Gate(map, 60, 60, 60, 60);
        entrance.IsSpawnGate = true;
        definition.ExitGates.Add(entrance);
        return map;
    }

    private void AddGateKind(short number) => this.World.Configuration.Monsters.Add(new Model.MonsterDefinition { Id = Guid.NewGuid(), Number = number, ObjectKind = NpcObjectKind.PassiveNpc });

    private async Task<string[]> DropAsync(int level, Point? target = null, int amount = 1, int group = 14, int number = 28)
    {
        var kind = this.Kind();
        (kind.Group, kind.Number, kind.Durability) = ((byte)group, (short)number, 5);
        var item = await this.AddAsync(Bag, kind, amount).ConfigureAwait(false);
        item.Level = (byte)level;
        this.Views.TakeLog();
        await new DropItemAction().DropItemAsync(this.Player, Bag, target ?? Target).ConfigureAwait(false);
        await Task.Delay(30).ConfigureAwait(false);
        return [.. this.Views.TakeLog().Where(x => x.StartsWith("dropped", StringComparison.Ordinal) || x.StartsWith("Blue", StringComparison.Ordinal) || x.StartsWith("durability", StringComparison.Ordinal))];
    }

    private async Task WaitAsync(double seconds)
    {
        for (var left = seconds * 1000; left > 0; left -= 500)
        {
            this.World.Clock.Advance(Math.Min(left, 500));
            await Task.Delay(10).ConfigureAwait(false);
        }
    }
}
