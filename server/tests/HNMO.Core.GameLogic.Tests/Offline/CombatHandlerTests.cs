// <copyright file="CombatHandlerTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.Offline;

using System.Globalization;
using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Bots;
using HNMO.GameLogic.Combat;
using HNMO.GameLogic.MuHelper;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.Offline;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Resets;
using HNMO.GameLogic.Tests.Bridge;
using HNMO.GameLogic.Tests.NPC;
using HNMO.Pathfinding;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests for the fight of a character without a client.</summary>
[TestFixture]
internal sealed class CombatHandlerTests : OfflineTestBase
{
    private CombatHandler? _handler;

    private CombatHandler Handler => this._handler ??= new(this.Offline, this.Settings, new(this.Offline, this.Settings));

    /// <summary>Makes its hits certain, and lets it hunt six tiles away.</summary>
    [SetUp]
    public void SetUpFight()
    {
        this._handler = null;
        foreach (var (attribute, value) in new[] { (Stats.AttackRatePvm, 100000f), (Stats.AttackDamageIncrease, 1f), (Stats.SkillMultiplier, 1f), (Stats.MinimumPhysBaseDmg, 50f), (Stats.MaximumPhysBaseDmg, 50f) })
        {
            this.Add(attribute, value, this.Offline);
        }

        this.Set((nameof(IMuHelperSettings.HuntingRange), 6));
    }

    /// <summary>OFF-CMB-001 of the vectors: it hunts at least one tile away.</summary>
    /// <param name="range">The setting; -1 without settings.</param>
    /// <param name="expected">The range.</param>
    [TestCase(-1, 1)]
    [TestCase(0, 1)]
    [TestCase(6, 6)]
    [TestCase(15, 15)]
    public void HuntingRange(int range, int expected)
    {
        this.Set((nameof(IMuHelperSettings.HuntingRange), range));
        var settings = range < 0 ? null : this.Settings;
        Assert.That(CombatHandler.CalculateHuntingRange(settings), Is.EqualTo(expected));
        Assert.That(new CombatHandler(this.Offline, settings, new(this.Offline, settings)).HuntingRange, Is.EqualTo(expected));
    }

    /// <summary>OFF-CMB-002 and 003 of the vectors, and their limits: against which monsters a character is strong enough.</summary>
    /// <param name="character">Its level, health, defense, defense rate, lowest and highest damage, and the damage of its best skill.</param>
    /// <param name="monster">Its level, lowest and highest damage, defense, health and attack rate.</param>
    /// <param name="expected">Whether it is.</param>
    [TestCase("120 1200 220 150 260 320 60", "90 300 340 180 12000 300", true)]
    [TestCase("200 1000 200 100 500 600 100", "120 800 1000 200 20000 400", false)]
    [TestCase("120 1200 220 150 260 320 60", "0 300 340 180 12000 300", false)]
    [TestCase("120 1200 220 150 260 320 60", "125 300 340 180 12000 300", true)]
    [TestCase("120 1200 220 150 260 320 60", "126 300 340 180 12000 300", false)]
    [TestCase("120 1000 220 150 260 320 60", "90 500 540 180 12000 300", true)]
    [TestCase("120 1000 220 150 260 320 60", "90 502 540 180 12000 300", false)]
    [TestCase("120 1000 220 150 260 320 60", "90 370 370 180 12000 0", true)]
    [TestCase("120 1000 220 150 260 320 60", "90 371 371 180 12000 0", false)]
    [TestCase("120 1000 220 300 260 320 60", "90 820 820 180 12000 300", true)]
    [TestCase("120 1000 220 300 260 320 60", "90 821 821 180 12000 300", false)]
    [TestCase("120 1000 220 270 260 320 60", "90 820 820 180 12000 300", true)]
    [TestCase("120 1000 900 0 260 320 60", "90 820 820 180 12000 300", true)]
    [TestCase("120 1200 220 150 260 320 60", "90 300 340 291 100 300", true)]
    [TestCase("120 1200 220 150 260 320 60", "90 300 340 292 100 300", false)]
    [TestCase("120 1200 220 150 260 320 60", "90 300 340 180 17000 300", true)]
    [TestCase("120 1200 220 150 260 320 60", "90 300 340 180 17001 300", false)]
    [TestCase("120 1200 220 150 260 320 0", "90 300 340 180 11000 300", true)]
    [TestCase("120 1200 220 150 260 320 0", "90 300 340 180 11001 300", false)]
    [TestCase("120 1000 220 300 260 320 60", "90 820 820 180 12000 1", true)]
    [TestCase("120 1 220 150 260 320 60", "90 10 10 180 12000 0", true)]
    [TestCase("120 1200 220 150 240 240 0", "90 300 340 200 100 300", false)]
    [TestCase("120 1200 220 150 240 240 0", "90 300 340 199 100 300", true)]
    public async Task SafeTargetAsync(string character, string monster, bool expected)
        => Assert.That(CombatHandler.IsSafeTarget(await this.StrongAsync(character).ConfigureAwait(false), Kind(monster)), Is.EqualTo(expected));

