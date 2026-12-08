// <copyright file="RankEightActiveSkillsGameplayTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.PlayerActions.Skills;
using HNMO.GameLogic.Views;
using HNMO.Persistence.Initialization.Skills;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;
using Microsoft.Extensions.Logging.Abstractions;

/// <summary>
/// What the rank 6-9 active skills of the master tree do in game: Iron Defense's buff and cool time, Cure, Party Healing's
/// amounts, Blind, Bless and Blood Howling's bleeding.
/// </summary>
[TestFixture]
public class RankEightActiveSkillsGameplayTest
{
    private GameConfiguration _configuration = null!;

    /// <summary>Creates the Season 6 data once.</summary>
    /// <returns>A task.</returns>
    [OneTimeSetUp]
    public async Task SetUpAsync()
    {
        var provider = new InMemoryPersistenceContextProvider();
        await new Persistence.Initialization.VersionSeasonSix.DataInitialization(provider, new NullLoggerFactory()).CreateInitialDataAsync(1, false).ConfigureAwait(false);
        using var context = provider.CreateNewContext();
        this._configuration = (await context.GetAsync<GameConfiguration>().ConfigureAwait(false)).First();
    }

    /// <summary>Restores the roll and the clock.</summary>
    [TearDown]
    public void TearDown()
    {
        MasterSkillProcs.Roll = chance => Rand.NextRandomBool(chance);
        CooldownSkillPlugInBase.UtcNow = () => DateTime.UtcNow;
    }

    /// <summary>
    /// Each cool-time plug-in holds its skill back exactly as long as the skill data's <c>Delay</c> (<see cref="SkillDelays"/>),
    /// which both clients show as the cooldown: a skill the client shows as ready is never refused for cooling down. Cure's
    /// plug-in held it back for 20 s while the data says 3 s (owner decision, 5 Dec 2026: 3 s).
    /// </summary>
    [Test]
    public void EveryCoolTimePlugInMatchesTheSkillDelay()
    {
        var plugIns = typeof(CooldownSkillPlugInBase).Assembly.GetTypes()
            .Where(t => t.IsSubclassOf(typeof(CooldownSkillPlugInBase)) && !t.IsAbstract && t.GetConstructor(Type.EmptyTypes) is not null)
            .Select(t => (CooldownSkillPlugInBase)Activator.CreateInstance(t)!)
            .ToList();

        Assert.That(plugIns.Select(p => p.Key), Is.SupersetOf(new short[] { 425, 426, 427, 461, 521, 565 }));
        foreach (var plugIn in plugIns)
        {
            Assert.That(plugIn.CoolTime, Is.EqualTo(SkillDelays.GetDelay(plugIn.Key)), $"skill {plugIn.Key} ({plugIn.GetType().Name})");
        }

        Assert.That(new CureSkillPlugIn().CoolTime, Is.EqualTo(TimeSpan.FromSeconds(3)));
    }

    /// <summary>Iron Defense adds 800 defense and health plus the strengthener's bonus, and can't be cast again for a minute.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task IronDefenseBuffsAndCoolsDownAsync()
    {
        var gameContext = this.CreateGameContext();
        var lord = await this.CreatePlayerAsync(gameContext, 17, (SkillNumber.IronDefenseLordEmperor, 10), (SkillNumber.IronDefenseStr, 20)).ConfigureAwait(false);
        lord.Attributes![Stats.CurrentMana] = 1000;
        lord.Attributes[Stats.CurrentAbility] = 1000;
        Assert.That(lord.Attributes[Stats.IronDefenseBonus], Is.EqualTo(53.2f).Within(0.01f));
        var defenseBefore = lord.Attributes[Stats.DefenseFinal];
        var healthBefore = lord.Attributes[Stats.MaximumHealth];
        await lord.ApplyMagicEffectAsync(lord, lord.SkillList!.GetSkill((ushort)SkillNumber.IronDefenseStr)!).ConfigureAwait(false);

        Assert.That(lord.MagicEffectList.ContainsEffect((short)MagicEffectNumber.IronDefense), Is.True);
        Assert.That(lord.Attributes[Stats.DefenseFinal] - defenseBefore, Is.EqualTo(853.2f).Within(1f));
        Assert.That(lord.Attributes[Stats.MaximumHealth] - healthBefore, Is.EqualTo(853.2f).Within(1f));

        // The cool time starts when a cast spends mana or AG, and ends after the plug-in's time.
        var now = new DateTime(2026, 12, 4, 12, 0, 0, DateTimeKind.Utc);
        CooldownSkillPlugInBase.UtcNow = () => now;
        var plugIn = new SpendingIronDefensePlugIn();
        await plugIn.PerformSkillAsync(lord, lord, (ushort)SkillNumber.IronDefenseStr).ConfigureAwait(false);
        Assert.That(plugIn.Casts, Is.EqualTo(1));
        Assert.That(CooldownSkillPlugInBase.IsCoolingDown(lord, 521), Is.True);
        await plugIn.PerformSkillAsync(lord, lord, (ushort)SkillNumber.IronDefenseStr).ConfigureAwait(false);
        Assert.That(plugIn.Casts, Is.EqualTo(1), "cooling down");
        now = now.AddSeconds(61);
        Assert.That(CooldownSkillPlugInBase.IsCoolingDown(lord, 521), Is.False);
        await plugIn.PerformSkillAsync(lord, lord, (ushort)SkillNumber.IronDefenseStr).ConfigureAwait(false);
        Assert.That(plugIn.Casts, Is.EqualTo(2));
    }

