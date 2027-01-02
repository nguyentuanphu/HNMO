// <copyright file="Batch81Tests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using HNMO.AttributeSystem;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Attributes;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.MiniGames;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.Tests.Actions;
using HNMO.GameLogic.Views;
using HNMO.GameLogic.Views.World;
using HNMO.Pathfinding;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests Batch #81: late-viewer magic effects, monster regen while sleeping, summoned follow, skill effects, and ArcaBattleScoreboard.</summary>
[TestFixture]
internal sealed class Batch81Tests : ActionTestBase
{
    /// <summary>Batch 81 #1: a late-joining observer receives active visible magic effects (and skips invisible ones).</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task LateObserverReceivesActiveVisibleMagicEffectsAsync()
    {
        var visibleDef = new Model.MagicEffectDefinition { Number = 71, Name = "VisibleBuff", InformObservers = true };
        var hiddenDef = new Model.MagicEffectDefinition { Number = 72, Name = "HiddenBuff", InformObservers = false };
        await this.Player.MagicEffectList.AddEffectAsync(new MagicEffect(visibleDef, TimeSpan.FromMinutes(1), [])).ConfigureAwait(false);
        await this.Player.MagicEffectList.AddEffectAsync(new MagicEffect(hiddenDef, TimeSpan.FromMinutes(1), [])).ConfigureAwait(false);

        var lateViewer = new RecordingObserver(this.Player.Position);
        await this.World.FirstMap.AddAsync(lateViewer).ConfigureAwait(false);
        await Task.Delay(50).ConfigureAwait(false);

        Assert.That(lateViewer.ActivatedEffectIds, Is.EqualTo(new[] { (short)71 }));
    }

