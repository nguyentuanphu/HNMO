// <copyright file="SkillListTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.Skills;

using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.PlayerActions.Character;
using HNMO.GameLogic.PlayerActions.ItemConsumeActions;
using HNMO.GameLogic.Tests.Actions.Consumption;
using HNMO.GameLogic.Tests.Bridge;
using HNMO.Interfaces;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests for the skills of a character, its master skills and the items which teach a skill.</summary>
[TestFixture]
internal sealed class SkillListTests : ConsumptionTestBase
{
    /// <summary>The client gets the learned skills first and then those of the worn items, once each.</summary>
    [Test]
    public async Task EnterAsync()
    {
        var (known, worn) = (this.Skill(1), this.Skill(2));
        var character = this.World.Character();
        character.Inventory!.Items.Add(this.Weapon(0, worn));
        character.Inventory.Items.Add(this.Weapon(1, known));
        character.Inventory.Items.Add(this.Weapon(Bag, this.Skill(3)));
        await this.ReplaceAsync(character, false, (known, 0)).ConfigureAwait(false);
        Assert.That(this.Views.TakeLog().Where(x => x.StartsWith("skill", StringComparison.Ordinal)), Is.EqualTo(new[] { "skills 1 2" }));
        Assert.That(new ushort[] { 1, 2, 3 }.Select(this.Player.SkillList!.ContainsSkill), Is.EqualTo(new[] { true, true, false }));
    }

    /// <summary>Items give their skill only while they are worn. The skill stays if it's learned or another item gives it.</summary>
    [Test]
    public async Task WearAsync()
    {
        await this.ReplaceAsync(this.World.Character(), true, (this.Skill(1), 0)).ConfigureAwait(false);
        var inventory = this.Player.Inventory!;
        Item[] items = [this.Weapon(0, this.Skill(2)), this.Weapon(1, this.Skill(2)), this.Weapon(2, this.Skill(1))];
        foreach (var item in items)
        {
            Assert.That(await inventory.AddItemAsync(item.ItemSlot, item).ConfigureAwait(false), Is.True);
        }

        Assert.That(this.TakeSkills(), Is.EqualTo(new[] { "skill +2" }));
        await inventory.RemoveItemAsync(items[0]).ConfigureAwait(false);
        await inventory.RemoveItemAsync(items[2]).ConfigureAwait(false);
        Assert.That(this.TakeSkills(), Is.Empty);
        await inventory.RemoveItemAsync(items[1]).ConfigureAwait(false);
        Assert.That(this.TakeSkills(), Is.EqualTo(new[] { "skill -2" }));
        var plain = this.Weapon(0, this.Skill(2));
        plain.HasSkill = false;
        await inventory.AddItemAsync(0, plain).ConfigureAwait(false);
        Assert.That(this.TakeSkills(), Is.Empty);
        Assert.That(this.Player.SelectedCharacter!.LearnedSkills, Has.Count.EqualTo(1));
    }

    /// <summary>A skill which an item gives can also be learned. The client has it already.</summary>
    [Test]
    public async Task LearnAsync()
    {
        var inventory = this.Player.Inventory!;
        var item = this.Weapon(0, this.Skill(2));
        await inventory.AddItemAsync(0, item).ConfigureAwait(false);
        this.TakeSkills();
        var skills = this.Player.SkillList!;
        var learned = skills.Learn(item.Definition!.Skill!);
        Assert.That((skills.GetSkill(2), skills.Learn(item.Definition.Skill!)), Is.EqualTo((learned, learned)));
        await inventory.RemoveItemAsync(item).ConfigureAwait(false);
        Assert.That(this.TakeSkills(), Is.Empty);
        Assert.That(this.Player.SelectedCharacter!.LearnedSkills, Is.EqualTo(new[] { learned }));
        skills.Learn(this.Skill(4));
        Assert.That(this.TakeSkills(), Is.EqualTo(new[] { "skill +4" }));
    }

