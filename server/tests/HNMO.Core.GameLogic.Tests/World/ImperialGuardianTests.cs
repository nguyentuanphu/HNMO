// <copyright file="ImperialGuardianTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.World;

using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.MiniGames;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlayerActions.Items;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Tests.Bridge;
using HNMO.GameLogic.Tests.Players;
using HNMO.Pathfinding;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests for the course of the Imperial Guardian. The players stand at 35/52, far away from everything else.</summary>
[TestFixture]
internal class ImperialGuardianTests : MiniGameRunTestBase
{
    private const short Early = 525;
    private const short Late = 524;
    private const short Statue = 526;
    private const short Soldier = 519;
    private const short Boss = 508;
    private const short TrapNumber = 523;
    private const double GameTime = 50 * Minute;

    private ImperialGuardianEventDefinition _event = null!;
    private TestRandom _random = null!;

    /// <summary>Makes a game whose chances the test decides.</summary>
    /// <returns>The task.</returns>
    [SetUp]
    public async Task SetUpEventAsync()
    {
        this.World.Configuration.ItemDropDuration = TimeSpan.FromMinutes(1);
        this.World.Class.BaseAttributeValues.Add(new Model.ConstValueAttribute(100, ModelBuilder.Stored(Stats.MaximumHealth)) { Id = Guid.NewGuid() });
        this.World.Class.BaseAttributeValues.Add(new Model.ConstValueAttribute(1, ModelBuilder.Stored(Stats.DamageReceiveDecrement)) { Id = Guid.NewGuid() });
        this.World.PlugInManager.RegisterPlugIn<IFeaturePlugIn, ImperialGuardianFeaturePlugIn>();
        await this.Game.DisposeAsync().ConfigureAwait(false);
        this._random = new();
        this.Game = new(this.World.Configuration, this.World.PersistenceContextProvider, this.World.PlugInManager, this.World, RealmKind.SeasonSix, this.World.Clock) { MiniGameRandomizer = this._random, DropRates = this.World };
        this._event = new();
        this.Game.FeaturePlugIns.GetPlugIn<ImperialGuardianFeaturePlugIn>()!.Configuration = this._event;
    }

    /// <summary>All settings have their usual values in a new object.</summary>
    [Test]
    public void DefaultSettings()
    {
        var settings = (ImperialGuardianEventDefinition)new ImperialGuardianFeaturePlugIn().CreateDefaultConfig();
        Assert.That((settings.StandbyDuration, settings.ZoneDuration, settings.StartNextZoneWhenCleared, settings.IsPartyRequired, settings.FixedDay), Is.EqualTo((TimeSpan.FromSeconds(60), TimeSpan.FromMinutes(10), true, true, (byte)0)));
        Assert.That(settings.BlockingGateNumbers, Is.EqualTo(new[] { 524, 525, 527, 528 }));
        Assert.That(settings.EarlyAttackableGateNumbers, Is.EqualTo(new[] { 525, 528 }));
        Assert.That(settings.LateAttackableGateNumbers, Is.EqualTo(new[] { 524, 526, 527 }));
        Assert.That(settings.TrapNumbers, Is.EqualTo(new[] { 523 }));
        Assert.That(settings.FragmentDrops.Select(x => (x.MonsterNumber, x.ItemNumber)), Is.EqualTo(new (short, short)[] { (508, 103), (509, 104), (510, 105), (511, 106), (507, 107), (506, 108) }));
        Assert.That(settings.FragmentCountChances, Is.EqualTo(new[] { 50, 29, 21 }));
        Assert.That(settings.ExperienceRewards.Select(x => (x.MaximumPlayerLevel, x.Experience)), Is.EqualTo(new[] { (int.MaxValue, 100_000) }));
        Assert.That((settings.SundayExperienceMultiplier, settings.MonsterScalings.Count, settings.SkillChance), Is.EqualTo((2, 0, 30)));
        Assert.That((settings.RageHealthPercentage, settings.RageSkillNumber, settings.RageBonus), Is.EqualTo((0, (short)59, 150)));
        Assert.That(settings.RageMonsterNumbers, Is.EqualTo(Enumerable.Range(504, 8)));
        var skills = settings.MonsterSkills;
        Assert.That((skills.Count, skills.Count(x => x.IsAroundMonster), skills.Count(x => x.Radius == 0)), Is.EqualTo((31, 6, 6)));
        Assert.That(skills.Select(x => (int)x.MonsterNumber).Distinct(), Is.EqualTo(Enumerable.Range(504, 14)));
        Assert.That(skills.Where(x => x.StunChance > 0).Select(x => (x.StunChance, x.StunDuration.TotalSeconds)).Distinct(), Is.EquivalentTo(new[] { (10, 5d), (30, 2d) }));
        var bare = new ImperialGuardianMonsterScaling();
        Assert.That((bare.LevelMultiplier, bare.HealthMultiplier, bare.DamageMultiplier, bare.DefenseMultiplier), Is.EqualTo((1f, 1f, 1f, 1f)));
    }

