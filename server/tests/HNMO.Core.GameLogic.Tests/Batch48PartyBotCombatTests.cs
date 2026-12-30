// <copyright file="Batch48PartyBotCombatTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Bots;
using HNMO.GameLogic.MuHelper;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.Offline;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Tests.Bridge;
using HNMO.GameLogic.Tests.NPC;
using HNMO.GameLogic.Tests.Players;
using HNMO.Pathfinding;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests party-bot re-anchoring, combat assist target selection, and support priority.</summary>
[TestFixture]
internal sealed class Batch48PartyBotCombatTests
{
    private readonly List<Monster> _monsters = [];
    private readonly List<Player> _players = [];
    private PlayerWorld _world = null!;
    private BotConfiguration _settings = null!;

    /// <summary>Sets up a clean world with deterministic combat settings.</summary>
    [SetUp]
    public void SetUp()
    {
        this._monsters.Clear();
        this._players.Clear();
        this._world = new();
        this._settings = new() { ForbidBossAndGoldenTargets = true };
        this._world.PlugInManager.RegisterPlugInAtPlugInPoint<IFeaturePlugIn>(new BotFeaturePlugIn { Configuration = this._settings });
    }

    /// <summary>Disposes all spawned entities and verifies no errors were logged.</summary>
    /// <returns>The task.</returns>
    [TearDown]
    public async Task TearDownAsync()
    {
        foreach (var monster in this._monsters)
        {
            monster.Dispose();
        }

        foreach (var player in this._players)
        {
            await player.DisposeAsync().ConfigureAwait(false);
        }

        this._world.Clock.Advance(10_000);
        Assert.That(this._world.Logger.Errors, Is.Empty);
    }

    /// <summary>A solo bot keeps OnlyHuntSafeMonsters enforced and skips unsafe monsters.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task SoloBot_OnlyHuntSafeMonsters_SkipsUnsafeMonster()
    {
        var terrain = this._world.FirstMap.Terrain;
        terrain.WalkMap[1, 1] = terrain.WalkMap[2, 1] = terrain.WalkMap[2, 2] = true;
        terrain.SafezoneMap[1, 1] = terrain.SafezoneMap[2, 1] = terrain.SafezoneMap[2, 2] = false;
        var bot = await this.EnterBotAsync("SoloBot", level: 10, position: new(1, 1)).ConfigureAwait(false);
        LearnAttackSkill(bot, 10, range: 6);
        var unsafeMonster = await this.SpawnMonsterAsync(this._world.FirstMap, 2, 1, level: 50).ConfigureAwait(false);
        var safeMonster = await this.SpawnMonsterAsync(this._world.FirstMap, 2, 2, level: 8).ConfigureAwait(false);
        Assert.That(CombatHandler.IsSafeTarget(bot, unsafeMonster.Definition), Is.False);
        Assert.That(CombatHandler.IsSafeTarget(bot, safeMonster.Definition), Is.True);

        var combat = new CombatHandler(bot, bot.MuHelperSettings, new(bot, bot.MuHelperSettings));
        await combat.PerformAttackAsync().ConfigureAwait(false);

        Assert.That(unsafeMonster.CurrentHealth, Is.EqualTo(unsafeMonster.Attributes[Stats.MaximumHealth]));
        Assert.That(safeMonster.CurrentHealth, Is.LessThan(safeMonster.Attributes[Stats.MaximumHealth]));
    }

    /// <summary>A party bot within 14 tiles of a human leader re-anchors its origin and prioritizes the leader's target even if unsafe.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task PartyBot_HumanLeaderWithin14Tiles_ReanchorsAndPrioritizesLeaderTarget()
    {
        var bot = await this.EnterBotAsync("AssistBot", level: 10, position: new(100, 100)).ConfigureAwait(false);
        var leader = await this.EnterHumanAsync("Leader", level: 100, map: this._world.FirstMap, position: new(114, 100)).ConfigureAwait(false);
        Assert.That(this._world.PartyManager.CreateParty(leader, bot), Is.Not.Null);

        var nearerUnsafe = await this.SpawnMonsterAsync(this._world.FirstMap, 109, 100, level: 50).ConfigureAwait(false);
        var leaderTarget = await this.SpawnMonsterAsync(this._world.FirstMap, 114, 101, level: 50).ConfigureAwait(false);
        var healthBeforeLeaderHit = leaderTarget.CurrentHealth;
        Assert.That(await leader.AttackAsync(leaderTarget).ConfigureAwait(false), Is.Not.Null);

        var settings = new TestHelperSettings(BotMuHelperSettings.Instance)
        {
            HuntingRange = 14,
            BasicSkillId = 10,
            OnlyHuntSafeMonsters = true,
            SupportParty = true,
        };
        LearnAttackSkill(bot, 10, range: 14);
        var combat = new CombatHandler(bot, settings, new(bot, settings));
        await combat.PerformAttackAsync().ConfigureAwait(false);

        Assert.That(bot.HuntingOrigin, Is.EqualTo(leader.Position));
        Assert.That(nearerUnsafe.CurrentHealth, Is.EqualTo(nearerUnsafe.Attributes[Stats.MaximumHealth]));
        Assert.That(leaderTarget.CurrentHealth, Is.LessThan(healthBeforeLeaderHit));
    }