    /// <summary>A passive skill adds its value and other effects, follows its level and ends with the stay in the world.</summary>
    [Test]
    public async Task PassiveAsync()
    {
        var skill = this.Master(300, 1, type: SkillType.PassiveBoost);
        var definition = skill.MasterDefinition!;
        (definition.TargetAttribute, definition.Aggregation) = (ModelBuilder.Stored(Stats.MaximumHealth), AggregateType.AddRaw);
        definition.PassivePowerUps.Add(ModelBuilder.PowerUp(Stats.MaximumMana, 7));
        var plain = this.World.Character();
        await this.ReplaceAsync(plain, true).ConfigureAwait(false);
        var (health, mana) = this.Maximum();
        await this.ReplaceAsync(this.World.Character(), true, (skill, 3)).ConfigureAwait(false);
        Assert.That(this.Maximum(), Is.EqualTo((health + 6, mana + 7)));
        var entry = this.Player.SkillList!.GetSkill(300)!;
        entry.Level = 4;
        Assert.That(this.Maximum(), Is.EqualTo((health + 8, mana + 7)));
        entry.Level = 0;
        Assert.That(this.Maximum(), Is.EqualTo((health, mana)));
        await this.Player.RemoveFromGameAsync().ConfigureAwait(false);
        Assert.That(() => entry.Level = 5, Throws.Nothing);
    }

    /// <summary>What master skills add to an attack: the value of each skill in the chain, and the attributes of the skill.</summary>
    [Test]
    public async Task AttackSkillAsync()
    {
        var effect = new Model.MagicEffectDefinition { Id = Guid.NewGuid(), Number = 9 };
        var first = this.Skill(1);
        (first.AttackDamage, first.MagicEffectDef) = (30, effect);
        var second = this.Master(301, 1, first);
        var third = this.Master(302, 2, second);
        third.AttackDamage = 50;
        var bonus = this.Master(303, 3, third);
        bonus.MasterDefinition!.TargetAttribute = ModelBuilder.Stored(Stats.SkillFinalDamageBonus);
        third.AttributeRelationships.Add(new Model.AttributeRelationship { Id = Guid.NewGuid(), TargetAttribute = ModelBuilder.Stored(Stats.SkillBaseMultiplier), InputAttribute = ModelBuilder.Stored(Stats.CurrentHealth), InputOperand = 0.5f, InputOperator = InputOperator.Multiply });
        third.AttributeRelationships.Add(new Model.AttributeRelationship { Id = Guid.NewGuid(), TargetAttribute = ModelBuilder.Stored(Stats.SkillFinalMultiplier), InputAttribute = ModelBuilder.Stored(Stats.MasterSkillValue), InputOperand = 1, InputOperator = InputOperator.Add });
        await this.ReplaceAsync(this.World.Character(), true, (first, 0), (second, 3), (third, 5), (bonus, 10)).ConfigureAwait(false);
        var skills = this.Player.SkillList!;
        var plain = skills.GetAttackSkill(skills.GetSkill(1)!);
        Assert.That((plain.AttackDamage, plain.Effect, plain.Attributes, plain.MasterValues.Count), Is.EqualTo((30, (MagicEffectDefinition?)effect, (ICombatAttributes?)null, 0)));
        var attack = skills.GetAttackSkill(skills.GetSkill(302)!);
        Assert.That((attack.AttackDamage, attack.Effect), Is.EqualTo((50, (MagicEffectDefinition?)effect)));
        Assert.That(attack.MasterValues, Is.EqualTo(new[] { 10f, 6f }));
        Assert.That((attack.Attributes![CombatAttribute.SkillBaseMultiplier], attack.Attributes[CombatAttribute.SkillFinalMultiplier], attack.Attributes[CombatAttribute.SkillFinalDamageBonus]), Is.EqualTo((25f, 11f, 0f)));
        attack = skills.GetAttackSkill(skills.GetSkill(303)!);
        Assert.That(attack.MasterValues, Is.EqualTo(new[] { 10f, 6f }));
        Assert.That((attack.Attributes![CombatAttribute.SkillFinalMultiplier], attack.Attributes[CombatAttribute.SkillFinalDamageBonus]), Is.EqualTo((21f, 20f)));
        Assert.That(skills.GetWithReplaced(skills.GetSkill(303)!).Select(x => x.Skill!.Number), Is.EqualTo(new[] { 303, 302, 301, 1 }));
    }