    /// <summary>A kind of monster without a level is left out.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task NoLevelAsync()
    {
        var kind = (Model.MonsterDefinition)MonsterAttributeTests.CreateDefinition([(Stats.MaximumHealth, 1)]);
        Assert.That(CombatHandler.IsSafeTarget(await this.StrongAsync("120 1200 220 150 260 320 60").ConfigureAwait(false), kind), Is.False);
    }

    /// <summary>A skill with the shortest range isn't used from as far as a bow reaches.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ShortSkillWithBowAsync()
    {
        this.LearnAll("10 100 1 -");
        this.Set((nameof(IMuHelperSettings.BasicSkillId), 10));
        this.Add(Stats.IsBowEquipped, 1, this.Offline);
        var target = await this.SpawnAsync(105, 100).ConfigureAwait(false);
        await this.Handler.PerformAttackAsync().ConfigureAwait(false);
        Assert.That((IsHit(target), this.Offline.IsWalking), Is.EqualTo((false, true)));
    }

    /// <summary>The best of the three kinds of damage counts, and the best of the skills.</summary>
    /// <param name="isWizardry">Whether it's wizardry, instead of curse.</param>
    [TestCase(true)]
    [TestCase(false)]
    public async Task OtherDamageAsync(bool isWizardry)
    {
        var player = await this.StrongAsync("120 1200 220 150 10 10 60").ConfigureAwait(false);
        var kind = Kind("90 300 340 180 17000 300");
        Assert.That(CombatHandler.IsSafeTarget(player, kind), Is.False);
        this.Add(isWizardry ? Stats.MinimumWizBaseDmg : Stats.MinimumCurseBaseDmg, 260, player);
        this.Add(isWizardry ? Stats.MaximumWizBaseDmg : Stats.MaximumCurseBaseDmg, 320, player);
        this.Learn(501, player: player).AttackDamage = 59;
        Assert.That(CombatHandler.IsSafeTarget(player, kind), Is.True);
    }

    /// <summary>OFF-CMB-004 of the vectors: a master with the highest level may take three times as long for its monsters.</summary>
    /// <param name="isMaster">Whether the class is one of the masters.</param>
    /// <param name="level">The level.</param>
    /// <param name="monsterLevel">The level of the monster.</param>
    /// <param name="health">The health of the monster.</param>
    /// <param name="expected">Whether the character is strong enough.</param>
    [TestCase(false, 400, 105, 50000, false)]
    [TestCase(true, 400, 105, 50000, true)]
    [TestCase(true, 399, 105, 50000, false)]
    [TestCase(true, 400, 95, 75000, true)]
    [TestCase(true, 400, 95, 75001, false)]
    [TestCase(true, 400, 94, 50000, false)]
    public async Task MasterAsync(bool isMaster, int level, int monsterLevel, int health, bool expected)
    {
        (this.World.Configuration.MaximumLevel, this.World.Configuration.MinimumMonsterLevelForMasterExperience, this.World.Class.IsMasterClass) = (400, 95, isMaster);
        var player = await this.StrongAsync($"{level} 3000 350 300 550 550 0").ConfigureAwait(false);
        Assert.That(CombatHandler.IsSafeTarget(player, Kind($"{monsterLevel} 350 450 300 {health} 300")), Is.EqualTo(expected));
    }

    /// <summary>The level of a master and the resets count for the level.</summary>
    /// <param name="masterLevel">The level as master.</param>
    /// <param name="resets">The resets.</param>
    /// <param name="requiredLevel">The level for a reset; <c>null</c> if there are none.</param>
    /// <param name="highest">The highest level of a monster.</param>
    [TestCase(0, 0, null, 15)]
    [TestCase(7, 0, null, 22)]
    [TestCase(0, 2, null, 15)]
    [TestCase(7, 2, 40, 102)]
    [TestCase(0, 2, -40, 15)]
    public async Task EffectiveLevelAsync(int masterLevel, int resets, int? requiredLevel, int highest)
    {
        if (requiredLevel is { } level)
        {
            this.World.PlugInManager.RegisterPlugIn<IFeaturePlugIn, ResetFeaturePlugIn>();
            new FeaturePlugInContainer(this.World.PlugInManager).GetPlugIn<ResetFeaturePlugIn>()!.Configuration = new() { RequiredLevel = level };
        }

        var player = await this.StrongAsync("10 1200 220 150 260 320 60").ConfigureAwait(false);
        this.Add(Stats.MasterLevel, masterLevel, player);
        this.Add(Stats.Resets, resets, player);
        Assert.That(CombatHandler.IsSafeTarget(player, Kind($"{highest} 0 0 0 1 0")), Is.True);
        Assert.That(CombatHandler.IsSafeTarget(player, Kind($"{highest + 1} 0 0 0 1 0")), Is.False);
    }