    /// <summary>A party bot within 14 tiles of a human leader assists on nearby spot monsters when OnlyHuntSafeMonsters is enabled.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task PartyBot_HumanLeaderWithin14Tiles_AssistsNearbyUnsafeSpotMonster()
    {
        var bot = await this.EnterBotAsync("SpotAssistBot", level: 10, position: new(100, 100)).ConfigureAwait(false);
        var leader = await this.EnterHumanAsync("Leader", level: 100, map: this._world.FirstMap, position: new(110, 100)).ConfigureAwait(false);
        Assert.That(this._world.PartyManager.CreateParty(leader, bot), Is.Not.Null);

        var unsafeSpotMonster = await this.SpawnMonsterAsync(this._world.FirstMap, 112, 100, level: 50).ConfigureAwait(false);
        var settings = new TestHelperSettings(BotMuHelperSettings.Instance)
        {
            HuntingRange = 8,
            BasicSkillId = 10,
            OnlyHuntSafeMonsters = true,
            SupportParty = true,
        };
        LearnAttackSkill(bot, 10, range: 14);
        var combat = new CombatHandler(bot, settings, new(bot, settings));
        await combat.PerformAttackAsync().ConfigureAwait(false);

        Assert.That(bot.HuntingOrigin, Is.EqualTo(leader.Position));
        Assert.That(unsafeSpotMonster.CurrentHealth, Is.LessThan(unsafeSpotMonster.Attributes[Stats.MaximumHealth]));
    }

    /// <summary>A party bot beyond 14 tiles or on another map keeps OnlyHuntSafeMonsters enforced and does not re-anchor.</summary>
    /// <param name="scenario">The out-of-range scenario.</param>
    /// <returns>The task.</returns>
    [TestCase("too far")]
    [TestCase("different map")]
    public async Task PartyBot_OutsideAssistRange_EnforcesOnlyHuntSafeAndKeepsOrigin(string scenario)
    {
        var bot = await this.EnterBotAsync("FarBot", level: 10, position: new(100, 100)).ConfigureAwait(false);
        var leaderMap = scenario == "different map" ? this._world.SecondMap : this._world.FirstMap;
        var leaderPos = scenario == "different map" ? new Point(100, 100) : new Point(115, 100);
        var leader = await this.EnterHumanAsync("Leader", level: 100, map: leaderMap, position: leaderPos).ConfigureAwait(false);
        Assert.That(this._world.PartyManager.CreateParty(leader, bot), Is.Not.Null);

        var originBefore = bot.HuntingOrigin;
        var unsafeMonster = await this.SpawnMonsterAsync(this._world.FirstMap, 101, 100, level: 50).ConfigureAwait(false);
        var combat = new CombatHandler(bot, bot.MuHelperSettings, new(bot, bot.MuHelperSettings));
        await combat.PerformAttackAsync().ConfigureAwait(false);

        Assert.That(bot.HuntingOrigin, Is.EqualTo(originBefore));
        Assert.That(unsafeMonster.CurrentHealth, Is.EqualTo(unsafeMonster.Attributes[Stats.MaximumHealth]));
    }

