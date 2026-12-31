// <copyright file="Batch28ProcsBossLuckyPolishTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlayerActions.Craftings;
using HNMO.GameLogic.PlugIns.ChatCommands;
using HNMO.GameLogic.Tests.Actions;
using HNMO.GameLogic.Tests.Bridge;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests for Batch #28 Track 2: Master Skill effect chance isolation, boss own/ancient drop groups, Lucky Armor refining rates, mace vs skill stun, multiplicative Elf summon bonuses, and /banacc DB-before-disconnect order.</summary>
[TestFixture]
internal sealed class Batch28ProcsBossLuckyPolishTests : ActionTestBase
{
    /// <summary>Strengthener MasterValues[0] = 5 does NOT clamp proc chance to 100%, while a learned skill targeting MasterSkillEffectValue uses its exact fractional chance.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task MasterSkillProcIgnoresDamageValueAndReadsEffectAttributeSkillAsync()
    {
        this.World.HasStoredStates = false;
        var (target, _) = await this.EnterAsync("Target28").ConfigureAwait(false);
        await using var dt = target.ConfigureAwait(false);

        var baseSkill = new Model.Skill { Id = Guid.NewGuid(), Number = 342, DamageType = DamageType.Physical };
        var effectSkill = new Model.Skill
        {
            Id = Guid.NewGuid(),
            Number = 342,
            DamageType = DamageType.Physical,
            MasterDefinition = new Model.MasterSkillDefinition
            {
                Id = Guid.NewGuid(),
                TargetAttribute = Stats.MasterSkillEffectValue,
                ValueFormula = "0.25",
            },
        };
        var entry = this.Player.SkillList!.Learn(effectSkill, 1);
        var attack = this.Player.SkillList.GetAttackSkill(entry);
        Assert.That(attack.MasterEffectValue, Is.EqualTo(0.25f).Within(1e-5f));

        // MasterValues[0] = 5 without MasterSkillEffectValue must NOT clamp to 100%: roll 0.50 misses fallback 10%.
        var noEffectSkill = new AttackSkill(DamageType.Physical, 10) { SkillNumber = 342, MasterValues = [5f] };
        var hit = new HitInfo(100, 0, default);
        var late = new LateDamage(this.World.Clock, new ScriptedRandomSource());
        var missed = await MasterSkillProcs.TryApplyAsync(noEffectSkill, this.Player, target, hit, late, new ScriptedRandomSource(0.50)).ConfigureAwait(false);
        Assert.That(missed, Is.EqualTo(MasterSkillProcKind.None));

        // With MasterEffectValue = 0.25, roll 0.20 hits!
        var landed = await MasterSkillProcs.TryApplyAsync(attack, this.Player, target, hit, late, new ScriptedRandomSource(0.20)).ConfigureAwait(false);
        Assert.That(landed, Is.EqualTo(MasterSkillProcKind.Stun));
        _ = baseSkill;
    }

    /// <summary>Boss own groups summing to 100% roll first and own ancient groups roll separately.</summary>
    [Test]
    public void BossOwnGroupsSummingToHundredRollFirstAndAncientSeparately()
    {
        var ownA = new DropItemDefinition { Number = 1, DropLevel = 1, MaximumItemLevel = 0, Durability = 1 };
        var ownB = new DropItemDefinition { Number = 2, DropLevel = 1, MaximumItemLevel = 0, Durability = 1 };
        var ancDef = new DropItemDefinition
        {
            Number = 3,
            DropLevel = 1,
            MaximumItemLevel = 0,
            Durability = 1,
            Sets = [new ItemSetMembership(IsAncient: true)],
        };
        var externalDef = new DropItemDefinition { Number = 4, DropLevel = 1, MaximumItemLevel = 0, Durability = 1 };

        var boss = new DropMonster
        {
            Level = 100,
            MaximumItemDrops = 1,
            DropItemGroups =
            [
                new DropGroupRule { Chance = 0.7, ItemType = SpecialItemType.RandomItem, PossibleItems = [ownA] },
                new DropGroupRule { Chance = 0.3, ItemType = SpecialItemType.RandomItem, PossibleItems = [ownB] },
                new DropGroupRule { Chance = 0.5, ItemType = SpecialItemType.Ancient, PossibleItems = [ancDef] },
            ],
        };
        var external = new DropGroupRule { Chance = 0.9, ItemType = SpecialItemType.RandomItem, PossibleItems = [externalDef] };
        var gen = new DefaultDropGenerator(new DropConfiguration(), new ScriptedRandomSource(0.1, 0, 0.2, 0, 0));
        var result = gen.GenerateItemDrops(new MonsterKill { Monster = boss, CharacterGroups = [external] });
        Assert.That(result.Items.Select(i => i.Definition), Is.EqualTo(new[] { ownA, ancDef }));
    }