    /// <summary>BOT-FAR-002 of the vectors: only bots leave golden monsters out, if that's set.</summary>
    /// <param name="name">The name of the monster.</param>
    /// <param name="isBot">Whether it's a bot.</param>
    /// <param name="setting">The setting; <c>null</c> without any.</param>
    /// <param name="expected">Whether it's allowed.</param>
    [TestCase("Budge Dragon", true, true, true)]
    [TestCase("Golden Goblin", true, true, false)]
    [TestCase("Golden Goblin", true, null, false)]
    [TestCase("golden Napin", true, true, false)]
    [TestCase("Golden Goblin", true, false, true)]
    [TestCase("Golden Goblin", false, true, true)]
    public void GoldenMonsters(string name, bool isBot, bool? setting, bool expected)
    {
        if (setting is { } value)
        {
            this.World.PlugInManager.RegisterPlugIn<IFeaturePlugIn, BotFeaturePlugIn>();
            new FeaturePlugInContainer(this.World.PlugInManager).GetPlugIn<BotFeaturePlugIn>()!.Configuration = new() { ForbidBossAndGoldenTargets = value };
        }

        this.Offline.Account!.IsBot = isBot;
        var kind = Kind("1 0 0 0 1 0");
        kind.Designation = name;
        Assert.That(BotFairnessRules.IsTargetAllowedForBot(this.Offline, kind), Is.EqualTo(expected));
        Assert.That(CombatHandler.IsSafeTarget(this.Offline, kind), Is.EqualTo(expected));
        Assert.That(new BotConfiguration().ForbidBossAndGoldenTargets, Is.True);
    }

    /// <summary>Which skill is the best one.</summary>
    /// <param name="skills">The skills: number, damage, range, and more: h2 for two hits, a for an area, w for wizardry, c for curse, f for Fenrir, m for a master skill, x if the mana is missing.</param>
    /// <param name="others">How many other monsters are near the target.</param>
    /// <param name="expected">The number of the skill; 0 for none.</param>
    [TestCase("10 120 2 aw|9 45 6 aw", 0, 9, TestName = "OFF-CMB-005 of the vectors")]
    [TestCase("10 120 2 w|9 8 6 w", 0, 9)]
    [TestCase("10 120 2 w|9 7 6 w", 0, 10)]
    [TestCase("10 100 4 |9 190 4 ", 0, 9)]
    [TestCase("10 100 4 |9 90 4 m", 0, 9)]
    [TestCase("10 100 4 |9 99 4 ", 0, 10)]
    [TestCase("10 100 4 |9 30 4 h2", 0, 9)]
    [TestCase("10 100 4 |9 20 4 h2", 0, 10)]
    [TestCase("10 200 4 |9 10 4 a", 3, 10)]
    [TestCase("10 200 4 |9 10 4 a", 4, 9)]
    [TestCase("10 270 4 |9 10 4 a", 6, 10)]
    [TestCase("10 100 4 |9 100 4 c", 0, 9)]
    [TestCase("10 100 4 |9 100 4 w", 0, 9)]
    [TestCase("10 100 4 |30 500 4 ", 0, 10)]
    [TestCase("10 100 4 |74 500 4 ", 0, 10)]
    [TestCase("10 100 4 |53 500 4 ", 0, 53)]
    [TestCase("10 100 4 |9 500 0 ", 0, 10)]
    [TestCase("10 100 4 |9 500 4 x", 0, 10)]
    [TestCase("10 100 4 |9 100 4 f", 0, 10)]
    [TestCase("9 500 4 x", 0, 0)]
    public async Task BestSkillAsync(string skills, int others, int expected)
    {
        this.Add(Stats.MaximumWizBaseDmg, 1000, this.Offline);
        this.Add(Stats.MaximumCurseBaseDmg, 500, this.Offline);
        this.LearnAll(skills);
        this.Set((nameof(IMuHelperSettings.AutoSelectBestSkill), true));
        await this.SpawnAsync(103, 100).ConfigureAwait(false);
        for (var i = 0; i < others; i++)
        {
            await this.SpawnAsync((byte)(104 + (i % 3)), (byte)(98 + (i / 3))).ConfigureAwait(false);
        }

        await this.SpawnAsync(103, 104).ConfigureAwait(false);
        await this.Handler.PerformAttackAsync().ConfigureAwait(false);
        Assert.That(this.TakeNumbers(), Is.EqualTo(expected == 0 ? [] : new[] { expected }));
    }

    /// <summary>The skill of a Fenrir needs one, and bots don't use the skills of mounts.</summary>
    [Test]
    public async Task MountsAsync()
    {
        this.LearnAll("10 100 4 |9 400 4 f|53 200 4 ");
        this.Set((nameof(IMuHelperSettings.AutoSelectBestSkill), true));
        await this.SpawnAsync(103, 100).ConfigureAwait(false);
        await this.Handler.PerformAttackAsync().ConfigureAwait(false);
        var kind = ModelBuilder.Definition([8]);
        (kind.Group, kind.Number, kind.Width, kind.Height) = (13, 37, 1, 1);
        kind.QualifiedCharacters.Add(this.World.Class);
        var horn = ModelBuilder.Item(kind);
        horn.Durability = 1;
        Assert.That(await this.Offline.Inventory!.AddItemAsync(8, horn).ConfigureAwait(false), Is.True);
        await this.Handler.PerformAttackAsync().ConfigureAwait(false);
        horn.Durability = 0;
        this.Offline.Account!.IsBot = true;
        await this.Handler.PerformAttackAsync().ConfigureAwait(false);
        Assert.That(this.TakeNumbers(), Is.EqualTo(new[] { 53, 9, 10 }));
    }