    /// <summary>A bot in an all-bot party keeps OnlyHuntSafeMonsters enforced even within 14 tiles of the leader.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task PartyBot_BotLeaderWithin14Tiles_EnforcesOnlyHuntSafe()
    {
        var bot = await this.EnterBotAsync("MemberBot", level: 10, position: new(100, 100)).ConfigureAwait(false);
        var botLeader = await this.EnterBotAsync("LeaderBot", level: 100, position: new(105, 100)).ConfigureAwait(false);
        Assert.That(this._world.PartyManager.CreateParty(botLeader, bot), Is.Not.Null);

        var unsafeMonster = await this.SpawnMonsterAsync(this._world.FirstMap, 101, 100, level: 50).ConfigureAwait(false);
        var combat = new CombatHandler(bot, bot.MuHelperSettings, new(bot, bot.MuHelperSettings));
        await combat.PerformAttackAsync().ConfigureAwait(false);

        Assert.That(unsafeMonster.CurrentHealth, Is.EqualTo(unsafeMonster.Attributes[Stats.MaximumHealth]));
    }

    /// <summary>Party buffing and party healing execute with higher priority than party combat assist.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task PartyBot_BuffAndHealPriority_PrecedesCombatAssist()
    {
        var bot = await this.EnterBotAsync("SupportElf", level: 10, position: new(100, 100)).ConfigureAwait(false);
        var leader = await this.EnterHumanAsync("Leader", level: 100, map: this._world.FirstMap, position: new(103, 100)).ConfigureAwait(false);
        Assert.That(this._world.PartyManager.CreateParty(leader, bot), Is.Not.Null);

        var effectDef = new Model.MagicEffectDefinition
        {
            Id = Guid.NewGuid(),
            Number = 27,
            SubType = 27,
            InformObservers = true,
            Duration = ModelBuilder.PowerUp(Stats.DefenseBase, 60).Boost,
        };
        effectDef.PowerUpDefinitions.Add(ModelBuilder.PowerUp(Stats.DefenseBase, 10));
        var buffSkill = new Model.Skill
        {
            Id = Guid.NewGuid(),
            Number = 27,
            Range = 6,
            SkillType = SkillType.Buff,
            Target = SkillTarget.Explicit,
            TargetRestriction = SkillTargetRestriction.Party,
            MagicEffectDef = effectDef,
        };
        buffSkill.QualifiedCharacters.Add(this._world.Class);
        bot.SkillList!.Learn(buffSkill);

        var healSkill = new Model.Skill
        {
            Id = Guid.NewGuid(),
            Number = 26,
            Range = 6,
            SkillType = SkillType.Buff,
            Target = SkillTarget.Explicit,
        };
        healSkill.MagicEffectDef = new Model.MagicEffectDefinition { Id = Guid.NewGuid(), Number = 26 };
        healSkill.MagicEffectDef.PowerUpDefinitions.Add(ModelBuilder.PowerUp(Stats.CurrentHealth, 100));
        healSkill.QualifiedCharacters.Add(this._world.Class);
        bot.SkillList.Learn(healSkill);
        LearnAttackSkill(bot, 10, range: 8);

        var settings = new TestHelperSettings(BotMuHelperSettings.Instance)
        {
            BuffSkill0Id = 27,
            BuffOnDuration = true,
            BuffDurationForParty = true,
            SupportParty = true,
            AutoHealParty = true,
            HealPartyThresholdPercent = 60,
            BasicSkillId = 10,
            OnlyHuntSafeMonsters = true,
        };

        var unsafeMonster = await this.SpawnMonsterAsync(this._world.FirstMap, 102, 100, level: 50).ConfigureAwait(false);
        leader.Attributes![Stats.CurrentHealth] = 100;

        var buffHandler = new BuffHandler(bot, settings);
        var healingHandler = new HealingHandler(bot, settings);
        var combatHandler = new CombatHandler(bot, settings, new(bot, settings));

        // Step 1: Buff runs first and returns true, matching OfflinePlayerMuHelper.PlayAsync (no attack in this step).
        Assert.That(await buffHandler.PerformBuffsAsync().ConfigureAwait(false), Is.True);
        Assert.That(bot.MagicEffectList.HasEffect(27), Is.True);
        Assert.That(unsafeMonster.CurrentHealth, Is.EqualTo(unsafeMonster.Attributes[Stats.MaximumHealth]));

        // Step 2: Party member buff executes before combat assist.
        Assert.That(await buffHandler.PerformBuffsAsync().ConfigureAwait(false), Is.True);
        Assert.That(leader.MagicEffectList.HasEffect(27), Is.True);
        Assert.That(unsafeMonster.CurrentHealth, Is.EqualTo(unsafeMonster.Attributes[Stats.MaximumHealth]));

        // Step 3: Once buffed, party healing runs before combat assist.
        Assert.That(await buffHandler.PerformBuffsAsync().ConfigureAwait(false), Is.False);
        await healingHandler.PerformHealthRecoveryAsync().ConfigureAwait(false);
        Assert.That(leader.Attributes[Stats.CurrentHealth], Is.GreaterThan(100));

        // Step 4: Combat assist then engages the unsafe monster at the human party spot.
        await combatHandler.PerformAttackAsync().ConfigureAwait(false);
        Assert.That(unsafeMonster.CurrentHealth, Is.LessThan(unsafeMonster.Attributes[Stats.MaximumHealth]));
    }