    /// <summary>Skills which replace each other in a circle don't hang the server.</summary>
    [Test]
    public async Task CircleAsync()
    {
        var first = this.Master(301, 1);
        var second = this.Master(302, 1, first);
        first.MasterDefinition!.ReplacedSkill = second;
        await this.ReplaceAsync(this.World.Character(), true, (first, 1), (second, 1)).ConfigureAwait(false);
        Assert.That(this.Player.SkillList!.GetWithReplaced(this.Player.SkillList.GetSkill(301)!), Has.Count.EqualTo(2));
    }

    /// <summary>CHAR-MASTER-SKILL-001 of the vectors, and what refuses a point.</summary>
    /// <param name="previous">The level of the skill of the rank before.</param>
    /// <param name="points">The free points.</param>
    /// <param name="level">The level of the skill.</param>
    /// <param name="expected">The level afterwards.</param>
    /// <param name="left">The points which are left.</param>
    /// <param name="refusal">What else is wrong.</param>
    [TestCase(10, 5, 0, 2, 3)]
    [TestCase(10, 2, 0, 2, 0)]
    [TestCase(9, 5, 0, 0, 5)]
    [TestCase(10, 1, 0, 0, 1)]
    [TestCase(10, 5, 2, 3, 4)]
    [TestCase(10, 5, 19, 20, 4)]
    [TestCase(10, 5, 20, 20, 5)]
    [TestCase(10, 0, 2, 2, 0)]
    [TestCase(10, 5, 0, 0, 5, "root")]
    [TestCase(10, 5, 0, 0, 5, "rank")]
    [TestCase(10, 5, 0, 0, 5, "class")]
    [TestCase(10, 5, 0, 0, 5, "master")]
    [TestCase(10, 5, 0, 0, 5, "required")]
    [TestCase(10, 5, 0, 0, 5, "realm")]
    [TestCase(10, 5, 0, 0, 5, "number")]
    public async Task AddPointAsync(int previous, int points, int level, int expected, int left, string? refusal = null)
    {
        this.World.Class.IsMasterClass = refusal != "master";
        this.World.Realm = refusal == "realm" ? RealmKind.Classic : RealmKind.SeasonSix;
        var (first, second) = (this.Master(301, refusal == "rank" ? (byte)2 : (byte)1), this.Master(302, 2));
        second.MasterDefinition!.MinimumLevel = 2;
        switch (refusal)
        {
            case "root":
                second.MasterDefinition.Root = new Model.MasterSkillRoot { Id = Guid.NewGuid() };
                break;
            case "class":
                second.QualifiedCharacters.Clear();
                break;
            case "required":
                second.MasterDefinition.RequiredMasterSkills.Add(first);
                second.MasterDefinition.RequiredMasterSkills.Add(this.Master(303, 1));
                break;
        }

        var character = this.World.Character();
        character.MasterLevelUpPoints = points;
        await this.ReplaceAsync(character, true, level > 0 ? [(first, previous), (second, level)] : [(first, previous)]).ConfigureAwait(false);
        await new AddMasterPointAction().AddMasterPointAsync(this.Player, (ushort)(refusal == "number" ? 999 : 302)).ConfigureAwait(false);
        Assert.That((this.Player.SkillList!.GetSkill(302)?.Level ?? 0, character.MasterLevelUpPoints), Is.EqualTo((expected, left)));
        Assert.That(this.Views.TakeLog(), Is.EqualTo(expected > level ? new[] { $"master 302 {expected}" } : []));
        Assert.That(character.LearnedSkills.FirstOrDefault(x => x.Skill == second)?.Level ?? 0, Is.EqualTo(expected));
    }

    /// <summary>The first rank needs no other skill, and a passive skill counts at once.</summary>
    [Test]
    public async Task FirstRankAsync()
    {
        this.World.Class.IsMasterClass = true;
        var skill = this.Master(301, 1, type: SkillType.PassiveBoost);
        skill.MasterDefinition!.TargetAttribute = ModelBuilder.Stored(Stats.MaximumHealth);
        var character = this.World.Character();
        character.MasterLevelUpPoints = 3;
        await this.ReplaceAsync(character, true).ConfigureAwait(false);
        var before = this.Maximum().Health;
        await new AddMasterPointAction().AddMasterPointAsync(this.Player, 301).ConfigureAwait(false);
        Assert.That(this.Maximum().Health, Is.EqualTo(before + 2));
        await new AddMasterPointAction().AddMasterPointAsync(this.Player, 301).ConfigureAwait(false);
        Assert.That((this.Maximum().Health, character.MasterLevelUpPoints), Is.EqualTo((before + 4, 1)));
        await this.Player.RemoveFromGameAsync().ConfigureAwait(false);
        await new AddMasterPointAction().AddMasterPointAsync(this.Player, 301).ConfigureAwait(false);
        Assert.That(character.MasterLevelUpPoints, Is.EqualTo(1));
    }