    /// <summary>It takes the nearest monster in the place where it hunts, and keeps it.</summary>
    [Test]
    public async Task TargetAsync()
    {
        this.LearnAll("10 100 6 ");
        this.Set((nameof(IMuHelperSettings.BasicSkillId), 10));
        this.Offline.Origin = new(104, 100);
        var outside = await this.SpawnAsync(97, 100).ConfigureAwait(false);
        var second = await this.SpawnAsync(105, 100).ConfigureAwait(false);
        var first = await this.SpawnAsync(104, 100, 300).ConfigureAwait(false);
        await this.Handler.PerformAttackAsync().ConfigureAwait(false);
        Assert.That(IsHit(first), Is.True);
        Assert.That(this.Offline.Rotation, Is.EqualTo(this.Offline.Position.GetDirectionTo(first.Position)));
        var nearer = await this.SpawnAsync(103, 100).ConfigureAwait(false);
        await this.Handler.PerformAttackAsync().ConfigureAwait(false);
        Assert.That((first.IsAlive, Lost(nearer)), Is.EqualTo((false, 0f)));
        await this.Handler.PerformAttackAsync().ConfigureAwait(false);
        Assert.That((IsHit(nearer), IsHit(second), IsHit(outside)), Is.EqualTo((true, false, false)));
        Assert.That(this.Offline.IsWalking, Is.False);
    }

    /// <summary>What isn't a monster, and what is too strong, is left out. The latter only if it's set.</summary>
    /// <param name="isSafe">Whether only weaker ones are wanted.</param>
    [TestCase(false)]
    [TestCase(true)]
    public async Task WrongTargetsAsync(bool isSafe)
    {
        this.LearnAll("10 100 6 ");
        this.Set((nameof(IMuHelperSettings.BasicSkillId), 10), (nameof(IMuHelperSettings.OnlyHuntSafeMonsters), isSafe));
        var guard = await this.SpawnAsync(102, 101).ConfigureAwait(false);
        guard.Definition.ObjectKind = NpcObjectKind.Guard;
        await this.Player.SummonAsync(guard.Definition).ConfigureAwait(false);
        var strong = await this.SpawnAsync(104, 100).ConfigureAwait(false);
        var weak = await this.SpawnAsync(105, 100).ConfigureAwait(false);
        this.Add(Stats.Level, 9, this.Offline);
        strong.Definition.Attributes.First(x => x.AttributeDefinition == Stats.Level).Value = 16;
        await this.Handler.PerformAttackAsync().ConfigureAwait(false);
        Assert.That((IsHit(guard), IsHit(strong), IsHit(weak)), Is.EqualTo((false, !isSafe, isSafe)));
    }

    /// <summary>It attacks if the target is in reach, and otherwise goes there.</summary>
    /// <param name="column">The column of the target.</param>
    /// <param name="ranges">The ranges of the three skills; 0 if one isn't learned.</param>
    /// <param name="isCombo">Whether they are used together.</param>
    /// <param name="expected">The column to which it goes; 0 if it attacks.</param>
    [TestCase(106, "4 2 3", false, 0)]
    [TestCase(107, "4 2 3", false, 103)]
    [TestCase(107, "4 2 3", true, 105)]
    [TestCase(107, "4 3 2", true, 105)]
    [TestCase(107, "0 0 0", false, 106)]
    public async Task ReachAsync(byte column, string ranges, bool isCombo, int expected)
    {
        var values = ranges.Split(' ').Select(short.Parse).ToArray();
        for (var i = 0; i < 3; i++)
        {
            if (values[i] > 0)
            {
                this.Learn((short)(i + 1), range: values[i], player: this.Offline);
            }
        }

        this.Set((nameof(IMuHelperSettings.BasicSkillId), 1), (nameof(IMuHelperSettings.ActivationSkill1Id), 2), (nameof(IMuHelperSettings.ActivationSkill2Id), 3), (nameof(IMuHelperSettings.UseCombo), isCombo));
        var target = await this.SpawnAsync(column, 100).ConfigureAwait(false);
        await this.Handler.PerformAttackAsync().ConfigureAwait(false);
        Assert.That((IsHit(target), this.Offline.IsWalking), Is.EqualTo((expected == 0, expected > 0)));
        if (expected > 0)
        {
            Assert.That(this.Offline.WalkTarget, Is.EqualTo(new Point((byte)expected, 100)));
        }
    }

