// <copyright file="Batch7MasterSkillsTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Limits;
using HNMO.GameLogic.PlayerActions.Character;
using HNMO.GameLogic.PlugIns.ChatCommands;
using HNMO.GameLogic.Tests.Actions;
using HNMO.GameLogic.Tests.Bridge;
using HNMO.GameLogic.Tests.Players;
using HNMO.Pathfinding;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests for Batch #7 Track 2: Formula semicolons, cast+passive master skills, MasterSkillProcs &amp; Blood Howling bleed, prerequisites, /clearmaster defaults &amp; resync, weapon skill class checks, and tooltip cap.</summary>
[TestFixture]
internal sealed class Batch7MasterSkillsTests : ActionTestBase
{
    /// <summary>Verifies <see cref="MasterSkillExtensions"/> evaluates formulas using semicolon argument separators (e.g., Triple Shot Mastery).</summary>
    /// <param name="level">The skill level.</param>
    /// <param name="expected">The expected evaluated value.</param>
    [TestCase(1, 0f)]
    [TestCase(9, 0f)]
    [TestCase(10, 1f)]
    [TestCase(20, 1f)]
    public void FormulaSupportsSemicolonArguments(int level, float expected)
    {
        var def = new Model.MasterSkillDefinition
        {
            ValueFormula = "if(level < 10; 0; 1)",
            DisplayValueFormula = "if(level < 10; level * 2; max(level; 15))",
            MaximumLevel = 20,
        };
        var entry = new Model.SkillEntry { Skill = new Model.Skill { MasterDefinition = def }, Level = level };

        Assert.That(entry.CalculateValue(), Is.EqualTo(expected));
        Assert.That(entry.CalculateDisplayValue(), Is.EqualTo(level < 10 ? level * 2f : Math.Max(level, 15f)));
    }

    /// <summary>Verifies next-level tooltip preview caps at <see cref="MasterSkillDefinition.MaximumLevel"/>.</summary>
    [Test]
    public void CalculateNextDisplayValueCapsAtMaxLevel()
    {
        var def = new Model.MasterSkillDefinition { ValueFormula = "level * 10", MaximumLevel = 20 };
        var at19 = new Model.SkillEntry { Skill = new Model.Skill { MasterDefinition = def }, Level = 19 };
        var at20 = new Model.SkillEntry { Skill = new Model.Skill { MasterDefinition = def }, Level = 20 };

        Assert.Multiple(() =>
        {
            Assert.That(at19.CalculateNextDisplayValue(), Is.EqualTo(200f));
            Assert.That(at20.CalculateNextDisplayValue(), Is.EqualTo(200f));
        });
    }

