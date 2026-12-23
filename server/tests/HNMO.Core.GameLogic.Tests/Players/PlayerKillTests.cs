// <copyright file="PlayerKillTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.Players;

using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Tests.Bridge;
using HNMO.GameLogic.Tests.NPC;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests of attacks of a player, and of what the player gets for a kill.</summary>
[TestFixture]
internal class PlayerKillTests
{
    private readonly List<IDisposable> _monsters = [];
    private PlayerWorld _world = null!;
    private Player _player = null!;
    private PlayerViews _views = null!;

    [SetUp]
    public void SetUp()
    {
        this._world = new();
        foreach (var (attribute, value) in new[]
                 {
                     (Stats.MaximumHealth, 100f), (Stats.MaximumMana, 80f), (Stats.MaximumAbility, 40f), (Stats.MaximumShield, 60f), (Stats.AttackRatePvm, 1000f),
                     (Stats.MinimumPhysBaseDmg, 10f), (Stats.MaximumPhysBaseDmg, 10f), (Stats.ExperienceRate, 1f), (Stats.MasterExperienceRate, 1f),
                     (Stats.PointsPerLevelUp, 5f), (Stats.MasterPointsPerLevelUp, 1f), (Stats.DurabilityReductionFactor, 1f), (Stats.AttackDamageIncrease, 1f),
                     (Stats.HealthAfterMonsterKillAbsolute, 7f), (Stats.ManaAfterMonsterKillMultiplier, 0.1f),
                 })
        {
            this._world.Class.BaseAttributeValues.Add(new Model.ConstValueAttribute(value, ModelBuilder.Stored(attribute)) { Id = Guid.NewGuid() });
        }

        this._world.Class.AttributeCombinations.Add(Relation(Stats.Level));
        this._world.Class.AttributeCombinations.Add(Relation(Stats.MasterLevel));
    }

    [TearDown]
    public async Task TearDownAsync()
    {
        this._monsters.ForEach(x => x.Dispose());
        this._monsters.Clear();
        await this._player.DisposeAsync().ConfigureAwait(false);
        Assert.That(this._world.Logger.Errors, Is.Empty);
    }

    /// <summary>An attack hits with the damage of the formulas.</summary>
    [Test]
    public async Task AttacksAsync()
    {
        await this.EnterAsync().ConfigureAwait(false);
        var monster = await this.SpawnAsync(20).ConfigureAwait(false);
        var hit = await this._player.AttackAsync(monster).ConfigureAwait(false);
        Assert.That((hit!.Value.Hit.HealthDamage, monster.CurrentHealth), Is.EqualTo((10u, 90)));
        Assert.That(monster.Damages.Single().Attacker, Is.EqualTo(this._player));
    }

    /// <summary>The factor and a completed combo make a skill stronger.</summary>
    [Test]
    public async Task SkillAsync()
    {
        this._world.Class.BaseAttributeValues.Add(new Model.ConstValueAttribute(1, ModelBuilder.Stored(Stats.SkillMultiplier)) { Id = Guid.NewGuid() });
        await this.EnterAsync().ConfigureAwait(false);
        var monster = await this.SpawnAsync(1).ConfigureAwait(false);
        var skill = new AttackSkill(DamageType.Physical, 0);
        var plain = await this._player.AttackAsync(monster, skill).ConfigureAwait(false);
        var stronger = await this._player.AttackAsync(monster, skill, damageFactor: 3).ConfigureAwait(false);
        var combo = await this._player.AttackAsync(monster, skill, true).ConfigureAwait(false);
        Assert.That(new[] { plain, stronger }.Select(x => x!.Value.Hit.HealthDamage), Is.EqualTo(new[] { 10u, 30u }));
        Assert.That((combo!.Value.Hit.Attributes & DamageAttributes.Combo) != 0, Is.True);
    }

    /// <summary>The dead don't attack, and nobody attacks the dead or somebody on another map.</summary>
    [Test]
    public async Task NoAttackAsync()
    {
        await this.EnterAsync().ConfigureAwait(false);
        var (other, _) = await this._world.EnterAsync(this.CreateCharacter()).ConfigureAwait(false);
        await other.WarpToAsync(PlayerWorld.Gate(this._world.SecondMap, 5, 5, 5, 5)).ConfigureAwait(false);
        await other.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
        Assert.That(await this._player.AttackAsync(other).ConfigureAwait(false), Is.Null);
        var monster = await this.SpawnAsync(1).ConfigureAwait(false);
        await monster.TakeHitAsync(Hit(500), TestCombatant.Monster()).ConfigureAwait(false);
        Assert.That(await this._player.AttackAsync(monster).ConfigureAwait(false), Is.Null);
        var living = await this.SpawnAsync(1).ConfigureAwait(false);
        await this._player.TakeHitAsync(Hit(500), TestCombatant.Monster()).ConfigureAwait(false);
        Assert.That(await this._player.AttackAsync(living).ConfigureAwait(false), Is.Null);
        Assert.That(living.CurrentHealth, Is.EqualTo(100));
        await other.DisposeAsync().ConfigureAwait(false);
    }

    /// <summary>The weapon in the left hand wears off by the damage: 10 / 69.</summary>
    [Test]
    public async Task WeaponWearsOffAsync()
    {
        var weapon = this.AddItem(EquipmentSlots.LeftHandSlot, 20);
        await this.EnterAsync().ConfigureAwait(false);
        var monster = await this.SpawnAsync(20).ConfigureAwait(false);
        await this._player.AttackAsync(monster).ConfigureAwait(false);
        Assert.That(weapon.Durability, Is.EqualTo(20 - (10 / 69.0)).Within(1e-9));
        Assert.That(() => this._views.TakeLog(), Has.One.StartsWith("durability").After(2000, 5));
    }