    /// <summary>Without a usable skill it only hits if it's set. With a bow, it does so from far away.</summary>
    /// <param name="isSet">Whether it's set.</param>
    /// <param name="weapon">The weapon.</param>
    /// <param name="column">The column of the target.</param>
    /// <param name="mana">Whether there is a skill, but no mana for it.</param>
    /// <param name="expected">What happens.</param>
    [TestCase(true, "", 103, false, "hits")]
    [TestCase(false, "", 103, false, "waits")]
    [TestCase(true, "", 104, false, "goes to 103")]
    [TestCase(true, "", 106, true, "goes to 105")]
    [TestCase(false, "", 106, true, "waits")]
    [TestCase(true, "bow", 108, false, "hits")]
    [TestCase(true, "crossbow", 108, false, "hits")]
    [TestCase(true, "bow", 109, false, "goes to 103")]
    public async Task WithoutSkillAsync(bool isSet, string weapon, byte column, bool mana, string expected)
    {
        this.Set((nameof(IMuHelperSettings.FallbackBasicAttack), isSet), (nameof(IMuHelperSettings.HuntingRange), 7));
        if (mana)
        {
            this.Learn(10, mana: 200, player: this.Offline);
            this.Set((nameof(IMuHelperSettings.BasicSkillId), 10));
        }

        if (weapon.Length > 0)
        {
            this.Add(weapon == "bow" ? Stats.IsBowEquipped : Stats.IsCrossBowEquipped, 1, this.Offline);
        }

        var target = await this.SpawnAsync(column, 100).ConfigureAwait(false);
        await this.Handler.PerformAttackAsync().ConfigureAwait(false);
        Assert.That(IsHit(target) ? "hits" : this.Offline.IsWalking ? $"goes to {this.Offline.WalkTarget.X}" : "waits", Is.EqualTo(expected));
        Assert.That(this.Views.TakeLog().Count(x => x.StartsWith("other animation 120 ", StringComparison.Ordinal)), Is.EqualTo(expected == "hits" ? 1 : 0));
    }

    /// <summary>A monster to which there is no way is left out for ten seconds after three attempts.</summary>
    [Test]
    public async Task NoWayAsync()
    {
        this.LearnAll("10 100 1 ");
        this.Set((nameof(IMuHelperSettings.BasicSkillId), 10));
        for (var x = 103; x <= 107; x++)
        {
            for (var y = 98; y <= 102; y++)
            {
                if (x is 103 or 107 || y is 98 or 102)
                {
                    this.World.FirstMap.Terrain.ApplyTerrainAttribute((byte)x, (byte)y, 4, true);
                }
            }
        }

        await this.SpawnAsync(105, 100).ConfigureAwait(false);
        var other = await this.SpawnAsync(97, 100).ConfigureAwait(false);
        for (var i = 0; i < 3; i++)
        {
            Assert.That(IsHit(other), Is.False);
            await this.Handler.PerformAttackAsync().ConfigureAwait(false);
            Assert.That(this.Offline.IsWalking, Is.False);
            await other.MoveAsync(new(101, 100)).ConfigureAwait(false);
        }

        this.Offline.Origin = new(101, 100);
        await this.Handler.PerformAttackAsync().ConfigureAwait(false);
        Assert.That(IsHit(other), Is.True);
        await other.MoveAsync(new(91, 100)).ConfigureAwait(false);
        this.World.Clock.Shift = TimeSpan.FromSeconds(9.9);
        await this.Handler.PerformAttackAsync().ConfigureAwait(false);
        Assert.That(this.Offline.IsWalking, Is.False);
        await other.MoveAsync(new(98, 100)).ConfigureAwait(false);
        this.World.Clock.Shift = TimeSpan.FromSeconds(10);
        for (var i = 0; i < 3; i++)
        {
            await this.Handler.PerformAttackAsync().ConfigureAwait(false);
            Assert.That(this.Offline.IsWalking, Is.False, "It tries the nearer one again.");
        }

        await this.Handler.PerformAttackAsync().ConfigureAwait(false);
        Assert.That(this.Offline.WalkTarget, Is.EqualTo(new Point(99, 100)));
    }

    /// <summary>If it's set, it strikes back at monsters outside of the place where it hunts.</summary>
    /// <param name="isSet">Whether it's set.</param>
    [TestCase(true)]
    [TestCase(false)]
    public async Task CounterAttackAsync(bool isSet)
    {
        this.LearnAll("10 100 4 ");
        this.Set((nameof(IMuHelperSettings.BasicSkillId), 10), (nameof(IMuHelperSettings.LongRangeCounterAttack), isSet));
        var target = await this.SpawnAsync(109, 100).ConfigureAwait(false);
        await this.Handler.PerformAttackAsync().ConfigureAwait(false);
        Assert.That(this.Offline.IsWalking, Is.False);
        await ProvokeAsync(target, this.Offline).ConfigureAwait(false);
        await this.Handler.PerformAttackAsync().ConfigureAwait(false);
        Assert.That(this.Offline.IsWalking, Is.False, "It hasn't hit the player.");
        await this.Offline.TakeHitAsync(new HitResult(new HitInfo(1, 0, 0)), target).ConfigureAwait(false);
        this.World.Clock.Shift = TimeSpan.FromSeconds(5.1);
        await this.Handler.PerformAttackAsync().ConfigureAwait(false);
        Assert.That(this.Offline.IsWalking, Is.False, "It's too long ago.");
        await this.Offline.TakeHitAsync(new HitResult(new HitInfo(1, 0, 0)), target).ConfigureAwait(false);
        this.World.Clock.Shift = TimeSpan.FromSeconds(10.1);
        await this.Handler.PerformAttackAsync().ConfigureAwait(false);
        Assert.That(this.Offline.IsWalking, Is.EqualTo(isSet));
    }