    private static void LearnAttackSkill(Player player, short number, short range)
    {
        var skill = new Model.Skill
        {
            Id = Guid.NewGuid(),
            Number = number,
            Range = range,
            SkillType = SkillType.DirectHit,
            Target = SkillTarget.Explicit,
            AttackDamage = 20,
        };
        player.SkillList!.Learn(skill);
    }

    private static void AddStat(Player player, AttributeDefinition stat, float value)
        => player.Attributes!.AddElement(new SimpleElement(value, AggregateType.AddRaw), stat);

    private static void SetCombatStats(Player player, int level)
    {
        AddStat(player, Stats.Level, level);
        AddStat(player, Stats.MaximumHealth, 1000f);
        player.Attributes![Stats.CurrentHealth] = 1000f;
        AddStat(player, Stats.AttackRatePvm, 100_000f);
        AddStat(player, Stats.AttackDamageIncrease, 1f);
        AddStat(player, Stats.SkillMultiplier, 1f);
        AddStat(player, Stats.MinimumPhysBaseDmg, 60f);
        AddStat(player, Stats.MaximumPhysBaseDmg, 60f);
        AddStat(player, Stats.DefensePvm, 100f);
        AddStat(player, Stats.DefenseRatePvm, 100f);
        AddStat(player, Stats.DamageReceiveDecrement, 1f);
    }

    private async Task<BotPlayer> EnterBotAsync(string name, int level, Point position)
    {
        var character = this._world.Character();
        character.Name = name;
        var bot = new BotPlayer(this._world)
        {
            Account = new Model.Account { Id = Guid.NewGuid(), LoginName = name, PasswordHash = "-", IsBot = true },
        };
        await bot.PlayerState.TryAdvanceToAsync(PlayerState.LoginScreen).ConfigureAwait(false);
        await bot.PlayerState.TryAdvanceToAsync(PlayerState.Authenticated).ConfigureAwait(false);
        await bot.PlayerState.TryAdvanceToAsync(PlayerState.CharacterSelection).ConfigureAwait(false);
        Assert.That(await bot.EnterWorldAsync(character).ConfigureAwait(false), Is.True);
        await bot.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
        await this.PlaceAsync(bot, this._world.FirstMap, position).ConfigureAwait(false);
        SetCombatStats(bot, level);
        this._players.Add(bot);
        return bot;
    }

    private async Task<Player> EnterHumanAsync(string name, int level, GameMap map, Point position)
    {
        var character = this._world.Character();
        character.Name = name;
        var (player, _) = await this._world.EnterAsync(character).ConfigureAwait(false);
        player.Account!.IsBot = false;
        await this.PlaceAsync(player, map, position).ConfigureAwait(false);
        SetCombatStats(player, level);
        this._players.Add(player);
        return player;
    }

    private async Task PlaceAsync(Player player, GameMap map, Point position)
    {
        if (player.CurrentMap != map)
        {
            Assert.That(await player.WarpToAsync(PlayerWorld.Gate(map, position.X, position.Y, position.X, position.Y)).ConfigureAwait(false), Is.True);
            await player.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
        }
        else
        {
            await player.MoveAsync(position).ConfigureAwait(false);
        }
    }

    private async Task<Monster> SpawnMonsterAsync(GameMap map, byte x, byte y, int level)
    {
        var definition = MonsterAttributeTests.CreateDefinition(
            [
                (Stats.Level, level),
                (Stats.MaximumHealth, 500f),
                (Stats.MinimumPhysBaseDmg, 10f),
                (Stats.MaximumPhysBaseDmg, 10f),
                (Stats.DefenseBase, 0f),
                (Stats.AttackRatePvm, 10f),
                (Stats.DefenseRatePvm, 0f),
            ]);
        var monster = new Monster(new Model.MonsterSpawnArea { X1 = x, X2 = x, Y1 = y, Y2 = y }, definition, map, this._world.Realm, clock: this._world.Clock, randomizer: this._world.Random)
        {
            Position = new(x, y),
        };
        await monster.SpawnAsync().ConfigureAwait(false);
        this._monsters.Add(monster);
        return monster;
    }

