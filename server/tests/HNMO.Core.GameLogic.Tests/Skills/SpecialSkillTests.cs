// <copyright file="SpecialSkillTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.Skills;

using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.PlayerActions;
using HNMO.GameLogic.PlayerActions.Skills;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Tests.Bridge;
using HNMO.GameLogic.Tests.PlugIns;
using HNMO.Pathfinding;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests for skills with rules of their own, for hits without a skill and for teleports.</summary>
[TestFixture]
internal sealed class SpecialSkillTests : SkillUseTestBase
{
    /// <summary>SKILL-NOVA-001 of the vectors: the charge goes on in stages, which cost mana, and ends when it's released.</summary>
    /// <param name="seconds">How long the player charges.</param>
    /// <param name="stage">The stage.</param>
    /// <param name="bonus">The additional damage.</param>
    /// <param name="mana">The mana which is left.</param>
    [TestCase(3.0, 6, 350, 40)]
    [TestCase(0.4, 0, 20, 100)]
    public async Task NovaAsync(double seconds, int stage, int bonus, float mana)
    {
        this.AddNova();
        this.Learn(40, mana: 120).AttackDamage = 0;
        this.Player.Attributes![Stats.CurrentMana] = 100;
        this.Add(Stats.MaximumMana, 100);
        this.Player.Attributes[Stats.CurrentMana] = 120;
        var (near, far) = (await this.SpawnAsync(106, 100).ConfigureAwait(false), await this.SpawnAsync(107, 100).ConfigureAwait(false));
        await new TargetedSkillAction().PerformSkillAsync(this.Player, this.Player, 58).ConfigureAwait(false);
        Assert.That(this.Views.TakeLog(), Is.EqualTo(new[] { "me charges" }));
        await this.WaitAsync(seconds).ConfigureAwait(false);
        Assert.That(this.Views.TakeLog().Where(x => x.Contains("stage", StringComparison.Ordinal)), Is.EqualTo(Enumerable.Range(1, stage).Select(x => $"me 40 stage {x}")));
        Assert.That(Lost(near), Is.Zero);
        await new TargetedSkillAction().PerformSkillAsync(this.Player, near, 40).ConfigureAwait(false);
        Assert.That(() => Lost(near), Is.InRange(bonus, bonus * 1.5).After(1000, 5));
        Assert.That((Lost(far), this.Mana()), Is.EqualTo((0f, mana + 20)));
        var lost = Lost(near);
        await new TargetedSkillAction().PerformSkillAsync(this.Player, near, 40).ConfigureAwait(false);
        await this.WaitAsync(1).ConfigureAwait(false);
        Assert.That(Lost(near), Is.EqualTo(lost));
    }

    /// <summary>Nova goes off by itself at the end, or when the mana is short. Whoever is dead or away doesn't release it.</summary>
    /// <param name="ending">What happens.</param>
    /// <param name="damage">The damage.</param>
    [TestCase("end", 1040)]
    [TestCase("mana", 50)]
    [TestCase("dead", 0)]
    [TestCase("away", 0)]
    [TestCase("again", 0)]
    public async Task NovaEndsAsync(string ending, int damage)
    {
        this.AddNova();
        this.Learn(40, mana: 12).AttackDamage = 0;
        var target = await this.SpawnAsync(102, 100).ConfigureAwait(false);
        await new TargetedSkillAction().PerformSkillAsync(this.Player, this.Player, 58).ConfigureAwait(false);
        await this.WaitAsync(0.5).ConfigureAwait(false);
        switch (ending)
        {
            case "mana":
                this.Player.Attributes![Stats.CurrentMana] = 0;
                break;
            case "dead":
                await this.KillAsync().ConfigureAwait(false);
                break;
            case "away":
                await this.Player.WarpToAsync(Players.PlayerWorld.Gate(this.World.SecondMap, 10, 10, 10, 10)).ConfigureAwait(false);
                await this.Player.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
                break;
            case "again":
                await new TargetedSkillAction().PerformSkillAsync(this.Player, this.Player, 58).ConfigureAwait(false);
                break;
        }

        await this.WaitAsync(ending == "end" ? 5.5 : 2.5).ConfigureAwait(false);
        if (damage > 0)
        {
            Assert.That(() => Lost(target), Is.GreaterThan(0).After(1000, 5));
        }

        Assert.That(Lost(target), Is.InRange(damage, damage * 1.5));
        Assert.That(ending != "dead" || this.Mana() == 99, Is.True);
    }

