// <copyright file="Batch44CashShopLeashTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.CashShop;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Tests.World;
using HNMO.Pathfinding;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests Batch #44 hardening for legacy cash-shop gift snapshot verification and 10-second monster leash heal cooldown.</summary>
[TestFixture]
internal sealed class Batch44CashShopLeashTests : GameContextTestBase
{
    /// <summary>Only payloads with exact ordinal Kind and matching non-empty StorageItemId are parsed or sanitized as legacy snapshots.</summary>
    [Test]
    public void LegacyGiftMessageRequiresExactKindAndMatchingStorageItemId()
    {
        var rowId = Guid.NewGuid();
        var otherId = Guid.NewGuid();
        var def = new Model.ItemDefinition { Id = Guid.NewGuid(), Group = 13, Number = 77, Width = 1, Height = 1, Durability = 1 };
        var cfg = new Model.GameConfiguration();
        cfg.Items.Add(def);

        var valid = $$$"""{"Kind":"cash-shop-bought-product-v1","StorageItemId":"{{{rowId}}}","ItemGroup":13,"ItemNumber":77,"ItemLevel":2,"Quantity":3,"Duration":"01:00:00","message":"Gift text"}""";
        var validNoMessage = $$$"""{"Kind":"cash-shop-bought-product-v1","StorageItemId":"{{{rowId}}}","ItemGroup":13,"ItemNumber":77,"ItemLevel":0,"Quantity":1}""";
        var missingKind = $$$"""{"StorageItemId":"{{{rowId}}}","ItemGroup":13,"ItemNumber":77}""";
        var wrongKind = $$$"""{"Kind":"user-gift-v1","StorageItemId":"{{{rowId}}}","ItemGroup":13,"ItemNumber":77}""";
        var wrongKindCase = $$$"""{"Kind":"CASH-SHOP-BOUGHT-PRODUCT-V1","StorageItemId":"{{{rowId}}}","ItemGroup":13,"ItemNumber":77}""";
        var missingId = """{"Kind":"cash-shop-bought-product-v1","ItemGroup":13,"ItemNumber":77}""";
        var mismatchedId = $$$"""{"Kind":"cash-shop-bought-product-v1","StorageItemId":"{{{otherId}}}","ItemGroup":13,"ItemNumber":77}""";

        var validRow = new Model.CashShopStorageItem { Id = rowId, ProductSequence = 1, PriceSequence = 2, GiftMessage = valid };
        var emptyIdRow = new Model.CashShopStorageItem { Id = Guid.Empty, ProductSequence = 1, PriceSequence = 2, GiftMessage = valid };

        var ok = CashShopBoughtProduct.TryReadLegacyGiftMessage(validRow, cfg, out var snap, out var hasSnap);

        Assert.Multiple(() =>
        {
            Assert.That(ok, Is.True);
            Assert.That(hasSnap, Is.True);
            Assert.That(snap!.ItemDefinition, Is.SameAs(def));
            Assert.That(snap.ItemLevel, Is.EqualTo((byte)2));
            Assert.That(snap.Quantity, Is.EqualTo(3));
            Assert.That(snap.Duration, Is.EqualTo(TimeSpan.FromHours(1)));
            Assert.That(CashShopBoughtProduct.IsLegacySnapshotPayload(valid, rowId), Is.True);
            Assert.That(CashShopBoughtProduct.SanitizeGiftMessage(valid, rowId), Is.EqualTo("Gift text"));
            Assert.That(CashShopBoughtProduct.SanitizeGiftMessage(validNoMessage, rowId), Is.Empty);

            Assert.That(CashShopBoughtProduct.TryReadLegacyGiftMessage(emptyIdRow, cfg, out _, out var emptyHas), Is.False);
            Assert.That(emptyHas, Is.False);
            Assert.That(CashShopBoughtProduct.SanitizeGiftMessage(valid, Guid.Empty), Is.EqualTo(valid));

            foreach (var forged in new[] { missingKind, wrongKind, wrongKindCase, missingId, mismatchedId })
            {
                var row = new Model.CashShopStorageItem { Id = rowId, ProductSequence = 1, PriceSequence = 2, GiftMessage = forged };
                Assert.That(CashShopBoughtProduct.TryReadLegacyGiftMessage(row, cfg, out _, out var forgedHas), Is.False, forged);
                Assert.That(forgedHas, Is.False, forged);
                Assert.That(CashShopBoughtProduct.IsLegacySnapshotPayload(forged, rowId), Is.False, forged);
                Assert.That(CashShopBoughtProduct.SanitizeGiftMessage(forged, rowId), Is.EqualTo(forged), forged);
            }
        });
    }

