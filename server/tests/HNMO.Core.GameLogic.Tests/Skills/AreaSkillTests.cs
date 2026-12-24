// <copyright file="AreaSkillTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.Skills;

using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlayerActions.Skills;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.AnimationCounters;
using HNMO.GameLogic.Tests.Bridge;
using HNMO.Pathfinding;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests for skills which are used on an area.</summary>
[TestFixture]
internal sealed class AreaSkillTests : SkillUseTestBase
{
    private static readonly AreaSkillAttackAction Action = new();

    /// <summary>Who selects the targets depends on the kind of skill.</summary>
    /// <param name="type">The kind.</param>
    /// <param name="isImplicit">Whether the server also selects targets which the client usually names.</param>
    /// <param name="hit">Who is hit: the named target or another one.</param>
    [TestCase(SkillType.AreaSkillAutomaticHits, false, "named other")]
    [TestCase(SkillType.AreaSkillExplicitTarget, false, "named")]
    [TestCase(SkillType.AreaSkillExplicitHits, false, "")]
    [TestCase(SkillType.AreaSkillExplicitHits, true, "named other")]
    public async Task KindsAsync(SkillType type, bool isImplicit, string hit)
    {
        this.LearnExact(9, type);
        var (named, other) = (await this.SpawnAsync(102, 100).ConfigureAwait(false), await this.SpawnAsync(103, 101).ConfigureAwait(false));
        await Action.AttackAsync(this.Player, named.Id, 9, new(102, 100), 7, isImplicit).ConfigureAwait(false);
        Assert.That(this.TakeUses(), Is.EqualTo(new[] { "me uses 9 at 102/100 to 7" }));
        Assert.That(Names(("named", named), ("other", other)), Is.EqualTo(hit));
        Assert.That(this.Mana(), Is.EqualTo(90));
    }

    /// <summary>A plug-in for the number of the skill can leave out targets.</summary>
    /// <param name="skill">The number of the skill.</param>
    /// <param name="hit">Who is hit.</param>
    [TestCase(9, "other")]
    [TestCase(10, "named other")]
    public async Task TargetFilterAsync(int skill, string hit)
    {
        this.World.PlugInManager.RegisterPlugIn<IAreaSkillTargetFilter, OnlyFarTargets>();
        this.LearnExact((short)skill, SkillType.AreaSkillAutomaticHits);
        var (named, other) = (await this.SpawnAsync(102, 100).ConfigureAwait(false), await this.SpawnAsync(103, 101).ConfigureAwait(false));
        await Action.AttackAsync(this.Player, named.Id, (ushort)skill, new(102, 100), 7).ConfigureAwait(false);
        Assert.That(Names(("named", named), ("other", other)), Is.EqualTo(hit));
    }

    /// <summary>What refuses a skill, without costs.</summary>
    /// <param name="obstacle">What refuses it.</param>
    [TestCase("far")]
    [TestCase("safe")]
    [TestCase("mana")]
    [TestCase("unknown")]
    [TestCase("buff")]
    [TestCase("stunned")]
    [TestCase("again")]
    public async Task RefusedAsync(string obstacle)
    {
        var number = (short)(obstacle == "again" ? 65 : 9);
        this.LearnExact(number, obstacle == "buff" ? SkillType.Buff : SkillType.AreaSkillAutomaticHits, mana: obstacle == "mana" ? 101 : 10);
        this.World.FirstMap.Terrain.SafezoneMap[100, 100] = obstacle == "safe";
        this.Player.Attributes![Stats.IsStunned] = obstacle == "stunned" ? 1 : 0;
        var target = await this.SpawnAsync(102, 100).ConfigureAwait(false);
        if (obstacle == "again")
        {
            await Action.AttackAsync(this.Player, 0, 65, new(110, 110), 0).ConfigureAwait(false);
            await Action.AttackAsync(this.Player, 0, 65, new(100, 106), 0).ConfigureAwait(false);
            this.TakeUses();
        }

        var (mana, lost) = (this.Mana(), Lost(target));
        await Action.AttackAsync(this.Player, 0, (ushort)(obstacle == "unknown" ? 8 : number), new((byte)(obstacle == "far" ? 107 : 102), 100), 0).ConfigureAwait(false);
        Assert.That((this.TakeUses().Length, this.Mana(), Lost(target)), Is.EqualTo((0, mana, lost)));
    }

    /// <summary>A circle around the place, or a cone in front of the player.</summary>
    /// <param name="isCone">Whether it's a cone.</param>
    /// <param name="hit">Who is hit.</param>
    [TestCase(false, "at near")]
    [TestCase(true, "at near front")]
    public async Task FiltersAsync(bool isCone, string hit)
    {
        var skill = this.LearnExact(9, SkillType.AreaSkillAutomaticHits, 6);
        skill.AreaSkillSettings = new Model.AreaSkillSettings { Id = Guid.NewGuid(), UseFrustumFilter = isCone, UseTargetAreaFilter = !isCone, TargetAreaDiameter = 2, FrustumStartWidth = 1, FrustumEndWidth = 1, FrustumDistance = 6 };
        var targets = new (string, Monster)[]
        {
            ("at", await this.SpawnAsync(104, 100).ConfigureAwait(false)),
            ("near", await this.SpawnAsync(105, 100).ConfigureAwait(false)),
            ("corner", await this.SpawnAsync(105, 102).ConfigureAwait(false)),
            ("front", await this.SpawnAsync(102, 100).ConfigureAwait(false)),
            ("back", await this.SpawnAsync(97, 100).ConfigureAwait(false)),
        };
        await Action.AttackAsync(this.Player, 0, 9, new(104, 100), FrustumBasedTargetFilter.GetRotation(new(100, 100), new(104, 100))).ConfigureAwait(false);
        Assert.That(Names(targets), Is.EqualTo(hit));
    }

