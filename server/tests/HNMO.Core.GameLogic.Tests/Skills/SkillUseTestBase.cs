// <copyright file="SkillUseTestBase.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.Skills;

using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlayerActions.Skills;
using HNMO.GameLogic.Tests.Actions;
using HNMO.GameLogic.Tests.Bridge;
using HNMO.GameLogic.Tests.NPC;
using HNMO.GameLogic.Tests.Players;
using HNMO.Pathfinding;
using Model = HNMO.Persistence.BasicModel;

/// <summary>A player at 100/100 with 100 mana and 100 ability, who hits monsters without armor.</summary>
internal abstract class SkillUseTestBase : ActionTestBase
{
    private readonly List<Monster> _monsters = [];

    /// <summary>Makes the player with its values.</summary>
    [SetUp]
    public async Task SetUpValuesAsync()
    {
        await this.Player.DisposeAsync().ConfigureAwait(false);
        (this.Player, this.Views) = await this.EnterAsync("A", 100, 100).ConfigureAwait(false);
    }

    /// <summary>Ends the monsters.</summary>
    [TearDown]
    public void EndMonsters()
    {
        this._monsters.ForEach(x => x.Dispose());
        this._monsters.Clear();
    }

    /// <summary>Makes another player.</summary>
    /// <param name="name">Its name.</param>
    /// <param name="x">Its column.</param>
    /// <param name="y">Its row.</param>
    /// <returns>The player and what its client is told.</returns>
    protected async Task<(Player Player, PlayerViews Views)> EnterAsync(string name, byte x, byte y)
    {
        var character = this.World.Character(x, y);
        character.Name = name;
        character.Attributes.Add(new Model.StatAttribute(ModelBuilder.Stored(Stats.CurrentMana), 100) { Id = Guid.NewGuid() });
        character.Attributes.Add(new Model.StatAttribute(ModelBuilder.Stored(Stats.CurrentAbility), 100) { Id = Guid.NewGuid() });
        character.Attributes.Add(new Model.StatAttribute(ModelBuilder.Stored(Stats.CurrentShield), 0) { Id = Guid.NewGuid() });
        var (player, views) = await this.World.EnterAsync(character).ConfigureAwait(false);
        foreach (var (attribute, value) in new[] { (Stats.MaximumHealth, 1000f), (Stats.MaximumMana, 100f), (Stats.MaximumAbility, 100f), (Stats.AttackRatePvm, 100000f), (Stats.AttackRatePvp, 100000f), (Stats.Level, 1f), (Stats.AttackDamageIncrease, 1f), (Stats.SkillMultiplier, 1f), (Stats.DamageReceiveDecrement, 1f) })
        {
            player.Attributes!.AddElement(new SimpleElement(value, AggregateType.AddRaw), attribute);
        }

        views.TakeLog();
        this.Views?.TakeLog();
        return (player, views);
    }

    /// <summary>Makes a monster which does nothing by itself.</summary>
    /// <param name="x">Its column.</param>
    /// <param name="y">Its row.</param>
    /// <param name="health">Its health.</param>
    /// <returns>The monster.</returns>
    protected async Task<Monster> SpawnAsync(byte x, byte y, float health = 10000)
    {
        var definition = MonsterAttributeTests.CreateDefinition((Stats.Level, 10), (Stats.MaximumHealth, health));
        definition.MoveDelay = TimeSpan.FromHours(1);
        definition.RespawnDelay = TimeSpan.FromHours(1);
        var monster = new Monster(new Model.MonsterSpawnArea { X1 = x, X2 = x, Y1 = y, Y2 = y }, definition, this.World.FirstMap, this.World.Realm, clock: this.World.Clock, randomizer: this.World.Random);
        this._monsters.Add(monster);
        await monster.SpawnAsync().ConfigureAwait(false);
        this.Views.TakeLog();
        return monster;
    }