    /// <summary>Nova can't begin in the safe zone.</summary>
    [Test]
    public async Task NovaInSafezoneAsync()
    {
        this.AddNova();
        this.Learn(40);
        this.World.FirstMap.Terrain.SafezoneMap[100, 100] = true;
        await new TargetedSkillAction().PerformSkillAsync(this.Player, this.Player, 58).ConfigureAwait(false);
        Assert.That((this.Views.TakeLog(), this.World.Clock.RunningDelays), Is.EqualTo((Array.Empty<string>(), 0)));
    }

    /// <summary>A strengthened soul barrier costs mana by the level of the strengthener, also for the mastery.</summary>
    /// <param name="number">The number of the skill.</param>
    [TestCase((ushort)403)]
    [TestCase((ushort)404)]
    public async Task SoulBarrierAsync(ushort number)
    {
        this.World.PlugInManager.RegisterPlugIn<ITargetedSkillPlugin, SoulBarrierStrengSkillAction>();
        this.World.PlugInManager.RegisterPlugIn<ITargetedSkillPlugin, SoulBarrierProficieSkillAction>();
        foreach (var skill in new[] { this.Learn(403, SkillType.Buff), this.Learn(404, SkillType.Buff) })
        {
            GiveEffect(skill, 4, Stats.DefenseBase, 5);
        }

        this.Player.SkillList!.GetSkill(403)!.Level = 20;
        await this.UseAsync(this.Player, number).ConfigureAwait(false);
        Assert.That(this.Player.Attributes![Stats.SoulBarrierManaTollPerHit], Is.EqualTo(2).Within(0.001));
    }

    /// <summary>Force hits everybody in the direction of its target. Its strengthener needs Force Wave.</summary>
    /// <param name="number">The number of the skill.</param>
    /// <param name="knowsForceWave">Whether the player knows Force Wave.</param>
    /// <param name="isUsed">Whether it can be used.</param>
    [TestCase((short)60, false, true)]
    [TestCase((short)66, true, true)]
    [TestCase((short)509, true, true)]
    [TestCase((short)509, false, false)]
    public async Task ForceAsync(short number, bool knowsForceWave, bool isUsed)
    {
        this.World.PlugInManager.RegisterPlugIn<ITargetedSkillPlugin, ForceSkillAction>();
        this.World.PlugInManager.RegisterPlugIn<ITargetedSkillPlugin, ForceWaveStrengSkillAction>();
        if (knowsForceWave && number != 66)
        {
            this.Learn(66);
        }

        var skill = this.Learn(number, SkillType.AreaSkillAutomaticHits);
        skill.AreaSkillSettings = new Model.AreaSkillSettings { Id = Guid.NewGuid(), UseFrustumFilter = true, FrustumStartWidth = 1, FrustumEndWidth = 1, FrustumDistance = 6 };
        var target = await this.SpawnAsync(103, 100).ConfigureAwait(false);
        var behind = await this.SpawnAsync(105, 100).ConfigureAwait(false);
        var other = await this.SpawnAsync(97, 100).ConfigureAwait(false);
        await this.UseAsync(target, (ushort)number).ConfigureAwait(false);
        Assert.That((Lost(target) > 0, Lost(behind) > 0, Lost(other) > 0), Is.EqualTo((isUsed, isUsed, false)));
    }

