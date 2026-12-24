// <copyright file="TargetedSkillTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.Skills;

using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.PlayerActions.Skills;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Tests.Bridge;
using HNMO.Pathfinding;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests for skills which are used on a target.</summary>
[TestFixture]
internal sealed class TargetedSkillTests : SkillUseTestBase
{
    /// <summary>A skill hits a target up to two tiles behind its range, and costs its mana.</summary>
    /// <param name="distance">The distance.</param>
    /// <param name="obstacle">What refuses the skill.</param>
    [TestCase(6, null)]
    [TestCase(7, "")]
    [TestCase(4, "mana")]
    [TestCase(4, "requirement")]
    [TestCase(4, "unknown")]
    [TestCase(4, "stunned")]
    [TestCase(4, "asleep")]
    [TestCase(4, "dead")]
    [TestCase(4, "safe")]
    [TestCase(4, "safe target")]
    [TestCase(4, "dead target")]
    [TestCase(4, "passive")]
    public async Task HitAsync(byte distance, string? obstacle)
    {
        var skill = this.Learn(4, obstacle == "passive" ? SkillType.PassiveBoost : SkillType.DirectHit, mana: obstacle == "mana" ? 101 : 10);
        var target = await this.SpawnAsync((byte)(100 + distance), 100).ConfigureAwait(false);
        switch (obstacle)
        {
            case "requirement":
                skill.Requirements.Add(ModelBuilder.Requirement(Stats.Level, 2));
                break;
            case "stunned":
                this.Player.Attributes![Stats.IsStunned] = 1;
                break;
            case "asleep":
                this.Player.Attributes![Stats.IsAsleep] = 1;
                break;
            case "dead":
                await this.KillAsync().ConfigureAwait(false);
                break;
            case "safe":
                this.World.FirstMap.Terrain.SafezoneMap[100, 100] = true;
                break;
            case "safe target":
                this.World.FirstMap.Terrain.SafezoneMap[104, 100] = true;
                break;
            case "dead target":
                await target.TakeHitAsync(new(new HitInfo(10000, 0, default)), TestCombatant.Monster()).ConfigureAwait(false);
                break;
        }

        var log = await this.UseAsync(target, (ushort)(obstacle == "unknown" ? 5 : 4)).ConfigureAwait(false);
        Assert.That(log, Is.EqualTo(obstacle is null ? new[] { "me uses 4 on other" } : []));
        Assert.That(this.Mana(), Is.EqualTo(obstacle is null ? 90 : 100));
        if (obstacle != "dead target")
        {
            Assert.That(Lost(target), obstacle is null ? Is.GreaterThan(0) : Is.Zero);
        }
    }

    /// <summary>A part of the costs can be saved, and Infinity Arrow adds mana.</summary>
    /// <param name="extra">The additional mana.</param>
    /// <param name="saved">The part which is saved.</param>
    /// <param name="expected">The mana which is left.</param>
    [TestCase(0, 0.25f, 85)]
    [TestCase(5, 0, 75)]
    [TestCase(5, 0.2f, 80)]
    [TestCase(0, 2, 100)]
    public async Task CostsAsync(float extra, float saved, float expected)
    {
        var skill = this.Learn(4, mana: 20);
        skill.ConsumeRequirements.Add(ModelBuilder.Requirement(Stats.CurrentAbility, 40));
        this.Add(Stats.SkillExtraManaCost, extra);
        this.Add(Stats.ManaUsageReduction, saved);
        this.Add(Stats.AbilityUsageReduction, 0.5f);
        await this.UseAsync(await this.SpawnAsync(101, 100).ConfigureAwait(false), 4).ConfigureAwait(false);
        Assert.That((this.Mana(), this.Player.Attributes![Stats.CurrentAbility]), Is.EqualTo((expected, 80f)));
    }