    private sealed class TestHelperSettings(IMuHelperSettings inner) : IMuHelperSettings
    {
        public int BasicSkillId { get; set; } = inner.BasicSkillId;

        public int ActivationSkill1Id => inner.ActivationSkill1Id;

        public int ActivationSkill2Id => inner.ActivationSkill2Id;

        public int DelayMinSkill1 => inner.DelayMinSkill1;

        public int DelayMinSkill2 => inner.DelayMinSkill2;

        public bool Skill1UseTimer => inner.Skill1UseTimer;

        public bool Skill1UseCondition => inner.Skill1UseCondition;

        public bool Skill1ConditionAttacking => inner.Skill1ConditionAttacking;

        public int Skill1SubCondition => inner.Skill1SubCondition;

        public bool Skill2UseTimer => inner.Skill2UseTimer;

        public bool Skill2UseCondition => inner.Skill2UseCondition;

        public bool Skill2ConditionAttacking => inner.Skill2ConditionAttacking;

        public int Skill2SubCondition => inner.Skill2SubCondition;

        public bool UseCombo => inner.UseCombo;

        public int HuntingRange { get; set; } = inner.HuntingRange;

        public int MaxSecondsAway => inner.MaxSecondsAway;

        public bool LongRangeCounterAttack => inner.LongRangeCounterAttack;

        public bool ReturnToOriginalPosition => inner.ReturnToOriginalPosition;

        public int BuffSkill0Id { get; set; } = inner.BuffSkill0Id;

        public int BuffSkill1Id => inner.BuffSkill1Id;

        public int BuffSkill2Id => inner.BuffSkill2Id;

        public bool BuffOnDuration { get; set; } = inner.BuffOnDuration;

        public bool BuffDurationForParty { get; set; } = inner.BuffDurationForParty;

        public int BuffCastIntervalSeconds => inner.BuffCastIntervalSeconds;

        public bool AutoHeal => inner.AutoHeal;

        public int HealThresholdPercent => inner.HealThresholdPercent;

        public bool UseDrainLife => inner.UseDrainLife;

        public bool UseHealPotion => inner.UseHealPotion;

        public int PotionThresholdPercent => inner.PotionThresholdPercent;

        public bool SupportParty { get; set; } = inner.SupportParty;

        public bool AutoHealParty { get; set; } = inner.AutoHealParty;

        public int HealPartyThresholdPercent { get; set; } = inner.HealPartyThresholdPercent;

        public bool UseDarkRaven => inner.UseDarkRaven;

        public int DarkRavenMode => inner.DarkRavenMode;

        public int ObtainRange => inner.ObtainRange;

        public bool PickAllItems => inner.PickAllItems;

        public bool PickSelectItems => inner.PickSelectItems;

        public bool PickJewel => inner.PickJewel;

        public bool PickZen => inner.PickZen;

        public bool PickAncient => inner.PickAncient;

        public bool PickExcellent => inner.PickExcellent;

        public bool PickExtraItems => inner.PickExtraItems;

        public IReadOnlyList<string> ExtraItemNames => inner.ExtraItemNames;

        public bool RepairItem => inner.RepairItem;

        public bool UseSelfDefense => inner.UseSelfDefense;

        public bool AutoAcceptFriend => inner.AutoAcceptFriend;

        public bool AutoAcceptGuild => inner.AutoAcceptGuild;

        public bool FallbackBasicAttack => inner.FallbackBasicAttack;

        public bool AutoAcceptAnyone => inner.AutoAcceptAnyone;

        public bool AutoSelectBestSkill => inner.AutoSelectBestSkill;

        public bool AutoSelectBuffs => inner.AutoSelectBuffs;

        public bool UseManaPotion => inner.UseManaPotion;

        public bool OnlyHuntSafeMonsters { get; set; } = inner.OnlyHuntSafeMonsters;

        public bool PickUpgradeItems => inner.PickUpgradeItems;
    }
}