    /// <summary>
    /// The cool time is kept by character: another character chosen on the same connection casts at once, and the first
    /// character, chosen again (a relog), is still cooling down.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task CoolTimeIsKeptByCharacterAsync()
    {
        var gameContext = this.CreateGameContext();
        var lord = await this.CreatePlayerAsync(gameContext, 17, (SkillNumber.IronDefenseLordEmperor, 10), (SkillNumber.IronDefenseStr, 20)).ConfigureAwait(false);
        lord.Attributes![Stats.CurrentMana] = 1000;
        lord.Attributes[Stats.CurrentAbility] = 1000;
        var character = lord.SelectedCharacter!;
        var first = Guid.NewGuid();
        character.Id = first;

        var now = new DateTime(2026, 12, 6, 12, 0, 0, DateTimeKind.Utc);
        CooldownSkillPlugInBase.UtcNow = () => now;
        var plugIn = new SpendingIronDefensePlugIn();
        await plugIn.PerformSkillAsync(lord, lord, (ushort)SkillNumber.IronDefenseStr).ConfigureAwait(false);
        Assert.That(CooldownSkillPlugInBase.IsCoolingDown(lord, 521), Is.True);

        character.Id = Guid.NewGuid();
        Assert.That(CooldownSkillPlugInBase.IsCoolingDown(lord, 521), Is.False, "another character");
        await plugIn.PerformSkillAsync(lord, lord, (ushort)SkillNumber.IronDefenseStr).ConfigureAwait(false);
        Assert.That(plugIn.Casts, Is.EqualTo(2));

        character.Id = first;
        Assert.That(CooldownSkillPlugInBase.IsCoolingDown(lord, 521), Is.True, "the first character, chosen again");
        await plugIn.PerformSkillAsync(lord, lord, (ushort)SkillNumber.IronDefenseStr).ConfigureAwait(false);
        Assert.That(plugIn.Casts, Is.EqualTo(2));
    }

    /// <summary>
    /// The cool time belongs to the character in its Realm: a new connection on the same Realm still cools down,
    /// while another Realm (or restarted context) starts fresh.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task CoolTimeSurvivesReconnectAndIsIsolatedPerRealmAsync()
    {
        var realmA = this.CreateGameContext();
        var realmB = this.CreateGameContext();
        var sharedCharacterId = Guid.NewGuid();

        var conn1 = await this.CreatePlayerAsync(realmA, 17, (SkillNumber.IronDefenseLordEmperor, 10), (SkillNumber.IronDefenseStr, 20)).ConfigureAwait(false);
        conn1.SelectedCharacter!.Id = sharedCharacterId;
        conn1.Attributes![Stats.CurrentMana] = 1000;
        conn1.Attributes[Stats.CurrentAbility] = 1000;

        var now = new DateTime(2026, 12, 6, 12, 0, 0, DateTimeKind.Utc);
        CooldownSkillPlugInBase.UtcNow = () => now;
        var plugIn = new SpendingIronDefensePlugIn();
        await plugIn.PerformSkillAsync(conn1, conn1, (ushort)SkillNumber.IronDefenseStr).ConfigureAwait(false);
        Assert.That(plugIn.Casts, Is.EqualTo(1));

        var conn2 = await this.CreatePlayerAsync(realmA, 17, (SkillNumber.IronDefenseLordEmperor, 10), (SkillNumber.IronDefenseStr, 20)).ConfigureAwait(false);
        conn2.SelectedCharacter!.Id = sharedCharacterId;
        conn2.Attributes![Stats.CurrentMana] = 1000;
        conn2.Attributes[Stats.CurrentAbility] = 1000;
        Assert.That(CooldownSkillPlugInBase.IsCoolingDown(conn2, 521), Is.True, "cooldown must survive disconnect/reconnect in same Realm");
        await plugIn.PerformSkillAsync(conn2, conn2, (ushort)SkillNumber.IronDefenseStr).ConfigureAwait(false);
        Assert.That(plugIn.Casts, Is.EqualTo(1));

        var otherRealmConn = await this.CreatePlayerAsync(realmB, 17, (SkillNumber.IronDefenseLordEmperor, 10), (SkillNumber.IronDefenseStr, 20)).ConfigureAwait(false);
        otherRealmConn.SelectedCharacter!.Id = sharedCharacterId;
        otherRealmConn.Attributes![Stats.CurrentMana] = 1000;
        otherRealmConn.Attributes[Stats.CurrentAbility] = 1000;
        Assert.That(CooldownSkillPlugInBase.IsCoolingDown(otherRealmConn, 521), Is.False, "cooldown must not leak to another Realm");
        await plugIn.PerformSkillAsync(otherRealmConn, otherRealmConn, (ushort)SkillNumber.IronDefenseStr).ConfigureAwait(false);
        Assert.That(plugIn.Casts, Is.EqualTo(2));
    }