    /// <summary>Leashing monsters do not heal to full until 10 seconds have passed since the last player hit, and repeated hits extend the cooldown.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task MonsterLeashHealRespectsTenSecondPlayerCombatCooldownAsync()
    {
        var aiPlugIn = new MonsterAiRulesPlugIn
        {
            Configuration = new()
            {
                ChaseAttacker = false,
                LeashToSpawnArea = true,
                LeashExtraRange = 2,
                HealToFullOnLeash = true,
            },
        };
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IFeaturePlugIn>(aiPlugIn);

        var player = await this.EnterAsync("LeashTester").ConfigureAwait(false);
        var map = player.CurrentMap!;
        var spawnArea = new Model.MonsterSpawnArea { X1 = 10, X2 = 10, Y1 = 10, Y2 = 10, SpawnTrigger = SpawnTrigger.Automatic };
        var def = Npc(60, (Stats.MaximumHealth, 500));
        def.ViewRange = 3;
        def.MoveRange = 4;
        def.MoveDelay = TimeSpan.FromMilliseconds(50);

        BasicMonsterIntelligence? ai = null;
        var monster = new Monster(spawnArea, def, map, RealmKind.SeasonSix, m => ai = new BasicMonsterIntelligence(m), this.World.Clock);
        monster.Position = new Point(10, 10);
        await monster.SpawnAsync().ConfigureAwait(false);

        // Even with ChaseAttacker=false and attacker outside ViewRange, player hit records combat cooldown.
        player.Position = new Point(20, 20);
        var maxHp = monster.CurrentHealth;
        await monster.TakeHitAsync(new HitResult(new HitInfo(150, 0, DamageAttributes.Undefined)), player).ConfigureAwait(false);
        monster.Position = new Point(25, 25);

        await ai!.ActAsync().ConfigureAwait(false);
        Assert.That(monster.CurrentHealth, Is.EqualTo(maxHp - 150));

        // At 9.9 seconds, still within cooldown -> must NOT heal.
        this.World.Clock.Advance(9_900);
        await ai.ActAsync().ConfigureAwait(false);
        Assert.That(monster.CurrentHealth, Is.EqualTo(maxHp - 150));

        // At 10.0 seconds with no further hit -> heals to full.
        this.World.Clock.Advance(100);
        await ai.ActAsync().ConfigureAwait(false);
        Assert.That(monster.CurrentHealth, Is.EqualTo(maxHp));

        // Repeated player hit at t=10s resets the 10s window (not healed at t=16s, healed at t=20s).
        await monster.TakeHitAsync(new HitResult(new HitInfo(100, 0, DamageAttributes.Undefined)), player).ConfigureAwait(false);
        this.World.Clock.Advance(6_000);
        await ai.ActAsync().ConfigureAwait(false);
        Assert.That(monster.CurrentHealth, Is.EqualTo(maxHp - 100));

        this.World.Clock.Advance(4_000);
        await ai.ActAsync().ConfigureAwait(false);
        Assert.That(monster.CurrentHealth, Is.EqualTo(maxHp));

        // Monster never hit by a player in its current life (fresh respawn) heals immediately on leash.
        var respawnDef = Npc(61, (Stats.MaximumHealth, 500));
        respawnDef.ViewRange = 3;
        respawnDef.MoveRange = 4;
        respawnDef.MoveDelay = TimeSpan.FromMilliseconds(50);
        respawnDef.RespawnDelay = TimeSpan.FromMilliseconds(50);
        var respawnArea = new Model.MonsterSpawnArea { X1 = 10, X2 = 10, Y1 = 10, Y2 = 10, SpawnTrigger = SpawnTrigger.Automatic };
        var respawnMonster = new Monster(respawnArea, respawnDef, map, RealmKind.SeasonSix, m => ai = new BasicMonsterIntelligence(m), this.World.Clock);
        respawnMonster.Position = new Point(10, 10);
        await respawnMonster.SpawnAsync().ConfigureAwait(false);
        await respawnMonster.TakeHitAsync(new HitResult(new HitInfo(120, 0, DamageAttributes.Undefined)), new NonPlayerAttacker()).ConfigureAwait(false);
        respawnMonster.Position = new Point(25, 25);
        await ai!.ActAsync().ConfigureAwait(false);
        Assert.That(respawnMonster.CurrentHealth, Is.EqualTo(maxHp));

        // Player hit blocks immediate heal, then death + respawn clears stale hit timestamp via OnRevived().
        await respawnMonster.TakeHitAsync(new HitResult(new HitInfo((uint)respawnMonster.CurrentHealth, 0, DamageAttributes.Undefined)), player).ConfigureAwait(false);
        Assert.That(respawnMonster.IsAlive, Is.False, $"hp={respawnMonster.CurrentHealth}, maxHp={maxHp}");
        await Task.Delay(50).ConfigureAwait(false);
        this.World.Clock.Advance(1_500);
        await Task.Delay(50).ConfigureAwait(false);
        Assert.That(respawnMonster.IsAlive, Is.True);
        await respawnMonster.TakeHitAsync(new HitResult(new HitInfo(80, 0, DamageAttributes.Undefined)), new NonPlayerAttacker()).ConfigureAwait(false);
        respawnMonster.Position = new Point(25, 25);
        await ai.ActAsync().ConfigureAwait(false);
        Assert.That(respawnMonster.CurrentHealth, Is.EqualTo(maxHp));

        await map.RemoveAsync(monster).ConfigureAwait(false);
        await map.RemoveAsync(respawnMonster).ConfigureAwait(false);
    }

    private sealed class NonPlayerAttacker : ICombatant
    {
        public CombatantKind Kind => CombatantKind.Monster;

        public ICombatant? Owner => null;

        public ICombatAttributes Attributes => null!;

        public bool HasEffect(short number) => false;
    }
}