    /// <summary>The second and the third skill after their time.</summary>
    [Test]
    public async Task TimersAsync()
    {
        this.LearnAll("1 10 4 |2 10 4 |3 10 4 ");
        this.Set(
            (nameof(IMuHelperSettings.BasicSkillId), 1),
            (nameof(IMuHelperSettings.ActivationSkill1Id), 2),
            (nameof(IMuHelperSettings.ActivationSkill2Id), 3),
            (nameof(IMuHelperSettings.Skill1UseTimer), true),
            (nameof(IMuHelperSettings.Skill2UseTimer), true),
            (nameof(IMuHelperSettings.DelayMinSkill1), 3),
            (nameof(IMuHelperSettings.DelayMinSkill2), 5));
        await this.SpawnAsync(104, 100).ConfigureAwait(false);
        foreach (var seconds in new[] { 0, 0, 0, 2.9, 3, 4.9, 5, 5.9, 6 })
        {
            this.World.Clock.Shift = TimeSpan.FromSeconds(seconds);
            await this.Handler.PerformAttackAsync().ConfigureAwait(false);
        }

        Assert.That(this.TakeNumbers(), Is.EqualTo(new[] { 2, 3, 1, 1, 2, 1, 3, 1, 2 }));
    }

    /// <summary>The second and the third skill if enough monsters are there. The last case is OFF-CMB-005 of the vectors: both settings together do nothing.</summary>
    /// <param name="slot">The skill.</param>
    /// <param name="onlyAttacking">Whether only those which attack count.</param>
    /// <param name="condition">The setting for the number.</param>
    /// <param name="monsters">How many are there.</param>
    /// <param name="attackers">How many of them attack.</param>
    /// <param name="expected">Whether the skill is used.</param>
    /// <param name="hasTimer">Whether it also has a time.</param>
    [TestCase(1, false, 0, 1, 1, false)]
    [TestCase(1, false, 0, 2, 0, true)]
    [TestCase(1, false, 3, 4, 0, false)]
    [TestCase(1, false, 3, 5, 0, true)]
    [TestCase(1, true, 1, 5, 2, false)]
    [TestCase(1, true, 1, 5, 3, true)]
    [TestCase(2, false, 1, 2, 0, false)]
    [TestCase(2, false, 1, 3, 0, true)]
    [TestCase(2, true, 0, 5, 1, false)]
    [TestCase(2, true, 0, 5, 2, true)]
    [TestCase(1, false, 0, 5, 5, false, true)]
    public async Task CrowdAsync(int slot, bool onlyAttacking, int condition, int monsters, int attackers, bool expected, bool hasTimer = false)
    {
        this.LearnAll("1 10 4 |2 10 4 ");
        this.Set(
            (nameof(IMuHelperSettings.BasicSkillId), 1),
            ($"ActivationSkill{slot}Id", 2),
            ($"Skill{slot}UseCondition", true),
            ($"Skill{slot}ConditionAttacking", onlyAttacking),
            ($"Skill{slot}SubCondition", condition),
            ($"Skill{slot}UseTimer", hasTimer),
            ($"DelayMinSkill{slot}", 5));
        for (var i = 0; i < monsters; i++)
        {
            var monster = await this.SpawnAsync((byte)(104 + i), 100).ConfigureAwait(false);
            await ProvokeAsync(monster, i < attackers ? this.Offline : this.Player).ConfigureAwait(false);
        }

        await this.SpawnAsync(109, 100).ConfigureAwait(false);
        await this.Handler.PerformAttackAsync().ConfigureAwait(false);
        Assert.That(this.TakeNumbers(), Is.EqualTo(new[] { expected ? 2 : 1 }));
    }