    /// <summary>RSS-16: the number of fragments and the experience.</summary>
    [Test]
    public void Rewards()
    {
        Assert.That(new[] { 0, 49, 50, 78, 79, 99 }.Select(x => ImperialGuardianGame.GetFragmentCount(this._event.FragmentCountChances, x)), Is.EqualTo(new[] { 1, 1, 2, 2, 3, 3 }));
        Assert.That(ImperialGuardianGame.GetFragmentCount([10, 20], 30), Is.Zero);
        Assert.That((ImperialGuardianGame.GetExperience(this._event, 350, 1), ImperialGuardianGame.GetExperience(this._event, 350, 7)), Is.EqualTo((100_000, 200_000)));
        this._event.ExperienceRewards = [new() { MaximumPlayerLevel = 400, Experience = 2_000_000_000 }, new() { MaximumPlayerLevel = 300, Experience = 5 }];
        Assert.That(new[] { 300, 301, 401 }.Select(x => ImperialGuardianGame.GetExperience(this._event, x, 7)), Is.EqualTo(new[] { 10, int.MaxValue, 0 }));
    }

    /// <summary>SMS-14: the zones and their waves.</summary>
    /// <param name="day">The day.</param>
    /// <param name="waves">The waves in the data.</param>
    [TestCase(1, new[] { 10, 11, 12 })]
    [TestCase(7, new[] { 70, 71, 72, 73 })]
    public void Zones(int day, int[] waves)
    {
        foreach (byte wave in new[] { 10, 11, 12, 70, 71, 72, 73 })
        {
            this.Spawn(Soldier, SpawnTrigger.OnceAtWaveStart, wave);
        }

        this.Spawn(Soldier, SpawnTrigger.Automatic, 15);
        var count = ImperialGuardianGame.GetZoneCount(this.EventMap.MonsterSpawns, day);
        Assert.That(Enumerable.Range(0, count).Select(x => (int)ImperialGuardianGame.GetWave(day, x)), Is.EqualTo(waves));
        Assert.That((this._event.StandbyDuration.TotalSeconds, this._event.ZoneDuration.TotalSeconds), Is.EqualTo((60, 600)));
        Assert.That(ImperialGuardianGame.GetZoneCount(this.EventMap.MonsterSpawns, 3), Is.EqualTo(1), "There is always one.");
    }

    /// <summary>The row with the smallest level which is not below the highest one of the players counts, or else the highest row.</summary>
    [Test]
    public void Strength()
    {
        Assert.That(ImperialGuardianGame.FindStrength([], 400), Is.EqualTo(new DoppelgangerStrength(1, 1, 1, 1)));
        ImperialGuardianMonsterScaling[] rows = [new() { MaximumPlayerLevel = 400, LevelMultiplier = 2, HealthMultiplier = 3, DamageMultiplier = 4, DefenseMultiplier = 5 }, new() { MaximumPlayerLevel = 200, HealthMultiplier = 2 }];
        Assert.That(new[] { 1, 200, 201, 400, 600 }.Select(x => ImperialGuardianGame.FindStrength(rows, x).Health), Is.EqualTo(new[] { 2, 2, 3, 3, 3 }));
        Assert.That(ImperialGuardianGame.FindStrength(rows, 300), Is.EqualTo(new DoppelgangerStrength(2, 3, 4, 5)));
    }

    /// <summary>The tiles which a gate blocks depend on its direction.</summary>
    /// <param name="direction">The direction.</param>
    /// <param name="startX">The first column.</param>
    /// <param name="startY">The first row.</param>
    /// <param name="endX">The last column.</param>
    /// <param name="endY">The last row.</param>
    [TestCase(2, 98, 50, 102, 53)]
    [TestCase(4, 97, 48, 100, 52)]
    [TestCase(6, 98, 47, 102, 50)]
    [TestCase(8, 100, 48, 103, 52)]
    [TestCase(0, 99, 49, 101, 51)]
    [TestCase(3, 99, 49, 101, 51)]
    public void GateArea(int direction, byte startX, byte startY, byte endX, byte endY)
        => Assert.That(ImperialGuardianGate.GetArea(100, 50, (Direction)direction), Is.EqualTo((startX, startY, endX, endY)));

    /// <summary>The areas end at the edge of the map.</summary>
    [Test]
    public void GateAreaAtTheEdge()
    {
        Assert.That(ImperialGuardianGate.GetArea(1, 254, Direction.SouthWest), Is.EqualTo(((byte)0, (byte)254, (byte)3, (byte)255)));
        Assert.That(ImperialGuardianGate.GetArea(254, 1, Direction.NorthEast), Is.EqualTo(((byte)252, (byte)0, (byte)255, (byte)1)));
    }