    /// <summary>The client may send a wrong rotation, but the cone goes to the target which it has locked.</summary>
    [Test]
    public async Task LockedTargetAsync()
    {
        var skill = this.LearnExact(9, SkillType.AreaSkillAutomaticHits, 6);
        skill.AreaSkillSettings = new Model.AreaSkillSettings { Id = Guid.NewGuid(), UseFrustumFilter = true, FrustumStartWidth = 1, FrustumEndWidth = 1, FrustumDistance = 6 };
        var (named, behind, back) = (await this.SpawnAsync(102, 100).ConfigureAwait(false), await this.SpawnAsync(104, 100).ConfigureAwait(false), await this.SpawnAsync(97, 100).ConfigureAwait(false));
        var wrong = FrustumBasedTargetFilter.GetRotation(new(100, 100), new(97, 100));
        await Action.AttackAsync(this.Player, named.Id, 9, new(100, 100), wrong).ConfigureAwait(false);
        Assert.That(Names(("named", named), ("behind", behind), ("back", back)), Is.EqualTo("named behind"));
        Assert.That(this.TakeUses().Single(), Does.EndWith($"to {FrustumBasedTargetFilter.GetRotation(new(100, 100), new(102, 100))}"));
    }

    /// <summary>The settings limit how often each target and all of them together are hit.</summary>
    /// <param name="minimum">The least hits of each target.</param>
    /// <param name="maximum">The most hits of each target.</param>
    /// <param name="all">The most hits of all targets.</param>
    /// <param name="first">The hits of the first target.</param>
    /// <param name="second">The hits of the second target.</param>
    [TestCase(1, 1, 0, 1, 1)]
    [TestCase(3, 3, 0, 3, 3)]
    [TestCase(3, 3, 5, 3, 2)]
    [TestCase(3, 3, 1, 1, 0)]
    public async Task HitsAsync(int minimum, int maximum, int all, int first, int second)
    {
        var skill = this.LearnExact(9, SkillType.AreaSkillAutomaticHits);
        skill.AreaSkillSettings = new Model.AreaSkillSettings { Id = Guid.NewGuid(), MinimumNumberOfHitsPerTarget = minimum, MaximumNumberOfHitsPerTarget = maximum, MaximumNumberOfHitsPerAttack = all };
        var (one, two) = (await this.SpawnAsync(102, 100, 1000000).ConfigureAwait(false), await this.SpawnAsync(103, 100, 1000000).ConfigureAwait(false));
        await Action.AttackAsync(this.Player, one.Id, 9, new(102, 100), 0).ConfigureAwait(false);
        Assert.That((Hits(one), Hits(two)), Is.EqualTo((first, second)));
    }

    /// <summary>Further hits are random, and never more than the maximum.</summary>
    [Test]
    public async Task RandomHitsAsync()
    {
        var skill = this.LearnExact(9, SkillType.AreaSkillAutomaticHits, mana: 0);
        skill.AreaSkillSettings = new Model.AreaSkillSettings { Id = Guid.NewGuid(), MinimumNumberOfHitsPerTarget = 1, MaximumNumberOfHitsPerTarget = 3 };
        var target = await this.SpawnAsync(102, 100, 1000000).ConfigureAwait(false);
        var counts = new HashSet<int>();
        for (var (i, before) = (0, 0f); i < 200; i++)
        {
            await Action.AttackAsync(this.Player, 0, 9, new(102, 100), 0).ConfigureAwait(false);
            counts.Add((int)Math.Round((Lost(target) - before) / 100));
            before = Lost(target);
        }

        Assert.That(counts, Is.EquivalentTo(new[] { 1, 2, 3 }));
    }

    /// <summary>Farther targets are hit more rarely.</summary>
    [Test]
    public async Task DistanceAsync()
    {
        var skill = this.LearnExact(9, SkillType.AreaSkillAutomaticHits, 8, 0);
        skill.AreaSkillSettings = new Model.AreaSkillSettings { Id = Guid.NewGuid(), HitChancePerDistanceMultiplier = 0.8f };
        var (near, far) = (await this.SpawnAsync(101, 100, 1000000).ConfigureAwait(false), await this.SpawnAsync(108, 100, 1000000).ConfigureAwait(false));
        for (var i = 0; i < 300; i++)
        {
            await Action.AttackAsync(this.Player, 0, 9, new(104, 100), 0).ConfigureAwait(false);
        }

        Assert.That((Lost(near) / 100 / 300, Lost(far) / 100 / 300), Is.EqualTo((0.8, Math.Pow(0.8, 8))).Within(0.12));
    }

    /// <summary>Some hits come later: the time for each hit, and for each tile.</summary>
    [Test]
    public async Task DeferredAsync()
    {
        var skill = this.LearnExact(9, SkillType.AreaSkillAutomaticHits);
        skill.AreaSkillSettings = new Model.AreaSkillSettings
        {
            Id = Guid.NewGuid(),
            MinimumNumberOfHitsPerTarget = 2,
            MaximumNumberOfHitsPerTarget = 2,
            UseDeferredHits = true,
            DelayPerOneDistance = TimeSpan.FromMilliseconds(100),
            DelayBetweenHits = TimeSpan.FromMilliseconds(300),
        };
        var target = await this.SpawnAsync(103, 100).ConfigureAwait(false);
        await Action.AttackAsync(this.Player, 0, 9, new(103, 100), 0).ConfigureAwait(false);
        Assert.That(() => this.World.Clock.RunningDelays, Is.GreaterThanOrEqualTo(2).After(1000, 5));
        foreach (var (time, hits) in new[] { (299, 0), (1, 1), (299, 1), (1, 2) })
        {
            this.World.Clock.Advance(time);
            Assert.That(() => Hits(target), Is.EqualTo(hits).After(1000, 5));
        }
    }