    /// <summary>SKILL-COOLDOWN-GROUP-001 of the vectors: the party healing and its strengthener share their time.</summary>
    [Test]
    public async Task CooldownAsync()
    {
        this.Learn(426);
        this.Learn(429);
        this.Learn(427);
        var target = await this.SpawnAsync(101, 100).ConfigureAwait(false);
        Assert.That(await this.UseAsync(target, 426).ConfigureAwait(false), Has.Length.EqualTo(1));
        this.World.Clock.Shift = TimeSpan.FromMilliseconds(7500);
        Assert.That(await this.UseAsync(target, 429).ConfigureAwait(false), Is.Empty);
        Assert.That((await this.UseAsync(target, 427).ConfigureAwait(false), this.Mana()), Is.EqualTo((new[] { "me uses 427 on other" }, 80f)));
        this.World.Clock.Shift = TimeSpan.FromMilliseconds(8100);
        Assert.That(await this.UseAsync(target, 429).ConfigureAwait(false), Has.Length.EqualTo(1));
    }

    /// <summary>Some skills need a mount which isn't broken, and bows need arrows.</summary>
    /// <param name="skill">The skill.</param>
    /// <param name="mount">The number of the worn mount.</param>
    /// <param name="durability">Its durability.</param>
    /// <param name="isUsed">Whether the skill can be used.</param>
    [TestCase((short)47, null, 0, false)]
    [TestCase((short)47, (short)2, 1, true)]
    [TestCase((short)47, (short)2, 0, false)]
    [TestCase((short)47, (short)3, 1, true)]
    [TestCase((short)47, (short)37, 1, true)]
    [TestCase((short)47, (short)4, 1, false)]
    [TestCase((short)62, (short)4, 1, true)]
    [TestCase((short)62, (short)37, 1, false)]
    [TestCase((short)76, (short)37, 1, true)]
    [TestCase((short)76, (short)4, 1, false)]
    [TestCase((short)4, null, 0, true)]
    public async Task MountAsync(short skill, short? mount, int durability, bool isUsed)
    {
        this.Learn(skill);
        if (mount is { } number)
        {
            var kind = this.Kind(EquipmentSlots.PetSlot);
            (kind.Group, kind.Number, kind.Durability) = (13, number, 100);
            await this.AddAsync(EquipmentSlots.PetSlot, kind, durability).ConfigureAwait(false);
        }

        var log = await this.UseAsync(await this.SpawnAsync(101, 100).ConfigureAwait(false), (ushort)skill).ConfigureAwait(false);
        Assert.That((log.Length, this.Mana()), Is.EqualTo(isUsed ? (1, 90f) : (0, 100f)));
    }

    /// <summary>Without ammunition a bow can't be used.</summary>
    [Test]
    public async Task AmmunitionAsync()
    {
        this.Learn(4);
        this.Add(Stats.AmmunitionConsumptionRate, 1);
        var target = await this.SpawnAsync(101, 100).ConfigureAwait(false);
        Assert.That(await this.UseAsync(target, 4).ConfigureAwait(false), Is.Empty);
        this.Add(Stats.AmmunitionAmount, 1);
        Assert.That(await this.UseAsync(target, 4).ConfigureAwait(false), Has.Length.EqualTo(1));
    }

    /// <summary>Which others a skill also reaches.</summary>
    /// <param name="target">The kind of target.</param>
    /// <param name="hit">Who is hit: the named target, one near to it, one near to the player.</param>
    [TestCase(SkillTarget.Explicit, "named")]
    [TestCase(SkillTarget.ExplicitWithImplicitInRange, "named near")]
    [TestCase(SkillTarget.ImplicitAllInRange, "own")]
    [TestCase(SkillTarget.ImplicitNpcsInRange, "own")]
    [TestCase(SkillTarget.ImplicitPlayersInRange, "")]
    public async Task OthersAsync(SkillTarget target, string hit)
    {
        var skill = this.Learn(4);
        (skill.Target, skill.ImplicitTargetRange) = (target, 1);
        var named = await this.SpawnAsync(104, 100).ConfigureAwait(false);
        var near = await this.SpawnAsync(105, 100).ConfigureAwait(false);
        var own = await this.SpawnAsync(99, 100).ConfigureAwait(false);
        await this.UseAsync(named, 4).ConfigureAwait(false);
        var hits = new[] { ("named", named), ("near", near), ("own", own) }.Where(x => Lost(x.Item2) > 0).Select(x => x.Item1);
        Assert.That(string.Join(' ', hits), Is.EqualTo(hit));
    }