    /// <summary>A whole game with two zones, which is won.</summary>
    /// <param name="day">The day.</param>
    /// <param name="experience">The experience at the end.</param>
    [TestCase(1, 100_000)]
    [TestCase(7, 200_000)]
    public async Task WinAsync(byte day, int experience)
    {
        this.AddZone(day, 0);
        this.AddZone(day, 1);
        var (game, all) = await this.JoinAllAsync(day, 2).ConfigureAwait(false);
        var views = all[0].Views;
        Assert.That((game.ZoneCount, Numbers(game)), Is.EqualTo((2, new[] { (int)Late, Early, Statue })).Using<(int, int[])>((x, y) => x.Item1 == y.Item1 && x.Item2.SequenceEqual(y.Item2)));
        await this.TickAsync().ConfigureAwait(false);
        await UntilShown("guardian Standby 89 0").ConfigureAwait(false);
        await this.CloseAsync(game).ConfigureAwait(false);
        await this.TickAsync().ConfigureAwait(false);
        await UntilShown("guardian Standby 29 0").ConfigureAwait(false);
        await this.TickAsync(29).ConfigureAwait(false);
        await UntilShown("guardian TimeAttack 600 2").ConfigureAwait(false);
        Assert.That(Numbers(game), Is.EqualTo(new[] { Soldier, Soldier, TrapNumber, Late, Early, Statue }));

        // The early gate can be destroyed at once, the others when the monsters are dead.
        await KillAsync(Find(game, Late), all[0].Player).ConfigureAwait(false);
        await KillAsync(Find(game, Statue), all[0].Player).ConfigureAwait(false);
        Assert.That((Find(game, Late).IsAlive, Find(game, Statue).IsAlive, game.Map.Terrain.WalkMap[100, 52]), Is.EqualTo((true, true, false)));
        Assert.That((game.Map.Terrain.WalkMap[98, 53], game.Map.Terrain.WalkMap[102, 50], game.Map.Terrain.WalkMap[102, 53]), Is.EqualTo((false, false, false)), "The whole area is blocked, with its edges.");
        await KillAsync(Find(game, Early), all[0].Player).ConfigureAwait(false);
        await UntilShown("-Water (98, 50, 102, 53)").ConfigureAwait(false);
        Assert.That(game.Map.Terrain.WalkMap[100, 52], Is.True);
        await this.KillSoldiersAsync(game, all[0].Player, 1).ConfigureAwait(false);
        await this.TickAsync().ConfigureAwait(false);
        await UntilShown("guardian TimeAttack 599 1").ConfigureAwait(false);
        await this.KillSoldiersAsync(game, all[0].Player, 1).ConfigureAwait(false);
        views.TakeLog();
        await this.TickAsync().ConfigureAwait(false);
        await UntilShown("guardian Standby 60 0").ConfigureAwait(false);
        Assert.That(views.TakeLog().Where(x => x.StartsWith("guardian", StringComparison.Ordinal)), Is.EqualTo(new[] { "guardian ZoneCleared 0", $"guardian enter Success {day} 1 Sun 60", "guardian Standby 60 0" }));
        Assert.That(game.Map.GetObjects().OfType<Destructible>().Count(x => x.SpawnArea.WaveNumber == (day * 10) + 1), Is.EqualTo(3), "The gates of the next zone are there before it begins.");
        var late = game.Map.GetObjects().OfType<Destructible>().First(x => x.Definition.Number == Late && x.SpawnArea.WaveNumber == day * 10);
        await KillAsync(late, all[0].Player).ConfigureAwait(false);
        Assert.That(late.IsAlive, Is.False);

        await this.TickAsync(60).ConfigureAwait(false);
        await UntilShown("guardian TimeAttack 600 2").ConfigureAwait(false);
        await this.KillSoldiersAsync(game, all[1].Player, 2).ConfigureAwait(false);
        await this.TickAsync().ConfigureAwait(false);
        foreach (var (_, shown) in all)
        {
            await this.UntilAsync(() => shown.Lines.Contains($"guardian Success {experience}")).ConfigureAwait(false);
            await this.UntilAsync(() => shown.Lines.Contains("guardian LootTime 60 0")).ConfigureAwait(false);
        }

        await this.TickAsync().ConfigureAwait(false);
        await UntilShown("guardian LootTime 59 0").ConfigureAwait(false);
        await this.UntilAsync(() => Numbers(game).Length == 0).ConfigureAwait(false);
        await this.PassAsync(29_000).ConfigureAwait(false);
        await UntilShown("guardian LootTime 30 0").ConfigureAwait(false);
        await this.PassAsync(30_000).ConfigureAwait(false);
        await this.UntilAsync(() => all.TrueForAll(x => x.Player.CurrentMiniGame is null)).ConfigureAwait(false);
        Assert.That(this.World.Logger.Errors, Is.Empty);

        Task UntilShown(string line) => this.UntilAsync(() => views.Lines.Contains(line));
    }

    /// <summary>With living monsters the game is lost when the time is over.</summary>
    [Test]
    public async Task TimeOverAsync()
    {
        this.AddZone(1, 0);
        var (game, all) = await this.PlayAllAsync(1, 1).ConfigureAwait(false);
        await this.KillSoldiersAsync(game, all[0].Player, 1).ConfigureAwait(false);
        await this.TickAsync(599).ConfigureAwait(false);
        await this.UntilAsync(() => all[0].Views.Lines.Contains("guardian TimeAttack 1 1")).ConfigureAwait(false);
        await this.TickAsync().ConfigureAwait(false);
        await this.UntilAsync(() => all[0].Views.Lines.Contains("guardian Failed 0")).ConfigureAwait(false);
        await this.UntilAsync(() => Numbers(game).Length == 0).ConfigureAwait(false);
        Assert.That(all[0].Views.Lines.Any(x => x.StartsWith("guardian LootTime", StringComparison.Ordinal)), Is.False);
    }