    /// <summary>Lucky Armor refining reads worn rate from SuccessPercent (fallback 30%) and unworn rate from MaximumSuccessPercent (fallback 80%).</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task LuckyItemRefiningUsesSeparateWornAndUnwornRatesAsync()
    {
        var luckyHelm = this.Kind(2);
        luckyHelm.Group = 7;
        luckyHelm.Number = 62;
        luckyHelm.Durability = 50;
        var settings = new Model.SimpleCraftingSettings
        {
            Id = Guid.NewGuid(),
            SuccessPercent = 25,
            MaximumSuccessPercent = 90,
        };
        var req = new Model.ItemCraftingRequiredItem { Id = Guid.NewGuid(), MinimumAmount = 1, MaximumAmount = 1 };
        req.PossibleItems.Add(luckyHelm);
        settings.RequiredItems.Add(req);
        var handler = new LuckyItemRefiningCrafting(settings);

        await this.TalkAsync(NpcWindow.ChaosMachine).ConfigureAwait(false);
        var window = this.Player.TemporaryStorage!;

        var worn = this.Player.PersistenceContext.CreateNew<Item>();
        worn.Definition = luckyHelm;
        worn.Durability = 20;
        await window.AddItemAsync(0, worn).ConfigureAwait(false);
        Assert.That(handler.TryGetRequiredItems(this.Player, out _, out var wornRate), Is.Null);
        Assert.That(wornRate, Is.EqualTo(25));

        worn.Durability = 50;
        Assert.That(handler.TryGetRequiredItems(this.Player, out _, out var fullRate), Is.Null);
        Assert.That(fullRate, Is.EqualTo(90));
    }

    /// <summary>Normal weapon hits apply only MaceMasteryStunChance (when mace equipped), never MasteryStunChance.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task NormalHitUsesMaceStunOnlyNotMasteryStunAsync()
    {
        this.World.HasStoredStates = false;
        this.World.Random = new AlwaysLowRandom();
        var (attacker, _) = await this.EnterAsync("MaceAttacker28").ConfigureAwait(false);
        var (target, _) = await this.EnterAsync("StunTarget28").ConfigureAwait(false);
        await using var da = attacker.ConfigureAwait(false);
        await using var dt = target.ConfigureAwait(false);
        attacker.Attributes!.AddElement(new SimpleElement(1.0f, AggregateType.AddRaw), Stats.MasteryStunChance);
        attacker.Attributes.AddElement(new SimpleElement(1000f, AggregateType.AddRaw), Stats.AttackRatePvp);
        attacker.Attributes.AddElement(new SimpleElement(100f, AggregateType.AddRaw), Stats.MinimumPhysBaseDmg);
        attacker.Attributes.AddElement(new SimpleElement(100f, AggregateType.AddRaw), Stats.MaximumPhysBaseDmg);
        attacker.Attributes.AddElement(new SimpleElement(1f, AggregateType.AddRaw), Stats.AttackDamageIncrease);
        target.Attributes!.AddElement(new SimpleElement(10000f, AggregateType.AddRaw), Stats.MaximumHealth);
        target.Attributes[Stats.CurrentHealth] = 10000f;
        target.Attributes.AddElement(new SimpleElement(0.5f, AggregateType.AddRaw), Stats.DamageReceiveDecrement);

        // Normal hit with only MasteryStunChance must NOT stun.
        var hit1 = await attacker.AttackAsync(target, null).ConfigureAwait(false);
        Assert.That(hit1?.Hit.TotalDamage, Is.GreaterThan(0));
        Assert.That(target.IsAlive, Is.True);
        Assert.That(target.HasEffect(MasterSkillProcs.StunEffectNumber), Is.False);

        // Normal hit with IsMaceEquipped + MaceMasteryStunChance DOES stun.
        attacker.Attributes.AddElement(new SimpleElement(1f, AggregateType.AddRaw), Stats.IsMaceEquipped);
        attacker.Attributes.AddElement(new SimpleElement(1.0f, AggregateType.AddRaw), Stats.MaceMasteryStunChance);
        var hit2 = await attacker.AttackAsync(target, null).ConfigureAwait(false);
        Assert.That(hit2?.Hit.TotalDamage, Is.GreaterThan(0));
        Assert.That(target.IsAlive, Is.True);
        Assert.That(target.HasEffect(MasterSkillProcs.StunEffectNumber), Is.True);
    }