    /// <summary>Lets the player learn a skill.</summary>
    /// <param name="number">The number.</param>
    /// <param name="type">The kind of skill.</param>
    /// <param name="range">The range.</param>
    /// <param name="mana">The mana which it costs.</param>
    /// <param name="player">Who learns it; the first player by default.</param>
    /// <returns>The skill.</returns>
    protected Model.Skill Learn(short number, SkillType type = SkillType.DirectHit, short range = 4, int mana = 10, Player? player = null)
    {
        var skill = new Model.Skill { Id = Guid.NewGuid(), Number = number, Name = $"Skill {number}", SkillType = type, Range = range, DamageType = DamageType.Physical, AttackDamage = 100 };
        if (mana > 0)
        {
            skill.ConsumeRequirements.Add(ModelBuilder.Requirement(Stats.CurrentMana, mana));
        }

        this.World.Configuration.Skills.Add(skill);
        (player ?? this.Player).SkillList!.Learn(skill);
        this.Views.TakeLog();
        return skill;
    }

    /// <summary>Gives a skill an effect which lasts a minute.</summary>
    /// <param name="skill">The skill.</param>
    /// <param name="number">The number of the effect.</param>
    /// <param name="attribute">What it changes.</param>
    /// <param name="value">The value.</param>
    protected static void GiveEffect(Model.Skill skill, short number, AttributeDefinition attribute, float value)
    {
        var effect = new Model.MagicEffectDefinition { Id = Guid.NewGuid(), Number = number, InformObservers = true, Duration = ModelBuilder.PowerUp(attribute, 60).Boost };
        effect.PowerUpDefinitions.Add(ModelBuilder.PowerUp(attribute, value));
        skill.MagicEffectDef = effect;
    }

    /// <summary>Uses a skill on a target.</summary>
    /// <param name="target">The target.</param>
    /// <param name="number">The number of the skill.</param>
    /// <returns>What the client is told about it, without values and hits.</returns>
    protected async Task<string[]> UseAsync(IAttackable target, ushort number)
    {
        await new TargetedSkillAction().PerformSkillAsync(this.Player, target, number).ConfigureAwait(false);
        return this.TakeUses();
    }

    /// <summary>Makes a combo of three skills, which the player can do.</summary>
    /// <param name="skills">The skills.</param>
    protected void AddCombo(params Model.Skill[] skills)
    {
        this.World.Class.ComboDefinition = new Model.SkillComboDefinition { Id = Guid.NewGuid() };
        for (var i = 0; i < 3; i++)
        {
            this.World.Class.ComboDefinition.Steps.Add(new Model.SkillComboStep { Id = Guid.NewGuid(), Order = i == 0 ? 1 : 2, Skill = skills[i] });
        }

        this.Add(Stats.IsSkillComboAvailable, 1);
    }

    /// <summary>Lets time pass in steps of half a second. What runs in the background can follow.</summary>
    /// <param name="seconds">The time.</param>
    /// <returns>The task.</returns>
    protected async Task WaitAsync(double seconds)
    {
        for (var left = seconds * 1000; left > 0; left -= 500)
        {
            this.World.Clock.Advance(Math.Min(left, 500));
            await Task.Delay(15).ConfigureAwait(false);
        }
    }

    /// <summary>Gets what the client was told about skills.</summary>
    /// <returns>The entries.</returns>
    protected string[] TakeUses() => [.. this.Views.TakeLog().Where(x => x.Contains("uses", StringComparison.Ordinal) || x.Contains("combo", StringComparison.Ordinal) || x.Contains("rage", StringComparison.Ordinal))];

    /// <summary>Gets the mana which is left.</summary>
    /// <returns>The mana.</returns>
    protected float Mana() => this.Player.Attributes![Stats.CurrentMana];

    /// <summary>Gets the health which a monster lost.</summary>
    /// <param name="monster">The monster.</param>
    /// <returns>The damage.</returns>
    protected static float Lost(Monster monster) => monster.Attributes[Stats.MaximumHealth] - monster.CurrentHealth;

    /// <summary>Adds a value to an attribute of the player.</summary>
    /// <param name="attribute">The attribute.</param>
    /// <param name="value">The value.</param>
    /// <param name="player">The player; the first one by default.</param>
    protected void Add(AttributeDefinition attribute, float value, Player? player = null)
        => (player ?? this.Player).Attributes!.AddElement(new SimpleElement(value, AggregateType.AddRaw), attribute);
}