    /// <summary>Without a living player the game is lost at once.</summary>
    [Test]
    public async Task AllDeadAsync()
    {
        this.AddZone(1, 0);
        var (game, all) = await this.PlayAllAsync(1, 2).ConfigureAwait(false);
        await all[0].Player.TakeHitAsync(new HitResult(new HitInfo(100_000, 0, 0)), all[1].Player).ConfigureAwait(false);
        await this.TickAsync().ConfigureAwait(false);
        Assert.That(game.State, Is.EqualTo(MiniGameState.Playing));
        await all[1].Player.TakeHitAsync(new HitResult(new HitInfo(100_000, 0, 0)), all[0].Player).ConfigureAwait(false);
        await this.TickAsync().ConfigureAwait(false);
        await this.UntilAsync(() => game.State != MiniGameState.Playing).ConfigureAwait(false);
    }

    /// <summary>The next zone can wait for the end of the time. The late gates don't, and the last zone neither.</summary>
    [Test]
    public async Task WaitForTheTimeAsync()
    {
        this._event.StartNextZoneWhenCleared = false;
        this.AddZone(1, 0);
        this.AddZone(1, 1);
        var (game, all) = await this.PlayAllAsync(1, 1).ConfigureAwait(false);
        await this.KillSoldiersAsync(game, all[0].Player, 2).ConfigureAwait(false);
        await this.TickAsync().ConfigureAwait(false);
        await this.UntilAsync(() => all[0].Views.Lines.Contains("guardian TimeAttack 599 0")).ConfigureAwait(false);
        await KillAsync(Find(game, Statue), all[0].Player).ConfigureAwait(false);
        Assert.That((game.Zone, Find(game, Statue).IsAlive), Is.EqualTo((0, false)));
        await this.TickAsync(599).ConfigureAwait(false);
        await this.UntilAsync(() => all[0].Views.Lines.Contains("guardian Standby 60 0")).ConfigureAwait(false);
        Assert.That((game.Zone, all[0].Views.Lines.Contains("guardian ZoneCleared 0")), Is.EqualTo((1, true)));
        await this.TickAsync(60).ConfigureAwait(false);
        await this.KillSoldiersAsync(game, all[0].Player, 2).ConfigureAwait(false);
        await this.TickAsync().ConfigureAwait(false);
        await this.UntilAsync(() => all[0].Views.Lines.Contains("guardian Success 100000")).ConfigureAwait(false);
    }

    /// <summary>Everybody who arrives gets the present zone, the weather and the blocked areas. Nobody can enter after the first minute.</summary>
    [Test]
    public async Task ArriveAsync()
    {
        this._random.Draw = (_, max) => max - 1;
        this.AddZone(1, 0);
        var definition = this.DefineDay(1);
        var player = await this.EnterAsync().ConfigureAwait(false);
        var views = (PlayerViews)player.ViewPlugIns;
        var game = (HostedMiniGame)(await this.Game.MiniGames.GetOrCreateAsync(definition, player).ConfigureAwait(false))!;
        await this.UntilAsync(() => Numbers(game).Length == 3).ConfigureAwait(false);
        await game.TryEnterAsync(player).ConfigureAwait(false);
        await player.WarpToAsync(definition.Entrance!).ConfigureAwait(false);
        await player.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
        await this.UntilAsync(() => views.Lines.Contains("guardian enter Success 1 0 Storm 90") || views.Lines.Any(x => x.StartsWith("guardian enter Success 1 0", StringComparison.Ordinal))).ConfigureAwait(false);
        Assert.That(views.Lines, Does.Contain($"guardian enter Success 1 0 {Enum.GetValues<ImperialGuardianWeather>()[^1]} 90"));
        var blocked = views.Lines.Last(x => x.StartsWith("+Water", StringComparison.Ordinal));
        Assert.That((blocked.Contains("(98, 50, 102, 53)", StringComparison.Ordinal), blocked.Contains("(117, 48, 120, 52)", StringComparison.Ordinal)), Is.EqualTo((true, true)));
        await this.CloseAsync((ImperialGuardianGame)game).ConfigureAwait(false);
        var other = await this.EnterAsync("Other").ConfigureAwait(false);
        Assert.That(await game.TryEnterAsync(other).ConfigureAwait(false), Is.EqualTo(GameLogic.PlayerActions.MiniGames.EnterResult.NotOpen));
    }