    /// <summary>The definition says how the value of a passive skill counts.</summary>
    [Test]
    public async Task FactorAsync()
    {
        this.World.Class.IsMasterClass = true;
        var skill = this.Master(301, 1, type: SkillType.PassiveBoost);
        (skill.MasterDefinition!.TargetAttribute, skill.MasterDefinition.Aggregation) = (ModelBuilder.Stored(Stats.MaximumHealth), AggregateType.Multiplicate);
        var character = this.World.Character();
        character.MasterLevelUpPoints = 1;
        await this.ReplaceAsync(character, true).ConfigureAwait(false);
        this.Player.Attributes!.AddElement(new SimpleElement(100, AggregateType.AddRaw), Stats.MaximumHealth);
        var before = this.Maximum().Health;
        await new AddMasterPointAction().AddMasterPointAsync(this.Player, 301).ConfigureAwait(false);
        Assert.That((before, this.Maximum().Health), Is.EqualTo((before, before * 2)));
        Assert.That(before, Is.GreaterThanOrEqualTo(100));
    }

    /// <summary>A scroll teaches its skill once. The class and the values of the character must be enough.</summary>
    /// <param name="obstacle">What refuses it.</param>
    [TestCase(null)]
    [TestCase("value")]
    [TestCase("class")]
    [TestCase("class of the skill")]
    [TestCase("known")]
    public async Task ScrollAsync(string? obstacle)
    {
        var skill = this.Skill(5);
        var scroll = this.Kind();
        (scroll.Group, scroll.Number, scroll.Skill) = (15, 1, skill);
        scroll.QualifiedCharacters.Clear();
        scroll.QualifiedCharacters.Add(obstacle == "class" ? new Model.CharacterClass { Id = Guid.NewGuid() } : this.World.Class);
        scroll.Requirements.Add(ModelBuilder.Requirement(Stats.CurrentHealth, obstacle == "value" ? 1000 : 10));
        skill.QualifiedCharacters.Clear();
        if (obstacle == "class of the skill")
        {
            skill.QualifiedCharacters.Add(new Model.CharacterClass { Id = Guid.NewGuid() });
        }

        await this.AddAsync(Bag, scroll).ConfigureAwait(false);
        if (obstacle == "known")
        {
            this.Player.SkillList!.Learn(skill);
        }

        this.Views.TakeLog();
        var log = await this.UseAsync().ConfigureAwait(false);
        var isUsed = obstacle is null;
        Assert.That((this.At(Bag) is null, log.Contains("skill +5"), log.Contains("not used")), Is.EqualTo((isUsed, isUsed, !isUsed)));
        Assert.That(log.Count(x => x == $"BlueNormal: You have learned {skill.Name}."), Is.EqualTo(isUsed ? 1 : 0));
        Assert.That(this.Player.SelectedCharacter!.LearnedSkills.Count(x => x.Skill == skill), Is.EqualTo(isUsed || obstacle == "known" ? 1 : 0));
    }

    /// <summary>The level of an orb says which monster can be summoned.</summary>
    /// <param name="level">The level of the orb.</param>
    /// <param name="skill">The skill, if there is one.</param>
    [TestCase((byte)0, 30)]
    [TestCase((byte)6, 36)]
    [TestCase((byte)7, null)]
    public async Task OrbAsync(byte level, int? skill)
    {
        this.Skill(30);
        this.Skill(36);
        var orb = this.Usable(12, 11);
        (await this.AddAsync(Bag, orb).ConfigureAwait(false)).Level = level;
        await this.UseAsync().ConfigureAwait(false);
        Assert.That(this.Player.SkillList!.Skills.Select(x => (int)x.Skill!.Number), Is.EqualTo(skill is { } number ? [number] : Array.Empty<int>()));
        Assert.That(this.At(Bag) is null, Is.EqualTo(skill is not null));
    }