    /// <summary>A skill can hit more than once, and bring the player to its target.</summary>
    [Test]
    public async Task SeveralHitsAsync()
    {
        var skill = this.Learn(4);
        (skill.NumberOfHitsPerAttack, skill.MovesToTarget) = (3, true);
        var target = await this.SpawnAsync(104, 100).ConfigureAwait(false);
        await new TargetedSkillAction().PerformSkillAsync(this.Player, target, 4).ConfigureAwait(false);
        Assert.That(this.Views.TakeLog().Count(x => x.StartsWith("other hit", StringComparison.Ordinal)), Is.EqualTo(3));
        Assert.That(this.Player.Position, Is.EqualTo(new Point(104, 100)));
    }

    /// <summary>Players can be attacked if the server allows it, but not the own party.</summary>
    /// <param name="isAllowed">Whether the server allows it.</param>
    /// <param name="isMember">Whether both are in the same party.</param>
    [TestCase(true, false)]
    [TestCase(true, true)]
    [TestCase(false, false)]
    public async Task PlayersAsync(bool isAllowed, bool isMember)
    {
        this.World.SkillRules = new SkillRules(isAllowed);
        this.Learn(4);
        var (other, _) = await this.EnterAsync("B", 101, 100).ConfigureAwait(false);
        await using var gone = other.ConfigureAwait(false);
        if (isMember)
        {
            this.World.PartyManager.CreateParty(this.Player, other);
        }

        Assert.That(await this.UseAsync(other, 4).ConfigureAwait(false), Has.Length.EqualTo(isAllowed && !isMember ? 1 : 0));
        Assert.That(await this.UseAsync(this.Player, 4).ConfigureAwait(false), Is.Empty);
    }

    /// <summary>The server decides whether players can fight, except for maps with a battle zone. A plug-in is asked before.</summary>
    /// <param name="isEnabled">The setting of the server.</param>
    /// <param name="hasBattleZone">Whether the map has a battle zone.</param>
    /// <param name="isPrevented">Whether the plug-in doesn't want it.</param>
    /// <param name="expected">Whether there is a hit.</param>
    [TestCase(true, false, false, true)]
    [TestCase(false, false, false, false)]
    [TestCase(false, true, false, true)]
    [TestCase(false, true, true, false)]
    [TestCase(true, false, true, false)]
    public async Task FightsAsync(bool isEnabled, bool hasBattleZone, bool isPrevented, bool expected)
    {
        var restriction = new Restriction(isPrevented);
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IPlayerAttackRestrictionPlugIn>(restriction);
        this.World.PvpEnabled = isEnabled;
        this.World.FirstMap.Definition.BattleZone = hasBattleZone ? new Model.BattleZoneDefinition { Id = Guid.NewGuid() } : null;
        this.Learn(4);
        var (other, _) = await this.EnterAsync("B", 101, 100).ConfigureAwait(false);
        await using var gone = other.ConfigureAwait(false);
        Assert.That(await this.UseAsync(other, 4).ConfigureAwait(false), Has.Length.EqualTo(expected ? 1 : 0));
        Assert.That(restriction.Asked, Is.Not.Empty.And.All.EqualTo((this.Player, other)));

        // Nobody asks for a monster or in a safe zone.
        restriction.Asked.Clear();
        var monster = await this.SpawnAsync(102, 100).ConfigureAwait(false);
        Assert.That(await this.UseAsync(monster, 4).ConfigureAwait(false), Has.Length.EqualTo(1));
        this.World.FirstMap.Terrain.SafezoneMap[101, 100] = true;
        Assert.That(await this.UseAsync(other, 4).ConfigureAwait(false), Is.Empty);
        Assert.That(restriction.Asked, Is.Empty);
    }

