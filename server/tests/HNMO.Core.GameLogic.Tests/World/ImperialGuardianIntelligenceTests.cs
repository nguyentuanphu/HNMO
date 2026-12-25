// <copyright file="ImperialGuardianIntelligenceTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.World;

using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.MiniGames;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.Tests.Bridge;
using HNMO.GameLogic.Tests.Players;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests for how the monsters of the Imperial Guardian fight. The monster stands at 100/100 and reaches 3 tiles.</summary>
[TestFixture]
internal class ImperialGuardianIntelligenceTests : MiniGameRunTestBase
{
    private const short Number = 508;

    private readonly ImperialGuardianEventDefinition _event = new();
    private readonly TestRandom _random = new();
    private Monster? _monster;

    /// <summary>Lets the players live longer.</summary>
    [SetUp]
    public void SetUpPlayers()
    {
        this.World.Class.BaseAttributeValues.Add(new Model.ConstValueAttribute(1000, ModelBuilder.Stored(Stats.MaximumHealth)) { Id = Guid.NewGuid() });
        this.World.Class.BaseAttributeValues.Add(new Model.ConstValueAttribute(1, ModelBuilder.Stored(Stats.DamageReceiveDecrement)) { Id = Guid.NewGuid() });
        (this._event.SkillChance, this._event.RageHealthPercentage) = (30, 0);
        this._event.MonsterSkills.Clear();
        this._random.Draw = (min, _) => min;
    }

    /// <summary>The chance decides whether it uses a skill, and then which one of its own.</summary>
    /// <param name="chance">The chance in percent.</param>
    /// <param name="roll">The random number.</param>
    /// <param name="choice">Which skill is drawn.</param>
    /// <param name="skill">The skill; <c>null</c> for the usual attack.</param>
    [TestCase(30, 30, 0, 57)]
    [TestCase(30, 30, 1, 58)]
    [TestCase(30, 31, 0, null)]
    [TestCase(0, 0, 0, null)]
    [TestCase(100, 99, 1, 58)]
    public async Task ChanceAsync(int chance, int roll, int choice, int? skill)
    {
        this._event.SkillChance = chance;
        this._event.MonsterSkills = [Skill(57), Skill(58), Skill(60, number: 509)];
        var (player, views) = await this.ComeAsync(102).ConfigureAwait(false);
        var intelligence = await this.MakeAsync().ConfigureAwait(false);
        this._random.Draw = (min, max) => max == 100 ? roll : max == 2 ? choice : min;
        var health = player.Attributes![Stats.CurrentHealth];
        views.TakeLog();
        await intelligence.ActAsync().ConfigureAwait(false);
        var log = views.TakeLog();
        Assert.That(player.Attributes[Stats.CurrentHealth], Is.EqualTo(health - 10));
        Assert.That(log.Where(x => x.StartsWith("guardian skill", StringComparison.Ordinal)).Select(x => x.Split(' ')[2]), Is.EqualTo(skill is null ? [] : new[] { $"{skill}" }));
    }

    /// <summary>A skill hits its target, or everybody around the target or the monster.</summary>
    /// <param name="radius">The radius.</param>
    /// <param name="isAroundMonster">Whether the monster is in the middle.</param>
    /// <param name="expected">Who is hit.</param>
    [TestCase(0, false, "103")]
    [TestCase(1, true, "")]
    [TestCase(3, false, "103 106")]
    [TestCase(3, true, "103 97")]
    [TestCase(5, true, "103 97")]
    [TestCase(6, true, "103 106 97")]
    public async Task RadiusAsync(int radius, bool isAroundMonster, string expected)
    {
        this._event.MonsterSkills = [Skill(57, radius, isAroundMonster)];
        this.EventMap.SafezoneMap = this.World.SecondMap.Definition;
        this.EventMap.TerrainData![3 + (100 * 256) + 104] = (byte)TerrainAttributeType.Safezone;
        var players = new List<(int Column, Player Player, float Health)>();
        foreach (byte column in new[] { 103, 104, 106 })
        {
            await AddAsync(column).ConfigureAwait(false);
        }

        var intelligence = await this.MakeAsync().ConfigureAwait(false);
        await AddAsync(97).ConfigureAwait(false);
        intelligence.RegisterHit(players[0].Player);
        await intelligence.ActAsync().ConfigureAwait(false);
        Assert.That(string.Join(' ', players.Where(x => x.Player.Attributes![Stats.CurrentHealth] < x.Health).Select(x => $"{x.Column}")), Is.EqualTo(string.Join(' ', players.Select(x => $"{x.Column}").Where(expected.Split(' ').Contains))));

        async Task AddAsync(byte column)
        {
            var (player, _) = await this.ComeAsync(column).ConfigureAwait(false);
            players.Add((column, player, player.Attributes![Stats.CurrentHealth]));
        }
    }