    /// <summary>The party comes after five seconds, unless something disturbs the player. Not everybody can come.</summary>
    /// <param name="obstacle">What happens.</param>
    /// <param name="comes">Whether the member comes.</param>
    [TestCase(null, true)]
    [TestCase("moved", false)]
    [TestCase("hurt", false)]
    [TestCase("away", false)]
    [TestCase("member dead", false)]
    [TestCase("forbidden", false)]
    public async Task SummonPartyAsync(string? obstacle, bool comes)
    {
        this.World.PlugInManager.RegisterPlugIn<ITargetedSkillPlugin, SummonPartySkillPlugin>();
        this.Learn(63);
        var (member, views) = await this.EnterAsync("B", 200, 200).ConfigureAwait(false);
        await using var gone = member.ConfigureAwait(false);
        Assert.That(await this.UseAsync(this.Player, 63).ConfigureAwait(false), Is.Empty);
        this.World.PartyManager.CreateParty(this.Player, member);
        Assert.That(await this.UseAsync(this.Player, 63).ConfigureAwait(false), Is.EqualTo(new[] { "me uses 63 on me!" }));
        await this.WaitAsync(4.5).ConfigureAwait(false);
        Assert.That(this.Views.TakeLog().Where(x => x.Contains("party", StringComparison.Ordinal)).TakeLast(4), Is.EqualTo(new[] { 4, 3, 2, 1 }.Select(x => $"BlueNormal: Your party is called in {x} seconds.")));
        Assert.That(member.Position, Is.EqualTo(new Point(200, 200)));
        switch (obstacle)
        {
            case "moved":
                await this.Player.MoveAsync(new(101, 100)).ConfigureAwait(false);
                break;
            case "hurt":
                await this.Player.TakeHitAsync(new(new HitInfo(1, 0, default)), TestCombatant.Monster()).ConfigureAwait(false);
                break;
            case "away":
                await this.Player.WarpToAsync(Players.PlayerWorld.Gate(this.World.SecondMap, 10, 10, 10, 10)).ConfigureAwait(false);
                await this.Player.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
                break;
            case "member dead":
                await member.TakeHitAsync(new(new HitInfo(5000, 0, default)), TestCombatant.Monster()).ConfigureAwait(false);
                break;
            case "forbidden":
                ((Model.GameMapDefinition)this.World.FirstMap.Definition).MapRequirements.Add(ModelBuilder.Requirement(Stats.Level, 100));
                break;
        }

        views.TakeLog();
        await this.WaitAsync(0.5).ConfigureAwait(false);
        if (comes)
        {
            Assert.That(() => member.Position.EuclideanDistanceTo(this.Player.Position), Is.LessThan(3).After(1000, 5));
            Assert.That(() => views.TakeLog(), Does.Contain("map").After(1000, 5));
            await member.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
        }
        else
        {
            await Task.Delay(30).ConfigureAwait(false);
            Assert.That(views.TakeLog(), Does.Not.Contain("map"));
        }

        var isCancelled = obstacle is "moved" or "hurt" or "away";
        Assert.That(() => this.Views.TakeLog().Count(x => x == "BlueNormal: Calling the party was broken off."), Is.EqualTo(isCancelled ? 1 : 0));
    }

    /// <summary>A hit without a skill is shown to the others, and turns the player.</summary>
    /// <param name="distance">The distance.</param>
    /// <param name="hasBow">Whether the player has a bow.</param>
    /// <param name="isHit">Whether the target is hit.</param>
    [TestCase(5, false, true)]
    [TestCase(6, false, false)]
    [TestCase(9, true, true)]
    [TestCase(10, true, false)]
    public async Task HitAsync(byte distance, bool hasBow, bool isHit)
    {
        this.Add(Stats.IsBowEquipped, hasBow ? 1 : 0);
        this.Add(Stats.MinimumPhysBaseDmg, 10);
        this.Add(Stats.MaximumPhysBaseDmg, 10);
        var (other, views) = await this.EnterAsync("B", 100, 101).ConfigureAwait(false);
        await using var gone = other.ConfigureAwait(false);
        var target = await this.SpawnAsync((byte)(100 + distance), 100).ConfigureAwait(false);
        views.TakeLog();
        await new HitAction().HitAsync(this.Player, target, 120, Direction.East).ConfigureAwait(false);
        Assert.That((Lost(target) > 0, this.Player.Rotation == Direction.East), Is.EqualTo((isHit, isHit)));
        Assert.That(views.TakeLog().Contains("other animation 120 East"), Is.EqualTo(isHit));
        Assert.That(this.Views.TakeLog(), Does.Not.Contain("me animation 120 East"));
    }