    /// <summary>Whoever comes back is told which gates are gone since then.</summary>
    [Test]
    public async Task ReturnAsync()
    {
        this.AddZone(1, 0);
        var (game, all) = await this.PlayAllAsync(1, 2).ConfigureAwait(false);
        var character = all[1].Player.SelectedCharacter!;
        await all[1].Player.DisconnectAsync().ConfigureAwait(false);
        await KillAsync(Find(game, Early), all[0].Player).ConfigureAwait(false);
        var views = new PlayerViews();
        var player = new Player(this.Game, views);
        views.Player = player;
        this.Game.TryAddPlayer(player);
        foreach (var state in new[] { PlayerState.LoginScreen, PlayerState.Authenticated, PlayerState.CharacterSelection })
        {
            await player.PlayerState.TryAdvanceToAsync(state).ConfigureAwait(false);
        }

        player.Account = new Model.Account { Id = Guid.NewGuid(), LoginName = "login" };
        Assert.That(await player.EnterWorldAsync(character).ConfigureAwait(false), Is.True);
        await player.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
        await this.UntilAsync(() => views.Lines.Contains("guardian enter Success 1 0 Sun 600")).ConfigureAwait(false);
        Assert.That(views.Lines.Where(x => x.Contains("Water", StringComparison.Ordinal)), Is.EqualTo(new[] { "-Water (98, 50, 102, 53)", "+Water (117, 48, 120, 52)" }));
    }

    /// <summary>Monsters, gates and statues get stronger with the highest player, even those which were there before the start. The number of players doesn't matter, and traps stay as they are.</summary>
    [Test]
    public async Task ScalingAsync()
    {
        this._event.MonsterScalings = [new() { MaximumPlayerLevel = 200, HealthMultiplier = 2 }, new() { MaximumPlayerLevel = 400, HealthMultiplier = 5, DamageMultiplier = 3, LevelMultiplier = 2, DefenseMultiplier = 4 }];
        this.AddZone(1, 0);
        foreach (var kind in this.EventMap.MonsterSpawns.Select(x => (Model.MonsterDefinition)x.MonsterDefinition!))
        {
            SetValues(kind, (Stats.Level, 50), (Stats.DefenseBase, 7), (Stats.MaximumPhysBaseDmg, 20));
        }

        var (game, _) = await this.PlayAllAsync(1, 3, player => player.Attributes!.AddElement(new SimpleElement(player.Name == "P2" ? 250 : 20, AggregateType.AddRaw), Stats.Level)).ConfigureAwait(false);
        Assert.That(game.Map.GetObjects().OfType<AttackableNpcBase>().Select(x => x.CurrentHealth), Is.EqualTo(Enumerable.Repeat(500, 5)));
        foreach (var npc in game.Map.GetObjects().OfType<AttackableNpcBase>())
        {
            Assert.That(
                (npc.Attributes[Stats.Level], npc.Attributes[Stats.DefenseBase], npc.Attributes[Stats.MinimumPhysBaseDmg], npc.Attributes[Stats.MaximumPhysBaseDmg]),
                Is.EqualTo((100f, 28f, 30f, 60f)),
                $"{npc.Definition.Number}");
        }

        var trap = game.Map.GetObjects().OfType<Trap>().Single().Attributes;
        Assert.That((trap[CombatAttribute.Level], trap[CombatAttribute.MinimumPhysBaseDmg], trap[CombatAttribute.MaximumPhysBaseDmg]), Is.EqualTo((50f, 10f, 20f)));
    }

    /// <summary>Gates and statues can neither be poisoned nor bleed; before they can be attacked, no effect works at all.</summary>
    [Test]
    public async Task EffectsAsync()
    {
        this.AddZone(1, 0);
        var (game, all) = await this.PlayAllAsync(1, 1).ConfigureAwait(false);
        var (early, late, soldier) = (Find(game, Early), Find(game, Late), Find(game, Soldier));
        foreach (var npc in new[] { early, late, soldier })
        {
            var damage = new LateDamage(this.World.Clock);
            await npc.MagicEffectList.AddEffectAsync(new PoisonMagicEffect(Kind(1), TimeSpan.FromSeconds(9), [], damage, npc, all[0].Player)).ConfigureAwait(false);
            await npc.MagicEffectList.AddEffectAsync(new BleedingMagicEffect(Kind(2), TimeSpan.FromSeconds(9), [], damage, npc, all[0].Player, 1)).ConfigureAwait(false);
            await npc.MagicEffectList.AddEffectAsync(new MagicEffect(Kind(3), TimeSpan.FromSeconds(9), [])).ConfigureAwait(false);
        }

        Assert.That(new[] { early, late, soldier }.Select(x => string.Join(' ', x.MagicEffectList.ActiveEffects.Select(y => y.Id).Order())), Is.EqualTo(new[] { "3", string.Empty, "1 2 3" }));

        static Model.MagicEffectDefinition Kind(short number) => new() { Id = Guid.NewGuid(), Number = number };
    }

    /// <summary>The clients don't know the traps, not even when they stand next to them.</summary>
    [Test]
    public async Task HiddenTrapAsync()
    {
        this.AddZone(1, 0);
        var (game, all) = await this.PlayAllAsync(1, 1).ConfigureAwait(false);
        var trap = game.Map.GetObjects().OfType<Trap>().Single();
        await all[0].Player.MoveAsync(new Point(131, 71)).ConfigureAwait(false);
        Assert.That(trap.Position.EuclideanDistanceTo(all[0].Player.Position), Is.LessThan(2));
        await all[0].Player.MoveAsync(new Point(150, 95)).ConfigureAwait(false);
        await this.UntilAsync(() => all[0].Views.KnownKinds.Contains(Soldier)).ConfigureAwait(false);
        Assert.That(all[0].Views.KnownKinds, Does.Not.Contain(TrapNumber));
    }