    /// <summary>Later hits don't come any more if the player left or is dead.</summary>
    /// <param name="isDead">Whether it's dead.</param>
    [TestCase(true)]
    [TestCase(false)]
    public async Task DeferredWithoutPlayerAsync(bool isDead)
    {
        var skill = this.LearnExact(9, SkillType.AreaSkillAutomaticHits);
        skill.AreaSkillSettings = new Model.AreaSkillSettings { Id = Guid.NewGuid(), UseDeferredHits = true, DelayPerOneDistance = TimeSpan.FromMilliseconds(100) };
        var target = await this.SpawnAsync(103, 100).ConfigureAwait(false);
        await Action.AttackAsync(this.Player, 0, 9, new(103, 100), 0).ConfigureAwait(false);
        if (isDead)
        {
            await this.KillAsync().ConfigureAwait(false);
        }
        else
        {
            await this.Player.WarpToAsync(Players.PlayerWorld.Gate(this.World.SecondMap, 10, 10, 10, 10)).ConfigureAwait(false);
            await this.Player.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
        }

        await this.WaitAsync(1).ConfigureAwait(false);
        Assert.That(Lost(target), Is.Zero);
    }

    /// <summary>The waves of a skill hit everybody once, one after the other.</summary>
    [Test]
    public async Task WavesAsync()
    {
        var skill = this.LearnExact(9, SkillType.AreaSkillAutomaticHits);
        var settings = new Model.AreaSkillSettings { Id = Guid.NewGuid(), MaximumNumberOfHitsPerTarget = 3 };
        skill.AreaSkillSettings = settings;
        var targets = new[] { await this.SpawnAsync(101, 100).ConfigureAwait(false), await this.SpawnAsync(102, 100).ConfigureAwait(false), await this.SpawnAsync(103, 100).ConfigureAwait(false) };
        var hits = new List<ushort>();
        var scheduler = new DeferredHitScheduler(this.Player, this.Player.SkillList!.GetSkill(9)!, skill, settings, new(101, 100), 0, 0, 0, x =>
        {
            hits.Add(x.Id);
            return default;
        });
        scheduler.ScheduleWavefrontSweeps([targets[0].Id], 0, 1, TimeSpan.FromMilliseconds(500));
        await this.WaitAsync(2).ConfigureAwait(false);
        Assert.That(hits, Has.Count.EqualTo(1));
        Assert.That(hits, Does.Not.Contain(targets[0].Id));
    }

    /// <summary>The least hits of all targets together don't depend on luck.</summary>
    [Test]
    public async Task LeastHitsOfAllAsync()
    {
        var skill = this.LearnExact(9, SkillType.AreaSkillAutomaticHits, mana: 0);
        skill.AreaSkillSettings = new Model.AreaSkillSettings { Id = Guid.NewGuid(), MinimumNumberOfHitsPerTarget = 1, MaximumNumberOfHitsPerTarget = 3, MinimumNumberOfHitsPerAttack = 3 };
        var target = await this.SpawnAsync(102, 100, 1000000).ConfigureAwait(false);
        for (var i = 1; i <= 20; i++)
        {
            await Action.AttackAsync(this.Player, 0, 9, new(102, 100), 0).ConfigureAwait(false);
            Assert.That(Hits(target), Is.EqualTo(3 * i));
        }
    }

    /// <summary>With several projectiles, each one only hits in its lane, but always the named target. Extra ones make the lanes narrower.</summary>
    /// <param name="isNamed">Whether the target is named.</param>
    /// <param name="extra">The number of extra projectiles.</param>
    [TestCase(false, 0)]
    [TestCase(false, 2)]
    [TestCase(false, 4)]
    [TestCase(true, 0)]
    [TestCase(true, 2)]
    public async Task LanesAsync(bool isNamed, int extra)
    {
        var skill = this.LearnExact(9, SkillType.AreaSkillAutomaticHits, 8);
        skill.AreaSkillSettings = new Model.AreaSkillSettings
        {
            Id = Guid.NewGuid(),
            UseFrustumFilter = true,
            FrustumStartWidth = 2,
            FrustumEndWidth = 4,
            FrustumDistance = 8,
            ProjectileCount = 3,
            MinimumNumberOfHitsPerTarget = 9,
            MaximumNumberOfHitsPerTarget = 9,
        };
        this.Add(Stats.SkillExtraProjectiles, extra);
        var target = await this.SpawnAsync(107, 100, 1000000).ConfigureAwait(false);
        var rotation = FrustumBasedTargetFilter.GetRotation(new(100, 100), target.Position);
        var filter = new FrustumBasedTargetFilter(2, 4, 8, 3);
        var lanes = CountLanes(target.Position, extra);

        // The additional projectiles make each lane narrower.
        for (byte y = 90; extra > 0 && lanes == CountLanes(target.Position, 0) && y < 110; y++)
        {
            await target.MoveAsync(new(107, y)).ConfigureAwait(false);
            lanes = CountLanes(target.Position, extra);
        }

        Assert.That(extra == 0 || lanes != CountLanes(target.Position, 0), Is.True);
        Assert.That(lanes, Is.InRange(1, 2 + extra));
        await Action.AttackAsync(this.Player, isNamed ? target.Id : (ushort)0, 9, new(107, 100), rotation).ConfigureAwait(false);
        Assert.That(Hits(target), Is.EqualTo(isNamed ? 3 + extra : lanes));

        int CountLanes(Point place, int additional)
            => Enumerable.Range(0, 3 + additional).Count(x => filter.IsTargetWithinBounds(new(100, 100), place, rotation, x, additional));
    }

