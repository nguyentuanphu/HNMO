// <copyright file="SelupanIntelligenceTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.Raklion;

using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.Raklion;
using HNMO.GameLogic.Tests.Players;
using HNMO.Pathfinding;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests for how Selupan and the Iron Knights fight. Selupan stands at 100/100.</summary>
[TestFixture]
internal class SelupanIntelligenceTests : RaklionTestBase, ISelupanEvent
{
    /// <summary>The health of a player who comes.</summary>
    private const float Health = 50;

    private readonly List<int> _patterns = [];
    private readonly TestRandom _random = new();
    private int _summons;

    /// <inheritdoc />
    public bool IsHelperMissing { get; private set; }

    /// <inheritdoc />
    public ValueTask SummonAsync()
    {
        this._summons++;
        return default;
    }

    /// <inheritdoc />
    public ValueTask ShowPatternAsync(int pattern)
    {
        this._patterns.Add(pattern);
        return default;
    }

    /// <summary>Forgets what was before.</summary>
    [SetUp]
    public void SetUpSelupan()
    {
        this._patterns.Clear();
        this._summons = 0;
        this.IsHelperMissing = false;
        this.World.HasStoredStates = false;
        this._random.Draw = (min, _) => min;
        foreach (var number in new short[] { 250, 251, 252, 253 })
        {
            this.World.Configuration.Skills.Add(new Model.Skill { Id = Guid.NewGuid(), Number = number, DamageType = DamageType.Physical });
        }
    }

    /// <summary>RSS-29: with less health its damage grows by 300 for each level, and the state is told once.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task BerserkAsync()
    {
        var (player, _) = await this.ComeAsync(x: 120, y: 100).ConfigureAwait(false);
        var (selupan, intelligence) = await this.MakeAsync().ConfigureAwait(false);
        var damages = new List<float>();
        foreach (var health in new[] { 100, 80, 60, 50, 40, 20, 10 })
        {
            await selupan.TakeHitAsync(new HitResult(new HitInfo((uint)(selupan.CurrentHealth - (health * 10)), 0, 0)), player).ConfigureAwait(false);
            Assert.That(await intelligence.ActAsync().ConfigureAwait(false), Is.EqualTo(TimeSpan.FromMilliseconds(1500)));
            await intelligence.ActAsync().ConfigureAwait(false);
            Assert.That(selupan.Attributes[Stats.MinimumPhysBaseDmg], Is.EqualTo(selupan.Attributes[Stats.MaximumPhysBaseDmg]));
            damages.Add(selupan.Attributes[Stats.MinimumPhysBaseDmg]);
        }

        Assert.That(this._patterns, Is.EqualTo(new[] { 1, 2, 3, 4, 5, 6, 7 }));
        Assert.That(damages, Is.EqualTo(new[] { 10, 310, 610, 610, 910, 1210, 1210 }));

        // It goes back after healing.
        selupan.Heal(500);
        await intelligence.ActAsync().ConfigureAwait(false);
        Assert.That((this._patterns[^1], selupan.Attributes[Stats.MinimumPhysBaseDmg], selupan.Attributes[Stats.MaximumPhysBaseDmg]), Is.EqualTo((3, 610, 610)));
        selupan.Heal(1000);
        await intelligence.ActAsync().ConfigureAwait(false);
        Assert.That((this._patterns[^1], selupan.Attributes[Stats.MinimumPhysBaseDmg], this._patterns.Count), Is.EqualTo((1, 10, 9)));
    }

    /// <summary>The first step is always the fall, even if nobody is there. Pattern 1 begins after it.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task FirstStepAsync()
    {
        var (_, views) = await this.ComeAsync(x: 112, y: 100).ConfigureAwait(false);
        var (selupan, intelligence) = await this.MakeAsync(hasFallen: false).ConfigureAwait(false);
        Assert.That((selupan.Attributes[Stats.MinimumPhysBaseDmg], selupan.Attributes[Stats.MaximumPhysBaseDmg]), Is.EqualTo((10, 10)));
        var stun = new AttributeSystem.ConstantElement(1);
        selupan.Attributes.AddElement(stun, Stats.IsStunned);
        await intelligence.ActAsync().ConfigureAwait(false);
        Assert.That((this._patterns, Skills(views)), Is.EqualTo((Array.Empty<int>(), Array.Empty<string>())));
        selupan.Attributes.RemoveElement(stun, Stats.IsStunned);
        Assert.That(await intelligence.ActAsync().ConfigureAwait(false), Is.EqualTo(TimeSpan.FromMilliseconds(1500)));
        Assert.That((this._patterns, Skills(views)), Is.EqualTo((new[] { 1 }, new[] { "selupan uses Fall" })));
        await intelligence.ActAsync().ConfigureAwait(false);
        Assert.That((this._patterns.Count, Skills(views)), Is.EqualTo((1, Array.Empty<string>())));
    }