    /// <summary>Batch 81 #2: a sleeping monster that was hit regenerates health after the cooldown elapses.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task SleepingMonsterRegeneratesHealthAfterCooldownAsync()
    {
        var def = new Model.MonsterDefinition
        {
            Id = Guid.NewGuid(),
            Number = 9101,
            Designation = "RegenMonster",
            MoveRange = 5,
            AttackRange = 1,
            ViewRange = 6,
            MoveDelay = TimeSpan.FromMilliseconds(400),
            AttackDelay = TimeSpan.FromMilliseconds(1000),
            RespawnDelay = TimeSpan.FromHours(1),
            ObjectKind = NpcObjectKind.Monster,
        };
        def.Attributes.Add(new Model.MonsterAttribute { AttributeDefinition = Stats.Level, Value = 1 });
        def.Attributes.Add(new Model.MonsterAttribute { AttributeDefinition = Stats.MaximumHealth, Value = 1_000 });

        var map = new GameMap(new Model.GameMapDefinition { Id = Guid.NewGuid(), Number = 98, TerrainData = new byte[(256 * 256) + 3] });
        var spawn = new Model.MonsterSpawnArea { X1 = 50, X2 = 55, Y1 = 50, Y2 = 55 };
        BasicMonsterIntelligence? brain = null;
        using var monster = new Monster(spawn, def, map, RealmKind.SeasonSix, m => brain = new BasicMonsterIntelligence(m), clock: this.World.Clock);
        await monster.SpawnAsync().ConfigureAwait(false);

        // Hit the monster (500 damage, 500 HP left) with a player, then remove player so it sleeps.
        await monster.TakeHitAsync(new HitResult(new HitInfo(500, 0, DamageAttributes.Undefined)), this.Player).ConfigureAwait(false);
        Assert.That(monster.CurrentHealth, Is.EqualTo(500));

        // Before cooldown elapses, health does not regenerate.
        await brain!.ActAsync().ConfigureAwait(false);
        Assert.That(monster.CurrentHealth, Is.EqualTo(500));

        // Advance past LeashHealCooldown (10s) and let the sleeping tick run: health regenerates even while sleeping.
        this.World.Clock.Advance((int)BasicMonsterIntelligence.LeashHealCooldown.TotalMilliseconds + 1_000);
        var wait = await brain.ActAsync().ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(wait, Is.EqualTo(BasicMonsterIntelligence.IdleSleepDelay));
            Assert.That(brain.IsSleeping, Is.True);
            Assert.That(monster.CurrentHealth, Is.GreaterThanOrEqualTo(600));
        });
    }

    /// <summary>Batch 81 #3: a monster attack with a skill effect applies that effect to the target via NpcAttack/SkillEffects.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task MonsterAttackSkillEffectAppliesToTargetAsync()
    {
        var duration = new Model.PowerUpDefinitionValue { Id = Guid.NewGuid() };
        duration.ConstantValue.Value = 10f;
        var effectDef = new Model.MagicEffectDefinition
        {
            Number = 88,
            Name = "MonsterCurse",
            InformObservers = true,
            Duration = duration,
        };
        var powerUp = new Model.PowerUpDefinition { Id = Guid.NewGuid(), TargetAttribute = Stats.DefenseBase };
        powerUp.Boost = new Model.PowerUpDefinitionValue { Id = Guid.NewGuid() };
        powerUp.Boost.ConstantValue.Value = 5f;
        powerUp.Boost.ConstantValue.AggregateType = AggregateType.AddRaw;
        effectDef.PowerUpDefinitions.Add(powerUp);

        var skillDef = new Model.Skill
        {
            Number = 120,
            Name = "CurseStrike",
            ElementalModifierTarget = null,
            MagicEffectDef = effectDef,
        };
        var monsterDef = new Model.MonsterDefinition
        {
            Id = Guid.NewGuid(),
            Number = 9102,
            Designation = "CurseMonster",
            MoveRange = 5,
            AttackRange = 2,
            ViewRange = 6,
            MoveDelay = TimeSpan.FromMilliseconds(400),
            AttackDelay = TimeSpan.FromMilliseconds(1000),
            RespawnDelay = TimeSpan.FromHours(1),
            ObjectKind = NpcObjectKind.Monster,
            AttackSkill = skillDef,
        };
        monsterDef.Attributes.Add(new Model.MonsterAttribute { AttributeDefinition = Stats.Level, Value = 10 });
        monsterDef.Attributes.Add(new Model.MonsterAttribute { AttributeDefinition = Stats.MaximumHealth, Value = 1_000 });
        monsterDef.Attributes.Add(new Model.MonsterAttribute { AttributeDefinition = Stats.MinimumPhysBaseDmg, Value = 10 });
        monsterDef.Attributes.Add(new Model.MonsterAttribute { AttributeDefinition = Stats.MaximumPhysBaseDmg, Value = 10 });
        monsterDef.Attributes.Add(new Model.MonsterAttribute { AttributeDefinition = Stats.AttackRatePvm, Value = 1_000 });

        var map = this.World.FirstMap;
        using var monster = new Monster(new Model.MonsterSpawnArea { X1 = 101, X2 = 101, Y1 = 100, Y2 = 100 }, monsterDef, map, RealmKind.SeasonSix, clock: this.World.Clock);
        await monster.SpawnAsync().ConfigureAwait(false);
        this.Player.Position = new Point(100, 100);

        await monster.AttackAsync(this.Player).ConfigureAwait(false);
        Assert.That(() => this.Player.MagicEffectList.HasEffect(88), Is.True.After(3_000, 10));
    }

    /// <summary>Batch 81 #4: ArcaBattleScoreboard tracks points, obelisks, and deterministic tie-breaking winners.</summary>
    [Test]
    public void ArcaBattleScoreboardTracksPointsObelisksAndWinner()
    {
        var board = new ArcaBattleScoreboard();
        Assert.That(board.GetWinner(), Is.Null);

        Assert.That(board.AddPoints("Alpha", 100), Is.EqualTo(100));
        Assert.That(board.AddPoints("Beta", 100), Is.EqualTo(100));
        Assert.That(board.CaptureObelisk(1, "Beta"), Is.True);
        Assert.That(board.CaptureObelisk(1, "beta"), Is.False);
        Assert.Multiple(() =>
        {
            Assert.That(board.GetObeliskOwner(1), Is.EqualTo("Beta"));
            Assert.That(board.GetWinner(), Is.EqualTo("Beta"));
        });

        board.AddPoints("Alpha", 50);
        Assert.That(board.GetWinner(), Is.EqualTo("Alpha"));

        board.Reset();
        Assert.Multiple(() =>
        {
            Assert.That(board.GetScore("Alpha"), Is.Zero);
            Assert.That(board.GetObeliskOwner(1), Is.Null);
            Assert.That(board.GetWinner(), Is.Null);
        });
    }

    private sealed class RecordingObserver(Point position) : ILocateable, IBucketMapObserver, ICustomPlugInContainer<HNMO.Core.PlugIns.IViewPlugIn>, IActivateMagicEffectPlugIn
    {
        public ushort Id => 999;

        public Point Position { get; set; } = position;

        public GameMap? CurrentMap => null;

        public int InfoRange => 12;

        public IList<Bucket<ILocateable>> ObservingBuckets { get; } = [];

        public List<short> ActivatedEffectIds { get; } = [];

        public ICustomPlugInContainer<HNMO.Core.PlugIns.IViewPlugIn> ViewPlugIns => this;

        public T? GetPlugIn<T>()
            where T : class, HNMO.Core.PlugIns.IViewPlugIn
            => this as T;

        public ValueTask ActivateMagicEffectAsync(MagicEffect magicEffect, IAttackable affectedObject)
        {
            this.ActivatedEffectIds.Add(magicEffect.Id);
            return default;
        }
    }
}