    /// <summary>Cure takes poison and stun off; buffs stay.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task CureTakesTheDebuffsOffAsync()
    {
        var gameContext = this.CreateGameContext();
        var elf = await this.CreatePlayerAsync(gameContext, 11).ConfigureAwait(false);
        var knight = await this.CreatePlayerAsync(gameContext, 7, (SkillNumber.DeathStab, 0), (SkillNumber.DeathStabStrengthener, 10), (SkillNumber.DeathStabProficiency, 10), (SkillNumber.DeathStabMastery, 10)).ConfigureAwait(false);
        MasterSkillProcs.Roll = _ => true;
        await MasterSkillProcs.ApplyAsync(knight, elf, knight.SkillList!.GetSkill((ushort)SkillNumber.DeathStabMastery)!).ConfigureAwait(false);
        Assert.That(elf.MagicEffectList.ContainsEffect(0x3D), Is.True);
        Assert.That(elf.MagicEffectList.ContainsEffect(0x4B), Is.True);

        Assert.That(await CureSkillPlugIn.CureAsync(elf).ConfigureAwait(false), Is.EqualTo(2));
        Assert.That(elf.MagicEffectList.ContainsEffect(0x3D), Is.False);
        Assert.That(elf.MagicEffectList.ContainsEffect(0x4B), Is.False);
    }

    /// <summary>Party Healing heals as Heal; the strengthener adds its percentage; without a party only the target.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task PartyHealingHealsAsHealPlusTheStrengthenerAsync()
    {
        var gameContext = this.CreateGameContext();
        var elf = await this.CreatePlayerAsync(gameContext, 11, (SkillNumber.PartyHealing, 10), (SkillNumber.PartyHealingStr, 20)).ConfigureAwait(false);
        var energy = elf.Attributes![Stats.TotalEnergy];
        var heal = 5 + (energy / 5);
        Assert.That(PartyHealingSkillPlugIn.GetHealth(elf, elf.SkillList!.GetSkill((ushort)SkillNumber.PartyHealing)!), Is.EqualTo(heal).Within(0.5f));
        Assert.That(PartyHealingSkillPlugIn.GetHealth(elf, elf.SkillList.GetSkill((ushort)SkillNumber.PartyHealingStr)!), Is.EqualTo(heal * 1.4408f).Within(0.5f));
        Assert.That(PartyHealingSkillPlugIn.DetermineTargets(elf), Is.EqualTo(new[] { elf }));
    }

    /// <summary>Blind halves the attack rate of the target for its duration; the strengthener can stun.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task BlindHalvesTheAttackRateAsync()
    {
        var gameContext = this.CreateGameContext();
        var summoner = await this.CreatePlayerAsync(gameContext, 23, (SkillNumber.Blind, 10), (SkillNumber.BlindStrengthener, 20)).ConfigureAwait(false);
        var victim = await this.CreatePlayerAsync(gameContext, 7).ConfigureAwait(false);
        var before = victim.Attributes![Stats.AttackRatePvm];
        MasterSkillProcs.Roll = _ => true;

        var blinded = await BlindSkillPlugIn.BlindAsync(summoner, victim, summoner.SkillList!.GetSkill((ushort)SkillNumber.BlindStrengthener)!).ConfigureAwait(false);

        Assert.That(blinded, Is.EqualTo(new IAttackable[] { victim }));
        Assert.That(victim.MagicEffectList.ContainsEffect(0x49), Is.True);
        Assert.That(victim.Attributes[Stats.AttackRatePvm], Is.EqualTo(before * 0.5f).Within(0.5f));
        Assert.That(victim.MagicEffectList.ContainsEffect(0x3D), Is.True, "Blind Strengthener's stun");
    }