    /// <summary>One point of health can be all of it.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task OnePointAsync()
    {
        await this.ComeAsync(x: 120, y: 100).ConfigureAwait(false);
        await this.MakeAsync(1).ConfigureAwait(false);
        Assert.That(this._patterns, Is.EqualTo(new[] { 1 }));
    }

    /// <summary>It can lose several patterns at once.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task SkipPatternsAsync()
    {
        var (player, _) = await this.ComeAsync().ConfigureAwait(false);
        var (selupan, intelligence) = await this.MakeAsync().ConfigureAwait(false);
        await selupan.TakeHitAsync(new HitResult(new HitInfo(700, 0, 0)), player).ConfigureAwait(false);
        await intelligence.ActAsync().ConfigureAwait(false);
        Assert.That((this._patterns[^1], selupan.Attributes[Stats.MinimumPhysBaseDmg]), Is.EqualTo((5, 910)));
    }

    /// <summary>It uses a drawn skill when a target is there and it can act.</summary>
    /// <param name="column">Where the player stands.</param>
    /// <param name="state">What keeps Selupan from acting: 1 stunned, 2 asleep, 3 frozen.</param>
    /// <param name="expected">The skill.</param>
    /// <returns>The task.</returns>
    [TestCase(110, 0, "selupan uses IceStorm on me")]
    [TestCase(111, 0, null)]
    [TestCase(110, 1, null)]
    [TestCase(110, 2, null)]
    [TestCase(110, 3, null)]
    public async Task ActAsync(byte column, int state, string? expected)
    {
        var (player, views) = await this.ComeAsync(x: column, y: 100).ConfigureAwait(false);
        var (selupan, intelligence) = await this.MakeAsync().ConfigureAwait(false);
        if (state > 0)
        {
            selupan.Attributes.AddElement(new AttributeSystem.ConstantElement(1), new[] { Stats.IsStunned, Stats.IsAsleep, Stats.IsFrozen }[state - 1]);
        }

        this._random.Draw = (_, max) => max == 11 ? 3 : 0;
        await selupan.TakeHitAsync(new HitResult(new HitInfo(1, 0, 0)), player).ConfigureAwait(false);
        await intelligence.ActAsync().ConfigureAwait(false);
        Assert.That(Skills(views).FirstOrDefault(), Is.EqualTo(expected));
        Assert.That(this._patterns, Is.EqualTo(new[] { 1 }));
    }

