// <copyright file="Batch108LifetimeGcTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using System.Runtime.CompilerServices;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlayerActions.Party;
using HNMO.GameLogic.Tests.Actions;
using HNMO.GameLogic.Tests.Bridge;
using HNMO.Pathfinding;
using Model = HNMO.Persistence.BasicModel;

/// <summary>
/// Batch 108: verifies that 1,000 expired dropped items, dismissed pets (summoned monsters),
/// and 200 created-and-dissolved parties are all released and garbage-collected.
/// </summary>
[TestFixture]
internal sealed class Batch108LifetimeGcTests : ActionTestBase
{
    /// <summary>1,000 dropped items that expire and are removed leave zero drops on map and zero live WeakReferences.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ThousandExpiredDropsAreCollectedAsync()
    {
        var def = ModelBuilder.Definition();
        def.Group = 14;
        def.Number = 13;
        def.Width = def.Height = 1;

        const int dropCount = 1_000;
        var weakRefs = new List<WeakReference<DroppedItem>>(dropCount);
        for (var i = 0; i < dropCount; i++)
        {
            weakRefs.Add(await this.SpawnAndRemoveDropAsync(def, (byte)(50 + (i % 100)), (byte)(50 + ((i / 100) % 100))).ConfigureAwait(false));
        }

        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();

        var onMap = this.World.FirstMap.GetObjects().OfType<DroppedItem>().Count();
        var alive = weakRefs.Count(wr => wr.TryGetTarget(out _));
        Assert.Multiple(() =>
        {
            Assert.That(onMap, Is.Zero);
            Assert.That(alive, Is.Zero, $"Expected 0 dropped items alive, found {alive}/{dropCount}.");
        });
    }

    /// <summary>Summoned pets are removed and collected cleanly when dismissed and owner leaves.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task DismissedPetsAndOwnersAreCollectedAsync()
    {
        var def = new Model.MonsterDefinition
        {
            Id = Guid.NewGuid(),
            Number = 9108,
            Designation = "GcTestPet",
            MoveRange = 3,
            AttackRange = 1,
            ViewRange = 5,
            MoveDelay = TimeSpan.FromMilliseconds(400),
            AttackDelay = TimeSpan.FromMilliseconds(1000),
            RespawnDelay = TimeSpan.FromHours(1),
            ObjectKind = NpcObjectKind.Monster,
        };
        def.Attributes.Add(new Model.MonsterAttribute { AttributeDefinition = Stats.Level, Value = 1 });
        def.Attributes.Add(new Model.MonsterAttribute { AttributeDefinition = Stats.MaximumHealth, Value = 500 });

        const int count = 20;
        var petRefs = new List<WeakReference<Monster>>(count);
        var ownerRefs = new List<WeakReference<Player>>(count);
        for (var i = 0; i < count; i++)
        {
            var (petRef, ownerRef) = await this.RunPetLifecycleAsync(def).ConfigureAwait(false);
            petRefs.Add(petRef);
            ownerRefs.Add(ownerRef);
        }

        await Task.Delay(50).ConfigureAwait(false);
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();

        var alivePets = petRefs.Count(wr => wr.TryGetTarget(out _));
        var aliveOwners = ownerRefs.Count(wr => wr.TryGetTarget(out _));
        var onMap = this.World.FirstMap.GetObjects().OfType<Monster>().Count();
        Assert.Multiple(() =>
        {
            Assert.That(onMap, Is.Zero);
            Assert.That(alivePets, Is.Zero, $"Expected 0 pets alive, found {alivePets}/{count}.");
            Assert.That(aliveOwners, Is.Zero, $"Expected 0 pet owners alive, found {aliveOwners}/{count}.");
        });
    }

    /// <summary>200 parties created and dissolved leave zero live Party objects.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task TwoHundredDissolvedPartiesAreCollectedAsync()
    {
        var (other, _) = await this.World.EnterAsync(this.World.Character(101, 100)).ConfigureAwait(false);
        await using var disposeOther = other.ConfigureAwait(false);

        var partyCount = 200;
        var weakRefs = new List<WeakReference<Party>>(partyCount);
        for (var i = 0; i < partyCount; i++)
        {
            weakRefs.Add(await this.CreateAndDissolvePartyAsync(other).ConfigureAwait(false));
        }

        await this.World.PartyManager.UpdateAsync().ConfigureAwait(false);
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();

        var alive = weakRefs.Count(wr => wr.TryGetTarget(out _));
        Assert.Multiple(() =>
        {
            Assert.That(this.Player.Party, Is.Null);
            Assert.That(other.Party, Is.Null);
            Assert.That(alive, Is.Zero, $"Expected 0 dissolved parties alive, found {alive}/{partyCount}.");
        });
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private async Task<WeakReference<DroppedItem>> SpawnAndRemoveDropAsync(Model.ItemDefinition def, byte x, byte y)
    {
        var item = new TemporaryItem { Definition = def, Durability = 1 };
        var drop = new DroppedItem(item, new Point(x, y), this.World.FirstMap, TimeSpan.FromMilliseconds(1), null, this.World.Clock);
        await this.World.FirstMap.AddAsync(drop).ConfigureAwait(false);
        this.World.Clock.Advance(10);
        await this.World.FirstMap.RemoveAsync(drop).ConfigureAwait(false);
        return new WeakReference<DroppedItem>(drop);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private async Task<(WeakReference<Monster> Pet, WeakReference<Player> Owner)> RunPetLifecycleAsync(Model.MonsterDefinition def)
    {
        var (owner, _) = await this.World.EnterAsync(this.World.Character(200, 200)).ConfigureAwait(false);
        var spawn = new Model.MonsterSpawnArea { X1 = 200, X2 = 202, Y1 = 200, Y2 = 202 };
        var pet = new Monster(spawn, def, this.World.FirstMap, RealmKind.SeasonSix, m => new BasicMonsterIntelligence(m), clock: this.World.Clock) { SummonedBy = owner };
        await pet.SpawnAsync().ConfigureAwait(false);
        var petRef = new WeakReference<Monster>(pet);
        var ownerRef = new WeakReference<Player>(owner);
        await this.World.FirstMap.RemoveAsync(pet).ConfigureAwait(false);
        pet.Dispose();
        await owner.RemoveFromGameAsync().ConfigureAwait(false);
        await owner.DisposeAsync().ConfigureAwait(false);
        return (petRef, ownerRef);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private async Task<WeakReference<Party>> CreateAndDissolvePartyAsync(Player other)
    {
        var party = this.World.PartyManager.CreateParty(this.Player, other)!;
        var weakRef = new WeakReference<Party>(party);
        await new PartyKickAction().KickPlayerAsync(this.Player, 1).ConfigureAwait(false);
        return weakRef;
    }
}