    /// <summary>An area skill can be the last step of a combo, and the list of the rage fighter a step before.</summary>
    [Test]
    public async Task ComboAsync()
    {
        var target = await this.SpawnAsync(101, 100, 1000000).ConfigureAwait(false);
        this.AddCombo(this.Learn(1), this.LearnExact(260, SkillType.AreaSkillExplicitHits), this.LearnExact(9, SkillType.AreaSkillAutomaticHits));
        await this.UseAsync(target, 1).ConfigureAwait(false);
        await new RageSkillAttackAction().AttackAsync(this.Player, target.Id, 260).ConfigureAwait(false);
        this.TakeUses();
        await Action.AttackAsync(this.Player, 0, 9, new(101, 100), 0).ConfigureAwait(false);
        Assert.That(this.TakeUses(), Is.EqualTo(new[] { "me uses 9 at 101/100 to 0", "me combo" }));
    }

    /// <summary>Electric Spike doesn't cost members anything as long as the server doesn't count them as near.</summary>
    [Test]
    public async Task ElectricSpikeWithoutMembersAsync()
    {
        this.LearnExact(65, SkillType.AreaSkillAutomaticHits);
        var (member, _) = await this.EnterAsync("B", 100, 103).ConfigureAwait(false);
        await using var gone = member.ConfigureAwait(false);
        this.World.PartyManager.CreateParty(this.Player, member);
        this.Add(Stats.NearbyPartyMemberCount, -this.Player.Attributes![Stats.NearbyPartyMemberCount]);
        member.Attributes![Stats.CurrentHealth] = 500;
        await this.SpawnAsync(102, 100).ConfigureAwait(false);
        await Action.AttackAsync(this.Player, 0, 65, new(102, 100), 0).ConfigureAwait(false);
        Assert.That(member.Attributes[Stats.CurrentHealth], Is.EqualTo(500));
    }

    /// <summary>Later hits don't follow the player to another map, not even when the target goes there too.</summary>
    /// <param name="number">The number of the skill: Pollution, or another one with a delay.</param>
    [TestCase((short)225)]
    [TestCase((short)9)]
    public async Task OtherMapMeanwhileAsync(short number)
    {
        var skill = this.LearnExact(number, SkillType.AreaSkillAutomaticHits);
        var isDeferred = number == 9;
        skill.AreaSkillSettings = isDeferred ? new Model.AreaSkillSettings { Id = Guid.NewGuid(), UseDeferredHits = true, DelayPerOneDistance = TimeSpan.FromMilliseconds(100) } : null;
        var (other, _) = await this.EnterAsync("B", (byte)(isDeferred ? 102 : 200), 100).ConfigureAwait(false);
        await using var gone = other.ConfigureAwait(false);
        await Action.AttackAsync(this.Player, 0, (ushort)number, new(102, 100), 0).ConfigureAwait(false);
        foreach (var (player, x) in new[] { (this.Player, (byte)100), (other, (byte)102) })
        {
            await player.WarpToAsync(Players.PlayerWorld.Gate(this.World.SecondMap, x, 100, x, 100)).ConfigureAwait(false);
            await player.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
        }

        Assert.That((other.CurrentMap, other.Position), Is.EqualTo((this.Player.CurrentMap, new Point(102, 100))));
        var health = other.Attributes![Stats.CurrentHealth];
        await this.WaitAsync(3).ConfigureAwait(false);
        Assert.That(other.Attributes[Stats.CurrentHealth], Is.EqualTo(health));
    }

    /// <summary>Nobody is hit from the safe zone, and the lightning doesn't jump into it.</summary>
    [Test]
    public async Task SafezoneMeanwhileAsync()
    {
        this.RegisterPlugIns();
        this.LearnExact(215, SkillType.AreaSkillExplicitTarget);
        this.LearnExact(9, SkillType.AreaSkillExplicitHits);
        var (target, next) = (await this.SpawnAsync(102, 100).ConfigureAwait(false), await this.SpawnAsync(103, 100).ConfigureAwait(false));
        await Action.AttackAsync(this.Player, target.Id, 215, new(102, 100), 0).ConfigureAwait(false);
        this.World.FirstMap.Terrain.SafezoneMap[103, 100] = true;
        await this.WaitAsync(1).ConfigureAwait(false);
        Assert.That((Lost(target), Lost(next)), Is.EqualTo((100f, 0f)));

        await Action.AttackAsync(this.Player, 0, 9, new(102, 100), 0).ConfigureAwait(false);
        this.World.FirstMap.Terrain.SafezoneMap[100, 100] = true;
        await new AreaSkillHitAction().AttackTargetAsync(this.Player, target, this.Player.SkillList!.GetSkill(9)!).ConfigureAwait(false);
        Assert.That(Lost(target), Is.EqualTo(100));
    }