    /// <summary>Each skill is drawn by its weight, but only if it's useful now.</summary>
    /// <param name="damage">The lost health of 1000.</param>
    /// <param name="isMissing">Whether a helper is missing.</param>
    /// <param name="isInvincible">Whether Selupan is already invincible.</param>
    /// <param name="total">The sum of the weights.</param>
    /// <param name="skills">The skills in their order.</param>
    /// <returns>The task.</returns>
    [TestCase(0, true, false, 11, "Poison Poison Poison IceStorm IceStorm IceStorm IceStrike IceStrike IceStrike Teleport Teleport")]
    [TestCase(200, true, false, 13, "Poison Poison Poison IceStorm IceStorm IceStorm IceStrike IceStrike IceStrike Teleport Teleport Freeze Freeze")]
    [TestCase(500, true, false, 15, "Heal Heal")]
    [TestCase(600, false, false, 15, "Heal Heal")]
    [TestCase(600, true, false, 17, "Heal Heal Summon Summon")]
    [TestCase(900, true, false, 19, "Heal Heal Summon Summon Invincibility Invincibility")]
    [TestCase(900, true, true, 17, "Heal Heal Summon Summon")]
    [TestCase(900, false, true, 15, "Heal Heal")]
    public async Task DrawAsync(int damage, bool isMissing, bool isInvincible, int total, string skills)
    {
        var (player, views) = await this.ComeAsync(x: 110, y: 100).ConfigureAwait(false);
        var (selupan, intelligence) = await this.MakeAsync().ConfigureAwait(false);
        this.IsHelperMissing = isMissing;
        this.Settings.BerserkDamagePerLevel = 0;
        await selupan.TakeHitAsync(new HitResult(new HitInfo((uint)damage, 0, 0)), player).ConfigureAwait(false);
        var expected = skills.Split(' ');
        for (var i = 0; i < expected.Length; i++)
        {
            if (isInvincible)
            {
                await intelligence.UseAsync(SelupanSkill.Invincibility, null).ConfigureAwait(false);
                views.TakeLog();
            }

            var ranges = new List<int>();
            this._random.Draw = (min, max) =>
            {
                ranges.Add(max - min);
                return ranges.Count == 1 ? total - expected.Length + i : min;
            };
            await intelligence.ActAsync().ConfigureAwait(false);
            Assert.That((ranges[0], Skills(views).Single().Split(' ')[2]), Is.EqualTo((total, expected[i])));
            await player.MoveAsync(new(110, 100)).ConfigureAwait(false);
            player.Attributes![Stats.CurrentHealth] = 100;
            this.World.Clock.Advance(damage == 900 ? 10_000 : 0);
            if (selupan.CurrentHealth > 1000 - damage)
            {
                await selupan.TakeHitAsync(new HitResult(new HitInfo((uint)(selupan.CurrentHealth - 1000 + damage), 0, 0)), player).ConfigureAwait(false);
            }
        }
    }

    /// <summary>The last attacker is the target, if it's still valid. Otherwise it's the nearest valid one.</summary>
    /// <param name="lastColumn">Where the last attacker stands.</param>
    /// <param name="change">What happens to it: 1 it becomes invisible, 2 it dies, 3 it stands in the safe zone, 4 it goes away.</param>
    /// <param name="isLast">Whether it's the target.</param>
    /// <returns>The task.</returns>
    [TestCase(109, 0, true)]
    [TestCase(110, 0, true)]
    [TestCase(111, 0, false)]
    [TestCase(109, 1, false)]
    [TestCase(109, 2, false)]
    [TestCase(109, 3, false)]
    [TestCase(109, 4, false)]
    public async Task TargetAsync(byte lastColumn, int change, bool isLast)
    {
        this.EventMap.TerrainData![3 + (103 * 256) + 109] = 1;
        await this.ComeAsync("Far", 106, 100).ConfigureAwait(false);
        var (_, nearViews) = await this.ComeAsync("Near", 104, 100).ConfigureAwait(false);
        var (last, lastViews) = await this.ComeAsync("Last", lastColumn, 100).ConfigureAwait(false);
        var (selupan, intelligence) = await this.MakeAsync().ConfigureAwait(false);
        await selupan.TakeHitAsync(new HitResult(new HitInfo(1, 0, 0)), last).ConfigureAwait(false);
        switch (change)
        {
            case 1:
                last.Attributes!.AddElement(new AttributeSystem.ConstantElement(1), Stats.IsInvisible);
                break;
            case 2:
                await last.TakeHitAsync(new HitResult(new HitInfo(100_000, 0, 0)), selupan).ConfigureAwait(false);
                break;
            case 3:
                await last.MoveAsync(new(109, 103)).ConfigureAwait(false);
                break;
            case 4:
                await last.RemoveFromGameAsync().ConfigureAwait(false);
                break;
            default:
                // It stays.
                break;
        }

        await intelligence.ActAsync().ConfigureAwait(false);
        Assert.That(Skills(isLast ? lastViews : nearViews).Single(), Is.EqualTo("selupan uses Poison on me"));
    }

    /// <summary>A summoned monster can be the target, but the monsters of the event can't.</summary>
    /// <param name="isSummoned">Whether a player has summoned it.</param>
    /// <returns>The task.</returns>
    [TestCase(true)]
    [TestCase(false)]
    public async Task SummonedTargetAsync(bool isSummoned)
    {
        var (player, views) = await this.ComeAsync(x: 105, y: 100).ConfigureAwait(false);
        var (_, intelligence) = await this.MakeAsync().ConfigureAwait(false);
        var kind = this.Kind(100);
        var pet = new Monster(Area(kind, this.EventMap, new(101, 100)), kind, player.CurrentMap!, RealmKind.SeasonSix, null, this.World.Clock, this._random) { SummonedBy = isSummoned ? player : null };
        await pet.SpawnAsync().ConfigureAwait(false);
        await intelligence.ActAsync().ConfigureAwait(false);
        Assert.That(Skills(views).Single(), Is.EqualTo($"selupan uses Poison on {(isSummoned ? "other" : "me")}"));
    }