    /// <summary>Of two weapons, a draw after those of the hit selects the one which wears off.</summary>
    /// <param name="drawn">The drawn hand.</param>
    [TestCase(0)]
    [TestCase(1)]
    public async Task TwoWeaponsAsync(int drawn)
    {
        var left = this.AddItem(EquipmentSlots.LeftHandSlot, 20);
        var right = this.AddItem(EquipmentSlots.RightHandSlot, 20);
        this._world.Class.BaseAttributeValues.Add(new Model.ConstValueAttribute(1, ModelBuilder.Stored(Stats.HasDoubleWield)) { Id = Guid.NewGuid() });
        var random = new DrawingRandom(drawn);
        this._world.Random = random;
        await this.EnterAsync().ConfigureAwait(false);
        var monster = await this.SpawnAsync(20).ConfigureAwait(false);
        random.Ranges.Clear();
        await this._player.AttackAsync(monster).ConfigureAwait(false);
        Assert.That((left.Durability < 20, right.Durability < 20), Is.EqualTo((drawn == 0, drawn == 1)));
        Assert.That(random.Ranges[^1], Is.EqualTo((0, 2)));
    }

    /// <summary>A miss wears off no weapon, and needs no draw for it.</summary>
    [Test]
    public async Task MissWithTwoWeaponsAsync()
    {
        var weapons = new[] { this.AddItem(EquipmentSlots.LeftHandSlot, 20), this.AddItem(EquipmentSlots.RightHandSlot, 20) };
        this._world.Class.BaseAttributeValues.Add(new Model.ConstValueAttribute(1, ModelBuilder.Stored(Stats.HasDoubleWield)) { Id = Guid.NewGuid() });
        var random = new DrawingRandom(0) { Double = 1 };
        this._world.Random = random;
        await this.EnterAsync().ConfigureAwait(false);
        var monster = await this.SpawnAsync(20).ConfigureAwait(false);
        monster.Attributes.AddElement(new SimpleElement(1_000_000, AggregateType.AddRaw), Stats.DefenseRatePvm);
        random.Ranges.Clear();
        var hit = await this._player.AttackAsync(monster).ConfigureAwait(false);
        Assert.That((hit!.Value.Hit.TotalDamage, random.Ranges.Count), Is.EqualTo((0u, 0)));
        Assert.That(weapons.Select(x => x.Durability), Is.All.EqualTo(20));
    }

    /// <summary>Each shot takes ammunition, also when it misses, until nothing is left.</summary>
    [Test]
    public async Task AmmunitionAsync()
    {
        var arrows = this.AddItem(EquipmentSlots.RightHandSlot, 3, true);
        this._world.Class.BaseAttributeValues.Add(new Model.ConstValueAttribute(2, ModelBuilder.Stored(Stats.AmmunitionConsumptionRate)) { Id = Guid.NewGuid() });
        await this.EnterAsync().ConfigureAwait(false);
        Assert.That(this._player.Attributes![Stats.AmmunitionAmount], Is.EqualTo(3));
        var monster = await this.SpawnAsync(20).ConfigureAwait(false);
        await this._player.AttackAsync(monster).ConfigureAwait(false);
        Assert.That((arrows.Durability, this._player.Attributes[Stats.AmmunitionAmount]), Is.EqualTo((1.0, 1f)));
        await this._player.AttackAsync(monster).ConfigureAwait(false);
        Assert.That((arrows.Durability, this._player.Attributes[Stats.AmmunitionAmount]), Is.EqualTo((0.0, 0f)));
        Assert.That(() => this._views.TakeLog().Where(x => x.StartsWith("durability", StringComparison.Ordinal)), Is.EqualTo(new[] { "durability 1", "durability 0" }).After(100));
    }

    /// <summary>Who takes off the arrows has none anymore.</summary>
    [Test]
    public async Task AmmunitionIsTakenOffAsync()
    {
        var arrows = this.AddItem(EquipmentSlots.RightHandSlot, 3, true);
        await this.EnterAsync().ConfigureAwait(false);
        await this._player.Inventory!.RemoveItemAsync(arrows).ConfigureAwait(false);
        Assert.That(this._player.Attributes![Stats.AmmunitionAmount], Is.Zero);
    }

    /// <summary>A kill gives experience by the level of the monster, and health and mana for the own blow.</summary>
    [Test]
    public async Task KillAsync()
    {
        await this.EnterAsync(100).ConfigureAwait(false);
        this._views.TakeLog();
        await this.KillAsync(120).ConfigureAwait(false);
        var expected = (int)BaseExperience.Of(120, 100, false);
        Assert.That(this._player.SelectedCharacter!.Experience, Is.EqualTo(expected));
        Assert.That((this._player.Attributes![Stats.CurrentHealth], this._player.Attributes[Stats.CurrentMana]), Is.EqualTo((57f, 28f)));
        Assert.That(() => this._views.TakeLog(), Is.SupersetOf(new[] { $"Normal +{expected} by a kill", "Current Health 57", "Current Mana 28" }).After(200));
    }

    /// <summary>The rates of the server, the character and the map multiply; the bonus of the character is added to its rate.</summary>
    [Test]
    public async Task RatesAsync()
    {
        this._world.ExperienceRates = new(3, 100);
        this._world.FirstMap.Definition.ExpMultiplier = 2;
        this._world.Class.BaseAttributeValues.Add(new Model.ConstValueAttribute(0.5f, ModelBuilder.Stored(Stats.BonusExperienceRate)) { Id = Guid.NewGuid() });
        await this.EnterAsync(100).ConfigureAwait(false);
        await this.KillAsync(120).ConfigureAwait(false);
        var expected = (int)(BaseExperience.Of(120, 100, false) * 3 * 1.5f * 2);
        Assert.That(this._player.SelectedCharacter!.Experience, Is.EqualTo(expected));
    }

