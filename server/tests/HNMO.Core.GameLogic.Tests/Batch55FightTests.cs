// <copyright file="Batch55FightTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Limits;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlayerActions;
using HNMO.GameLogic.PlayerActions.Skills;
using HNMO.GameLogic.Tests.NPC;
using HNMO.GameLogic.Tests.Players;
using HNMO.GameLogic.Tests.Skills;
using HNMO.Interfaces;
using HNMO.Pathfinding;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Deterministic regression tests for Batch #55 Track A (Items 1–10: Fight).</summary>
[TestFixture]
internal sealed class Batch55FightTests : SkillUseTestBase
{
    /// <summary>Item 1: Damage never drops below zero after adjustments, and negative outcomes never wrap to large unsigned values in HitSplit.</summary>
    [Test]
    public void Item1_DamageNeverNegativeAndHitSplitDoesNotWrap()
    {
        var attacker = TestCombatant.Player(new()
        {
            { CombatAttribute.MinimumPhysBaseDmg, 100 },
            { CombatAttribute.MaximumPhysBaseDmg, 100 },
            { CombatAttribute.AttackDamageIncrease, 1 },
            { CombatAttribute.Level, 100 },
            { CombatAttribute.TotalLevel, 100 },
        });
        var defender = TestCombatant.Monster(new()
        {
            { CombatAttribute.DamageReceiveDecrement, 1 },
        });
        var attack = new Attack(RealmKind.SeasonSix, attacker, defender)
        {
            Adjustments = [new FixedAdjustment(-500)],
        };

        var outcome = DamageCalculator.CalculateDamage(attack, new RecordingRandomSource(1));
        var split = HitSplit.Split(new(-250), attacker, defender, null, new RecordingRandomSource(1));

        Assert.Multiple(() =>
        {
            Assert.That(outcome.Damage, Is.Zero);
            Assert.That(split.Hit.HealthDamage, Is.Zero);
            Assert.That(split.Hit.ShieldDamage, Is.Zero);
        });
    }

    /// <summary>Item 2: Chances are always fractions in [0, 1] (values &gt; 1 clamp to 1, never divided by 100) and summon bonuses are always direct ratios (1.5 = +150%).</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task Item2_ChancesClampToUnitIntervalAndSummonBonusesUseRatioAsync()
    {
        // A chance of 1.5f must clamp to 1.0 (always trigger even with roll 0.99), NOT be divided by 100 to 0.015.
        this.Add(Stats.CastInvincibilityChance, 1.5f);
        this.Player.Attributes![Stats.CurrentHealth] = 1000f;
        this.World.Random = new ScriptedRandomSource(0.99);
        var (invinciblePlayer, _) = await this.EnterAsync("Inv", 102, 100).ConfigureAwait(false);
        await using var di = invinciblePlayer.ConfigureAwait(false);
        invinciblePlayer.Attributes!.AddElement(new SimpleElement(1.5f, AggregateType.AddRaw), Stats.CastInvincibilityChance);
        invinciblePlayer.Attributes[Stats.CurrentHealth] = 1000f;

        await invinciblePlayer.TakeHitAsync(new(new HitInfo(200, 0, default)), TestCombatant.Monster()).ConfigureAwait(false);
        Assert.That(invinciblePlayer.Attributes[Stats.CurrentHealth], Is.EqualTo(1000f));

        // Summon bonuses: 0.5 = +50% (x1.5), 1.5 = +150% (x2.5), never divided by 100.
        this.Add(Stats.SummonedMonsterHealthIncrease, 1.5f);
        this.Add(Stats.SummonedMonsterDefenseIncrease, 0.5f);
        this.Add(Stats.SummonedMonsterAttackIncrease, 1.5f);
        var monsterDef = CreateSummoned(26);
        monsterDef.Attributes.Add(new Model.MonsterAttribute { Id = Guid.NewGuid(), AttributeDefinition = this.World.Configuration.Attributes.FirstOrDefault(a => a.Id == Stats.DefenseBase.Id) ?? new Model.AttributeDefinition(Stats.DefenseBase.Id, "DefenseBase", "DefenseBase"), Value = 100 });
        monsterDef.Attributes.Add(new Model.MonsterAttribute { Id = Guid.NewGuid(), AttributeDefinition = this.World.Configuration.Attributes.FirstOrDefault(a => a.Id == Stats.MinimumPhysBaseDmg.Id) ?? new Model.AttributeDefinition(Stats.MinimumPhysBaseDmg.Id, "MinDmg", "MinDmg"), Value = 100 });
        monsterDef.Attributes.Add(new Model.MonsterAttribute { Id = Guid.NewGuid(), AttributeDefinition = this.World.Configuration.Attributes.FirstOrDefault(a => a.Id == Stats.MaximumPhysBaseDmg.Id) ?? new Model.AttributeDefinition(Stats.MaximumPhysBaseDmg.Id, "MaxDmg", "MaxDmg"), Value = 200 });
        await this.Player.SummonAsync(monsterDef).ConfigureAwait(false);
        var summon = this.Player.Summon!;

        Assert.Multiple(() =>
        {
            Assert.That(summon.Attributes[Stats.MaximumHealth], Is.EqualTo(250f).Within(0.01));
            Assert.That(summon.Attributes[Stats.DefenseBase], Is.EqualTo(150f).Within(0.01));
            Assert.That(summon.Attributes[Stats.MinimumPhysBaseDmg], Is.EqualTo(250f).Within(0.01));
            Assert.That(summon.Attributes[Stats.MaximumPhysBaseDmg], Is.EqualTo(500f).Within(0.01));
        });
    }