    /// <summary>The area skills hit the players around the target who are in the attack range, and the strike of ice pushes some of them away from Selupan. RSS-31.</summary>
    /// <param name="skill">The skill.</param>
    /// <param name="targetColumn">Where the target stands.</param>
    /// <param name="column">Where the player stands.</param>
    /// <param name="characterClass">The class of the player.</param>
    /// <param name="isHit">Whether it's hit.</param>
    /// <param name="push">How far it's pushed.</param>
    /// <returns>The task.</returns>
    [TestCase(SelupanSkill.IceStrike, 101, 107, 17, true, 10)]
    [TestCase(SelupanSkill.IceStrike, 101, 107, 1, true, 2)]
    [TestCase(SelupanSkill.IceStrike, 101, 108, 17, false, 0)]
    [TestCase(SelupanSkill.Poison, 104, 110, 17, true, 0)]
    [TestCase(SelupanSkill.Poison, 106, 111, 17, false, 0)]
    [TestCase(SelupanSkill.Poison, 103, 110, 17, false, 0)]
    [TestCase(SelupanSkill.IceStorm, 104, 110, 17, true, 0)]
    [TestCase(SelupanSkill.IceStorm, 103, 110, 17, false, 0)]
    public async Task HitAreaAsync(SelupanSkill skill, byte targetColumn, byte column, byte characterClass, bool isHit, int push)
    {
        this.World.Class.Number = characterClass;
        var (target, _) = await this.ComeAsync("Target", targetColumn, 100).ConfigureAwait(false);
        var (player, views) = await this.ComeAsync(x: column, y: 100).ConfigureAwait(false);
        var (_, intelligence) = await this.MakeAsync().ConfigureAwait(false);
        await intelligence.UseAsync(skill, target).ConfigureAwait(false);
        Assert.That(Skills(views), Is.EqualTo(new[] { $"selupan uses {skill} on other" }));
        Assert.That((player.Attributes![Stats.CurrentHealth] < Health, player.Position), Is.EqualTo((isHit, new Point((byte)(column + push), 100))));
        Assert.That(target.Attributes![Stats.CurrentHealth], Is.LessThan(Health));
        await intelligence.UseAsync(skill, null).ConfigureAwait(false);
        Assert.That(Skills(views), Is.Empty);
    }

    /// <summary>The fall hits everybody closer than 4 tiles.</summary>
    /// <param name="distance">How far the player is away.</param>
    /// <param name="characterClass">The class of the player.</param>
    /// <param name="isHit">Whether it's hit.</param>
    /// <param name="push">How far it's pushed.</param>
    /// <returns>The task.</returns>
    [TestCase(3, 4, true, 4)]
    [TestCase(3, 1, true, 2)]
    [TestCase(4, 4, false, 0)]
    public async Task FallAsync(byte distance, byte characterClass, bool isHit, int push)
    {
        this.World.Class.Number = characterClass;
        var (player, views) = await this.ComeAsync(x: (byte)(100 + distance), y: 100).ConfigureAwait(false);
        var (_, intelligence) = await this.MakeAsync().ConfigureAwait(false);
        await intelligence.UseAsync(SelupanSkill.Fall, null).ConfigureAwait(false);
        Assert.That(Skills(views), Is.EqualTo(new[] { "selupan uses Fall" }));
        Assert.That((player.Attributes![Stats.CurrentHealth] < Health, player.Position), Is.EqualTo((isHit, new Point((byte)(100 + distance + push), 100))));
    }

    /// <summary>A push can also be one tile far.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ShortPushAsync()
    {
        this.World.Class.Number = 4;
        this.Settings.FallPushDistance = 1;
        var (player, _) = await this.ComeAsync(x: 103, y: 100).ConfigureAwait(false);
        var (_, intelligence) = await this.MakeAsync().ConfigureAwait(false);
        await intelligence.UseAsync(SelupanSkill.Fall, null).ConfigureAwait(false);
        Assert.That(player.Position, Is.EqualTo(new Point(104, 100)));
    }