    /// <summary>With a range the experience is drawn.</summary>
    [Test]
    public async Task RandomExperienceAsync()
    {
        this._world.Class.BaseAttributeValues.Add(new Model.ConstValueAttribute(0.8f, ModelBuilder.Stored(Stats.RandomExperienceMinMultiplier)) { Id = Guid.NewGuid() });
        this._world.Class.BaseAttributeValues.Add(new Model.ConstValueAttribute(1.2f, ModelBuilder.Stored(Stats.RandomExperienceMaxMultiplier)) { Id = Guid.NewGuid() });
        await this.EnterAsync(100).ConfigureAwait(false);
        await this.KillAsync(12, new DrawingRandom(0)).ConfigureAwait(false);
        var expected = (int)(BaseExperience.Of(12, 100, false) * 0.8f);
        Assert.That(this._player.SelectedCharacter!.Experience, Is.EqualTo(expected));
    }

    /// <summary>A plug-in can change the experience before the draw, and another one hears what was gained.</summary>
    [Test]
    public async Task PlugInsAsync()
    {
        var plugIn = new ExperiencePlugIn();
        this._world.PlugInManager.RegisterPlugInAtPlugInPoint<IExperienceCalculationPlugIn>(plugIn);
        this._world.PlugInManager.RegisterPlugInAtPlugInPoint<IPlayerGainedExperiencePlugIn>(plugIn);
        this._world.PlugInManager.RegisterPlugInAtPlugInPoint<ICharacterLevelUpPlugIn>(plugIn);
        await this.EnterAsync(100).ConfigureAwait(false);
        await this.KillAsync(12).ConfigureAwait(false);
        var expected = (int)(BaseExperience.Of(12, 100, false) * 2);
        Assert.That(this._player.SelectedCharacter!.Experience, Is.EqualTo(expected));
        await this._player.AddExperienceAsync((int)ExperienceTables.CreateNormal(110)[101]).ConfigureAwait(false);
        Assert.That(plugIn.Log, Is.EqualTo(new[] { $"gained {expected}", "level 101" }));
    }

    /// <summary>A summoned monster gives nothing but its killer's recovery, and a monster which dies by another one gives nobody anything.</summary>
    [Test]
    public async Task WorthlessKillsAsync()
    {
        await this.EnterAsync().ConfigureAwait(false);
        await this.KillAsync(12, summoner: TestCombatant.Player()).ConfigureAwait(false);
        var monster = await this.SpawnAsync(12).ConfigureAwait(false);
        await monster.TakeHitAsync(Hit(500), TestCombatant.Monster()).ConfigureAwait(false);
        Assert.That(this._player.SelectedCharacter!.Experience, Is.Zero);
        Assert.That(this._views.TakeLog(), Has.None.Contains(" +0"));
    }

    /// <summary>For the kill of its pet or its summoned monster a player gets experience, but no health.</summary>
    /// <param name="kind">What struck the blow.</param>
    [TestCase(CombatantKind.Pet)]
    [TestCase(CombatantKind.SummonedMonster)]
    public async Task KillOfAHelperAsync(CombatantKind kind)
    {
        await this.EnterAsync(100).ConfigureAwait(false);
        var monster = await this.SpawnAsync(120).ConfigureAwait(false);
        await monster.TakeHitAsync(Hit(500), new Helper(kind, this._player)).ConfigureAwait(false);
        Assert.That((this._player.SelectedCharacter!.Experience, this._player.Attributes![Stats.CurrentHealth]), Is.EqualTo(((long)BaseExperience.Of(120, 100, false), 50f)));
    }

    /// <summary>If experience is shared by damage, each one gets the own part; otherwise the killer gets all.</summary>
    /// <param name="isShared">Whether it's shared.</param>
    /// <param name="first">The experience of the one who dealt 25 %.</param>
    /// <param name="killer">The experience of the killer.</param>
    [TestCase(false, 0L, 185L)]
    [TestCase(true, 46L, 139L)]
    public async Task SharedExperienceAsync(bool isShared, long first, long killer)
    {
        await this.EnterAsync().ConfigureAwait(false);
        var (other, _) = await this._world.EnterAsync(this.CreateCharacter()).ConfigureAwait(false);
        var monster = await this.SpawnAsync(12, isShared: isShared).ConfigureAwait(false);
        await monster.TakeHitAsync(Hit(25), other).ConfigureAwait(false);
        await monster.TakeHitAsync(Hit(75), this._player).ConfigureAwait(false);
        Assert.That((other.SelectedCharacter!.Experience, this._player.SelectedCharacter!.Experience), Is.EqualTo((first, killer)));
        await other.DisposeAsync().ConfigureAwait(false);
    }

    /// <summary>
    /// Members who see the killer share by their level, others of the party get nothing. If the experience is shared by damage, all
    /// members together get the part for their damage.
    /// </summary>
    /// <param name="isFar">Whether the other one is on another map.</param>
    /// <param name="share">The part of the damage which the party made; 0 if the experience isn't shared by damage.</param>
    [TestCase(false, 0)]
    [TestCase(true, 0)]
    [TestCase(false, 60)]
    public async Task PartyExperienceAsync(bool isFar, int share)
    {
        this._world.ExperienceRates = new(2, 3);
        await this.EnterAsync(3).ConfigureAwait(false);
        var (member, _) = await this._world.EnterAsync(this.CreateCharacter(10)).ConfigureAwait(false);
        var (stranger, _) = await this._world.EnterAsync(this.CreateCharacter()).ConfigureAwait(false);
        this._world.PartyManager.CreateParty(member, this._player);
        if (isFar)
        {
            await member.WarpToAsync(PlayerWorld.Gate(this._world.SecondMap, 5, 5, 5, 5)).ConfigureAwait(false);
        }

        var before = this.GetExperience(this._player, member, stranger);
        var monster = await this.SpawnAsync(50, isShared: share > 0).ConfigureAwait(false);
        if (share > 0)
        {
            await monster.TakeHitAsync(Hit((uint)(100 - share)), stranger).ConfigureAwait(false);
            await monster.TakeHitAsync(Hit(10), member).ConfigureAwait(false);
        }

        await monster.TakeHitAsync(Hit(500), this._player).ConfigureAwait(false);
        PartyExperienceMember[] members = isFar ? [new(1, 3, 2, 1, new(0, 0))] : [new(1, 10, 2, 1, new(0, 0)), new(1, 3, 2, 1, new(0, 0))];
        var expected = PartyExperience.Split(new(50, false, 1), members, share > 0 ? share / 100.0 : 1, new ScriptedRandomSource());
        var gained = this.GetExperience(this._player, member, stranger).Zip(before, (after, x) => after - x).ToArray();
        Assert.That(gained[..2], Is.EqualTo(isFar ? new long[] { expected[0], 0 } : [expected[1], expected[0]]));
        Assert.That(gained[2], share > 0 ? Is.GreaterThan(0) : Is.Zero);
        await member.DisposeAsync().ConfigureAwait(false);
        await stranger.DisposeAsync().ConfigureAwait(false);
    }