    /// <summary>Item 3: Locks existing Chaos Castle PvP halving rules (halved once normally, halved again when defender max shield is 0).</summary>
    /// <param name="inChaosCastle">Whether the fight is in Chaos Castle.</param>
    /// <param name="maxShield">Defender maximum shield.</param>
    /// <param name="expectedDamage">Expected final damage.</param>
    [TestCase(false, 100f, 100)]
    [TestCase(false, 0f, 100)]
    [TestCase(true, 100f, 50)]
    [TestCase(true, 0f, 25)]
    public void Item3_ChaosCastlePvpDamageHalvingRulesAreLocked(bool inChaosCastle, float maxShield, int expectedDamage)
    {
        var attacker = TestCombatant.Player(new()
        {
            { CombatAttribute.MinimumPhysBaseDmg, 100 },
            { CombatAttribute.MaximumPhysBaseDmg, 100 },
            { CombatAttribute.AttackDamageIncrease, 1 },
            { CombatAttribute.Level, 100 },
            { CombatAttribute.TotalLevel, 100 },
        });
        var defender = TestCombatant.Player(new()
        {
            { CombatAttribute.DamageReceiveDecrement, 1 },
            { CombatAttribute.MaximumShield, maxShield },
        });
        var attack = new Attack(RealmKind.SeasonSix, attacker, defender)
        {
            IsInChaosCastle = inChaosCastle,
        };

        var outcome = DamageCalculator.CalculateDamage(attack, new RecordingRandomSource(1));
        Assert.That(outcome.Damage, Is.EqualTo(expectedDamage));
    }

    /// <summary>Item 4: Shield after a hit is never below 0, always a whole number with fractional part dropped, including extreme shield damage.</summary>
    [Test]
    public void Item4_ShieldIsWholeAndNeverNegativeEvenAtExtremeDamage()
    {
        var r1 = PlayerHit.Apply(RealmKind.SeasonSix, new(10, 20, default), new(1000, 50.9f, 0, 0.2f));
        var r2 = PlayerHit.Apply(RealmKind.SeasonSix, new(10, 100, default), new(1000, 25.7f, 0, 0.2f));
        var r3 = PlayerHit.Apply(RealmKind.SeasonNine, new(0, 0, default), new(1000, 10.9f, 0, 0.2f), new ScrollEffects(false, 100));
        var r4 = PlayerHit.Apply(RealmKind.SeasonSix, new(0, uint.MaxValue, default), new(1000, 50f, 0, 0.2f));

        Assert.Multiple(() =>
        {
            Assert.That(r1.Shield, Is.EqualTo(30f));
            Assert.That(r2.Shield, Is.Zero);
            Assert.That(r3.Shield, Is.Zero);
            Assert.That(r4.Shield, Is.Zero);
            Assert.That(r4.HealthLoss, Is.GreaterThan(0u));
        });
    }