    /// <summary>The higher one of the factor of the skill and that of Selupan counts. Without the skill in the data it's the usual damage.</summary>
    /// <param name="skill">The skill.</param>
    /// <param name="own">The factor of Selupan.</param>
    /// <param name="isStored">Whether the skill is in the data.</param>
    /// <param name="damage">The damage. The usual one is 10.</param>
    /// <returns>The task.</returns>
    [TestCase(SelupanSkill.Poison, 2, true, 20)]
    [TestCase(SelupanSkill.IceStorm, 2, true, 22)]
    [TestCase(SelupanSkill.IceStrike, 2, true, 23)]
    [TestCase(SelupanSkill.Fall, 2, true, 25)]
    [TestCase(SelupanSkill.Poison, 3, true, 30)]
    [TestCase(SelupanSkill.Fall, 2, false, 10)]
    [TestCase(SelupanSkill.Freeze, 2, true, 10)]
    public async Task FactorAsync(SelupanSkill skill, int own, bool isStored, int damage)
    {
        if (!isStored)
        {
            this.World.Configuration.Skills.Clear();
        }

        var (player, _) = await this.ComeAsync(x: 102, y: 100).ConfigureAwait(false);
        var (_, intelligence) = await this.MakeAsync(factor: own).ConfigureAwait(false);
        await intelligence.UseAsync(skill, player).ConfigureAwait(false);
        Assert.That(Health - player.Attributes![Stats.CurrentHealth], Is.EqualTo(damage));
    }

    /// <summary>A push ends before a wall and before the safe zone.</summary>
    /// <param name="tile">The kind of the tile four columns away from the player.</param>
    /// <param name="column">Where the player comes to.</param>
    /// <returns>The task.</returns>
    [TestCase(0, 112)]
    [TestCase(1, 105)]
    [TestCase(4, 105)]
    public async Task PushEndAsync(byte tile, byte column)
    {
        this.EventMap.TerrainData![3 + (100 * 256) + 106] = tile;
        this.World.Class.Number = 17;
        var (player, _) = await this.ComeAsync(x: 102, y: 100).ConfigureAwait(false);
        var (_, intelligence) = await this.MakeAsync().ConfigureAwait(false);
        await intelligence.UseAsync(SelupanSkill.IceStrike, player).ConfigureAwait(false);
        Assert.That(player.Position, Is.EqualTo(new Point(column, 100)));
    }

    /// <summary>Stunned and frozen players are hit, but not pushed.</summary>
    /// <param name="isStunned">Whether the player is stunned; else it's frozen.</param>
    /// <returns>The task.</returns>
    [TestCase(true)]
    [TestCase(false)]
    public async Task HeldPlayerAsync(bool isStunned)
    {
        this.World.Class.Number = 17;
        var (player, _) = await this.ComeAsync(x: 102, y: 100).ConfigureAwait(false);
        var (_, intelligence) = await this.MakeAsync().ConfigureAwait(false);
        player.Attributes!.AddElement(new AttributeSystem.ConstantElement(1), isStunned ? Stats.IsStunned : Stats.IsFrozen);
        await intelligence.UseAsync(SelupanSkill.IceStrike, player).ConfigureAwait(false);
        Assert.That((player.Attributes[Stats.CurrentHealth] < Health, player.Position), Is.EqualTo((true, new Point(102, 100))));
    }

    /// <summary>The dead aren't hit, nor pushed, nor frozen.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task DeadPlayerAsync()
    {
        var (player, _) = await this.ComeAsync(x: 102, y: 100).ConfigureAwait(false);
        var (selupan, intelligence) = await this.MakeAsync().ConfigureAwait(false);
        selupan.Attributes.AddElement(new AttributeSystem.ConstantElement(10_000), Stats.MinimumPhysBaseDmg);
        selupan.Attributes.AddElement(new AttributeSystem.ConstantElement(10_000), Stats.MaximumPhysBaseDmg);
        await intelligence.UseAsync(SelupanSkill.Freeze, player).ConfigureAwait(false);
        Assert.That((player.IsAlive, player.MagicEffectList!.HasEffect(61)), Is.EqualTo((false, false)));
        var death = player.LastDeath;
        await intelligence.UseAsync(SelupanSkill.IceStrike, player).ConfigureAwait(false);
        Assert.That((player.LastDeath, player.Position), Is.EqualTo((death, new Point(102, 100))));
    }