    /// <summary>A summoned monster defends itself against another player only if players can fight.</summary>
    /// <param name="isEnabled">The setting of the server.</param>
    [TestCase(true)]
    [TestCase(false)]
    public async Task SummonFightsAsync(bool isEnabled)
    {
        var restriction = new Restriction(false);
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IPlayerAttackRestrictionPlugIn>(restriction);
        this.World.PvpEnabled = isEnabled;
        this.Learn(30, SkillType.SummonMonster);
        var kind = this.Summoned(26);
        (kind.MoveDelay, kind.AttackDelay, kind.ViewRange, kind.AttackRange) = (TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1), 8, 5);
        this.World.Configuration.Monsters.Add(kind);
        await this.UseAsync(this.Player, 30).ConfigureAwait(false);
        var summon = this.Player.Summon!;
        var (other, views) = await this.EnterAsync("B", 101, 100).ConfigureAwait(false);
        await using var gone = other.ConfigureAwait(false);
        await summon.TakeHitAsync(new HitResult(new HitInfo(1, 0, DamageAttributes.Undefined)), other).ConfigureAwait(false);
        views.TakeLog();
        for (var i = 0; i < 5; i++)
        {
            this.World.Clock.Advance(1000);
            await Task.Delay(20).ConfigureAwait(false);
        }