    /// <summary>A miss neither heals nor explodes.</summary>
    [Test]
    public async Task MissAsync()
    {
        this.LearnExact(214, SkillType.AreaSkillExplicitTarget);
        this.Add(Stats.DrainLifeStrBonusHealing, 7);
        this.Player.Attributes![Stats.CurrentHealth] = 100;
        var (target, near) = (await this.SpawnAsync(102, 100).ConfigureAwait(false), await this.SpawnAsync(103, 100).ConfigureAwait(false));
        var entry = this.Player.SkillList!.GetSkill(214)!;
        for (var i = 0; i < 30; i++)
        {
            foreach (var plugIn in new IAreaSkillPlugIn[] { new DrainLifeSkillPlugIn(), new FireScreamSkillPlugIn() })
            {
                await plugIn.AfterTargetGotAttackedAsync(this.Player, target, entry, target.Position, new HitInfo(0, 0, default)).ConfigureAwait(false);
                await plugIn.AfterTargetGotAttackedAsync(this.Player, target, entry, target.Position, null).ConfigureAwait(false);
            }
        }

        Assert.That((this.Player.Attributes[Stats.CurrentHealth], Lost(near)), Is.EqualTo((100f, 0f)));
    }

    /// <summary>Electric Spike takes a fifth of the health and a twentieth of the mana from the party members nearby.</summary>
    /// <param name="hasTarget">Whether somebody is hit.</param>
    [TestCase(true)]
    [TestCase(false)]
    public async Task ElectricSpikeAsync(bool hasTarget)
    {
        this.LearnExact(65, SkillType.AreaSkillAutomaticHits);
        var (near, _) = await this.EnterAsync("B", 100, 103).ConfigureAwait(false);
        await using var gone = near.ConfigureAwait(false);
        var (far, _) = await this.EnterAsync("C", 200, 200).ConfigureAwait(false);
        await using var goneToo = far.ConfigureAwait(false);
        var party = this.World.PartyManager.CreateParty(this.Player, near)!;
        Assert.That(party.Add(far), Is.True);
        this.Add(Stats.NearbyPartyMemberCount, 1);
        (near.Attributes![Stats.CurrentHealth], far.Attributes![Stats.CurrentHealth], this.Player.Attributes![Stats.CurrentHealth]) = (500, 500, 500);
        if (hasTarget)
        {
            await this.SpawnAsync(102, 100).ConfigureAwait(false);
        }

        await Action.AttackAsync(this.Player, 0, 65, new(102, 100), 0).ConfigureAwait(false);
        Assert.That((near.Attributes[Stats.CurrentHealth], near.Attributes[Stats.CurrentMana]), Is.EqualTo(hasTarget ? (400f, 95f) : (500f, 100f)));
        Assert.That((far.Attributes[Stats.CurrentHealth], this.Player.Attributes[Stats.CurrentHealth]), Is.EqualTo((500f, 500f)));
    }

    /// <summary>Pollution goes on for five seconds, and costs only once.</summary>
    [Test]
    public async Task PollutionAsync()
    {
        this.LearnExact(225, SkillType.AreaSkillAutomaticHits);
        var target = await this.SpawnAsync(102, 100).ConfigureAwait(false);
        await Action.AttackAsync(this.Player, 0, 225, new(102, 100), 0).ConfigureAwait(false);
        Assert.That(Hits(target), Is.EqualTo(1));
        await this.WaitAsync(3).ConfigureAwait(false);
        Assert.That(Hits(target), Is.EqualTo(4));
        await this.WaitAsync(5).ConfigureAwait(false);
        Assert.That((Hits(target), this.Mana()), Is.EqualTo((6, 90f)));
    }

    /// <summary>The client can only name targets where the skill was used just before.</summary>
    /// <param name="skill">The number of the skill which was used.</param>
    /// <param name="x">The column of the target.</param>
    /// <param name="counter">The number of the use which the client sends with the hit.</param>
    /// <param name="seconds">The time after the use.</param>
    /// <param name="isHit">Whether the target is hit.</param>
    [TestCase(9, (byte)109, (byte)5, 0, true)]
    [TestCase(9, (byte)110, (byte)5, 0, false)]
    [TestCase(9, (byte)103, (byte)6, 0, false)]
    [TestCase(9, (byte)103, (byte)5, 10, true)]
    [TestCase(9, (byte)103, (byte)5, 11, false)]
    [TestCase(8, (byte)103, (byte)5, 0, false)]
    public async Task NamedAsync(int skill, byte x, byte counter, int seconds, bool isHit)
    {
        this.LearnExact(9, SkillType.AreaSkillExplicitHits);
        this.LearnExact(8, SkillType.AreaSkillExplicitHits);
        var target = await this.SpawnAsync(x, 100).ConfigureAwait(false);
        Assert.That(this.Player.SkillHitValidator.TryRegisterAnimation((ushort)skill, 5), Is.True);
        await Action.AttackAsync(this.Player, 0, (ushort)skill, new(103, 100), 0).ConfigureAwait(false);
        Assert.That((this.Player.SkillHitValidator.LastRegisteredSkillId, this.Player.SkillHitValidator.TryRegisterAnimation((ushort)skill, 5)), Is.EqualTo(((ushort)skill, false)));
        this.World.Clock.Shift += TimeSpan.FromSeconds(seconds);
        await new AreaSkillHitAction().AttackTargetAsync(this.Player, target, this.Player.SkillList!.GetSkill(9)!, counter).ConfigureAwait(false);
        Assert.That(Lost(target) > 0, Is.EqualTo(isHit));
    }

    /// <summary>A use without a number only takes hits with the number 0, and only a skill for named targets does so.</summary>
    [TestCase(SkillType.AreaSkillExplicitHits, (byte)0, true)]
    [TestCase(SkillType.AreaSkillExplicitHits, (byte)1, false)]
    [TestCase(SkillType.AreaSkillAutomaticHits, (byte)0, false)]
    public async Task NamedWithoutNumberAsync(SkillType type, byte counter, bool isHit)
    {
        this.LearnExact(9, type);
        var target = await this.SpawnAsync(103, 100).ConfigureAwait(false);
        this.Player.SkillHitValidator.RegisterArea(9, new(103, 100), 6);
        await new AreaSkillHitAction().AttackTargetAsync(this.Player, target, this.Player.SkillList!.GetSkill(9)!, counter).ConfigureAwait(false);
        Assert.That(Lost(target) > 0, Is.EqualTo(isHit));
    }