    /// <summary>Only the target is hit and stunned, for 5 seconds.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task FreezeAsync()
    {
        var (other, _) = await this.ComeAsync("Other", 102, 100).ConfigureAwait(false);
        var (player, views) = await this.ComeAsync(x: 101, y: 100).ConfigureAwait(false);
        var (_, intelligence) = await this.MakeAsync().ConfigureAwait(false);
        await intelligence.UseAsync(SelupanSkill.Freeze, player).ConfigureAwait(false);
        Assert.That(Skills(views), Is.EqualTo(new[] { "selupan uses Freeze on me" }));
        Assert.That((player.Attributes![Stats.IsStunned], player.HasEffect(61), player.Attributes[Stats.CurrentHealth] < Health), Is.EqualTo((1, true, true)));
        Assert.That((other.Attributes![Stats.IsStunned], other.Attributes[Stats.CurrentHealth]), Is.EqualTo((0, Health)));
        await this.PassAsync(4900, 7).ConfigureAwait(false);
        Assert.That(player.Attributes[Stats.IsStunned], Is.EqualTo(1));
        await this.PassAsync(200, 2).ConfigureAwait(false);
        await this.UntilAsync(() => player.Attributes[Stats.IsStunned] == 0).ConfigureAwait(false);
    }

    /// <summary>RSS-32: it heals a part of the health which it still has, rounded down.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task HealAsync()
    {
        var (player, _) = await this.ComeAsync().ConfigureAwait(false);
        var (selupan, intelligence) = await this.MakeAsync(1_200_000).ConfigureAwait(false);
        await selupan.TakeHitAsync(new HitResult(new HitInfo(720_000, 0, 0)), player).ConfigureAwait(false);
        await intelligence.UseAsync(SelupanSkill.Heal, null).ConfigureAwait(false);
        Assert.That(selupan.CurrentHealth, Is.EqualTo(504_000));
        await selupan.TakeHitAsync(new HitResult(new HitInfo(503_961, 0, 0)), player).ConfigureAwait(false);
        await intelligence.UseAsync(SelupanSkill.Heal, null).ConfigureAwait(false);
        Assert.That(selupan.CurrentHealth, Is.EqualTo(40));
    }

    /// <summary>It calls others, and for 10 seconds nobody can hurt it.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task SummonAndInvincibilityAsync()
    {
        var (player, _) = await this.ComeAsync().ConfigureAwait(false);
        var (selupan, intelligence) = await this.MakeAsync().ConfigureAwait(false);
        await intelligence.UseAsync(SelupanSkill.Summon, null).ConfigureAwait(false);
        Assert.That(this._summons, Is.EqualTo(1));
        await intelligence.UseAsync(SelupanSkill.Invincibility, null).ConfigureAwait(false);
        this.World.Clock.Advance(9_999);
        await selupan.TakeHitAsync(new HitResult(new HitInfo(100, 50, 0), false, 30), player).ConfigureAwait(false);
        Assert.That((selupan.CurrentHealth, selupan.Damages.Count), Is.EqualTo((1000, 0)));
        this.World.Clock.Advance(1);
        await selupan.TakeHitAsync(new HitResult(new HitInfo(100, 0, 0)), player).ConfigureAwait(false);
        Assert.That((selupan.CurrentHealth, this._summons), Is.EqualTo((900, 1)));
    }