    /// <summary>The traps of the event hurt whoever stands next to them, but nobody is shown the attack. Those of other maps show it.</summary>
    [Test]
    public async Task HiddenTrapAttackAsync()
    {
        const short usual = 100;
        this.Add(Soldier, NpcObjectKind.Monster, 10, 150, 100, Direction.South);
        this.Add(TrapNumber, NpcObjectKind.Trap, 10, 36, 52, Direction.South);
        this.Add(usual, NpcObjectKind.Trap, 10, 35, 53, Direction.South);
        foreach (var kind in this.EventMap.MonsterSpawns.Skip(1).Select(x => (Model.MonsterDefinition)x.MonsterDefinition!))
        {
            SetValues(kind, (Stats.MinimumPhysBaseDmg, 5), (Stats.MaximumPhysBaseDmg, 5), (Stats.AttackRatePvm, 1000));
            (kind.AttackRange, kind.AttackDelay) = (2, TimeSpan.FromSeconds(5));
        }

        // Only what comes with a zone is hidden, so this one is an ordinary trap.
        this.EventMap.MonsterSpawns.Last().SpawnTrigger = SpawnTrigger.Automatic;
        var (game, all) = await this.PlayAllAsync(1, 1).ConfigureAwait(false);
        Assert.That(Numbers(game), Is.EqualTo(new[] { usual, Soldier, TrapNumber }));
        var (player, views) = all[0];

        // Each trap begins at its own time. A shown attack comes before its hit, so there can't be more hits than shown attacks if both are shown.
        var health = player.Attributes![Stats.CurrentHealth];
        var shown = views.AttackingKinds.Count;
        for (var i = 0; i < 60 && (GetShown() < 2 || GetHits() < GetShown() + 2); i++)
        {
            this.World.Clock.Advance(1000);
            await Task.Delay(20).ConfigureAwait(false);
        }

        Assert.That(GetShown(), Is.GreaterThanOrEqualTo(2));
        Assert.That(GetHits() - GetShown(), Is.GreaterThanOrEqualTo(2), "Those of the hidden trap");

        Assert.That(views.AttackingKinds.Distinct(), Is.EqualTo(new[] { usual }));

        int GetShown() => views.AttackingKinds.Count - shown;

        int GetHits() => (int)(health - player.Attributes[Stats.CurrentHealth]) / 5;
    }

    /// <summary>A boss leaves fragments, which at first only its killer may take. On Sunday there are none.</summary>
    /// <param name="day">The day.</param>
    /// <param name="roll">The random number.</param>
    /// <param name="expected">The number of fragments.</param>
    [TestCase(1, 49, 1)]
    [TestCase(1, 50, 2)]
    [TestCase(6, 79, 3)]
    [TestCase(7, 79, 0)]
    public async Task FragmentsAsync(byte day, int roll, int expected)
    {
        this.World.Configuration.Items.Add(new Model.ItemDefinition { Id = Guid.NewGuid(), Group = 14, Number = 103, Name = "Fragment", Width = 1, Height = 1, Durability = 1 });
        this.Add(Boss, NpcObjectKind.Monster, (byte)(day * 10), 100, 100, Direction.South);
        this.Add(Soldier, NpcObjectKind.Monster, (byte)(day * 10), 110, 100, Direction.South);
        var (game, all) = await this.PlayAllAsync(day, 2).ConfigureAwait(false);
        this._random.Draw = (min, max) => max == 100 ? min + roll : min;
        await KillAsync(Find(game, Soldier), all[0].Player).ConfigureAwait(false);
        await KillAsync(Find(game, Boss), all[0].Player).ConfigureAwait(false);
        await this.UntilWaitingAsync(1000).ConfigureAwait(false);
        var drops = game.Map.GetObjects().OfType<DroppedItem>().ToList();
        Assert.That((drops.Count, drops.TrueForAll(x => x.Item.Definition!.Number == 103 && x.Position.EuclideanDistanceTo(new Point(100, 100)) < 2 && x.Item.Durability == 1)), Is.EqualTo((expected, true)));
        if (expected == 0)
        {
            return;
        }

        Assert.That(drops[0].Position, Is.EqualTo(new Point(100, 100)));
        Assert.That(drops.TrueForAll(x => x.Owners!.Single() == all[0].Player), Is.True);
        this.World.Clock.Advance(9_999);
        Assert.That(drops[0].Owners, Is.Not.Null);
        this.World.Clock.Advance(1);
        Assert.That(drops.TrueForAll(x => x.Owners is null), Is.True);
    }

