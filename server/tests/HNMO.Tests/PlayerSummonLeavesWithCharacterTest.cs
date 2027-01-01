// <copyright file="PlayerSummonLeavesWithCharacterTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using HNMO.DataModel.Configuration;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.Pathfinding;
using MonsterAttribute = HNMO.Persistence.BasicModel.MonsterAttribute;
using MonsterDefinition = HNMO.Persistence.BasicModel.MonsterDefinition;

/// <summary>
/// A summon (the elf's Satyros, her other summons) belongs to the character which called it. When that character leaves
/// the world, e.g. back to the character selection, the summon goes with it. It used to stay with the player object and
/// came back on the next character's map, carrying that character's name.
/// </summary>
[TestFixture]
public class PlayerSummonLeavesWithCharacterTest
{
    /// <summary>
    /// Leaving the world removes the summon from its map and forgets it.
    /// </summary>
    [Test]
    public async ValueTask SummonIsRemovedWhenTheCharacterLeavesTheWorldAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        await player.CreateSummonedMonsterAsync(CreateMonsterDefinition()).ConfigureAwait(false);
        var (summon, _) = player.Summon!.Value;
        var map = player.CurrentMap!;
        Assert.That(map.GetObject(summon.Id), Is.SameAs(summon));

        await player.RemoveFromGameAsync().ConfigureAwait(false);

        Assert.That(player.Summon, Is.Null);
        Assert.That(map.GetObject(summon.Id), Is.Not.SameAs(summon));
    }

    /// <summary>
    /// A summon which is only set aside during a map change still follows the player onto its next map; that is
    /// unchanged.
    /// </summary>
    [Test]
    public async ValueTask SummonStillFollowsAMapChangeAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        await player.CreateSummonedMonsterAsync(CreateMonsterDefinition()).ConfigureAwait(false);
        var (summon, _) = player.Summon!.Value;
        var definition = player.CurrentMap!.Definition;

        await player.WarpToAsync(new ExitGate { Map = definition, X1 = 20, X2 = 20, Y1 = 20, Y2 = 20 }).ConfigureAwait(false);
        await player.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);

        Assert.That(player.Summon?.Item1, Is.SameAs(summon));
        Assert.That(player.CurrentMap!.GetObject(summon.Id), Is.SameAs(summon));
    }

    /// <summary>
    /// A summon which followed its owner belongs to the new map: it can move there, and it's removed there.
    /// </summary>
    [Test]
    public async ValueTask SummonMovesAndLeavesOnTheNextMapAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var firstMap = player.CurrentMap!;
        var nextMap = new GameMap(firstMap.Definition, TimeSpan.FromSeconds(60), 8);
        var movement = new PlayerSummon(player);
        await movement.CreateAsync(CreateMonsterDefinition()).ConfigureAwait(false);
        var summon = movement.Current!.Value.Monster;
        await movement.RemoveFromMapAsync(firstMap).ConfigureAwait(false);
        summon.Position = new Point(20, 20);
        await movement.AddToMapAsync(nextMap).ConfigureAwait(false);

        Assert.That(summon.CurrentMap, Is.SameAs(nextMap));
        player.Position = new Point(60, 60);
        await summon.MoveAsync(new Point(60, 60)).ConfigureAwait(false);
        Assert.That(summon.Position, Is.EqualTo(new Point(60, 60)));
        var deadline = DateTime.UtcNow.AddSeconds(2);
        while (!nextMap.GetNpcsInRange(new Point(60, 60), 3).Contains(summon) && DateTime.UtcNow < deadline)
        {
            await Task.Delay(10).ConfigureAwait(false);
        }

        Assert.That(nextMap.GetNpcsInRange(new Point(60, 60), 3), Does.Contain(summon));

        await movement.RemoveAsync().ConfigureAwait(false);
        Assert.That(nextMap.GetObject(summon.Id), Is.Null);
        Assert.That(nextMap.GetNpcsInRange(new Point(60, 60), 3), Is.Empty);
    }

    /// <summary>
    /// A summon which is walking when its owner leaves the map stops, so the walk can't change its place on the next map.
    /// </summary>
    [Test]
    public async ValueTask SummonStopsWalkingWhenItLeavesTheMapAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var movement = new PlayerSummon(player);
        var definition = CreateMonsterDefinition();
        definition.MoveDelay = TimeSpan.FromMinutes(1); // otherwise the walk may be over before we look at it
        await movement.CreateAsync(definition).ConfigureAwait(false);
        var summon = movement.Current!.Value.Monster;
        var start = summon.Position;
        var next = new Point((byte)(start.X + 1), start.Y);
        var target = new Point((byte)(start.X + 2), start.Y);
        var steps = new[] { new WalkingStep(start, next, Direction.South), new WalkingStep(next, target, Direction.South) };
        await summon.WalkToAsync(target, steps).ConfigureAwait(false);
        var rest = new WalkingStep[16];
        Assert.That(await summon.GetStepsAsync(rest).ConfigureAwait(false), Is.GreaterThan(0), "is walking");

        await movement.RemoveFromMapAsync(player.CurrentMap!).ConfigureAwait(false);

        Assert.That(await summon.GetStepsAsync(rest).ConfigureAwait(false), Is.EqualTo(0));
    }

    private static MonsterDefinition CreateMonsterDefinition()
    {
        var monsterDefinition = new MonsterDefinition
        {
            Id = Guid.NewGuid(),
            ObjectKind = NpcObjectKind.Monster,
            MoveDelay = TimeSpan.FromMinutes(1),
        };
        monsterDefinition.Attributes.Add(new MonsterAttribute { AttributeDefinition = Stats.MaximumHealth, Value = 1000 });
        return monsterDefinition;
    }
}