    /// <summary>It goes diagonally to a free place 3 to 6 tiles away, half a second after the animations.</summary>
    /// <param name="distance">The first drawn distance.</param>
    /// <param name="right">Whether it goes to a higher column.</param>
    /// <param name="down">Whether it goes to a higher row.</param>
    /// <param name="x">Where it comes to.</param>
    /// <param name="y">The row.</param>
    /// <returns>The task.</returns>
    [TestCase(3, 1, 1, 103, 103)]
    [TestCase(6, 0, 1, 94, 106)]
    [TestCase(4, 1, 0, 104, 96)]
    [TestCase(5, 0, 0, 95, 95)]
    [TestCase(5, 1, 1, 97, 97)]
    [TestCase(4, 1, 1, 97, 97)]
    public async Task TeleportAsync(int distance, int right, int down, byte x, byte y)
    {
        // A wall at 105/105, and the safe zone at 104/104.
        this.EventMap.TerrainData![3 + (105 * 256) + 105] = 4;
        this.EventMap.TerrainData[3 + (104 * 256) + 104] = 1;
        var (_, views) = await this.ComeAsync(x: 102, y: 100).ConfigureAwait(false);
        var (selupan, intelligence) = await this.MakeAsync().ConfigureAwait(false);
        var draws = new Queue<int>([distance, right, down, 3, 0, 0]);
        this._random.Draw = (min, max) =>
        {
            Assert.That((min, max), Is.EqualTo(draws.Count % 3 == 0 ? (3, 7) : (0, 2)));
            return draws.Dequeue();
        };
        views.TakeLog();
        await intelligence.UseAsync(SelupanSkill.Teleport, null).ConfigureAwait(false);
        Assert.That(views.TakeLog(), Is.EqualTo(new[] { "selupan uses Teleport", "other uses 6 on other!" }));
        this.World.Clock.Advance(499);
        Assert.That(selupan.Position, Is.EqualTo(new Point(100, 100)));
        this.World.Clock.Advance(1);
        await this.UntilAsync(() => selupan.Position == new Point(x, y)).ConfigureAwait(false);
    }

    /// <summary>After 10 tries without a place it stays, and nothing is shown.</summary>
    /// <param name="edge">Where Selupan stands. The drawn places are outside of the map.</param>
    /// <param name="direction">The drawn direction.</param>
    /// <returns>The task.</returns>
    [TestCase(1, 0)]
    [TestCase(254, 1)]
    public async Task NoTeleportAsync(byte edge, int direction)
    {
        var (_, views) = await this.ComeAsync(x: edge, y: edge).ConfigureAwait(false);
        var (selupan, intelligence) = await this.MakeAsync(place: new(edge, edge)).ConfigureAwait(false);
        var draws = 0;
        this._random.Draw = (_, max) =>
        {
            draws++;
            return max == 7 ? 3 : direction;
        };
        await intelligence.UseAsync(SelupanSkill.Teleport, null).ConfigureAwait(false);
        Assert.That((draws, Skills(views), selupan.Position, this.World.Clock.IsWaiting(500)), Is.EqualTo((30, Array.Empty<string>(), new Point(edge, edge), false)));
    }

    /// <summary>A dead Selupan doesn't arrive.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task DeadTeleportAsync()
    {
        var (player, _) = await this.ComeAsync(x: 102, y: 100).ConfigureAwait(false);
        var (selupan, intelligence) = await this.MakeAsync().ConfigureAwait(false);
        this._random.Draw = (min, max) => max == 7 ? 3 : 1;
        await intelligence.UseAsync(SelupanSkill.Teleport, null).ConfigureAwait(false);
        await KillAsync(selupan, player).ConfigureAwait(false);
        await this.PassAsync(500, 2).ConfigureAwait(false);
        Assert.That(selupan.Position, Is.EqualTo(new Point(100, 100)));
    }

    /// <summary>An Iron Knight stabs in 31 of 100 cases, if it could, and hits either way.</summary>
    /// <param name="drawn">The drawn number.</param>
    /// <param name="stabs">Whether it stabs.</param>
    /// <param name="tile">A special tile: 1 for the safe zone, 4 for a wall.</param>
    /// <param name="chance">The setting.</param>
    /// <returns>The task.</returns>
    [TestCase(0, true)]
    [TestCase(29, true)]
    [TestCase(30, false)]
    [TestCase(99, false)]
    [TestCase(0, false, 4)]
    [TestCase(0, false, 1)]
    [TestCase(49, true, 0, 50)]
    [TestCase(0, true, 0, 1)]
    [TestCase(0, false, 0, 0)]
    [TestCase(99, true, 0, 100)]
    public async Task IronKnightAsync(int drawn, bool stabs, int tile = 0, int chance = 30)
    {
        // A wall between them, or the safe zone below the knight.
        this.EventMap.TerrainData![3 + (100 * 256) + (tile == 1 ? 100 : 101)] = (byte)tile;
        var (player, views) = await this.ComeAsync(x: 102, y: 100).ConfigureAwait(false);
        var map = player.CurrentMap!;
        this.Settings.IronKnightStabChance = chance;
        await this.UpdateAsync().ConfigureAwait(false);
        var kind = this.Kind(1000);
        kind.AttackRange = 2;
        IronKnightIntelligence? intelligence = null;
        var knight = new Monster(Area(kind, this.EventMap, new(100, 100)), kind, map, RealmKind.SeasonSix, x => intelligence = new(x), this.World.Clock, this._random);
        await knight.SpawnAsync().ConfigureAwait(false);
        this._random.Draw = (min, max) => max == 100 ? Math.Max(min, drawn) : min;
        var health = player.Attributes![Stats.CurrentHealth];
        views.TakeLog();
        await intelligence!.ActAsync().ConfigureAwait(false);
        await this.UntilAsync(() => player.Attributes[Stats.CurrentHealth] < health).ConfigureAwait(false);
        Assert.That((views.Lines.Contains("stab"), knight.Rotation), Is.EqualTo((stabs, new Point(100, 100).GetDirectionTo(new Point(102, 100)))));
    }