    /// <summary>Item 5: Reflected damage only lands when both combatants remain on the same map; bleeding heals drainer only by damage actually dealt.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task Item5_ReflectionRequiresSameMapAndBleedingDrainsActualDamageAsync()
    {
        this.World.Configuration.Maps.Add(this.World.SecondMap.Definition);
        var (other, _) = await this.EnterAsync("ReflTarget", 102, 100).ConfigureAwait(false);
        await using var dOther = other.ConfigureAwait(false);
        this.Add(Stats.DamageReflection, 1f, this.Player);
        other.Attributes![Stats.CurrentHealth] = 1000f;

        var late = new LateDamage(this.World.Clock, new RecordingRandomSource(1));
        var reflection = late.ReflectAsync(new(200, 0, default), other, this.Player);
        Assert.That(await other.WarpToAsync(PlayerWorld.Gate(this.World.SecondMap, 10, 10, 10, 10)).ConfigureAwait(false), Is.True);
        await other.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
        Assert.That(other.CurrentMap, Is.SameAs(this.World.SecondMap));
        this.World.Clock.Advance(500);
        await reflection.ConfigureAwait(false);
        Assert.That(other.Attributes[Stats.CurrentHealth], Is.EqualTo(1000f));

        // Bleeding: target has only 7 HP left, tick is 50 damage -> drainer heals only 7, not 50.
        var monster = await this.SpawnAsync(101, 100, health: 7).ConfigureAwait(false);
        this.Player.Attributes![Stats.CurrentHealth] = 100f;
        var bleed = late.BleedAsync(monster, this.Player, 50f, TimeSpan.FromSeconds(3), this.Player);
        this.World.Clock.Advance(1000);
        await Task.Delay(20).ConfigureAwait(false);
        this.World.Clock.Advance(2000);
        await bleed.ConfigureAwait(false);

        Assert.That(this.Player.Attributes[Stats.CurrentHealth], Is.EqualTo(107f).Within(0.01));
    }