    /// <summary>A fragment which isn't in the data is left out.</summary>
    [Test]
    public async Task MissingFragmentAsync()
    {
        this.Add(Boss, NpcObjectKind.Monster, 10, 100, 100, Direction.South);
        var (game, all) = await this.PlayAllAsync(1, 1).ConfigureAwait(false);
        await KillAsync(Find(game, Boss), all[0].Player).ConfigureAwait(false);
        await this.TickAsync().ConfigureAwait(false);
        await this.UntilAsync(() => all[0].Views.Lines.Contains("guardian Success 100000")).ConfigureAwait(false);
        Assert.That(game.Map.GetObjects().OfType<DroppedItem>(), Is.Empty);
    }

    /// <summary>The rate of the server counts for the experience, but the players are told the amount without it.</summary>
    /// <param name="rate">The rate; 0 counts as 1.</param>
    /// <param name="given">The experience which a player gets.</param>
    /// <param name="day">The day; on Sunday it's twice as much.</param>
    /// <param name="stored">The stored experience.</param>
    [TestCase(3, 30)]
    [TestCase(0, 10)]
    [TestCase(3, 3, 1, 1)]
    public async Task ExperienceRateAsync(float rate, int given, byte day = 7, int stored = 5)
    {
        this.World.Configuration.ExperienceRate = rate;
        this._event.ExperienceRewards = [new() { MaximumPlayerLevel = 400, Experience = stored }];
        this.Add(Statue, NpcObjectKind.Destructible, (byte)(day * 10), 100, 100, Direction.South);
        var (_, all) = await this.PlayAllAsync(day, 1).ConfigureAwait(false);
        await this.TickAsync().ConfigureAwait(false);
        await this.UntilAsync(() => all[0].Views.Lines.Contains($"guardian Success {stored * (day == 7 ? 2 : 1)}")).ConfigureAwait(false);
        await this.UntilAsync(() => all[0].Views.Lines.Contains($"Normal +{given}")).ConfigureAwait(false);
    }

    /// <summary>The winners have the time of the settings to collect what lies there, but at least a minute. When the game is ended before, nobody sees the time any more.</summary>
    /// <param name="seconds">The time of the settings.</param>
    /// <param name="shown">The time which the players see.</param>
    [TestCase(10, 60)]
    [TestCase(120, 120)]
    public async Task LootTimeAsync(int seconds, int shown)
    {
        this.Add(Statue, NpcObjectKind.Destructible, 10, 100, 100, Direction.South);
        var (game, all) = await this.PlayAllAsync(1, 1, exit: TimeSpan.FromSeconds(seconds)).ConfigureAwait(false);
        var views = all[0].Views;
        await this.TickAsync().ConfigureAwait(false);
        await this.UntilAsync(() => views.Lines.Contains($"guardian LootTime {shown} 0")).ConfigureAwait(false);
        await this.TickAsync().ConfigureAwait(false);
        await this.UntilAsync(() => views.Lines.Contains($"guardian LootTime {shown - 1} 0")).ConfigureAwait(false);

        await this.UntilWaitingAsync(1000).ConfigureAwait(false);
        await game.DisposeAsync().ConfigureAwait(false);
        await this.UntilAsync(() => !this.World.Clock.IsWaiting(1000)).ConfigureAwait(false);
    }

    /// <summary>What the last boss leaves as usual falls after the end of the game, which comes earlier.</summary>
    [Test]
    public async Task LastBossDropsAsync()
    {
        this.Add(Boss, NpcObjectKind.Monster, 10, 100, 100, Direction.South);
        var kind = this.EventMap.MonsterSpawns.Single().MonsterDefinition!;
        kind.NumberOfMaximumItemDrops = 1;
        kind.DropItemGroups.Add(new Model.DropItemGroup { Id = Guid.NewGuid(), Chance = 1, PossibleItems = { new Model.ItemDefinition { Id = Guid.NewGuid(), Group = 14, Number = 13, Name = "Jewel", Width = 1, Height = 1, Durability = 1, DropsFromMonsters = true } } });
        var (game, all) = await this.PlayAllAsync(1, 1).ConfigureAwait(false);
        await this.UntilWaitingAsync(1000).ConfigureAwait(false);
        this.World.Clock.Advance(500);
        await KillAsync(Find(game, Boss), all[0].Player).ConfigureAwait(false);
        this.World.Clock.Advance(500);
        await this.UntilAsync(() => all[0].Views.Lines.Contains("guardian LootTime 60 0")).ConfigureAwait(false);
        await this.UntilWaitingAsync(500).ConfigureAwait(false);
        Assert.That(game.Map.GetObjects().OfType<DroppedItem>(), Is.Empty);
        this.World.Clock.Advance(500);
        await this.UntilAsync(() => game.Map.GetObjects().OfType<DroppedItem>().Any(x => x.Item.Definition!.Number == 13)).ConfigureAwait(false);
    }

    private static AttackableNpcBase Find(ImperialGuardianGame game, short number) => game.Map.GetObjects().OfType<AttackableNpcBase>().First(x => x.Definition.Number == number);

    private static void SetValues(Model.MonsterDefinition kind, params (AttributeDefinition Attribute, float Value)[] values)
    {
        foreach (var (attribute, value) in values)
        {
            if (kind.Attributes.FirstOrDefault(x => x.AttributeDefinition == attribute) is { } old)
            {
                old.Value = value;
            }
            else
            {
                kind.Attributes.Add(new Model.MonsterAttribute { Id = Guid.NewGuid(), AttributeDefinition = ModelBuilder.Stored(attribute), Value = value });
            }
        }
    }