    /// <summary>Who wears the shape of a monster also has the effect of its attack.</summary>
    /// <param name="skin">The number of the monster.</param>
    /// <param name="isPoisoned">Whether the effect works.</param>
    [TestCase(7, true)]
    [TestCase(8, false)]
    [TestCase(0, false)]
    public async Task TransformationAsync(int skin, bool isPoisoned)
    {
        var skill = new Model.Skill { Id = Guid.NewGuid(), Number = 1 };
        GiveEffect(skill, 55, Stats.DefenseBase, 1);
        this.World.Configuration.Monsters.Add(new Model.MonsterDefinition { Id = Guid.NewGuid(), Number = 7, AttackSkill = skill });
        this.World.Configuration.Monsters.Add(new Model.MonsterDefinition { Id = Guid.NewGuid(), Number = 8 });
        this.Add(Stats.TransformationSkin, skin);
        this.Add(Stats.MinimumPhysBaseDmg, 10);
        this.Add(Stats.MaximumPhysBaseDmg, 10);
        var target = await this.SpawnAsync(101, 100).ConfigureAwait(false);
        await new HitAction().HitAsync(this.Player, target, 120, Direction.East).ConfigureAwait(false);
        Assert.That(Lost(target), Is.GreaterThan(0));
        Assert.That(target.MagicEffectList.HasEffect(55), Is.EqualTo(isPoisoned));
    }

    /// <summary>Without damage, the shape has no effect.</summary>
    [Test]
    public async Task TransformationWithoutDamageAsync()
    {
        var skill = new Model.Skill { Id = Guid.NewGuid(), Number = 1 };
        GiveEffect(skill, 55, Stats.DefenseBase, 1);
        this.World.Configuration.Monsters.Add(new Model.MonsterDefinition { Id = Guid.NewGuid(), Number = 7, AttackSkill = skill });
        this.Add(Stats.TransformationSkin, 7);
        this.Add(Stats.AttackDamageIncrease, -this.Player.Attributes![Stats.AttackDamageIncrease]);
        var target = await this.SpawnAsync(101, 100).ConfigureAwait(false);
        await new HitAction().HitAsync(this.Player, target, 120, Direction.East).ConfigureAwait(false);
        Assert.That((Lost(target), target.MagicEffectList.HasEffect(55)), Is.EqualTo((0f, false)));
    }

    /// <summary>A player teleports within the range of its skill.</summary>
    /// <param name="x">The column of the place.</param>
    /// <param name="obstacle">What refuses it.</param>
    [TestCase((byte)106, null)]
    [TestCase((byte)107, "")]
    [TestCase((byte)105, "wall")]
    [TestCase((byte)105, "safe")]
    [TestCase((byte)105, "safe start")]
    [TestCase((byte)105, "frozen")]
    [TestCase((byte)105, "stunned")]
    [TestCase((byte)105, "locked")]
    [TestCase((byte)105, "unknown")]
    [TestCase((byte)105, "mana")]
    public async Task TeleportAsync(byte x, string? obstacle)
    {
        if (obstacle != "unknown")
        {
            this.Learn(6, SkillType.Other, 6, obstacle == "mana" ? 101 : 10);
        }

        var terrain = this.World.FirstMap.Terrain;
        terrain.WalkMap[x, 100] &= obstacle != "wall";
        terrain.SafezoneMap[x, 100] |= obstacle == "safe";
        terrain.SafezoneMap[100, 100] |= obstacle == "safe start";
        this.Player.Attributes![Stats.IsFrozen] = obstacle == "frozen" ? 1 : 0;
        this.Player.Attributes[Stats.IsStunned] = obstacle == "stunned" ? 1 : 0;
        this.World.SkillRules = obstacle == "locked" ? new LockedMaps() : this.World.SkillRules;
        this.Views.TakeLog();
        await new WizardTeleportAction().TryTeleportWithSkillAsync(this.Player, new(x, 100)).ConfigureAwait(false);
        var isDone = obstacle is null;
        Assert.That((this.Player.Position.X, this.Mana(), this.Player.IsTeleporting), Is.EqualTo((isDone ? x : (byte)100, isDone ? 90f : 100f, false)));
        var log = this.Views.TakeLog();
        Assert.That(log.Contains($"teleported {x}/100"), Is.EqualTo(isDone));
        Assert.That(log.Contains("me Instant 100/100"), Is.EqualTo(!isDone));
    }