    /// <summary>A combo waits one step between its skills, and three after the last one. A character which can't do it uses the skills without that break.</summary>
    /// <param name="isPossible">Whether the character can do it.</param>
    /// <param name="expected">The skill of each step.</param>
    [TestCase(true, "1 2 3 - - 1 2 3")]
    [TestCase(false, "1 2 3 1 2 3 1 2")]
    public async Task ComboAsync(bool isPossible, string expected)
    {
        this.LearnAll("1 10 4 |2 10 4 |3 10 4 ");
        this.AddCombo([.. this.World.Configuration.Skills.OfType<Model.Skill>().TakeLast(3)]);
        if (isPossible)
        {
            this.Add(Stats.IsSkillComboAvailable, 1, this.Offline);
        }

        this.Set((nameof(IMuHelperSettings.BasicSkillId), 1), (nameof(IMuHelperSettings.ActivationSkill1Id), 2), (nameof(IMuHelperSettings.ActivationSkill2Id), 3), (nameof(IMuHelperSettings.UseCombo), true));
        await this.SpawnAsync(104, 100, 1_000_000).ConfigureAwait(false);
        var steps = new List<string>();
        for (var i = 0; i < 8; i++)
        {
            this.Handler.DecrementCooldown();
            await this.Handler.PerformAttackAsync().ConfigureAwait(false);
            steps.Add(this.TakeNumbers() is [var number] ? $"{number}" : "-");
            Assert.That(this.Handler.SkillCooldownTicks, Is.EqualTo(!isPossible ? 1 : i switch { 2 or 7 => 3, 3 => 2, _ => 1 }));
        }

        Assert.That(string.Join(' ', steps), Is.EqualTo(expected));
        await this.Handler.PerformAttackAsync().ConfigureAwait(false);
        Assert.That(this.TakeNumbers(), Is.Empty);
        for (var i = 0; i < 5; i++)
        {
            this.Handler.DecrementCooldown();
        }

        Assert.That(this.Handler.SkillCooldownTicks, Is.Zero);
    }

    /// <summary>A skill on an area is aimed at the target, or goes out from the player if it isn't aimed.</summary>
    /// <param name="type">The kind of skill.</param>
    /// <param name="diameter">The diameter of the area.</param>
    /// <param name="implicitRange">How far around the target it also works.</param>
    /// <param name="column">The expected column of its center.</param>
    [TestCase(SkillType.AreaSkillAutomaticHits, 0, 0, 102)]
    [TestCase(SkillType.AreaSkillExplicitHits, 0, 0, 102)]
    [TestCase(SkillType.AreaSkillAutomaticHits, 3, 0, 105)]
    [TestCase(SkillType.AreaSkillAutomaticHits, 0, 1, 105)]
    public async Task AreaAsync(SkillType type, int diameter, int implicitRange, int column)
    {
        var skill = this.Learn(10, type, player: this.Offline);
        skill.ImplicitTargetRange = (short)implicitRange;
        if (diameter > 0)
        {
            skill.AreaSkillSettings = new Model.AreaSkillSettings { Id = Guid.NewGuid(), UseTargetAreaFilter = true, TargetAreaDiameter = diameter };
        }

        this.Set((nameof(IMuHelperSettings.BasicSkillId), 10));
        var target = await this.SpawnAsync(105, 100).ConfigureAwait(false);
        var other = await this.SpawnAsync(106, 100).ConfigureAwait(false);
        await this.Handler.PerformAttackAsync().ConfigureAwait(false);
        Assert.That(this.Views.TakeLog(), Has.Some.Contains($" uses 10 at {column}/100 to "));
        Assert.That((IsHit(target), IsHit(other)), Is.EqualTo((true, true)));
    }

    /// <summary>It takes life from a monster if the health is too low.</summary>
    /// <param name="health">The health in percent.</param>
    /// <param name="isSet">Whether it's set.</param>
    /// <param name="column">The column of the target.</param>
    /// <param name="number">The number of the learned skill.</param>
    /// <param name="expected">Whether it does so.</param>
    [TestCase(49, true, 104, 214, true)]
    [TestCase(50, true, 104, 214, false)]
    [TestCase(49, false, 104, 214, false)]
    [TestCase(49, true, 106, 214, true)]
    [TestCase(49, true, 107, 214, false)]
    [TestCase(49, true, 104, 458, true)]
    [TestCase(49, true, 104, 215, false)]
    public async Task DrainLifeAsync(int health, bool isSet, byte column, short number, bool expected)
    {
        var skill = this.Learn(number, SkillType.AreaSkillExplicitTarget, player: this.Offline);
        if (number == 458)
        {
            skill.MasterDefinition = new Model.MasterSkillDefinition { Id = Guid.NewGuid(), ReplacedSkill = new Model.Skill { Id = Guid.NewGuid(), Number = 214 } };
        }

        this.Set((nameof(IMuHelperSettings.UseDrainLife), isSet), (nameof(IMuHelperSettings.HealThresholdPercent), 50));
        this.Offline.Attributes![Stats.CurrentHealth] = health * 10;
        var target = await this.SpawnAsync(column, 100).ConfigureAwait(false);
        await this.Handler.PerformDrainLifeRecoveryAsync().ConfigureAwait(false);
        Assert.That(this.TakeNumbers(), Is.EqualTo(expected ? [number] : Array.Empty<int>()));
        Assert.That(IsHit(target), Is.EqualTo(expected));
        Assert.That(this.Offline.IsWalking, Is.False);
    }

