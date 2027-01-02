// <copyright file="Batch104PlayerGcTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using System.Runtime.CompilerServices;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.Tests.Actions;
using HNMO.GameLogic.Tests.Players;
using HNMO.Pathfinding;
using Model = HNMO.Persistence.BasicModel;

/// <summary>
/// Batch 104: proves that a player who leaves a map can be garbage collected even while a sleeping monster
/// previously targeted or was hit by that player.
/// </summary>
[TestFixture]
internal sealed class Batch104PlayerGcTests : ActionTestBase
{
    /// <summary>After a player hits a monster, becomes its target, and leaves the map, GC collects the player.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task MonsterGoalDoesNotPinPlayerAfterLeaveAsync()
    {
        var def = new Model.MonsterDefinition
        {
            Id = Guid.NewGuid(),
            Number = 9104,
            Designation = "GcTestGoblin",
            MoveRange = 4,
            AttackRange = 2,
            ViewRange = 6,
            MoveDelay = TimeSpan.FromMilliseconds(400),
            AttackDelay = TimeSpan.FromMilliseconds(1000),
            RespawnDelay = TimeSpan.FromHours(1),
            ObjectKind = NpcObjectKind.Monster,
        };
        def.Attributes.Add(new Model.MonsterAttribute { AttributeDefinition = Stats.Level, Value = 1 });
        def.Attributes.Add(new Model.MonsterAttribute { AttributeDefinition = Stats.MaximumHealth, Value = 10_000 });

        var spawn = new Model.MonsterSpawnArea { X1 = 200, X2 = 202, Y1 = 200, Y2 = 202 };
        BasicMonsterIntelligence? brain = null;
        using var monster = new Monster(spawn, def, this.World.FirstMap, RealmKind.SeasonSix, m => brain = new BasicMonsterIntelligence(m), clock: this.World.Clock);
        await monster.SpawnAsync().ConfigureAwait(false);
        monster.Position = new Point(201, 200);

        var weakPlayer = await this.RunPlayerVisitAndLeaveAsync(monster, brain!).ConfigureAwait(false);

        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();

        Assert.Multiple(() =>
        {
            Assert.That(monster.Observers, Is.Empty);
            Assert.That(weakPlayer.TryGetTarget(out _), Is.False, "Monster intelligence must not keep a strong reference to a player who left.");
            Assert.That(brain!.Target, Is.Null);
        });
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private async Task<WeakReference<Player>> RunPlayerVisitAndLeaveAsync(Monster monster, BasicMonsterIntelligence brain)
    {
        var (visitor, _) = await this.World.EnterAsync(this.World.Character(200, 200)).ConfigureAwait(false);
        await monster.TakeHitAsync(new HitResult(new HitInfo(10, 0, default)), visitor).ConfigureAwait(false);
        await brain.ActAsync().ConfigureAwait(false);
        Assert.That(brain.Target, Is.SameAs(visitor));

        var weakRef = new WeakReference<Player>(visitor);
        await visitor.RemoveFromGameAsync().ConfigureAwait(false);
        await visitor.DisposeAsync().ConfigureAwait(false);
        await Task.Delay(50).ConfigureAwait(false);
        return weakRef;
    }
}