    /// <summary>A plug-in can prevent that somebody is teleported. The skill costs nothing then.</summary>
    [Test]
    public async Task PreventedTeleportAsync()
    {
        var events = ItemEventRecorder.Register(this.World.PlugInManager);
        events.IsPreventing = true;
        this.Learn(6, SkillType.Other, 6);
        this.Learn(15, SkillType.Other, 6);
        var (other, _) = await this.EnterAsync("B", 98, 100).ConfigureAwait(false);
        await using var gone = other.ConfigureAwait(false);
        this.World.PartyManager.CreateParty(this.Player, other);
        await new WizardTeleportAction().TryTeleportWithSkillAsync(this.Player, new(103, 100)).ConfigureAwait(false);
        await new WizardTeleportAction().TryTeleportTargetWithSkillAsync(this.Player, other.Id, new(104, 100)).ConfigureAwait(false);
        Assert.That(events.Log, Is.EqualTo(new[] { $"{this.Player.Name} to 103/100", "B to 104/100" }));
        Assert.That((this.Player.Position.X, other.Position.X, this.Mana()), Is.EqualTo(((byte)100, (byte)98, 100f)));
    }

    /// <summary>A party member can be teleported by another one.</summary>
    /// <param name="isMember">Whether it's a member.</param>
    /// <param name="distance">How far it's away.</param>
    /// <param name="isMoved">Whether it's teleported.</param>
    /// <param name="hasOtherParty">Whether the player is in a party with somebody else.</param>
    [TestCase(true, 8, true, false)]
    [TestCase(true, 9, false, false)]
    [TestCase(false, 8, false, false)]
    [TestCase(false, 8, false, true)]
    public async Task TeleportAllyAsync(bool isMember, int distance, bool isMoved, bool hasOtherParty)
    {
        this.Learn(15, SkillType.Other, 6);
        var (other, views) = await this.EnterAsync("B", (byte)(100 - distance), 100).ConfigureAwait(false);
        await using var gone = other.ConfigureAwait(false);
        if (isMember)
        {
            this.World.PartyManager.CreateParty(this.Player, other);
        }

        var (third, _) = await this.EnterAsync("C", 200, 200).ConfigureAwait(false);
        await using var thirdGone = third.ConfigureAwait(false);
        if (hasOtherParty)
        {
            this.World.PartyManager.CreateParty(this.Player, third);
        }

        await new WizardTeleportAction().TryTeleportTargetWithSkillAsync(this.Player, other.Id, new(103, 100)).ConfigureAwait(false);
        Assert.That((other.Position.X, this.Mana()), Is.EqualTo((isMoved ? (byte)103 : (byte)(100 - distance), isMoved ? 90f : 100f)));
        Assert.That(views.TakeLog().Contains("teleported 103/100"), Is.EqualTo(isMoved));
        await new WizardTeleportAction().TryTeleportTargetWithSkillAsync(this.Player, this.Player.Id, new(104, 100)).ConfigureAwait(false);
        Assert.That(this.Player.Position, Is.EqualTo(new Point(100, 100)));
    }

    private void AddNova()
    {
        this.World.PlugInManager.RegisterPlugIn<ITargetedSkillPlugin, NovaSkillStartPlugin>();
        this.World.PlugInManager.RegisterPlugIn<ITargetedSkillPlugin, NovaSkillStopPlugin>();
    }

    private sealed class LockedMaps : GameLogic.Limits.ISkillRules
    {
        public bool IsHostile(Player player, IAttackable target) => true;

        public bool HasEquipment(Player player, Skill skill) => true;

        public bool TryStartDelay(Player player, short skillNumber) => true;

        public bool IsTeleportLocked(GameMapDefinition map) => true;
    }
}