    /// <summary>A target near the player can't be named, if the skill was aimed at another place.</summary>
    [Test]
    public async Task NamedNearPlayerAsync()
    {
        this.LearnExact(9, SkillType.AreaSkillExplicitHits);
        var (near, far) = (await this.SpawnAsync(112, 100).ConfigureAwait(false), await this.SpawnAsync(99, 100).ConfigureAwait(false));
        await Action.AttackAsync(this.Player, 0, 9, new(106, 100), 0).ConfigureAwait(false);
        foreach (var target in new[] { near, far })
        {
            await new AreaSkillHitAction().AttackTargetAsync(this.Player, target, this.Player.SkillList!.GetSkill(9)!).ConfigureAwait(false);
        }

        Assert.That((Hits(near), Hits(far)), Is.EqualTo((1, 0)));
    }

    /// <summary>The uses are counted from 1 to 50, for all skills together. The first number can be any, and 0 isn't counted.</summary>
    [Test]
    public void CountedUses()
    {
        var validator = new SkillHitValidator(this.World.Clock);
        bool[] results =
        [
            validator.TryRegisterAnimation(20, 51),
            validator.TryRegisterAnimation(20, 0),
            validator.TryRegisterAnimation(20, 49),
            validator.TryRegisterAnimation(20, 49),
            validator.TryRegisterAnimation(20, 0),
            validator.TryRegisterAnimation(21, 50),
            validator.TryRegisterAnimation(20, 51),
            validator.TryRegisterAnimation(20, 1),
        ];
        Assert.That(results, Is.EqualTo(new[] { false, true, true, false, true, true, false, true }));
        validator.IncreaseCounterAfterHit();
        Assert.That((validator.TryRegisterAnimation(20, 2), validator.TryRegisterAnimation(20, 3)), Is.EqualTo((false, true)));
        Assert.That((validator.IsHitValid(20, 49), validator.IsHitValid(21, 49)), Is.EqualTo((SkillHitState.Valid, SkillHitState.Unknown)));
        this.World.Clock.Shift += TimeSpan.FromSeconds(10);
        Assert.That(validator.IsHitValid(20, 3), Is.EqualTo(SkillHitState.Valid));
        this.World.Clock.Shift += TimeSpan.FromSeconds(1);
        Assert.That(validator.IsHitValid(20, 3), Is.EqualTo(SkillHitState.TooOld));
    }

    /// <summary>A packet with hits which comes again within a second is dropped.</summary>
    [Test]
    public void RepeatedHits()
    {
        var validator = new SkillHitValidator(this.World.Clock);
        bool[] results = [validator.IsHitCounterValid(9, 1, 7), validator.IsHitCounterValid(9, 1, 7), validator.IsHitCounterValid(9, 1, 8), validator.IsHitCounterValid(9, 2, 7), validator.IsHitCounterValid(8, 1, 7)];
        Assert.That(results, Is.EqualTo(new[] { true, false, true, true, true }));
        this.World.Clock.Shift += TimeSpan.FromMilliseconds(999);
        Assert.That(validator.IsHitCounterValid(9, 1, 7), Is.False);
        this.World.Clock.Shift += TimeSpan.FromMilliseconds(1);
        Assert.That(validator.IsHitCounterValid(9, 1, 7), Is.True);
    }

    /// <summary>Some skills count in their own way.</summary>
    /// <param name="skill">The number of the skill.</param>
    /// <param name="isZeroCounted">Whether a use with the number 0 counts.</param>
    /// <param name="isLast">Whether a hit with the number 0 belongs to the last use.</param>
    [TestCase((ushort)8, true, true)]
    [TestCase((ushort)9, true, false)]
    [TestCase((ushort)235, false, true)]
    [TestCase((ushort)20, false, false)]
    public void OwnCounters(ushort skill, bool isZeroCounted, bool isLast)
    {
        var plugIns = this.World.PlugInManager;
        plugIns.RegisterPlugIn<ISkillAnimationCounterStrategy, TwisterAnimationCounterStrategy>();
        plugIns.RegisterPlugIn<ISkillAnimationCounterStrategy, EvilSpiritAnimationCounterStrategy>();
        plugIns.RegisterPlugIn<ISkillAnimationCounterStrategy, MultiShotAnimationCounterStrategy>();
        var validator = this.Player.SkillHitValidator;
        Assert.That(validator.TryRegisterAnimation(skill, 5), Is.True);
        Assert.That(validator.IsHitValid(skill, 0), Is.EqualTo(isLast ? SkillHitState.Valid : SkillHitState.Unknown));
        Assert.That(validator.TryRegisterAnimation(skill, 0), Is.EqualTo(!isZeroCounted));
    }

    /// <summary>A skill can reach less far around its place than the player can aim.</summary>
    [Test]
    public async Task ImplicitRangeAsync()
    {
        this.LearnExact(9, SkillType.AreaSkillAutomaticHits, 6).ImplicitTargetRange = 2;
        var (near, far) = (await this.SpawnAsync(105, 100).ConfigureAwait(false), await this.SpawnAsync(106, 100).ConfigureAwait(false));
        await Action.AttackAsync(this.Player, 0, 9, new(103, 100), 0).ConfigureAwait(false);
        Assert.That((Hits(near), Hits(far)), Is.EqualTo((1, 0)));
    }