    /// <summary>StoredAccounts.BanAsync persists the account ban before disconnecting an online player.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task BanAsyncPersistsBeforeDisconnectingAsync()
    {
        using (var seed = this.World.PersistenceContextProvider.CreateNewPlayerContext(this.World.Configuration))
        {
            var acc = seed.CreateNew<Account>();
            acc.LoginName = "victim28";
            await seed.SaveChangesAsync().ConfigureAwait(false);
        }

        var (target, _) = await this.EnterAsync("Victim28").ConfigureAwait(false);
        await using var dt = target.ConfigureAwait(false);
        this.World.Players.Add(target);
        target.Account!.LoginName = "victim28";
        this.Player.SelectedCharacter!.CharacterStatus = CharacterStatus.GameMaster;

        await new BanAccChatCommandPlugIn().HandleCommandAsync(this.Player, "/banacc victim28").ConfigureAwait(false);

        await this.UntilAsync(() => target.PlayerState.CurrentState != PlayerState.EnteredWorld).ConfigureAwait(false);
        using var check = this.World.PersistenceContextProvider.CreateNewPlayerContext(this.World.Configuration);
        var stored = await check.GetAccountByLoginNameAsync("victim28").ConfigureAwait(false);
        Assert.That(stored?.State, Is.EqualTo(AccountState.Banned));
    }

    /// <summary>SummonedMonsterDefenseIncrease and SummonedMonsterAttackIncrease apply multiplicatively like HP.</summary>
    [Test]
    public void ElfSummonBonusesApplyMultiplicatively()
    {
        var method = typeof(Player).GetMethod("ApplySummonBonuses", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
        Assert.That(method, Is.Not.Null);

        var def = new Model.MonsterDefinition
        {
            Id = Guid.NewGuid(),
            Number = 26,
        };
        def.Attributes.Add(new Model.MonsterAttribute { Id = Guid.NewGuid(), AttributeDefinition = Stats.MaximumHealth, Value = 100f });
        def.Attributes.Add(new Model.MonsterAttribute { Id = Guid.NewGuid(), AttributeDefinition = Stats.DefenseBase, Value = 100f });
        def.Attributes.Add(new Model.MonsterAttribute { Id = Guid.NewGuid(), AttributeDefinition = Stats.MinimumPhysBaseDmg, Value = 100f });
        def.Attributes.Add(new Model.MonsterAttribute { Id = Guid.NewGuid(), AttributeDefinition = Stats.MaximumPhysBaseDmg, Value = 200f });

        var summonAttrs = new MonsterAttributeHolder(def);
        var ownerAttrs = new AttributeSystem([], [], []);
        ownerAttrs.AddElement(new SimpleElement(0.2f, AggregateType.AddRaw), Stats.SummonedMonsterHealthIncrease);
        ownerAttrs.AddElement(new SimpleElement(0.25f, AggregateType.AddRaw), Stats.SummonedMonsterDefenseIncrease);
        ownerAttrs.AddElement(new SimpleElement(0.5f, AggregateType.AddRaw), Stats.SummonedMonsterAttackIncrease);

        method!.Invoke(null, [summonAttrs, ownerAttrs]);

        Assert.That(summonAttrs[Stats.MaximumHealth], Is.EqualTo(120f).Within(1e-3f));
        Assert.That(summonAttrs[Stats.DefenseBase], Is.EqualTo(125f).Within(1e-3f));
        Assert.That(summonAttrs[Stats.MinimumPhysBaseDmg], Is.EqualTo(150f).Within(1e-3f));
        Assert.That(summonAttrs[Stats.MaximumPhysBaseDmg], Is.EqualTo(300f).Within(1e-3f));
    }

    private async Task UntilAsync(Func<bool> condition)
    {
        for (var i = 0; i < 100 && !condition(); i++)
        {
            await Task.Delay(10).ConfigureAwait(false);
        }
    }

    private sealed class AlwaysLowRandom : RandomSourceBase
    {
        public override int NextInt(int min, int max) => min;

        public override double NextDouble() => 0.0;
    }
}
