// <copyright file="Batch107PlayerChurnGcTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using System.Runtime.CompilerServices;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.Tests.Actions;
using HNMO.Pathfinding;
using Model = HNMO.Persistence.BasicModel;

/// <summary>
/// Batch 107: proves departed players do not accumulate across repeated joins and leaves
/// (even after fighting monsters on the map).
/// </summary>
[TestFixture]
internal sealed class Batch107PlayerChurnGcTests : ActionTestBase
{
    /// <summary>After 50 sequential join-fight-leave cycles, all departed players can be collected by GC.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task RepeatedJoinFightLeaveAllowsAllPlayersToBeCollectedAsync()
    {
        var def = new Model.MonsterDefinition
        {
            Id = Guid.NewGuid(),
            Number = 9107,
            Designation = "ChurnTestGoblin",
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

        const int cycles = 50;
        var weakRefs = new List<WeakReference<Player>>(cycles);
        for (var i = 0; i < cycles; i++)
        {
            weakRefs.Add(await this.RunOneVisitorAsync(monster, brain!).ConfigureAwait(false));
        }

        await Task.Delay(50).ConfigureAwait(false);
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();

        var alive = weakRefs.Count(wr => wr.TryGetTarget(out _));
        Assert.Multiple(() =>
        {
            Assert.That(monster.Observers, Is.Empty);
            Assert.That(brain!.Target, Is.Null);
            Assert.That(alive, Is.Zero, $"Expected 0 departed players alive, found {alive}/{cycles}.");
        });
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private async Task<WeakReference<Player>> RunOneVisitorAsync(Monster monster, BasicMonsterIntelligence brain)
    {
        var (visitor, _) = await this.World.EnterAsync(this.World.Character(200, 200)).ConfigureAwait(false);
        await monster.TakeHitAsync(new HitResult(new HitInfo(10, 0, default)), visitor).ConfigureAwait(false);
        await brain.ActAsync().ConfigureAwait(false);
        var weakRef = new WeakReference<Player>(visitor);
        await visitor.RemoveFromGameAsync().ConfigureAwait(false);
        await visitor.DisposeAsync().ConfigureAwait(false);
        return weakRef;
    }
}