    /// <summary>What follows a hit of some skills.</summary>
    /// <param name="skill">The number of the skill.</param>
    /// <param name="distance">How far the target is pushed.</param>
    [TestCase((short)62, 3)]
    [TestCase((short)225, 2)]
    [TestCase((short)332, 2)]
    [TestCase((short)9, 0)]
    public async Task PushAsync(short skill, int distance)
    {
        this.RegisterPlugIns();
        if (skill == 62)
        {
            var kind = this.Kind(EquipmentSlots.PetSlot);
            (kind.Group, kind.Number, kind.Durability) = (13, 4, 100);
            await this.AddAsync(EquipmentSlots.PetSlot, kind, 100).ConfigureAwait(false);
        }

        this.LearnExact(skill, SkillType.AreaSkillAutomaticHits);
        this.Add(Stats.MasteryMoveTargetChance, 1);
        var target = await this.SpawnAsync(102, 100).ConfigureAwait(false);
        await Action.AttackAsync(this.Player, 0, (ushort)skill, new(102, 100), 0).ConfigureAwait(false);
        Assert.That(target.Position, Is.EqualTo(new Point((byte)(102 + distance), 100)));
        if (skill is 225 or 332)
        {
            Assert.That(Lost(target), Is.GreaterThan(0));
        }
    }

    /// <summary>SKILL-CHAIN-LIGHTNING-001 of the vectors: the whole damage, then 70 and 50 percent, 300 ms apart.</summary>
    [Test]
    public async Task ChainLightningAsync()
    {
        this.RegisterPlugIns();
        this.LearnExact(215, SkillType.AreaSkillExplicitTarget);
        var targets = new List<Monster>();
        for (byte x = 102; x < 106; x++)
        {
            targets.Add(await this.SpawnAsync(x, 100).ConfigureAwait(false));
        }

        await Action.AttackAsync(this.Player, targets[0].Id, 215, new(102, 100), 0).ConfigureAwait(false);
        Assert.That(this.Views.TakeLog(), Does.Contain("me lightning on 3"));
        Assert.That(targets.Select(x => Lost(x) > 0), Is.EqualTo(new[] { true, false, false, false }));
        foreach (var count in new[] { 2, 3 })
        {
            Assert.That(() => this.World.Clock.RunningDelays, Is.GreaterThan(0).After(1000, 5));
            this.World.Clock.Advance(300);
            Assert.That(() => targets.Count(x => Lost(x) > 0), Is.EqualTo(count).After(1000, 5));
        }

        await this.WaitAsync(1).ConfigureAwait(false);
        Assert.That(targets.Select(Lost), Is.EqualTo(new[] { 100f, 70, 50, 0 }));
    }

    /// <summary>Two skills also hit up to seven others within three tiles.</summary>
    /// <param name="skill">The number of the skill.</param>
    [TestCase((short)264)]
    [TestCase((short)270)]
    public async Task DragonRoarAsync(short skill)
    {
        this.RegisterPlugIns();
        this.LearnExact(skill, SkillType.AreaSkillExplicitTarget);
        var target = await this.SpawnAsync(102, 100).ConfigureAwait(false);
        var others = new List<Monster>();
        for (byte y = 94; y < 104; y++)
        {
            others.Add(await this.SpawnAsync(103, y).ConfigureAwait(false));
        }

        await Action.AttackAsync(this.Player, target.Id, (ushort)skill, new(102, 100), 0).ConfigureAwait(false);
        Assert.That((Hits(target), others.Sum(Hits)), Is.EqualTo((1, others.Count(x => x.Position.EuclideanDistanceTo(target.Position) <= 3))));
    }

    /// <summary>Drain Life heals the player.</summary>
    /// <param name="isPlayer">Whether the target is a player.</param>
    [TestCase(true)]
    [TestCase(false)]
    public async Task DrainLifeAsync(bool isPlayer)
    {
        this.RegisterPlugIns();
        this.LearnExact(214, SkillType.AreaSkillExplicitTarget);
        this.Add(Stats.DrainLifeStrBonusHealing, 7);
        this.Player.Attributes![Stats.CurrentHealth] = 100;
        this.Add(Stats.TotalEnergy, 345 - this.Player.Attributes[Stats.TotalEnergy]);
        var (other, _) = await this.EnterAsync("B", 102, 100).ConfigureAwait(false);
        await using var gone = other.ConfigureAwait(false);
        other.Attributes![Stats.CurrentHealth] = 1000;
        IAttackable target = isPlayer ? other : await this.SpawnAsync(102, 101).ConfigureAwait(false);
        await Action.AttackAsync(this.Player, target.Id, 214, new(102, 100), 0).ConfigureAwait(false);
        var damage = 1000 - other.Attributes[Stats.CurrentHealth];
        Assert.That(damage > 0, Is.EqualTo(isPlayer));
        Assert.That(this.Player.Attributes[Stats.CurrentHealth], Is.EqualTo(isPlayer ? 100 + 7 + 15 + (damage / 10) : 100 + 7 + 23 + 4).Within(1));
    }