    /// <summary>Item 6: Rage Fighter selects explicit target + up to 4 nearest monsters (never players automatically); no targets costs nothing/no combo; with targets costs once, combo once, hits twice 200 ms apart re-checking alive/safezone.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task Item6_RageSkillSelectionCostsComboAndTwoHitsAsync()
    {
        var skill = this.Learn(260, SkillType.AreaSkillExplicitTarget, range: 6, mana: 15);
        var other1 = this.Learn(1, mana: 0);
        var other2 = this.Learn(2, mana: 0);
        var finisher = this.Learn(3, mana: 0);
        this.AddCombo(other1, other2, skill);
        this.World.Class.ComboDefinition!.Steps.Add(new Model.SkillComboStep { Id = Guid.NewGuid(), Order = 2, Skill = finisher });

        var action = new RageSkillAttackAction();

        // Advance combo to Skill2Used, then invoke Rage with no targets: empty list, no mana spent, combo NOT consumed/reset.
        var comboDummy = await this.SpawnAsync(101, 100, 10000).ConfigureAwait(false);
        await this.UseAsync(comboDummy, 1).ConfigureAwait(false);
        await this.UseAsync(comboDummy, 2).ConfigureAwait(false);
        await comboDummy.CurrentMap.RemoveAsync(comboDummy).ConfigureAwait(false);
        comboDummy.Dispose();
        this.Views.TakeLog();

        await action.AttackAsync(this.Player, 0, 260).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(this.Mana(), Is.EqualTo(100f));
            Assert.That(this.TakeUses(), Has.Some.Matches<string>(s => s.Contains("rage", StringComparison.Ordinal)));
        });

        // Nearby bystander player must NOT be auto-selected among candidates.
        var (bystander, _) = await this.EnterAsync("Bystander", 101, 100).ConfigureAwait(false);
        await using var db = bystander.ConfigureAwait(false);
        bystander.Attributes![Stats.CurrentHealth] = 1000f;
        this.Add(Stats.ComboBonus, 1000f);
        var m1 = await this.SpawnAsync(101, 100, 10000).ConfigureAwait(false);
        var m2 = await this.SpawnAsync(102, 100, 10000).ConfigureAwait(false);
        var m3 = await this.SpawnAsync(103, 100, 10000).ConfigureAwait(false);
        var m4 = await this.SpawnAsync(104, 100, 10000).ConfigureAwait(false);
        var m5 = await this.SpawnAsync(105, 100, 10000).ConfigureAwait(false);
        var m6 = await this.SpawnAsync(106, 100, 10000).ConfigureAwait(false);
        var selected = RageSkillAttackAction.SelectTargets(this.Player, m1, this.Player.Position, [bystander, m2, m3, m4, m5, m6]);
        Assert.Multiple(() =>
        {
            Assert.That(selected, Has.Count.EqualTo(5));
            Assert.That(selected, Does.Not.Contain(bystander));
            Assert.That(selected[0], Is.SameAs(m1));
            Assert.That(selected, Does.Not.Contain(m6));
        });

        // Because the no-target cast above did NOT touch combo, this cast completes the combo!
        // Real attack: cost once (100 -> 85), combo once, hit 1 immediately, hit 2 after 200 ms re-checking safezone/alive.
        this.Views.TakeLog();
        await action.AttackAsync(this.Player, m1.Id, 260).ConfigureAwait(false);
        var hit1Log = this.Views.TakeLog();
        var lostAfterHit1 = Lost(m1);
        Assert.Multiple(() =>
        {
            Assert.That(this.Mana(), Is.EqualTo(85f));
            Assert.That(lostAfterHit1, Is.GreaterThanOrEqualTo(1000f));
            Assert.That(hit1Log.Any(x => x.StartsWith("other hit", StringComparison.Ordinal)), Is.True);
            Assert.That(bystander.Attributes[Stats.CurrentHealth], Is.EqualTo(1000f));
        });

        // Move m2 into safezone before second hit at +200 ms.
        this.World.FirstMap.Terrain.SafezoneMap[102, 100] = true;
        var m2LostAfterHit1 = Lost(m2);
        this.World.Clock.Advance(200);
        await Task.Delay(30).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(Lost(m1), Is.GreaterThan(lostAfterHit1));
            Assert.That(Lost(m2), Is.EqualTo(m2LostAfterHit1));
        });
    }

    /// <summary>Item 7: Combo flag applies to every hit of a multi-hit skill; buffs and heals neither advance nor reset the combo.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task Item7_ComboCountsOnAllHitsAndSupportSkillsDoNotTouchComboAsync()
    {
        var s1 = this.Learn(1, mana: 0);
        var s2 = this.Learn(2, mana: 0);
        var s3 = this.Learn(3, mana: 0);
        s3.NumberOfHitsPerAttack = 3;
        var heal = this.Learn(26, SkillType.Regeneration, mana: 0);
        GiveEffect(heal, 0, Stats.CurrentHealth, 50);
        var buff = this.Learn(27, SkillType.Buff, mana: 0);
        GiveEffect(buff, 7, Stats.DefenseBase, 10);
        this.AddCombo(s1, s2, s3);
        this.Add(Stats.ComboBonus, 1000f);

        var monster = await this.SpawnAsync(101, 100, 100000).ConfigureAwait(false);
        await this.UseAsync(monster, 1).ConfigureAwait(false);

        // Heal and buff must leave combo stage untouched so 2 -> 3 still completes the combo.
        await this.UseAsync(this.Player, 26).ConfigureAwait(false);
        await this.UseAsync(this.Player, 27).ConfigureAwait(false);

        await this.UseAsync(monster, 2).ConfigureAwait(false);

        this.Views.TakeLog();
        await new TargetedSkillAction().PerformSkillAsync(this.Player, monster, 3).ConfigureAwait(false);
        var log = this.Views.TakeLog();
        var hits = log.Where(x => x.StartsWith("other hit", StringComparison.Ordinal)).ToList();
        Assert.Multiple(() =>
        {
            Assert.That(log, Does.Contain("me combo"));
            Assert.That(hits, Has.Count.EqualTo(3));
            Assert.That(hits.Select(ParseHitHealthDamage), Is.All.GreaterThanOrEqualTo(1000));
        });
    }

    /// <summary>Item 8: Nova checks SkillCooldownGuard like other skills.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task Item8_NovaChecksSkillCooldownGuardAsync()
    {
        var guard = new RejectingCooldownGuard();
        this.World.SkillCooldownGuard = guard;
        this.Learn(NovaSkillStartPlugin.Nova, mana: 12);
        var monster = await this.SpawnAsync(102, 100).ConfigureAwait(false);
        this.Views.TakeLog();

        await new NovaSkillStartPlugin().PerformSkillAsync(this.Player, monster, 58).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(guard.CheckedSkills, Is.EqualTo(new[] { NovaSkillStartPlugin.Nova }));
            Assert.That(this.Views.TakeLog(), Is.Empty);
        });
    }

    /// <summary>Item 9: Normal bow attack refuses without arrows unless AmmunitionConsumptionRate is 0.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task Item9_NormalBowAttackRequiresArrowsUnlessConsumptionIsZeroAsync()
    {
        this.Add(Stats.IsBowEquipped, 1);
        this.Add(Stats.AmmunitionConsumptionRate, 1);
        var monster = await this.SpawnAsync(105, 100, 10000).ConfigureAwait(false);
        var hit = new HitAction();

        await hit.HitAsync(this.Player, monster, 1, Direction.East).ConfigureAwait(false);
        Assert.That(Lost(monster), Is.Zero);

        // With consumption lowered to 0 (e.g. Infinity Arrow), shooting works even with 0 arrows.
        this.Add(Stats.AmmunitionConsumptionRate, -1);
        await hit.HitAsync(this.Player, monster, 1, Direction.East).ConfigureAwait(false);
        Assert.That(Lost(monster), Is.GreaterThan(0));
    }

    /// <summary>Item 10: Summon Party excludes any party member with an open window (NPC dialog, open store, etc.).</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task Item10_SummonPartyLeavesOutMemberWithOpenWindowAsync()
    {
        this.World.Configuration.Maps.Add(this.World.SecondMap.Definition);
        this.Learn(63, SkillType.Buff, mana: 0);
        var (freeMember, _) = await this.EnterAsync("FreeMember", 10, 10).ConfigureAwait(false);
        var (npcMember, _) = await this.EnterAsync("NpcMember", 12, 10).ConfigureAwait(false);
        var (storeMember, _) = await this.EnterAsync("StoreMember", 14, 10).ConfigureAwait(false);
        await using var df = freeMember.ConfigureAwait(false);
        await using var dn = npcMember.ConfigureAwait(false);
        await using var ds = storeMember.ConfigureAwait(false);

        var party = this.World.PartyManager.CreateParty(this.Player, freeMember)!;
        party.Add(npcMember);
        party.Add(storeMember);

        var npcDef = new Model.MonsterDefinition
        {
            Id = Guid.NewGuid(),
            Number = 250,
            NpcWindow = NpcWindow.Merchant,
            MerchantStore = new Model.ItemStorage { Id = Guid.NewGuid() },
        };
        var npc = new NonPlayerCharacter(new Model.MonsterSpawnArea { Id = Guid.NewGuid(), MonsterDefinition = npcDef }, npcDef, this.World.FirstMap)
        {
            Position = npcMember.Position,
        };
        await this.World.FirstMap.AddAsync(npc).ConfigureAwait(false);
        await new TalkNpcAction().TalkToNpcAsync(npcMember, npc).ConfigureAwait(false);
        Assert.That(npcMember.OpenedNpc, Is.Not.Null);
        storeMember.ShopStorage!.StoreOpen = true;

        await this.Player.WarpToAsync(PlayerWorld.Gate(this.World.SecondMap, 80, 80, 80, 80)).ConfigureAwait(false);
        await this.Player.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);

        await new SummonPartySkillPlugin().PerformSkillAsync(this.Player, this.Player, 63).ConfigureAwait(false);
        await this.WaitAsync(6).ConfigureAwait(false);
        Assert.That(() => freeMember.CurrentMap is null || freeMember.CurrentMap == this.World.SecondMap, Is.True.After(1000, 10));
        await freeMember.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(freeMember.CurrentMap, Is.SameAs(this.World.SecondMap));
            Assert.That(npcMember.CurrentMap, Is.SameAs(this.World.FirstMap));
            Assert.That(storeMember.CurrentMap, Is.SameAs(this.World.FirstMap));
        });
    }

    private static int ParseHitHealthDamage(string line)
    {
        var part = line["other hit ".Length..];
        var plus = part.IndexOf('+', StringComparison.Ordinal);
        return int.Parse(plus >= 0 ? part[..plus] : part, System.Globalization.CultureInfo.InvariantCulture);
    }

    private static Model.MonsterDefinition CreateSummoned(short number)
    {
        var result = (Model.MonsterDefinition)MonsterAttributeTests.CreateDefinition((Stats.Level, 10), (Stats.MaximumHealth, 100));
        (result.Number, result.MoveDelay, result.RespawnDelay) = (number, TimeSpan.FromHours(1), TimeSpan.FromHours(1));
        return result;
    }

    private sealed class FixedAdjustment(int delta) : IDamageAdjustment
    {
        public int Adjust(int damage, Attack attack) => damage + delta;
    }

    private sealed class RejectingCooldownGuard : ISkillCooldownGuard
    {
        public List<short> CheckedSkills { get; } = [];

        public SkillCooldownPolicy DefaultPolicy { get; } = new();

        public bool IsEnabledForSeason(string season) => true;

        public int ComputeRequiredIntervalMs(int attackSpeed, SkillCooldownPolicy policy) => 500;

        public SkillCooldownCheckResult EvaluateAndRecord(Guid playerId, short skillNumber, int attackSpeed, SkillCooldownPolicy policy)
        {
            this.CheckedSkills.Add(skillNumber);
            return new SkillCooldownCheckResult(false, 500, 100, 400);
        }

        public void RemovePlayer(Guid playerId)
        {
        }

        public int CleanupStaleEntries(TimeSpan maxIdle) => 0;
    }
}