    /// <summary>A replacement chain of up to ten master skills resolves, while eleven hops stop short.</summary>
    /// <param name="hops">The number of replacement links.</param>
    /// <param name="isFound">Whether the root skill is still resolved.</param>
    [TestCase(10, true)]
    [TestCase(11, false)]
    public async Task ReplacedSkillChainDepthLimitAsync(int hops, bool isFound)
    {
        var root = new Model.Skill { Id = Guid.NewGuid(), Number = 214 };
        var current = root;
        for (var i = 1; i <= hops; i++)
        {
            current = new Model.Skill
            {
                Id = Guid.NewGuid(),
                Number = (short)(450 + i),
                SkillType = SkillType.AreaSkillExplicitTarget,
                MasterDefinition = new Model.MasterSkillDefinition { Id = Guid.NewGuid(), ReplacedSkill = current },
            };
        }

        var learned = this.Learn(current.Number, SkillType.AreaSkillExplicitTarget, player: this.Offline);
        learned.MasterDefinition = current.MasterDefinition;
        this.Set((nameof(IMuHelperSettings.UseDrainLife), true), (nameof(IMuHelperSettings.HealThresholdPercent), 50));
        this.Offline.Attributes![Stats.CurrentHealth] = 400;
        var target = await this.SpawnAsync(104, 100).ConfigureAwait(false);
        await this.Handler.PerformDrainLifeRecoveryAsync().ConfigureAwait(false);
        Assert.That(this.TakeNumbers(), Is.EqualTo(isFound ? [(int)current.Number] : Array.Empty<int>()));
        Assert.That(IsHit(target), Is.EqualTo(isFound));
    }

    /// <summary>Without settings, or while it can't move, it does nothing.</summary>
    [Test]
    public async Task IdleAsync()
    {
        this.LearnAll("10 100 4 ");
        this.Set((nameof(IMuHelperSettings.BasicSkillId), 10));
        await this.SpawnAsync(107, 100).ConfigureAwait(false);
        var idle = new CombatHandler(this.Offline, null, new(this.Offline, null));
        await idle.PerformAttackAsync().ConfigureAwait(false);
        await idle.PerformDrainLifeRecoveryAsync().ConfigureAwait(false);
        this.Offline.Attributes![Stats.IsStunned] = 1;
        await this.Handler.PerformAttackAsync().ConfigureAwait(false);
        Assert.That((this.TakeNumbers().Count, this.Offline.IsWalking), Is.EqualTo((0, false)));
    }

    private static Model.MonsterDefinition Kind(string values)
    {
        var numbers = values.Split(' ').Select(x => float.Parse(x, CultureInfo.InvariantCulture)).ToArray();
        AttributeDefinition[] attributes = [Stats.Level, Stats.MinimumPhysBaseDmg, Stats.MaximumPhysBaseDmg, Stats.DefenseBase, Stats.MaximumHealth, Stats.AttackRatePvm];
        return (Model.MonsterDefinition)MonsterAttributeTests.CreateDefinition([.. attributes.Zip(numbers)]);
    }

    private static bool IsHit(Monster monster) => Lost(monster) > 0;

    private static async Task ProvokeAsync(Monster monster, ICombatant attacker)
        => await monster.TakeHitAsync(new HitResult(new HitInfo(1, 0, 0)), attacker).ConfigureAwait(false);

    /// <summary>Makes a character with its level, health, defense, defense rate, lowest and highest damage, and the damage of its skill.</summary>
    private async Task<Player> StrongAsync(string values)
    {
        var numbers = values.Split(' ').Select(x => float.Parse(x, CultureInfo.InvariantCulture)).ToArray();
        var (player, _) = await this.EnterAsync("Strong", 150, 150).ConfigureAwait(false);
        AttributeDefinition[] attributes = [Stats.Level, Stats.MaximumHealth, Stats.DefensePvm, Stats.DefenseRatePvm, Stats.MinimumPhysBaseDmg, Stats.MaximumPhysBaseDmg];
        foreach (var (attribute, value) in attributes.Zip(numbers))
        {
            this.Add(attribute, value - player.Attributes![attribute], player);
        }

        this.Learn(500, player: player).AttackDamage = (int)numbers[6];
        return player;
    }

    private void LearnAll(string skills)
    {
        foreach (var parts in skills.Split('|').Select(x => x.Split(' ')))
        {
            var more = parts[3];
            var skill = this.Learn(short.Parse(parts[0], CultureInfo.InvariantCulture), more.Contains('a') ? SkillType.AreaSkillAutomaticHits : SkillType.DirectHit, short.Parse(parts[2], CultureInfo.InvariantCulture), more.Contains('x') ? 1000 : 1, this.Offline);
            skill.AttackDamage = int.Parse(parts[1], CultureInfo.InvariantCulture);
            skill.NumberOfHitsPerAttack = (short)(more.Contains('2') ? 2 : 1);
            skill.DamageType = more.Contains('w') ? DamageType.Wizardry : more.Contains('c') ? DamageType.Curse : more.Contains('f') ? DamageType.Fenrir : DamageType.Physical;
            if (more.Contains('m'))
            {
                skill.MasterDefinition = new Model.MasterSkillDefinition { Id = Guid.NewGuid() };
            }
        }
    }

    private List<int> TakeNumbers()
        => [.. this.Views.TakeLog().Where(x => x.Contains(" uses ", StringComparison.Ordinal)).Select(x => int.Parse(x.Split(" uses ")[1].Split(' ')[0].TrimEnd('!'), CultureInfo.InvariantCulture))];
}