    private async Task KillSoldiersAsync(ImperialGuardianGame game, Player player, int count)
    {
        foreach (var soldier in game.Map.GetObjects().OfType<Monster>().Where(x => x.Definition.Number == Soldier && x.IsAlive).Take(count).ToList())
        {
            await KillAsync(soldier, player).ConfigureAwait(false);
            Assert.That(soldier.IsAlive, Is.False);
        }
    }

    /// <summary>Lets everything of a zone appear: an early gate at 100/50, a late one at 120/50, a statue, two soldiers and a trap.</summary>
    private void AddZone(byte day, byte zone)
    {
        var wave = (byte)((day * 10) + zone);
        this.Add(Early, NpcObjectKind.Destructible, wave, 100, 50, Direction.SouthWest);
        this.Add(Late, NpcObjectKind.Destructible, wave, 120, 50, Direction.SouthEast);
        this.Add(Statue, NpcObjectKind.Destructible, wave, 140, 50, Direction.SouthWest);
        this.Add(Soldier, NpcObjectKind.Monster, wave, 150, 100, Direction.South);
        this.Add(Soldier, NpcObjectKind.Monster, wave, 152, 100, Direction.South);
        this.Add(TrapNumber, NpcObjectKind.Trap, wave, 130, 72, Direction.South);
    }

    private void Add(short number, NpcObjectKind kind, byte wave, byte x, byte y, Direction direction)
    {
        var definition = Npc(number, (Stats.MinimumPhysBaseDmg, 10));
        definition.ObjectKind = kind;
        this.EventMap.MonsterSpawns.Add(new Model.MonsterSpawnArea
        {
            Id = Guid.NewGuid(), GameMap = this.EventMap, MonsterDefinition = definition, X1 = x, X2 = x, Y1 = y, Y2 = y, Quantity = 1, Direction = direction, SpawnTrigger = SpawnTrigger.OnceAtWaveStart, WaveNumber = wave,
        });
    }

    private Model.MiniGameDefinition DefineDay(byte day, TimeSpan? exit = null) => this.Define(MiniGameType.ImperialGuardian, x =>
    {
        (x.GameLevel, x.MapCreationPolicy, x.GameDuration, x.ExitDuration) = (day, MiniGameMapCreationPolicy.Shared, TimeSpan.FromMinutes(50), exit ?? TimeSpan.FromMinutes(1));
        (x.Entrance!.X1, x.Entrance.X2, x.Entrance.Y1, x.Entrance.Y2) = (35, 35, 52, 52);
    });

    private async Task<(ImperialGuardianGame Game, List<(Player Player, PlayerViews Views)> Players)> JoinAllAsync(byte day, int count, Action<Player>? prepare = null, TimeSpan? exit = null)
    {
        var definition = this.DefineDay(day, exit);
        var players = new List<(Player Player, PlayerViews Views)>();
        HostedMiniGame? game = null;
        for (var i = 1; i <= count; i++)
        {
            (var player, var views, game) = await this.JoinAsync(definition, $"P{i}").ConfigureAwait(false);
            prepare?.Invoke(player);
            players.Add((player, views));
        }

        return ((ImperialGuardianGame)game!, players);
    }

    /// <summary>Lets a game begin, and its first zone.</summary>
    private async Task<(ImperialGuardianGame Game, List<(Player Player, PlayerViews Views)> Players)> PlayAllAsync(byte day, int count, Action<Player>? prepare = null, TimeSpan? exit = null)
    {
        var result = await this.JoinAllAsync(day, count, prepare, exit).ConfigureAwait(false);
        await this.CloseAsync(result.Game).ConfigureAwait(false);
        await this.TickAsync(30).ConfigureAwait(false);
        await this.UntilAsync(() => result.Players[0].Views.Lines.Any(x => x.StartsWith("guardian TimeAttack 600", StringComparison.Ordinal))).ConfigureAwait(false);
        return result;
    }

    private async Task CloseAsync(ImperialGuardianGame game)
    {
        this.World.Clock.Advance((game.EnterEndsAtUtc - this.World.Clock.UtcNow).TotalMilliseconds);
        await this.UntilWaitingAsync(GameTime).ConfigureAwait(false);
        await this.UntilWaitingAsync(1000).ConfigureAwait(false);
        Assert.That(game.State, Is.EqualTo(MiniGameState.Playing));
    }

    /// <summary>Lets some seconds pass at once, after which the game looks once.</summary>
    private Task TickAsync(int seconds = 1) => this.TickAsync(seconds * 1000d);

    private async Task TickAsync(double milliseconds)
    {
        await this.UntilWaitingAsync(1000).ConfigureAwait(false);
        this.World.Clock.Advance(milliseconds);
    }

    private sealed class TestRandom : RandomSourceBase
    {
        public Func<int, int, int> Draw { get; set; } = (min, _) => min;

        public override int NextInt(int min, int max) => this.Draw(min, max);

        public override double NextDouble() => 0.5;
    }
}