    /// <summary>Fire Scream explodes in about three of ten hits, with a tenth of the damage, and more with its mastery.</summary>
    /// <param name="skill">The number of the skill.</param>
    [TestCase((short)78)]
    [TestCase((short)520)]
    public async Task FireScreamAsync(short skill)
    {
        this.RegisterPlugIns();
        var learned = this.LearnExact(skill, SkillType.AreaSkillExplicitTarget, mana: 0);
        if (skill == 520)
        {
            learned.MasterDefinition = new Model.MasterSkillDefinition { Id = Guid.NewGuid(), ValueFormula = "level", MaximumLevel = 20, ReplacedSkill = this.LearnExact(78, SkillType.AreaSkillExplicitTarget) };
            this.Player.SkillList!.GetSkill(520)!.Level = 3;
        }

        var (target, near, far) = (await this.SpawnAsync(102, 100, 1000000).ConfigureAwait(false), await this.SpawnAsync(104, 100, 1000000).ConfigureAwait(false), await this.SpawnAsync(105, 100, 1000000).ConfigureAwait(false));
        var losses = new List<float>();
        for (var i = 0; i < 300; i++)
        {
            var before = Lost(near);
            await Action.AttackAsync(this.Player, target.Id, (ushort)skill, new(102, 100), 0).ConfigureAwait(false);
            losses.Add(Lost(near) - before);
        }

        var explosions = losses.Where(x => x > 0).ToList();
        Assert.That(explosions.Count / 300.0, Is.EqualTo(0.3).Within(0.1));
        Assert.That(explosions, skill == 520 ? Has.All.InRange(43, 63) : Has.All.EqualTo(10));
        Assert.That((Lost(target) % 100, Lost(far)), Is.EqualTo((0f, 0f)));
        Assert.That(Lost(target), Is.GreaterThanOrEqualTo(30000));
    }

    /// <summary>The rage fighter gets a list of up to five targets, which it can hit then.</summary>
    /// <param name="obstacle">What is wrong.</param>
    /// <param name="expected">The number of targets, or -1 without an answer.</param>
    [TestCase(null, 4)]
    [TestCase("no target", 5)]
    [TestCase("far target", 5)]
    [TestCase("mana", -1)]
    [TestCase("safe", -1)]
    [TestCase("unknown", -1)]
    public async Task RageAsync(string? obstacle, int expected)
    {
        this.LearnExact(260, SkillType.AreaSkillExplicitHits, 3, obstacle == "mana" ? 101 : 10);
        this.World.FirstMap.Terrain.SafezoneMap[100, 100] = obstacle == "safe";
        var targets = new List<Monster>();
        for (byte y = 97; y < 104; y++)
        {
            targets.Add(await this.SpawnAsync(102, y).ConfigureAwait(false));
        }

        var far = await this.SpawnAsync(110, 100).ConfigureAwait(false);
        var named = obstacle switch { "no target" => (ushort)0, "far target" => far.Id, _ => targets[0].Id };
        await new RageSkillAttackAction().AttackAsync(this.Player, named, (ushort)(obstacle == "unknown" ? 261 : 260)).ConfigureAwait(false);
        var answer = this.TakeUses().SingleOrDefault()?.Split(' ')[3..];
        Assert.That((answer?.Length ?? -1, this.Mana()), Is.EqualTo((expected, expected < 0 ? 100f : 90f)));
        if (answer is not null)
        {
            Assert.That(answer, Does.Not.Contain(far.Id.ToString()));
            Assert.That(answer[0], Is.EqualTo((obstacle is null ? targets[0] : targets[3]).Id.ToString()));
            await new AreaSkillHitAction().AttackTargetAsync(this.Player, targets[1], this.Player.SkillList!.GetSkill(260)!).ConfigureAwait(false);
            Assert.That(Lost(targets[1]), Is.GreaterThan(0));
        }
    }

    private static string Names(params (string Name, Monster Monster)[] monsters) => string.Join(' ', monsters.Where(x => Lost(x.Monster) > 0).Select(x => x.Name));

    private static int Hits(Monster monster) => (int)Lost(monster) / 100;

    /// <summary>Lets the player learn a skill of which each hit does exactly 100 damage.</summary>
    private Model.Skill LearnExact(short number, SkillType type, short range = 4, int mana = 10)
    {
        var skill = this.Learn(number, type, range, mana);
        skill.AttackDamage = 1;
        this.Add(Stats.SkillMultiplier, 100 - this.Player.Attributes![Stats.SkillMultiplier]);
        return skill;
    }

    private void RegisterPlugIns()
    {
        var plugIns = this.World.PlugInManager;
        plugIns.RegisterPlugIn<IAreaSkillPlugIn, EarthShakeSkillPlugIn>();
        plugIns.RegisterPlugIn<IAreaSkillPlugIn, PollutionSkillPlugIn>();
        plugIns.RegisterPlugIn<IAreaSkillPlugIn, TwistingSlashMasterySkillPlugIn>();
        plugIns.RegisterPlugIn<IAreaSkillPlugIn, ChainLightningSkillPlugIn>();
        plugIns.RegisterPlugIn<IAreaSkillPlugIn, DragonRoarSkillPlugIn>();
        plugIns.RegisterPlugIn<IAreaSkillPlugIn, PhoenixShotSkillPlugIn>();
        plugIns.RegisterPlugIn<IAreaSkillPlugIn, DrainLifeSkillPlugIn>();
        plugIns.RegisterPlugIn<IAreaSkillPlugIn, FireScreamSkillPlugIn>();
    }

    [Guid("6E0F3C2B-51E5-4C38-9B43-0B0C1B8A7C11")]
    [PlugIn]
    private sealed class OnlyFarTargets : IAreaSkillTargetFilter
    {
        public short Key => 9;

        public bool IsTargetWithinBounds(ILocateable attacker, ILocateable target, Point targetAreaCenter, byte rotation)
            => target.Position.X - attacker.Position.X > 2 && targetAreaCenter == new Point(102, 100) && rotation == 7;
    }
}
