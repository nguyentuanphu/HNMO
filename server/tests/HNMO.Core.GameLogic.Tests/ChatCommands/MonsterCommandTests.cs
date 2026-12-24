// <copyright file="MonsterCommandTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.ChatCommands;

using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlugIns.ChatCommands;
using HNMO.GameLogic.Tests.NPC;
using HNMO.Pathfinding;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests for the commands which make, move and remove monsters.</summary>
[TestFixture]
internal sealed class MonsterCommandTests : ChatCommandTestBase
{
    /// <summary>A monster appears at the place of the game master.</summary>
    /// <param name="values">What stands behind the command.</param>
    /// <param name="acts">Whether it acts by itself.</param>
    /// <returns>The task.</returns>
    [TestCase("7", true)]
    [TestCase("7 true", true)]
    [TestCase("7 false", false)]
    public async Task CreateAsync(string values, bool acts)
    {
        this.Add<CreateMonsterChatCommand>();
        var answer = await this.WriteAsync(this.Admin, "/createmonster " + values).ConfigureAwait(false);
        using var monster = this.World.FirstMap.GetObjects().OfType<Monster>().Single();
        Assert.That(answer, Does.EndWith($"Its number is {monster.Id}."));
        Assert.That((monster.Position, monster.Definition.Number, monster.IsAlive), Is.EqualTo((new Point(100, 100), (short)7, true)));

        this.World.Clock.Advance(TimeSpan.FromMinutes(3).TotalMilliseconds);
        var near = await this.EnterAsync("Carl").ConfigureAwait(false);
        await using var _ = near.ConfigureAwait(false);
        Log(near);
        var wasHit = false;
        for (var i = 0; i < 40 && !wasHit; i++)
        {
            this.World.Clock.Advance(1000);
            await Task.Delay(5).ConfigureAwait(false);
            wasHit = monster.Position != new Point(100, 100) || new[] { this.Admin, this.Bob, near }.Any(x => Log(x).Contains(" hit ", StringComparison.Ordinal));
        }

        Assert.That(wasHit, Is.EqualTo(acts));
    }

    /// <summary>There are only the kinds of this realm.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task UnknownKindAsync()
    {
        this.Add<CreateMonsterChatCommand>();
        Assert.That(await this.WriteAsync(this.Admin, "/createmonster 9").ConfigureAwait(false), Is.EqualTo("BlueNormal: There is no kind of monster with the number 9."));
        this.World.Configuration.Monsters.Single().IsActive = false;
        Assert.That(await this.WriteAsync(this.Admin, "/createmonster 7").ConfigureAwait(false), Is.EqualTo("BlueNormal: There is no kind of monster with the number 7."));
        Assert.That(this.World.FirstMap.GetObjects().OfType<Monster>(), Is.Empty);
    }

    /// <summary>A monster is put to another place, or walks there; a long way only as far as one walk can be.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task MoveAsync()
    {
        this.Add<MoveMonsterChatCommand>();
        this.Add<WalkMonsterChatCommand>();
        this.Add<CreateMonsterChatCommand>();
        await this.WriteAsync(this.Admin, "/createmonster 7 false").ConfigureAwait(false);
        using var monster = this.World.FirstMap.GetObjects().OfType<Monster>().Single();
        using var other = await this.SpawnAsync().ConfigureAwait(false);
        Assert.That(await this.WriteAsync(this.Admin, $"/movemonster 110 111 {monster.Id}").ConfigureAwait(false), Does.EndWith("Instant 110/111"));
        Assert.That(monster.Position, Is.EqualTo(new Point(110, 111)));
        await this.WalkAsync(monster, 113, 111).ConfigureAwait(false);
        Assert.That(monster.Position, Is.EqualTo(new Point(113, 111)));
        await this.WalkAsync(monster, 143, 111).ConfigureAwait(false);
        Assert.That(monster.Position.X, Is.EqualTo(113 + Walker.MaximumSteps), "The way can lead sidewards.");

        foreach (var id in new[] { this.Bob.Id, other.Id, (ushort)4000 })
        {
            Assert.That(await this.WriteAsync(this.Admin, $"/movemonster 1 1 {id}").ConfigureAwait(false), Is.EqualTo($"BlueNormal: There is no monster with the number {id} on this map."));
            Assert.That(await this.WriteAsync(this.Admin, $"/walkmonster 1 1 {id}").ConfigureAwait(false), Is.EqualTo($"BlueNormal: There is no monster with the number {id} on this map."));
        }
    }