    /// <summary>Each player who is hit and still lives can be stunned.</summary>
    /// <param name="chance">The chance in percent.</param>
    /// <param name="roll">The random number.</param>
    /// <param name="isStunned">Whether the player is stunned.</param>
    /// <param name="isEffectThere">Whether the data has the effect.</param>
    [TestCase(10, 10, true)]
    [TestCase(10, 11, false)]
    [TestCase(0, 0, false)]
    [TestCase(10, 0, false, false)]
    public async Task StunAsync(int chance, int roll, bool isStunned, bool isEffectThere = true)
    {
        this.World.Configuration.MagicEffects.Clear();
        if (isEffectThere)
        {
            this.World.Configuration.MagicEffects.Add(new Model.MagicEffectDefinition { Number = 61, StopByDeath = true });
        }

        this.World.HasStoredStates = false;
        this._event.SkillChance = 100;
        this._event.MonsterSkills = [Skill(55)];
        (this._event.MonsterSkills[0].StunChance, this._event.MonsterSkills[0].StunDuration) = (chance, TimeSpan.FromSeconds(5));
        var (player, _) = await this.ComeAsync(102).ConfigureAwait(false);
        var intelligence = await this.MakeAsync().ConfigureAwait(false);
        this._random.Draw = (min, max) => max == 100 ? roll : min;
        await intelligence.ActAsync().ConfigureAwait(false);
        Assert.That(player.Attributes![Stats.IsStunned], Is.EqualTo(isStunned ? 1 : 0));
        this.World.Clock.Advance(4_999);
        Assert.That(player.Attributes[Stats.IsStunned] > 0, Is.EqualTo(isStunned));
        this.World.Clock.Advance(1);
        await this.UntilAsync(() => player.Attributes[Stats.IsStunned] <= 0).ConfigureAwait(false);
    }

    /// <summary>Out of its reach it uses no skill, but comes closer.</summary>
    [Test]
    public async Task FarTargetAsync()
    {
        this._event.SkillChance = 100;
        this._event.MonsterSkills = [Skill(57, 10)];
        var (_, views) = await this.ComeAsync(105).ConfigureAwait(false);
        var intelligence = await this.MakeAsync().ConfigureAwait(false);
        await intelligence.ActAsync().ConfigureAwait(false);
        Assert.That(views.Lines.Where(x => x.StartsWith("guardian", StringComparison.Ordinal)), Is.Empty);
    }

    /// <summary>With little health some monsters get furious, once and for good.</summary>
    /// <param name="percentage">The setting.</param>
    /// <param name="number">The number of the monster.</param>
    /// <param name="damage">The damage which it takes, of 1000.</param>
    /// <param name="isFurious">Whether it gets furious.</param>
    [TestCase(20, 508, 800, true)]
    [TestCase(20, 508, 799, false)]
    [TestCase(20, 508, 1000, false)]
    [TestCase(20, 512, 900, false)]
    [TestCase(0, 508, 999, false)]
    public async Task RageAsync(int percentage, short number, int damage, bool isFurious)
    {
        this._event.RageHealthPercentage = percentage;
        var (player, views) = await this.ComeAsync(102).ConfigureAwait(false);
        var intelligence = await this.MakeAsync(number).ConfigureAwait(false);
        var monster = this._monster!;
        await monster.TakeHitAsync(new HitResult(new HitInfo((uint)damage, 0, 0)), player).ConfigureAwait(false);
        await intelligence.ActAsync().ConfigureAwait(false);
        monster.Heal(1000);
        await intelligence.ActAsync().ConfigureAwait(false);
        var bonus = isFurious ? 150 : 0;
        Assert.That((intelligence.IsFurious, monster.Attributes[Stats.MinimumPhysBaseDmg], monster.Attributes[Stats.MaximumPhysBaseDmg], monster.Attributes[Stats.DefenseBase]), Is.EqualTo((isFurious, 10f + bonus, 10f + bonus, 5f + bonus)));
        Assert.That(views.Lines.Count(x => x.StartsWith("guardian skill 59", StringComparison.Ordinal)), Is.EqualTo(isFurious ? 1 : 0));
    }

    private static ImperialGuardianMonsterSkill Skill(short skill, int radius = 0, bool isAroundMonster = false, short number = Number)
        => new() { MonsterNumber = number, SkillNumber = skill, Radius = radius, IsAroundMonster = isAroundMonster };

    private async Task<(Player Player, PlayerViews Views)> ComeAsync(byte column)
    {
        var player = await this.EnterAsync($"P{column}").ConfigureAwait(false);
        Assert.That(await player.WarpToAsync(new Model.ExitGate { Id = Guid.NewGuid(), Map = this.EventMap, X1 = column, X2 = column, Y1 = 100, Y2 = 100 }).ConfigureAwait(false), Is.True);
        await player.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
        return (player, (PlayerViews)player.ViewPlugIns);
    }

    private async Task<ImperialGuardianIntelligence> MakeAsync(short number = Number)
    {
        var map = (await this.Game.GetMapAsync(this.EventMap).ConfigureAwait(false))!;
        var kind = (Model.MonsterDefinition)NPC.MonsterAttributeTests.CreateDefinition(
            (Stats.MaximumHealth, 1000), (Stats.AttackRatePvm, 1000), (Stats.MinimumPhysBaseDmg, 10), (Stats.MaximumPhysBaseDmg, 10), (Stats.DefenseBase, 5));
        (kind.Number, kind.ObjectKind, kind.ViewRange, kind.AttackRange) = (number, NpcObjectKind.Monster, 10, 3);
        (kind.MoveDelay, kind.AttackDelay, kind.RespawnDelay) = (TimeSpan.FromHours(1), TimeSpan.FromHours(1), TimeSpan.FromHours(1));
        var area = new Model.MonsterSpawnArea { Id = Guid.NewGuid(), GameMap = this.EventMap, MonsterDefinition = kind, X1 = 100, X2 = 100, Y1 = 100, Y2 = 100, Quantity = 1 };
        ImperialGuardianIntelligence? intelligence = null;
        this._monster = new Monster(area, kind, map, RealmKind.SeasonSix, x => intelligence = new(x, this._event), this.World.Clock, this._random);
        await this._monster.SpawnAsync().ConfigureAwait(false);
        return intelligence!;
    }

    private sealed class TestRandom : RandomSourceBase
    {
        public Func<int, int, int> Draw { get; set; } = (min, _) => min;

        public override int NextInt(int min, int max) => this.Draw(min, max);

        public override double NextDouble() => 0;
    }
}