    /// <summary>An item which can be worn isn't used up for its skill.</summary>
    [Test]
    public async Task WeaponInBagAsync()
    {
        var item = this.Weapon(Bag, this.Skill(2));
        await this.Player.Inventory!.AddItemAsync(Bag, item).ConfigureAwait(false);
        await this.UseAsync().ConfigureAwait(false);
        Assert.That((this.At(Bag), this.Player.SkillList!.Skills.Count), Is.EqualTo(((Item?)item, 0)));
    }

    /// <summary>A master skill which the class can't have any more gives its points back when the character is selected.</summary>
    [Test]
    public async Task RefundAsync()
    {
        var (kept, gone, plain) = (this.Master(301, 1), this.Master(314, 1), this.Skill(1));
        gone.QualifiedCharacters.Clear();
        plain.QualifiedCharacters.Clear();
        var character = this.World.Character();
        character.MasterLevelUpPoints = 1;
        foreach (var (skill, level) in new[] { (kept, 4), (gone, 7), (plain, 0) })
        {
            character.LearnedSkills.Add(new Model.SkillEntry { Id = Guid.NewGuid(), Skill = skill, Level = level });
        }

        await this.Player.DisposeAsync().ConfigureAwait(false);
        (this.Player, this.Views) = await this.World.LogInAsync().ConfigureAwait(false);
        this.Player.Account!.Characters.Add(character);
        await new SelectCharacterAction().SelectCharacterAsync(this.Player, character.Name).ConfigureAwait(false);
        Assert.That(this.Player.SkillList!.Skills.Select(x => x.Skill!.Number), Is.EqualTo(new[] { 301, 1 }));
        Assert.That((character.MasterLevelUpPoints, character.LearnedSkills.Count), Is.EqualTo((8, 2)));
    }

    private (float Health, float Mana) Maximum() => (this.Player.Attributes![Stats.MaximumHealth], this.Player.Attributes[Stats.MaximumMana]);

    private string[] TakeSkills() => [.. this.Views.TakeLog().Where(x => x.StartsWith("skill", StringComparison.Ordinal))];

    /// <summary>Puts another character in the place of the first one.</summary>
    private async Task ReplaceAsync(Model.Character character, bool forgets, params (Model.Skill Skill, int Level)[] skills)
    {
        foreach (var (skill, level) in skills)
        {
            character.LearnedSkills.Add(new Model.SkillEntry { Id = Guid.NewGuid(), Skill = skill, Level = level });
        }

        await this.Player.DisposeAsync().ConfigureAwait(false);
        (this.Player, this.Views) = await this.World.LogInAsync().ConfigureAwait(false);
        Assert.That(await this.Player.EnterWorldAsync(character).ConfigureAwait(false), Is.True);
        if (forgets)
        {
            this.Views.TakeLog();
        }
    }

    private Model.Skill Skill(short number)
    {
        if (this.World.Configuration.Skills.FirstOrDefault(x => x.Number == number) is Model.Skill known)
        {
            return known;
        }

        var result = new Model.Skill { Id = Guid.NewGuid(), Number = number, Name = $"Skill {number}", DamageType = DamageType.Physical };
        result.QualifiedCharacters.Add(this.World.Class);
        this.World.Configuration.Skills.Add(result);
        return result;
    }

    /// <summary>Makes a master skill whose value is twice its level.</summary>
    private Model.Skill Master(short number, byte rank, Model.Skill? replaced = null, SkillType type = SkillType.DirectHit)
    {
        var result = this.Skill(number);
        result.SkillType = type;
        result.MasterDefinition = new Model.MasterSkillDefinition
        {
            Id = Guid.NewGuid(),
            Rank = rank,
            MinimumLevel = 1,
            MaximumLevel = 20,
            ValueFormula = "level * 2",
            ReplacedSkill = replaced,
        };
        return result;
    }

    private Model.Item Weapon(byte slot, Model.Skill skill)
    {
        var definition = this.Kind(0, 1, 2);
        definition.Skill = skill;
        var result = ModelBuilder.Item(definition, 0);
        (result.ItemSlot, result.HasSkill) = (slot, true);
        return result;
    }
}