    /// <summary>NPCs and monsters are shown with their numbers, and can be removed; players can't.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ShowAndRemoveAsync()
    {
        this.Add<ShowNpcIdsChatCommand>();
        this.Add<RemoveNpcChatCommand>();
        var near = await this.SpawnAsync().ConfigureAwait(false);
        using var far = await this.SpawnAsync(200).ConfigureAwait(false);
        Assert.That(await this.WriteAsync(this.Admin, "/showids").ConfigureAwait(false), Is.EqualTo($"BlueNormal: {near.Id}: Spider (7)"));
        var id = near.Id;
        Assert.That(await this.WriteAsync(this.Admin, $"/removenpc {id}").ConfigureAwait(false), Is.EqualTo($"BlueNormal: The NPC with the number {id} has been removed."));
        Assert.That(this.World.FirstMap.GetObjects().OfType<NonPlayerCharacter>(), Is.EqualTo(new[] { far }));
        foreach (var other in new[] { id, this.Bob.Id })
        {
            Assert.That(await this.WriteAsync(this.Admin, $"/removenpc {other}").ConfigureAwait(false), Is.EqualTo($"BlueNormal: There is no NPC with the number {other} on this map."));
        }

        Assert.That(this.World.FirstMap.GetObject(this.Bob.Id), Is.SameAs(this.Bob));
        Assert.That(await this.WriteAsync(this.Admin, "/showids").ConfigureAwait(false), Is.Empty);
    }

    /// <summary>All monsters of the map die, but no guards and nobody's summoned monster.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task KillAllAsync()
    {
        this.Add<KillAllMonstersChatCommandPlugIn>();
        using var first = await this.SpawnAsync().ConfigureAwait(false);
        using var second = await this.SpawnAsync(200).ConfigureAwait(false);
        using var guard = await this.SpawnAsync(210, NpcObjectKind.Guard).ConfigureAwait(false);
        using var summoned = await this.SpawnAsync(220, owner: this.Bob).ConfigureAwait(false);
        Assert.That(await this.WriteAsync(this.Admin, "/killall").ConfigureAwait(false), Does.EndWith("BlueNormal: 2 monsters have been killed."));
        Assert.That((first.IsAlive, second.IsAlive, guard.IsAlive, summoned.IsAlive), Is.EqualTo((false, false, true, true)));
        Assert.That(await this.WriteAsync(this.Admin, "/killall").ConfigureAwait(false), Is.EqualTo("BlueNormal: 0 monsters have been killed."));
    }

    /// <inheritdoc />
    protected override void Prepare()
    {
        var definition = MonsterAttributeTests.CreateDefinition((Stats.Level, 10), (Stats.MaximumHealth, 1000), (Stats.MinimumPhysBaseDmg, 10), (Stats.MaximumPhysBaseDmg, 20), (Stats.AttackRatePvm, 1000));
        (definition.Number, definition.Designation, definition.MoveDelay, definition.AttackDelay, definition.RespawnDelay) = (7, "Spider", TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1), TimeSpan.FromHours(1));
        (definition.ViewRange, definition.AttackRange, definition.MoveRange) = (5, 2, 3);
        this.World.Configuration.Monsters.Add(definition);
    }

    private async Task<Monster> SpawnAsync(byte x = 101, NpcObjectKind kind = NpcObjectKind.Monster, Player? owner = null)
    {
        var definition = MonsterAttributeTests.CreateDefinition((Stats.Level, 10), (Stats.MaximumHealth, 1000));
        (definition.Number, definition.Designation, definition.ObjectKind) = (7, "Spider", kind);
        (definition.MoveDelay, definition.RespawnDelay) = (TimeSpan.FromHours(1), TimeSpan.FromHours(1));
        var result = new Monster(new Model.MonsterSpawnArea { X1 = x, X2 = x, Y1 = 100, Y2 = 100 }, definition, this.World.FirstMap, this.World.Realm, clock: this.World.Clock, randomizer: this.World.Random) { SummonedBy = owner };
        await result.SpawnAsync().ConfigureAwait(false);
        Log(this.Admin);
        return result;
    }

    private async Task WalkAsync(Monster monster, byte x, byte y)
    {
        await this.WriteAsync(this.Admin, $"/walkmonster {x} {y} {monster.Id}").ConfigureAwait(false);
        for (var i = 0; i < 40 && monster.IsWalking; i++)
        {
            this.World.Clock.Advance(TimeSpan.FromHours(2).TotalMilliseconds);
            await Task.Delay(5).ConfigureAwait(false);
        }
    }
}
