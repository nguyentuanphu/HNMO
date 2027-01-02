// <copyright file="Batch111And112Tests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using System.Runtime.CompilerServices;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlayerActions.Party;
using HNMO.GameLogic.Tests.Actions;
using HNMO.Pathfinding;
using Model = HNMO.Persistence.BasicModel;

/// <summary>
/// Batch 111 &amp; 112:
/// - Dead weak-referenced monster goals are cleared in SelectTarget and replaced in RegisterHit
///   (both from outside view range and on summoned monsters).
/// - Parties closed by kick or last-member disconnect are removed immediately from PartyManager
///   without waiting for the 1-second sweep.
/// </summary>
[TestFixture]
internal sealed class Batch111And112Tests : ActionTestBase
{
    /// <summary>A monster whose weak goal was collected clears it and retargets an attacker from outside view range.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task MonsterWithDeadGoalRetargetsAttackerOutsideViewRangeAsync()
    {
        var def = CreateMonsterDef(9111, "OutsideRangeGoblin", viewRange: 4);
        var spawn = new Model.MonsterSpawnArea { X1 = 200, X2 = 202, Y1 = 200, Y2 = 202 };
        BasicMonsterIntelligence? brain = null;
        using var monster = new Monster(spawn, def, this.World.FirstMap, RealmKind.SeasonSix, m => brain = new BasicMonsterIntelligence(m), clock: this.World.Clock);
        await monster.SpawnAsync().ConfigureAwait(false);
        monster.Position = new Point(200, 200);

        // Give monster a goal whose target is collected.
        await this.HitAndLeaveAsync(monster, brain!, new Point(201, 200)).ConfigureAwait(false);
        Collect();
        Assert.That(brain!.Target, Is.Null);

        // New attacker hits from outside view range (distance 10 > viewRange 4).
        var (farAttacker, _) = await this.World.EnterAsync(this.World.Character(210, 200)).ConfigureAwait(false);
        await using var disposeFar = farAttacker.ConfigureAwait(false);
        await monster.TakeHitAsync(new HitResult(new HitInfo(10, 0, default)), farAttacker).ConfigureAwait(false);

        Assert.That(brain.Target, Is.SameAs(farAttacker), "Dead goal must not block a new attacker from outside view range.");
    }

    /// <summary>A summoned monster whose weak goal was collected clears it and fights back against a new attacker.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task SummonedMonsterWithDeadGoalClearsAndFightsBackAsync()
    {
        var (owner, _) = await this.World.EnterAsync(this.World.Character(200, 200)).ConfigureAwait(false);
        await using var disposeOwner = owner.ConfigureAwait(false);

        var def = CreateMonsterDef(9112, "SummonGoblin", viewRange: 5);
        var spawn = new Model.MonsterSpawnArea { X1 = 200, X2 = 202, Y1 = 200, Y2 = 202 };
        BasicMonsterIntelligence? brain = null;
        using var pet = new Monster(spawn, def, this.World.FirstMap, RealmKind.SeasonSix, m => brain = new BasicMonsterIntelligence(m), clock: this.World.Clock)
        {
            SummonedBy = owner,
        };
        await pet.SpawnAsync().ConfigureAwait(false);
        pet.Position = new Point(201, 200);

        // First attacker becomes goal and is collected.
        await this.HitAndLeaveAsync(pet, brain!, new Point(202, 200)).ConfigureAwait(false);
        Collect();

        // Calling ActAsync / SelectTarget with no target must clear the dead Goal.
        await brain!.ActAsync().ConfigureAwait(false);
        Assert.That(brain.Target, Is.Null);

        // A new attacker hits the summoned monster from outside view range.
        var (attacker, _) = await this.World.EnterAsync(this.World.Character(212, 200)).ConfigureAwait(false);
        await using var disposeAttacker = attacker.ConfigureAwait(false);
        await pet.TakeHitAsync(new HitResult(new HitInfo(10, 0, default)), attacker).ConfigureAwait(false);

        Assert.That(brain.Target, Is.SameAs(attacker), "Summoned monster must replace a dead goal and target the new attacker.");
    }

    /// <summary>A party closed by kick or by disconnecting the last connected member is immediately dropped and both players can form a new party.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ClosedPartyRemovedImmediatelyOnKickAndDisconnectAsync()
    {
        var (other, _) = await this.World.EnterAsync(this.World.Character(101, 100)).ConfigureAwait(false);
        await using var disposeOther = other.ConfigureAwait(false);

        // 1. Close via kick.
        var kickedPartyRef = await this.CreateAndKickAsync(other).ConfigureAwait(false);
        Collect();
        Assert.Multiple(() =>
        {
            Assert.That(this.Player.Party, Is.Null);
            Assert.That(other.Party, Is.Null);
            Assert.That(kickedPartyRef.TryGetTarget(out _), Is.False, "Kicked party must be removed immediately without waiting for UpdateAsync.");
        });

        // 2. Immediately create a new party and close via disconnect of the last connected member.
        var disconnectedPartyRef = this.CreateAndDisconnect(other);
        Collect();
        Assert.Multiple(() =>
        {
            Assert.That(this.Player.Party, Is.Null);
            Assert.That(disconnectedPartyRef.TryGetTarget(out _), Is.False, "Party closed by disconnect must be removed immediately without waiting for UpdateAsync.");
        });
    }

    private static Model.MonsterDefinition CreateMonsterDef(short number, string name, short viewRange)
    {
        var def = new Model.MonsterDefinition
        {
            Id = Guid.NewGuid(),
            Number = number,
            Designation = name,
            MoveRange = 4,
            AttackRange = 1,
            ViewRange = viewRange,
            MoveDelay = TimeSpan.FromMilliseconds(400),
            AttackDelay = TimeSpan.FromMilliseconds(1000),
            RespawnDelay = TimeSpan.FromHours(1),
            ObjectKind = NpcObjectKind.Monster,
        };
        def.Attributes.Add(new Model.MonsterAttribute { AttributeDefinition = Stats.Level, Value = 1 });
        def.Attributes.Add(new Model.MonsterAttribute { AttributeDefinition = Stats.MaximumHealth, Value = 10_000 });
        return def;
    }

    private static void Collect()
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private async Task HitAndLeaveAsync(Monster monster, BasicMonsterIntelligence brain, Point pos)
    {
        var (temp, _) = await this.World.EnterAsync(this.World.Character(pos.X, pos.Y)).ConfigureAwait(false);
        await monster.TakeHitAsync(new HitResult(new HitInfo(10, 0, default)), temp).ConfigureAwait(false);
        Assert.That(brain.Target, Is.SameAs(temp));
        await temp.RemoveFromGameAsync().ConfigureAwait(false);
        await temp.DisposeAsync().ConfigureAwait(false);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private async Task<WeakReference<Party>> CreateAndKickAsync(Player other)
    {
        var party = this.World.PartyManager.CreateParty(this.Player, other)!;
        var weakRef = new WeakReference<Party>(party);
        await new PartyKickAction().KickPlayerAsync(this.Player, 1).ConfigureAwait(false);
        return weakRef;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private WeakReference<Party> CreateAndDisconnect(Player other)
    {
        var party = this.World.PartyManager.CreateParty(this.Player, other)!;
        var weakRef = new WeakReference<Party>(party);
        this.World.PartyManager.OnMemberLeft(other, other.SelectedCharacter!.Id, isDisconnected: true);
        this.World.PartyManager.OnMemberLeft(this.Player, this.Player.SelectedCharacter!.Id, isDisconnected: true);
        return weakRef;
    }
}