    /// <summary>While Blood Howling is active, a hit makes the target bleed.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task BloodHowlingMakesTheTargetBleedAsync()
    {
        var gameContext = this.CreateGameContext();
        var fighter = await this.CreatePlayerAsync(gameContext, 25, (SkillNumber.KillingBlow, 0)).ConfigureAwait(false);
        var victim = await this.CreatePlayerAsync(gameContext, 7).ConfigureAwait(false);
        var hit = fighter.SkillList!.GetSkill((ushort)SkillNumber.KillingBlow)!;

        MasterSkillProcs.Roll = _ => true;
        Assert.That(await MasterSkillProcs.ApplyAsync(fighter, victim, hit).ConfigureAwait(false), Is.Empty, "not without Blood Howling");

        fighter.Attributes!.AddElement(new SimpleElement(0.1f, AggregateType.AddRaw), Stats.BloodHowlingChance);
        Assert.That(await MasterSkillProcs.ApplyAsync(fighter, victim, hit).ConfigureAwait(false), Is.EqualTo(new short[] { 565 }));
        Assert.That(victim.MagicEffectList.ContainsEffect(0x4B), Is.True);
    }

    /// <summary>Bless adds one of every stat per 100 energy of the caster, plus the strengthener's bonus.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task BlessAddsStatsAsync()
    {
        var gameContext = this.CreateGameContext();
        var elf = await this.CreatePlayerAsync(gameContext, 11, (SkillNumber.Bless, 10), (SkillNumber.BlessStrengthener, 1)).ConfigureAwait(false);
        var knight = await this.CreatePlayerAsync(gameContext, 7).ConfigureAwait(false);
        elf.Attributes![Stats.BaseEnergy] = 1000;
        var strengthBefore = knight.Attributes![Stats.TotalStrength];

        await knight.ApplyMagicEffectAsync(elf, elf.SkillList!.GetSkill((ushort)SkillNumber.BlessStrengthener)!).ConfigureAwait(false);

        var expected = (elf.Attributes[Stats.BaseEnergy] / 100) + 8.03f;
        Assert.That(knight.Attributes[Stats.TotalStrength] - strengthBefore, Is.EqualTo(expected).Within(0.5f));
    }

    private GameContext CreateGameContext()
    {
        var mapInit = new MapInitializer(this._configuration, new NullLogger<MapInitializer>(), NullDropGenerator.Instance, null);
        var gameContext = new GameContext(this._configuration, new InMemoryPersistenceContextProvider(), mapInit, new NullLoggerFactory(), new PlugInManager(null, new NullLoggerFactory(), null, null), NullDropGenerator.Instance, new ConfigurationChangeMediator());
        mapInit.PlugInManager = gameContext.PlugInManager;
        mapInit.PathFinderPool = gameContext.PathFinderPool;
        return gameContext;
    }

    private async ValueTask<Player> CreatePlayerAsync(GameContext gameContext, byte classNumber, params (SkillNumber Number, int Level)[] skills)
    {
        var characterClass = this._configuration.CharacterClasses.First(c => c.Number == classNumber);
        var character = PlayerTestHelper.CreateCharacter(gameContext);
        character.CharacterClass = characterClass;
        character.Attributes.Clear();
        foreach (var definition in characterClass.StatAttributes)
        {
            character.Attributes.Add(new Persistence.BasicModel.StatAttribute(definition.Attribute!, definition.BaseValue));
        }

        foreach (var (number, level) in skills)
        {
            character.LearnedSkills.Add(new Persistence.BasicModel.SkillEntry { Skill = this._configuration.Skills.Single(s => s.Number == (short)number), Level = level });
        }

        var player = new TestPlayer(gameContext);
        await PlayerTestHelper.EnterWorldAsync(player, character).ConfigureAwait(false);
        player.IsAlive = true;
        return player;
    }

    /// <summary>Iron Defense's plug-in whose cast only spends mana (the test player stands in the safezone).</summary>
    private sealed class SpendingIronDefensePlugIn : IronDefenseSkillPlugIn
    {
        public int Casts { get; private set; }

        protected override ValueTask PerformCooledSkillAsync(Player player, IAttackable target, ushort skillId)
        {
            player.Attributes![Stats.CurrentMana] -= 64;
            this.Casts++;
            return ValueTask.CompletedTask;
        }
    }

    private sealed class TestPlayer : Player
    {
        public TestPlayer(IGameContext gameContext)
            : base(gameContext)
        {
        }

        protected override ICustomPlugInContainer<IViewPlugIn> CreateViewPlugInContainer() => new MockViewPlugInContainer();
    }
}