        Assert.That(restriction.Asked, Is.Not.Empty.And.All.EqualTo((this.Player, other)));
        Assert.That(views.TakeLog().Any(x => x.Contains("hit", StringComparison.Ordinal)), Is.EqualTo(isEnabled));
    }

    /// <summary>An effect works on whom the skill is meant for, also in the safe zone.</summary>
    /// <param name="restriction">For whom the skill is.</param>
    /// <param name="target">Whom the client names.</param>
    /// <param name="expected">Who gets the effect.</param>
    [TestCase(SkillTargetRestriction.Self, "other", "me")]
    [TestCase(SkillTargetRestriction.Player, "other", "other")]
    [TestCase(SkillTargetRestriction.Player, "monster", "")]
    [TestCase(SkillTargetRestriction.Party, "other", "")]
    [TestCase(SkillTargetRestriction.Party, "member", "other")]
    [TestCase(SkillTargetRestriction.Party, "me", "me")]
    public async Task EffectAsync(SkillTargetRestriction restriction, string target, string expected)
    {
        this.World.FirstMap.Terrain.SafezoneMap[100, 100] = true;
        var skill = this.Learn(27, SkillType.Buff);
        skill.TargetRestriction = restriction;
        GiveEffect(skill, 7, Stats.DefenseBase, 5);
        var (other, _) = await this.EnterAsync("B", 101, 100).ConfigureAwait(false);
        await using var gone = other.ConfigureAwait(false);
        var monster = await this.SpawnAsync(102, 100).ConfigureAwait(false);
        if (target == "member")
        {
            this.World.PartyManager.CreateParty(this.Player, other);
        }

        this.Views.TakeLog();
        await new TargetedSkillAction().PerformSkillAsync(this.Player, target switch { "me" => this.Player, "monster" => monster, _ => other }, 27).ConfigureAwait(false);
        var log = this.Views.TakeLog().Where(x => x.Contains("uses", StringComparison.Ordinal) || x.Contains("effect", StringComparison.Ordinal));
        Assert.That(log, Is.EqualTo(expected.Length > 0 ? new[] { $"{expected} effect 7", $"me uses 27 on {expected}!" } : []));
        Assert.That(this.Mana(), Is.EqualTo(expected.Length > 0 ? 90 : 100));
    }

    /// <summary>Healing works at once, and a strengthener makes it stronger. More than the maximum is lost.</summary>
    /// <param name="health">The health before.</param>
    /// <param name="level">The level of the strengthener.</param>
    /// <param name="expected">The health afterwards.</param>
    [TestCase(50, 0, 250)]
    [TestCase(50, 10, 290)]
    [TestCase(900, 0, 1000)]
    public async Task HealAsync(float health, int level, float expected)
    {
        var skill = this.Learn(26, SkillType.Regeneration);
        GiveEffect(skill, 0, Stats.CurrentHealth, 200);
        if (level > 0)
        {
            skill.MasterDefinition = new Model.MasterSkillDefinition { Id = Guid.NewGuid(), ValueFormula = "level * 2", MaximumLevel = 20 };
            this.Player.SkillList!.GetSkill(26)!.Level = level;
        }

        this.Player.Attributes![Stats.CurrentHealth] = health;
        Assert.That(await this.UseAsync(this.Player, 26).ConfigureAwait(false), Is.EqualTo(new[] { "me uses 26 on me!" }));
        Assert.That(this.Player.Attributes[Stats.CurrentHealth], Is.EqualTo(expected).Within(0.01));
    }

    /// <summary>A monster only has health, so nothing else of the effect counts.</summary>
    /// <param name="isHealth">Whether the effect is about health.</param>
    [TestCase(true)]
    [TestCase(false)]
    public async Task HealMonsterAsync(bool isHealth)
    {
        GiveEffect(this.Learn(26, SkillType.Regeneration), 0, isHealth ? Stats.CurrentHealth : Stats.CurrentMana, 20);
        this.Learn(1);
        var monster = await this.SpawnAsync(102, 100).ConfigureAwait(false);
        await this.UseAsync(monster, 1).ConfigureAwait(false);
        var health = monster.CurrentHealth;
        Assert.That(Lost(monster), Is.GreaterThan(20));
        await this.UseAsync(monster, 26).ConfigureAwait(false);
        Assert.That(monster.CurrentHealth - health, Is.EqualTo(isHealth ? 20 : 0));
    }

    /// <summary>A monster is summoned, a second one takes its place, and it leaves with its owner.</summary>
    [Test]
    public async Task SummonAsync()
    {
        this.Learn(30, SkillType.SummonMonster);
        this.World.Configuration.Monsters.Add(this.Summoned(26));
        await this.UseAsync(this.Player, 30).ConfigureAwait(false);
        var first = this.Player.Summon!;
        Assert.That((first.Definition.Number, first.SummonedBy, first.IsAlive, IsThere(first)), Is.EqualTo(((short)26, (ICombatant)this.Player, true, true)));
        Assert.That(first.Position.EuclideanDistanceTo(this.Player.Position), Is.LessThan(2));
        await this.UseAsync(this.Player, 30).ConfigureAwait(false);
        var second = this.Player.Summon!;
        Assert.That((IsThere(first), IsThere(second), this.Mana()), Is.EqualTo((false, true, 80f)));
        Assert.That(second, Is.Not.SameAs(first));
        Assert.That(await this.UseAsync(second, 30).ConfigureAwait(false), Has.Length.EqualTo(1));
        second = this.Player.Summon!;
        await this.Player.WarpToAsync(Players.PlayerWorld.Gate(this.World.SecondMap, 10, 10, 10, 10)).ConfigureAwait(false);
        Assert.That((IsThere(second), this.Player.Summon), Is.EqualTo((false, (object?)null)));
        await this.Player.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
    }

    /// <summary>A summoned monster follows its owner, and appears next to it if it's too far away.</summary>
    /// <param name="x">Where the owner goes.</param>
    /// <param name="moved">How far the monster is away afterwards at most.</param>
    /// <param name="stays">Whether it stays.</param>
    [TestCase((byte)103, 3, true)]
    [TestCase((byte)106, 5, false)]
    [TestCase((byte)150, 0, false)]
    public async Task FollowAsync(byte x, int moved, bool stays)
    {
        this.Learn(30, SkillType.SummonMonster);
        var kind = this.Summoned(26);
        (kind.MoveDelay, kind.ViewRange) = (TimeSpan.FromSeconds(1), 8);
        this.World.Configuration.Monsters.Add(kind);
        await this.UseAsync(this.Player, 30).ConfigureAwait(false);
        var summon = this.Player.Summon!;
        await summon.MoveAsync(new(100, 100)).ConfigureAwait(false);
        await this.Player.MoveAsync(new(x, 100)).ConfigureAwait(false);
        this.World.Clock.Advance(1000);
        Assert.That(() => summon.Position == new Point(100, 100), Is.EqualTo(stays).After(500, 10));
        Assert.That(summon.Position.EuclideanDistanceTo(this.Player.Position), Is.LessThanOrEqualTo(moved + 0.5));
    }

    /// <summary>Some skills need no target from the client: the player itself, or its whole party.</summary>
    /// <param name="kind">The kind of target.</param>
    /// <param name="expected">Who gets the effect.</param>
    [TestCase(SkillTarget.ImplicitPlayer, "me")]
    [TestCase(SkillTarget.ImplicitParty, "me other")]
    public async Task ImplicitEffectAsync(SkillTarget kind, string expected)
    {
        var skill = this.Learn(27, SkillType.Buff);
        skill.Target = kind;
        GiveEffect(skill, 7, Stats.DefenseBase, 5);
        var (other, _) = await this.EnterAsync("B", 101, 100).ConfigureAwait(false);
        await using var gone = other.ConfigureAwait(false);
        this.World.PartyManager.CreateParty(this.Player, other);
        this.Views.TakeLog();
        await this.UseAsync(kind == SkillTarget.ImplicitPlayer ? other : this.Player, 27).ConfigureAwait(false);
        Assert.That((this.Player.MagicEffectList.HasEffect(7), other.MagicEffectList.HasEffect(7)), Is.EqualTo((true, expected == "me other")));
        Assert.That(this.Mana(), Is.EqualTo(90));
    }

    /// <summary>Some skills move their target by one tile, others don't.</summary>
    /// <param name="isMoved">Whether it's such a skill.</param>
    [TestCase(true)]
    [TestCase(false)]
    public async Task MovesTargetAsync(bool isMoved)
    {
        this.Learn(4, mana: 0).MovesTarget = isMoved;
        var target = await this.SpawnAsync(102, 100, 1000000).ConfigureAwait(false);
        var places = new HashSet<Point>();
        for (var i = 0; i < 20; i++)
        {
            var before = target.Position;
            await this.UseAsync(target, 4).ConfigureAwait(false);
            Assert.That(target.Position.EuclideanDistanceTo(before), Is.LessThan(2));
            places.Add(target.Position);
            await target.MoveAsync(new(102, 100)).ConfigureAwait(false);
        }

        Assert.That(places, isMoved ? Has.Count.GreaterThan(2) : Is.EqualTo(new[] { new Point(102, 100) }));
        Assert.That(this.Player.Position, Is.EqualTo(new Point(100, 100)));
    }

    /// <summary>Three skills in their order complete a combo, if the character can do it.</summary>
    /// <param name="isAvailable">Whether it can.</param>
    [TestCase(true)]
    [TestCase(false)]
    public async Task ComboAsync(bool isAvailable)
    {
        var skills = new[] { this.Learn(1), this.Learn(2), this.Learn(3) };
        this.World.Class.ComboDefinition = new Model.SkillComboDefinition { Id = Guid.NewGuid() };
        for (var i = 0; i < 3; i++)
        {
            this.World.Class.ComboDefinition.Steps.Add(new Model.SkillComboStep { Id = Guid.NewGuid(), Order = i == 0 ? 1 : 2, Skill = skills[i] });
        }

        this.Add(Stats.IsSkillComboAvailable, isAvailable ? 1 : 0);
        var target = await this.SpawnAsync(101, 100).ConfigureAwait(false);
        await this.UseAsync(target, 1).ConfigureAwait(false);
        await this.UseAsync(target, 2).ConfigureAwait(false);
        Assert.That(await this.UseAsync(target, 3).ConfigureAwait(false), Is.EqualTo(isAvailable ? new[] { "me uses 3 on other", "me combo" } : ["me uses 3 on other"]));
    }

    private static bool IsThere(GameLogic.NPC.Monster monster) => monster.CurrentMap.GetObject(monster.Id) == monster;

    private Model.MonsterDefinition Summoned(short number)
    {
        var result = (Model.MonsterDefinition)NPC.MonsterAttributeTests.CreateDefinition((Stats.Level, 10), (Stats.MaximumHealth, 100));
        (result.Number, result.MoveDelay, result.RespawnDelay) = (number, TimeSpan.FromHours(1), TimeSpan.FromHours(1));
        return result;
    }

    [System.Runtime.InteropServices.Guid("1C6E3C0B-7B0E-4E59-9A55-4B6D1C0F2A65")]
    private sealed class Restriction(bool isPrevented) : IPlayerAttackRestrictionPlugIn
    {
        public List<(Player Attacker, Player Target)> Asked { get; } = [];

        public void PlayerAttacking(PlayerAttackingArgs args)
        {
            this.Asked.Add((args.Attacker, args.Target));
            args.Cancel = isPrevented;
        }
    }
}