    /// <summary>The class, the rates and the random range of each member count, and the multipliers of the map and of the host.</summary>
    /// <param name="hasHostBonus">Whether the host has set another bonus.</param>
    [Test]
    public async Task PartyExperienceFactorsAsync([Values] bool hasHostBonus)
    {
        this._world.ExperienceRates = new(2, 3);
        this._world.FirstMap.Definition.ExpMultiplier = 1.5;
        var characters = new[] { 1, 4, 8 }.Select(this.CreateMember).ToArray();
        var others = new List<Player>();
        foreach (var character in characters[1..])
        {
            others.Add((await this._world.EnterAsync(character).ConfigureAwait(false)).Player);
        }

        await this.EnterAsync(400, characters[0]).ConfigureAwait(false);
        Func<int, bool, double>? bonus = hasHostBonus ? (count, isSet) => count + (isSet ? 10 : 0) : null;
        this._world.PartyManager.CreateParty(this._player, others[0])!.Add(others[1]);
        var members = new[] { 1, 4, 8 }.Select((x, i) => new PartyExperienceMember(x, i == 0 ? 400 : 100, i == 0 ? 3 : 2, x + 1, new(2, 5))).ToArray();
        var expected = PartyExperience.Split(new(100, false, 1.5f), members, 1, new RecordingRandomSource(7), bonus);
        var before = this.GetExperience([.. others]);
        var monster = await this.SpawnAsync(100).ConfigureAwait(false);
        var rewards = new KillRewards(this._world, false, new RecordingRandomSource(7)) { PartyBonus = bonus };
        await rewards.GiveAsync(monster, new(this._player, new HitInfo(500, 0, default), [], default)).ConfigureAwait(false);
        Assert.That(this._player.SelectedCharacter!.MasterExperience, Is.EqualTo(expected[0]));
        Assert.That(this.GetExperience([.. others]).Zip(before, (after, x) => after - x), Is.EqualTo(expected[1..]));
        foreach (var other in others)
        {
            await other.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>Plug-ins change and hear of the part of each member. Who can't gain any experience gets none, but its part still counts.</summary>
    [Test]
    public async Task PartyExperiencePlugInsAsync()
    {
        var plugIn = new ExperiencePlugIn();
        await this.EnterAsync(400).ConfigureAwait(false);
        var (member, _) = await this._world.EnterAsync(this.CreateCharacter(100)).ConfigureAwait(false);
        this._world.PartyManager.CreateParty(member, this._player);
        this._world.PlugInManager.RegisterPlugInAtPlugInPoint<IExperienceCalculationPlugIn>(plugIn);
        this._world.PlugInManager.RegisterPlugInAtPlugInPoint<IPlayerGainedExperiencePlugIn>(plugIn);
        PartyExperienceMember[] members = [new(1, 100, 1, 1, new(0, 0), x => x * 2), new(1, 400, 1, 1, new(0, 0), x => x * 2)];
        var expected = PartyExperience.Split(new(50, false, 1), members, 1, new ScriptedRandomSource());
        var monster = await this.SpawnAsync(50).ConfigureAwait(false);
        var rewards = new KillRewards(this._world, false, new ScriptedRandomSource());
        var sum = await rewards.GiveAsync(monster, new(this._player, new HitInfo(500, 0, default), [], default)).ConfigureAwait(false);
        Assert.That(plugIn.Log, Is.EqualTo(expected.Select(x => $"gained {x}")));
        Assert.That(sum, Is.EqualTo(new[] { member, this._player }.Zip(expected, (player, experience) => new GainedExperience(player, experience))));
        Assert.That(this._player.SelectedCharacter!.Experience, Is.Zero);
        await member.DisposeAsync().ConfigureAwait(false);
    }

    /// <summary>A new level gives points and fills up everything. Everybody sees it.</summary>
    [Test]
    public async Task LevelUpAsync()
    {
        await this.EnterAsync().ConfigureAwait(false);
        var (other, others) = await this._world.EnterAsync(this.CreateCharacter()).ConfigureAwait(false);
        this._views.TakeLog();
        var table = ExperienceTables.CreateNormal(10);
        await this._player.AddExperienceAsync((int)table[3] + 1).ConfigureAwait(false);
        var character = this._player.SelectedCharacter!;
        Assert.That((this._player.Attributes![Stats.Level], character.LevelUpPoints, character.Experience), Is.EqualTo((3f, 10, table[3] + 1)));
        Assert.That(
            new[] { Stats.CurrentHealth, Stats.CurrentMana, Stats.CurrentAbility, Stats.CurrentShield }.Select(x => this._player.Attributes[x]),
            Is.EqualTo(new[] { 100f, 80f, 40f, 60f }));
        await Task.Delay(50).ConfigureAwait(false);
        var log = this._views.TakeLog();
        Assert.That(log.Take(2), Is.EqualTo(new[] { $"Normal +{table[3] + 1}", "level 3" }));
        Assert.That(log, Has.One.EqualTo("me LevelUp").And.One.EqualTo("Current Health 100").And.One.Contains("level 3!"));
        Assert.That(others.TakeLog(), Is.EqualTo(new[] { "other LevelUp" }));
        await other.DisposeAsync().ConfigureAwait(false);
    }

    /// <summary>At the highest level a master class gains master experience from strong monsters, one level at a time.</summary>
    [Test]
    public async Task MasterLevelAsync()
    {
        this._world.Class.IsMasterClass = true;
        this._world.ExperienceRates = new(1, 1_000_000);
        await this.EnterAsync(400).ConfigureAwait(false);
        this._views.TakeLog();
        await this.KillAsync(94).ConfigureAwait(false);
        Assert.That(this._player.SelectedCharacter!.MasterExperience, Is.Zero);
        await this.KillAsync(95).ConfigureAwait(false);
        Assert.That((this._player.Attributes![Stats.MasterLevel], this._player.SelectedCharacter.MasterLevelUpPoints), Is.EqualTo((1f, 1)));
        Assert.That(this._player.SelectedCharacter.MasterExperience, Is.EqualTo(ExperienceTables.CreateMaster(200)[1]));
        await Task.Delay(50).ConfigureAwait(false);
        Assert.That(this._views.TakeLog(), Has.One.EqualTo("MonsterLevelTooLowForMasterExperience +0 by a kill").And.One.EqualTo("master level 1"));
    }

    /// <summary>A level which is reached by a late kill doesn't bring back the dead.</summary>
    [Test]
    public async Task LevelUpOfTheDeadAsync()
    {
        await this.EnterAsync().ConfigureAwait(false);
        await this._player.TakeHitAsync(Hit(500), TestCombatant.Monster()).ConfigureAwait(false);
        await this._player.AddExperienceAsync(100_000).ConfigureAwait(false);
        Assert.That((this._player.IsAlive, this._player.Attributes![Stats.Level] > 1), Is.EqualTo((false, true)));
    }

    /// <summary>None of many gains at the same time gets lost.</summary>
    [Test]
    public async Task ManyGainsAsync()
    {
        await this.EnterAsync().ConfigureAwait(false);
        await Task.WhenAll(Enumerable.Range(0, 200).Select(_ => Task.Run(() => this._player.AddExperienceAsync(1000).AsTask()))).ConfigureAwait(false);
        var level = (int)this._player.Attributes![Stats.Level];
        Assert.That((this._player.SelectedCharacter!.Experience, this._player.SelectedCharacter.LevelUpPoints), Is.EqualTo((200_000L, (level - 1) * 5)));
    }

    /// <summary>Who kills a harmless player becomes an outlaw, and everybody sees it.</summary>
    [Test]
    public async Task UnprovokedKillAsync()
    {
        await this.EnterAsync().ConfigureAwait(false);
        var (victim, victimViews) = await this._world.EnterAsync(this.CreateCharacter()).ConfigureAwait(false);
        this._views.TakeLog();
        await victim.TakeHitAsync(Hit(500), this._player).ConfigureAwait(false);
        var character = this._player.SelectedCharacter!;
        Assert.That(() => character.State, Is.EqualTo(HeroState.PlayerKillWarning).After(2000, 5));
        await Task.Delay(30).ConfigureAwait(false);
        Assert.That((character.StateRemainingSeconds, character.PlayerKillCount), Is.EqualTo((10_800, 1)));
        Assert.That(this._views.TakeLog(), Has.One.EqualTo("me is PlayerKillWarning"));
        Assert.That(victimViews.TakeLog(), Has.One.EqualTo("other is PlayerKillWarning").And.One.EqualTo("BlueNormal: You were killed by Tester."));
        await victim.DisposeAsync().ConfigureAwait(false);
    }

    /// <summary>For the kill of its helper the owner becomes an outlaw. It's shown that a pet's owner killed the player.</summary>
    /// <param name="kind">What struck the blow.</param>
    /// <param name="shown">Who is shown as the killer.</param>
    [TestCase(CombatantKind.Pet, "me dead by other")]
    [TestCase(CombatantKind.SummonedMonster, "me dead by nobody")]
    public async Task UnprovokedKillOfAHelperAsync(CombatantKind kind, string shown)
    {
        await this.EnterAsync().ConfigureAwait(false);
        var (victim, victimViews) = await this._world.EnterAsync(this.CreateCharacter()).ConfigureAwait(false);
        await victim.TakeHitAsync(Hit(500), new Helper(kind, this._player)).ConfigureAwait(false);
        Assert.That(() => this._player.SelectedCharacter!.State, Is.EqualTo(HeroState.PlayerKillWarning).After(2000, 5));
        await Task.Delay(30).ConfigureAwait(false);
        Assert.That(victimViews.TakeLog(), Has.One.EqualTo(shown));
        await victim.DisposeAsync().ConfigureAwait(false);
    }

    /// <summary>A hit of a player or of its helper gives the right of self-defense, but reflected damage doesn't.</summary>
    /// <param name="kind">What hits.</param>
    /// <param name="isReflected">Whether the damage is reflected.</param>
    [TestCase(CombatantKind.Player, false)]
    [TestCase(CombatantKind.Pet, false)]
    [TestCase(CombatantKind.SummonedMonster, false)]
    [TestCase(CombatantKind.Player, true)]
    public async Task RightOfSelfDefenseAsync(CombatantKind kind, bool isReflected)
    {
        await this.EnterAsync().ConfigureAwait(false);
        var (victim, _) = await this._world.EnterAsync(this.CreateCharacter()).ConfigureAwait(false);
        ICombatant attacker = kind == CombatantKind.Player ? this._player : new Helper(kind, this._player);
        await victim.TakeHitAsync(new(new HitInfo(1, 0, isReflected ? DamageAttributes.Reflected : DamageAttributes.Undefined)), attacker).ConfigureAwait(false);
        Assert.That(this._player.GameContext.SelfDefense.IsActive(this._player, victim), Is.EqualTo(!isReflected));
        await victim.DisposeAsync().ConfigureAwait(false);
    }

    /// <summary>A hit on a summoned monster gives its owner the right of self-defense, but not against the owner.</summary>
    [Test]
    public async Task SummonedMonsterIsHitAsync()
    {
        await this.EnterAsync().ConfigureAwait(false);
        var (owner, _) = await this._world.EnterAsync(this.CreateCharacter()).ConfigureAwait(false);
        var monster = await this.SpawnAsync(20, summoner: owner).ConfigureAwait(false);
        await monster.TakeHitAsync(Hit(1), owner).ConfigureAwait(false);
        await monster.TakeHitAsync(Hit(1), TestCombatant.Monster()).ConfigureAwait(false);
        Assert.That(this._world.SelfDefense.CanArrangeDuel(this._player, owner), Is.True);
        await monster.TakeHitAsync(Hit(1), this._player).ConfigureAwait(false);
        Assert.That(this._world.SelfDefense.IsActive(this._player, owner), Is.True);
        await owner.DisposeAsync().ConfigureAwait(false);
    }

    /// <summary>The aggressor stands first when a self-defense begins, and the victim when it ends. The victim reads it first.</summary>
    [Test]
    public async Task SelfDefenseTextsAsync()
    {
        await this.EnterAsync().ConfigureAwait(false);
        var character = this.CreateCharacter();
        character.Name = "Victim";
        var (victim, victimViews) = await this._world.EnterAsync(character).ConfigureAwait(false);
        this._views.TakeLog();
        await victim.TakeHitAsync(Hit(1), this._player).ConfigureAwait(false);
        await Task.Delay(50).ConfigureAwait(false);
        var begin = $"BlueNormal: {string.Format(null, PlayerMessage.SelfDefenseInitiatedFormat, "Tester", "Victim")}";
        Assert.That(this._views.TakeLog(), Has.One.EqualTo(begin));
        Assert.That(victimViews.TakeLog(), Has.One.EqualTo(begin));
        Assert.That(begin, Does.EndWith("Tester has attacked. Victim may now defend."));
        await victim.DisposeAsync().ConfigureAwait(false);
    }

    /// <summary>Whoever dies by its own doing is no outlaw, and isn't told that somebody killed it.</summary>
    [Test]
    public async Task OwnDeathAsync()
    {
        await this.EnterAsync().ConfigureAwait(false);
        this._views.TakeLog();
        await this._player.TakeHitAsync(Hit(500), this._player).ConfigureAwait(false);
        await Task.Delay(50).ConfigureAwait(false);
        Assert.That((this._player.IsAlive, this._player.SelectedCharacter!.State, this._player.SelectedCharacter.PlayerKillCount), Is.EqualTo((false, HeroState.New, 0)));
        Assert.That(this._views.TakeLog(), Has.None.Contains("killed"));
    }

    /// <summary>A kill in self-defense, or of an outlaw, has no penalty.</summary>
    /// <param name="state">The state of the victim.</param>
    /// <param name="attackedFirst">Whether the victim has attacked before.</param>
    [TestCase(HeroState.Normal, true)]
    [TestCase(HeroState.PlayerKiller1stStage, false)]
    public async Task JustifiedKillAsync(HeroState state, bool attackedFirst)
    {
        await this.EnterAsync().ConfigureAwait(false);
        var character = this.CreateCharacter();
        character.State = state;
        character.StateRemainingSeconds = 15_000;
        var (victim, victimViews) = await this._world.EnterAsync(character).ConfigureAwait(false);
        if (attackedFirst)
        {
            await this._player.TakeHitAsync(Hit(1), victim).ConfigureAwait(false);
            await Task.Delay(30).ConfigureAwait(false);
            Assert.That(this._views.TakeLog().Concat(victimViews.TakeLog()).Count(x => x.Contains("defend", StringComparison.Ordinal)), Is.EqualTo(2));
        }

        await victim.TakeHitAsync(Hit(500), this._player).ConfigureAwait(false);
        await Task.Delay(50).ConfigureAwait(false);
        Assert.That((this._player.SelectedCharacter!.State, this._player.SelectedCharacter.PlayerKillCount), Is.EqualTo((HeroState.New, 0)));
        await victim.DisposeAsync().ConfigureAwait(false);
    }

    /// <summary>The time and killed monsters take points away. Without points the character is normal again.</summary>
    [Test]
    public async Task OutlawBecomesNormalAsync()
    {
        var character = this.CreateCharacter();
        character.State = HeroState.PlayerKiller1stStage;
        character.StateRemainingSeconds = 10_810;
        character.PlayerKillCount = 2;
        await this.EnterAsync(character: character).ConfigureAwait(false);
        this._world.Clock.Advance(4500);
        await this._player.RegenerateAsync().ConfigureAwait(false);
        this._world.Clock.Advance(4500);
        await this._player.RegenerateAsync().ConfigureAwait(false);
        Assert.That((character.StateRemainingSeconds, character.State), Is.EqualTo((10_801, HeroState.PlayerKiller1stStage)));
        await this.KillAsync(12).ConfigureAwait(false);
        Assert.That((character.StateRemainingSeconds, character.State), Is.EqualTo((10_795, HeroState.PlayerKillWarning)));
        this._world.Clock.Advance(10_795_000);
        await this._player.RegenerateAsync().ConfigureAwait(false);
        Assert.That((character.StateRemainingSeconds, character.State, character.PlayerKillCount), Is.EqualTo((0, HeroState.Normal, 0)));
        Assert.That(() => this._views.TakeLog().Where(x => x.StartsWith("me is", StringComparison.Ordinal)), Is.EqualTo(new[] { "me is PlayerKillWarning", "me is Normal" }).After(50));
    }

    /// <summary>A killed summoned monster takes no points away.</summary>
    [Test]
    public async Task OutlawKillsASummonedMonsterAsync()
    {
        var character = this.CreateCharacter();
        character.State = HeroState.PlayerKiller1stStage;
        character.StateRemainingSeconds = 10_810;
        await this.EnterAsync(character: character).ConfigureAwait(false);
        var monster = await this.SpawnAsync(12, summoner: TestCombatant.Monster()).ConfigureAwait(false);
        await monster.TakeHitAsync(Hit(500), this._player).ConfigureAwait(false);
        Assert.That((monster.IsAlive, character.StateRemainingSeconds), Is.EqualTo((false, 10_810)));
    }

    /// <summary>None of many changes of the status at the same time gets lost.</summary>
    [Test]
    public async Task ManyKillsOfPlayersAsync()
    {
        await this.EnterAsync().ConfigureAwait(false);
        var victims = new List<Player>();
        for (var i = 0; i < 100; i++)
        {
            victims.Add((await this._world.EnterAsync(this.CreateCharacter()).ConfigureAwait(false)).Player);
        }

        await Task.WhenAll(victims.Select(x => Task.Run(() => x.TakeHitAsync(Hit(500), this._player).AsTask()))).ConfigureAwait(false);
        Assert.That(() => this._player.SelectedCharacter!.PlayerKillCount, Is.EqualTo(100).After(2000, 5));
        foreach (var victim in victims)
        {
            await victim.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>Each value recovers at a kill by its own settings, also of a killer who is dead already. It stays dead.</summary>
    /// <param name="isDead">Whether the killer is dead.</param>
    [Test]
    public async Task RecoveryAfterAKillAsync([Values] bool isDead)
    {
        this.SetBaseValue(Stats.AbilityAfterMonsterKillAbsolute, 3);
        this.SetBaseValue(Stats.ShieldAfterMonsterKillAbsolute, 4);
        await this.EnterAsync(200).ConfigureAwait(false);
        await this._player.TakeHitAsync(Hit(isDead ? 500u : 20u), TestCombatant.Monster()).ConfigureAwait(false);
        await this.KillAsync(1).ConfigureAwait(false);
        Assert.That(
            new[] { Stats.CurrentHealth, Stats.CurrentMana, Stats.CurrentAbility, Stats.CurrentShield }.Select(x => this._player.Attributes![x]),
            Is.EqualTo(new[] { isDead ? 7f : 37f, 28f, 3f, 4f }));
        Assert.That(this._player.IsAlive, Is.EqualTo(!isDead));
    }

    /// <summary>A plug-in hears of the experience which the player really got, after the draw.</summary>
    [Test]
    public async Task GainedExperienceIsToldAsync()
    {
        this.SetBaseValue(Stats.RandomExperienceMinMultiplier, 5);
        this.SetBaseValue(Stats.RandomExperienceMaxMultiplier, 5);
        var plugIn = new ExperiencePlugIn();
        this._world.PlugInManager.RegisterPlugInAtPlugInPoint<IPlayerGainedExperiencePlugIn>(plugIn);
        await this.EnterAsync().ConfigureAwait(false);
        await this.KillAsync(20).ConfigureAwait(false);
        var gained = this._player.SelectedCharacter!.Experience;
        Assert.That((plugIn.Log.Single(x => x.StartsWith("gained", StringComparison.Ordinal)), gained > 0), Is.EqualTo(($"gained {gained}", true)));
    }

    /// <summary>For master experience, the master rate of the character counts.</summary>
    [Test]
    public async Task MasterRateOfTheCharacterAsync()
    {
        this._world.Class.IsMasterClass = true;
        await this.EnterAsync(400).ConfigureAwait(false);
        await this.KillAsync(100).ConfigureAwait(false);
        var single = this._player.SelectedCharacter!.MasterExperience;
        await this._player.DisposeAsync().ConfigureAwait(false);
        this.SetBaseValue(Stats.MasterExperienceRate, 1);
        await this.EnterAsync(400).ConfigureAwait(false);
        await this.KillAsync(100).ConfigureAwait(false);
        Assert.That((double)this._player.SelectedCharacter!.MasterExperience, Is.EqualTo(single * 2).Within(1).And.GreaterThan(0));
    }

    /// <summary>If the experience is shared by damage, what each one got is returned.</summary>
    [Test]
    public async Task SumOfSharedExperienceAsync()
    {
        await this.EnterAsync().ConfigureAwait(false);
        var (other, _) = await this._world.EnterAsync(this.CreateCharacter()).ConfigureAwait(false);
        var monster = await this.SpawnAsync(20).ConfigureAwait(false);
        var rewards = new KillRewards(this._world, true, new RecordingRandomSource(1));
        var sum = await rewards.GiveAsync(monster, new(this._player, new HitInfo(60, 0, default), [new(this._player, null, 60), new(other, null, 40)], default)).ConfigureAwait(false);
        var gained = this.GetExperience(this._player, other);
        Assert.That(gained, Is.All.GreaterThan(0));
        Assert.That(sum, Is.EqualTo(new GainedExperience[] { new(this._player, gained[0]), new(other, gained[1]) }));
        await other.DisposeAsync().ConfigureAwait(false);
    }

    /// <summary>A hero slowly becomes normal.</summary>
    [Test]
    public async Task HeroFadesAsync()
    {
        var character = this.CreateCharacter();
        character.State = HeroState.Hero;
        character.StateRemainingSeconds = 10;
        await this.EnterAsync(character: character).ConfigureAwait(false);
        this._world.Clock.Advance(11_000);
        await this._player.RegenerateAsync().ConfigureAwait(false);
        Assert.That((character.StateRemainingSeconds, character.State), Is.EqualTo((3599, HeroState.LightHero)));
    }

    private void SetBaseValue(AttributeDefinition attribute, float value)
        => this._world.Class.BaseAttributeValues.Add(new Model.ConstValueAttribute(value, ModelBuilder.Stored(attribute)) { Id = Guid.NewGuid() });

    private static Model.AttributeRelationship Relation(AttributeDefinition input) => new()
    {
        Id = Guid.NewGuid(),
        TargetAttribute = ModelBuilder.Stored(Stats.TotalLevel),
        InputAttribute = ModelBuilder.Stored(input),
        InputOperator = InputOperator.Multiply,
        InputOperand = 1,
    };

    private long[] GetExperience(params Player[] players) => [.. players.Select(x => x.SelectedCharacter!.Experience)];

    private static HitResult Hit(uint health) => new(new HitInfo(health, 0, DamageAttributes.Undefined));

    private Model.Character CreateCharacter(int level = 1)
    {
        var result = this._world.Character();
        foreach (var (attribute, value) in new[] { (Stats.CurrentMana, 20f), (Stats.CurrentAbility, 0f), (Stats.CurrentShield, 0f), (Stats.Level, level), (Stats.MasterLevel, 0f) })
        {
            result.Attributes.Add(new Model.StatAttribute(ModelBuilder.Stored(attribute), value) { Id = Guid.NewGuid() });
        }

        return result;
    }

    private Model.Item AddItem(byte slot, double durability, bool isAmmunition = false)
    {
        var definition = ModelBuilder.Definition(slot);
        definition.IsAmmunition = isAmmunition;
        var item = ModelBuilder.Item(definition);
        item.ItemSlot = slot;
        item.Durability = durability;
        this._items.Add(item);
        return item;
    }

    private readonly List<Model.Item> _items = [];

    /// <summary>Makes a character of another class, with own rates. The first one is a master.</summary>
    private Model.Character CreateMember(int classNumber)
    {
        var isMaster = classNumber == 1;
        var result = this.CreateCharacter(isMaster ? 400 : 100);
        var characterClass = new Model.CharacterClass { Id = Guid.NewGuid(), Number = (byte)classNumber, IsMasterClass = isMaster };
        foreach (var value in this._world.Class.BaseAttributeValues)
        {
            var isRate = value.Definition == Stats.ExperienceRate || value.Definition == Stats.MasterExperienceRate;
            characterClass.BaseAttributeValues.Add(new Model.ConstValueAttribute(isRate ? classNumber + 1 : value.Value, value.Definition!) { Id = Guid.NewGuid() });
        }

        characterClass.BaseAttributeValues.Add(new Model.ConstValueAttribute(2, ModelBuilder.Stored(Stats.RandomExperienceMinMultiplier)) { Id = Guid.NewGuid() });
        characterClass.BaseAttributeValues.Add(new Model.ConstValueAttribute(5, ModelBuilder.Stored(Stats.RandomExperienceMaxMultiplier)) { Id = Guid.NewGuid() });
        characterClass.AttributeCombinations.Add(Relation(Stats.Level));
        characterClass.AttributeCombinations.Add(Relation(Stats.MasterLevel));
        result.CharacterClass = characterClass;
        return result;
    }

    private async Task EnterAsync(int level = 1, Model.Character? character = null)
    {
        character ??= this.CreateCharacter(level);
        this._items.ForEach(character.Inventory!.Items.Add);
        this._items.Clear();
        (this._player, this._views) = await this._world.EnterAsync(character).ConfigureAwait(false);
    }

    private async Task<Monster> SpawnAsync(int level, IRandomizer? random = null, ICombatant? summoner = null, bool isShared = false)
    {
        var definition = MonsterAttributeTests.CreateDefinition((Stats.Level, level), (Stats.MaximumHealth, 100));
        definition.RespawnDelay = TimeSpan.FromHours(1);
        definition.MoveDelay = TimeSpan.FromHours(1);
        var monster = new Monster(
            new Model.MonsterSpawnArea { X1 = 101, X2 = 101, Y1 = 100, Y2 = 100 }, definition, this._world.FirstMap, RealmKind.SeasonSix, clock: this._world.Clock, randomizer: random)
        {
            SummonedBy = summoner,
            Rewards = new KillRewards(this._world, isShared, random ?? new RecordingRandomSource(1)),
        };
        this._monsters.Add(monster);
        await monster.SpawnAsync().ConfigureAwait(false);
        return monster;
    }

    private async Task KillAsync(int level, IRandomizer? random = null, ICombatant? summoner = null)
    {
        var monster = await this.SpawnAsync(level, random, summoner).ConfigureAwait(false);
        await monster.TakeHitAsync(Hit(500), this._player).ConfigureAwait(false);
    }

    /// <summary>Always draws the same number, as far as the range allows it.</summary>
    private sealed class DrawingRandom(int offset) : RandomSourceBase
    {
        public List<(int Minimum, int Maximum)> Ranges { get; } = [];

        public override int NextInt(int min, int max)
        {
            this.Ranges.Add((min, max));
            return Math.Min(min + offset, max - 1);
        }

        public double Double { get; init; }

        public override double NextDouble() => this.Double;
    }

    private sealed class Helper(CombatantKind kind, Player owner) : ICombatant
    {
        public CombatantKind Kind => kind;

        public ICombatAttributes Attributes => ((ICombatant)owner).Attributes;

        public ICombatant? Owner => owner;

        public bool HasEffect(short number) => false;
    }

    [System.Runtime.InteropServices.Guid("8F0E7E0B-5C41-4B0A-9A53-7C1D2E3F4A5B")]
    private sealed class ExperiencePlugIn : IExperienceCalculationPlugIn, IPlayerGainedExperiencePlugIn, ICharacterLevelUpPlugIn
    {
        public List<string> Log { get; } = [];

        public ValueTask CalculateExperienceAsync(ExperienceCalculationArgs args)
        {
            args.Experience *= 2;
            return default;
        }

        public ValueTask PlayerGainedExperienceAsync(Player player, int experience, IAttackable? killedObject)
        {
            this.Log.Add($"gained {experience}");
            return default;
        }

        public ValueTask CharacterLeveledUpAsync(Player player)
        {
            this.Log.Add($"level {player.Attributes![Stats.Level]}");
            return default;
        }
    }
}