    /// <summary>The stored behaviour of an Iron Knight is found.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task StoredIronKnightAsync()
    {
        this.Spawn(Summoned, SpawnTrigger.Automatic);
        var kind = this.EventMap.MonsterSpawns.Single().MonsterDefinition!;
        kind.IntelligenceTypeName = "HNMO.GameLogic.NPC.IronKnightIntelligence";
        await this.ComeAsync().ConfigureAwait(false);
        Assert.That(this.World.Logger.Errors, Is.Empty);
    }

    private static Model.MonsterSpawnArea Area(MonsterDefinition kind, GameMapDefinition map, Point place)
        => new() { Id = Guid.NewGuid(), GameMap = map, MonsterDefinition = kind, X1 = place.X, X2 = place.X, Y1 = place.Y, Y2 = place.Y, Quantity = 1 };

    /// <summary>Takes the skills of Selupan which somebody has seen.</summary>
    private static string[] Skills(PlayerViews views) => [.. views.TakeLog().Where(x => x.StartsWith("selupan uses", StringComparison.Ordinal))];

    private Model.MonsterDefinition Kind(float health, float factor = 0)
    {
        var result = (Model.MonsterDefinition)NPC.MonsterAttributeTests.CreateDefinition(
            (Stats.MaximumHealth, health), (Stats.AttackRatePvm, 1000), (Stats.MinimumPhysBaseDmg, 10), (Stats.MaximumPhysBaseDmg, 10), (Stats.SkillMultiplier, factor));
        (result.Number, result.ObjectKind, result.ViewRange, result.AttackRange) = (Selupan, NpcObjectKind.Monster, 10, 10);
        (result.MoveDelay, result.AttackDelay, result.RespawnDelay) = (TimeSpan.FromHours(1), TimeSpan.FromHours(1), TimeSpan.FromHours(1));
        return result;
    }

    /// <summary>Makes Selupan, who only acts when the test wants it.</summary>
    private async Task<(Monster Selupan, SelupanIntelligence Intelligence)> MakeAsync(float health = 1000, Point? place = null, bool hasFallen = true, float factor = 0)
    {
        var map = (await this.Game.GetMapAsync(this.EventMap).ConfigureAwait(false))!;
        var kind = this.Kind(health, factor);
        SelupanIntelligence? intelligence = null;
        var selupan = new Monster(
            Area(kind, this.EventMap, place ?? new(100, 100)),
            kind,
            map,
            RealmKind.SeasonSix,
            x => intelligence = new(x, this.Settings, this.World.Clock, this.World.Configuration.Skills, this),
            this.World.Clock,
            this._random);
        await selupan.SpawnAsync().ConfigureAwait(false);
        if (hasFallen)
        {
            // The first step hits nobody here.
            var radius = this.Settings.FallRadius;
            this.Settings.FallRadius = 0;
            await intelligence!.ActAsync().ConfigureAwait(false);
            this.Settings.FallRadius = radius;
            foreach (var player in map.GetObjects().OfType<Player>())
            {
                ((PlayerViews)player.ViewPlugIns).TakeLog();
            }
        }

        return (selupan, intelligence!);
    }

    private sealed class TestRandom : RandomSourceBase
    {
        public Func<int, int, int> Draw { get; set; } = (min, _) => min;

        public override int NextInt(int min, int max) => this.Draw(min, max);

        public override double NextDouble() => 0;
    }
}