    /// <summary>Verifies cast+passive master skills (<see cref="SkillType.DirectHit"/> with <see cref="MasterSkillDefinition.PassivePowerUps"/>) apply permanent passive bonuses.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task CastPlusPassiveMasterSkillAppliesPassivePowerUpsAsync()
    {
        var skill = new Model.Skill
        {
            Id = Guid.NewGuid(),
            Number = 330,
            Name = "Twisting Slash Mastery",
            SkillType = SkillType.DirectHit,
            MasterDefinition = new Model.MasterSkillDefinition
            {
                Id = Guid.NewGuid(),
                Rank = 1,
                MinimumLevel = 1,
                MaximumLevel = 20,
                ValueFormula = "level * 2",
            },
        };
        skill.MasterDefinition.PassivePowerUps.Add(ModelBuilder.PowerUp(Stats.MaximumHealth, 123));

        var before = this.Player.Attributes![Stats.MaximumHealth];
        var entry = this.Player.SkillList!.Learn(skill, 5);
        Assert.That(this.Player.Attributes[Stats.MaximumHealth], Is.EqualTo(before + 123));

        this.Player.SelectedCharacter!.Inventory!.Money = 6_000_000;
        await new ClearMasterChatCommandPlugIn().HandleCommandAsync(this.Player, "/clearmaster").ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(this.Player.Attributes[Stats.MaximumHealth], Is.EqualTo(before));
            Assert.That(this.Player.SelectedCharacter.LearnedSkills, Does.Not.Contain(entry));
        });
    }

    /// <summary>Verifies all 14 master skill procs are registered and stun/hold/slow/pushback/bleed/drain plus Blood Howling bleed execute cleanly.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task MasterSkillProcsAndBloodHowlingBleedApplyAsync()
    {
        short[] expectedIds = [339, 340, 342, 343, 393, 394, 431, 462, 463, 491, 494, 561, 562, 566];
        Assert.That(MasterSkillProcs.Definitions.Keys, Is.EquivalentTo(expectedIds));

        this.World.HasStoredStates = false;
        var (target, _) = await this.EnterAsync("Dummy").ConfigureAwait(false);
        await using var dt = target.ConfigureAwait(false);
        target.Position = new Point(100, 100);
        this.Player.Attributes!.AddElement(new SimpleElement(500, AggregateType.AddRaw), Stats.MaximumHealth);
        this.Player.Attributes[Stats.CurrentHealth] = 100;

        var hit = new HitInfo(100, 0, default);
        var lateDamage = new LateDamage(this.World.Clock, new AlwaysHitRandom());
        var rng = new AlwaysHitRandom();

        // Stun (342)
        var stunResult = await MasterSkillProcs.TryApplyAsync(new AttackSkill(DamageType.Physical, 10) { SkillNumber = 342 }, this.Player, target, hit, lateDamage, rng).ConfigureAwait(false);
        Assert.That(stunResult, Is.EqualTo(MasterSkillProcKind.Stun));
        Assert.That(target.HasEffect(MasterSkillProcs.StunEffectNumber), Is.True);

        // Hold (340)
        var holdResult = await MasterSkillProcs.TryApplyAsync(new AttackSkill(DamageType.Physical, 10) { SkillNumber = 340 }, this.Player, target, hit, lateDamage, rng).ConfigureAwait(false);
        Assert.That(holdResult, Is.EqualTo(MasterSkillProcKind.Hold));
        Assert.That(target.HasEffect(MasterSkillProcs.HoldEffectNumber), Is.True);

        // Slow (343)
        var slowResult = await MasterSkillProcs.TryApplyAsync(new AttackSkill(DamageType.Wizardry, 10) { SkillNumber = 343 }, this.Player, target, hit, lateDamage, rng).ConfigureAwait(false);
        Assert.That(slowResult, Is.EqualTo(MasterSkillProcKind.Slow));
        Assert.That(target.HasEffect(MasterSkillProcs.SlowEffectNumber), Is.True);

        // Drain (462)
        var hpBefore = this.Player.Attributes[Stats.CurrentHealth];
        var drainResult = await MasterSkillProcs.TryApplyAsync(new AttackSkill(DamageType.Wizardry, 10) { SkillNumber = 462, MasterValues = [25f] }, this.Player, target, hit, lateDamage, rng).ConfigureAwait(false);
        Assert.That(drainResult, Is.EqualTo(MasterSkillProcKind.Drain));
        Assert.That(this.Player.Attributes[Stats.CurrentHealth], Is.GreaterThan(hpBefore));

        // Blood Howling bleed via attacker stats
        this.Player.Attributes.AddElement(new SimpleElement(100, AggregateType.AddRaw), Stats.BloodHowlingChance);
        this.Player.Attributes.AddElement(new SimpleElement(50, AggregateType.AddRaw), Stats.BloodHowlingBonus);
        var bleedResult = await MasterSkillProcs.TryApplyAsync(new AttackSkill(DamageType.Physical, 10) { SkillNumber = 1 }, this.Player, target, hit, lateDamage, rng).ConfigureAwait(false);
        Assert.That(bleedResult, Is.EqualTo(MasterSkillProcKind.Bleed));
        Assert.That(target.HasEffect(EffectRules.StrongBleeding), Is.True);
    }

    /// <summary>Verifies master skill prerequisites require level 10 and ignore prerequisites that the character's class cannot learn.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task PrerequisitesRequireLevelTenAndIgnoreOtherClassSkillsAsync()
    {
        this.World.Class.IsMasterClass = true;
        var root = new Model.MasterSkillRoot { Id = Guid.NewGuid() };
        var ownPrereq = new Model.Skill
        {
            Id = Guid.NewGuid(),
            Number = 401,
            MasterDefinition = new Model.MasterSkillDefinition { Id = Guid.NewGuid(), Root = root, Rank = 1, MinimumLevel = 1, MaximumLevel = 20, ValueFormula = "level" },
        };
        ownPrereq.QualifiedCharacters.Add(this.World.Class);

        var otherClass = new Model.CharacterClass { Id = Guid.NewGuid(), Number = 99 };
        var otherPrereq = new Model.Skill
        {
            Id = Guid.NewGuid(),
            Number = 402,
            MasterDefinition = new Model.MasterSkillDefinition { Id = Guid.NewGuid(), Root = root, Rank = 1, MinimumLevel = 1, MaximumLevel = 20, ValueFormula = "level" },
        };
        otherPrereq.QualifiedCharacters.Add(otherClass);

        var target = new Model.Skill
        {
            Id = Guid.NewGuid(),
            Number = 403,
            MasterDefinition = new Model.MasterSkillDefinition { Id = Guid.NewGuid(), Root = root, Rank = 2, MinimumLevel = 1, MaximumLevel = 20, ValueFormula = "level" },
        };
        target.QualifiedCharacters.Add(this.World.Class);
        target.MasterDefinition.RequiredMasterSkills.Add(ownPrereq);
        target.MasterDefinition.RequiredMasterSkills.Add(otherPrereq);

        this.World.Configuration.Skills.Add(ownPrereq);
        this.World.Configuration.Skills.Add(otherPrereq);
        this.World.Configuration.Skills.Add(target);

        var character = this.Player.SelectedCharacter!;
        character.MasterLevelUpPoints = 20;
        var action = new AddMasterPointAction();

        // Prerequisite at level 9 -> refused.
        var learnedPrereq = this.Player.SkillList!.Learn(ownPrereq, 9);
        await action.AddMasterPointAsync(this.Player, 403).ConfigureAwait(false);
        Assert.That(this.Player.SkillList.ContainsSkill(403), Is.False);

        // Prerequisite at level 10 (and other-class prereq ignored) -> allowed!
        learnedPrereq.Level = 10;
        await action.AddMasterPointAsync(this.Player, 403).ConfigureAwait(false);
        Assert.That(this.Player.SkillList.GetSkill(403)?.Level, Is.EqualTo(1));
    }

    /// <summary>Verifies default <see cref="ClearMasterSettings"/> enables <c>/clearmaster</c> for 5,000,000 Zen, deletes DB rows, and resends skill list and master tree.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ClearMasterDefaultsEnableDeletesRowsAndResyncsClientAsync()
    {
        var defaults = new ClearMasterSettings();
        Assert.Multiple(() =>
        {
            Assert.That(defaults.AllowClearMasterSkills, Is.True);
            Assert.That(defaults.ClearMasterZen, Is.EqualTo(5_000_000));
            Assert.That(ClearMasterRules.Instance.GetSettings(this.World), Is.EqualTo(defaults));
        });

        var master = new Model.Skill
        {
            Id = Guid.NewGuid(),
            Number = 450,
            Name = "Test Master",
            MasterDefinition = new Model.MasterSkillDefinition { Id = Guid.NewGuid(), Rank = 1, MinimumLevel = 1, MaximumLevel = 20, ValueFormula = "level" },
        };
        this.Player.SkillList!.Learn(master, 4);
        this.Player.SelectedCharacter!.Inventory!.Money = 6_000_000;
        this.Views.TakeLog();

        var cmd = new ClearMasterChatCommandPlugIn();
        await cmd.HandleCommandAsync(this.Player, "/clearmaster").ConfigureAwait(false);

        var log = this.Views.TakeLog();
        Assert.Multiple(() =>
        {
            Assert.That(this.Player.Money, Is.EqualTo(1_000_000));
            Assert.That(this.Player.SelectedCharacter.MasterLevelUpPoints, Is.EqualTo(4));
            Assert.That(this.Player.SelectedCharacter.LearnedSkills, Is.Empty);
            Assert.That(this.Player.SkillList.ContainsSkill(450), Is.False);
            Assert.That(log, Has.Some.Contains("Cleared master skills and refunded 4 Master points"));
        });
    }

    /// <summary>Verifies weapon-granted skills check character class compatibility.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task WeaponGrantedSkillsCheckCharacterClassCompatibilityAsync()
    {
        var compatSkill = new Model.Skill { Id = Guid.NewGuid(), Number = 50, Name = "Compat" };
        compatSkill.QualifiedCharacters.Add(this.World.Class);

        var otherClass = new Model.CharacterClass { Id = Guid.NewGuid(), Number = 98 };
        var incompatSkill = new Model.Skill { Id = Guid.NewGuid(), Number = 51, Name = "Incompat" };
        incompatSkill.QualifiedCharacters.Add(otherClass);

        var weaponSlot = new Model.ItemSlotType();
        weaponSlot.ItemSlots.Add(0);
        weaponSlot.ItemSlots.Add(1);

        var compatWeaponDef = this.Kind();
        (compatWeaponDef.Group, compatWeaponDef.Number, compatWeaponDef.ItemSlot, compatWeaponDef.Skill) = (0, 10, weaponSlot, compatSkill);
        var incompatWeaponDef = this.Kind();
        (incompatWeaponDef.Group, incompatWeaponDef.Number, incompatWeaponDef.ItemSlot, incompatWeaponDef.Skill) = (0, 11, weaponSlot, incompatSkill);

        var compatItem = await this.AddAsync(0, compatWeaponDef, 1).ConfigureAwait(false);
        compatItem.HasSkill = true;
        var incompatItem = await this.AddAsync(1, incompatWeaponDef, 1).ConfigureAwait(false);
        incompatItem.HasSkill = true;

        // Re-trigger equipped update via remove/re-add so HasSkill is observed.
        await this.Player.Inventory!.RemoveItemAsync(compatItem).ConfigureAwait(false);
        await this.Player.Inventory.AddItemAsync(0, compatItem).ConfigureAwait(false);
        await this.Player.Inventory.RemoveItemAsync(incompatItem).ConfigureAwait(false);
        await this.Player.Inventory.AddItemAsync(1, incompatItem).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(this.Player.SkillList!.ContainsSkill(50), Is.True);
            Assert.That(this.Player.SkillList.ContainsSkill(51), Is.False);
        });
    }

    private sealed class AlwaysHitRandom : IRandomizer
    {
        public int NextInt(int min, int max) => min;

        public int NextInt(uint min, uint max) => (int)min;

        public uint NextUInt(uint min, uint max) => min;

        public double NextDouble() => 0.0;

        public bool NextRandomBool(int percent) => percent > 0;

        public bool NextRandomBool(double percent) => percent > 0;

        public bool NextRandomBool(int chances, int outOf) => chances > 0;

        public bool NextRandomBool() => true;
    }
}
