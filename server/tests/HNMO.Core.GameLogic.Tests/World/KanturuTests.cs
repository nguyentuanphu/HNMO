// <copyright file="KanturuTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.World;

using HNMO.AttributeSystem;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.MiniGames;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlayerActions;
using HNMO.GameLogic.PlayerActions.Items;
using HNMO.GameLogic.PlayerActions.MiniGames;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.PeriodicTasks;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Tests.Bridge;
using HNMO.GameLogic.Tests.Players;
using HNMO.Interfaces;
using HNMO.Pathfinding;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests of the Kanturu event and its tower.</summary>
[TestFixture]
internal class KanturuTests : MiniGameRunTestBase
{
    private const double Second = 1000;
    private const double Hour = 60 * Minute;
    private const byte PendantSlot = 9;
    private const short Body = 364;
    private const short LeftHand = 362;
    private const short RightHand = 363;
    private const short Nightmare = 361;

    private static readonly short[] Fighters = [354, 360, 359];
    private static readonly short[] Guardians = [357, 360, 358];

    private Model.MiniGameDefinition _definition = null!;
    private KanturuStartPlugIn _start = null!;
    private Model.PlugInConfiguration _stored = null!;
    private GameMapDefinition _outside = null!;

    private DateTime? TowerEnd => this._start.Configuration!.TowerOpenUntilUtc;

    /// <summary>Makes the event with the usual settings and with the waves of the specification, but each with fewer kinds of values.</summary>
    /// <returns>The task.</returns>
    [SetUp]
    public async Task SetUpEventAsync()
    {
        PlayerMessage.Culture = System.Globalization.CultureInfo.InvariantCulture;
        this._outside = this.World.SecondMap.Definition;
        this.World.Class.BaseAttributeValues.Add(new Model.ConstValueAttribute(1000, ModelBuilder.Stored(Stats.MaximumHealth)) { Id = Guid.NewGuid() });
        this.World.Class.BaseAttributeValues.Add(new Model.ConstValueAttribute(1, ModelBuilder.Stored(Stats.DamageReceiveDecrement)) { Id = Guid.NewGuid() });
        this.EventMap.Number = 39;
        this.EventMap.MapRequirements.Add(ModelBuilder.Requirement(Stats.MoonstonePendantEquipped, 1));
        for (var x = 73; x <= 91; x++)
        {
            for (var y = 143; y <= 195; y++)
            {
                this.EventMap.TerrainData![3 + (y * 256) + x] = 8;
            }
        }

        this.Wave(0, (Body, 1));
        this.Wave(1, (354, 30), (360, 10));
        this.Wave(2, (LeftHand, 1));
        this.Wave(3, (354, 30), (360, 10));
        this.Wave(4, (RightHand, 1));
        this.Wave(5, (360, 10), (359, 10));
        this.Wave(6, (LeftHand, 1), (RightHand, 1));
        this.Wave(7, (357, 15), (360, 15), (358, 15));
        this.Wave(8, (Nightmare, 1));
        this.Wave(9, (360, 7));
        this.Wave(10, (360, 7));
        this.Wave(11, (360, 7));
        this._definition = this.Define(MiniGameType.Kanturu, x =>
        {
            (x.Name, x.MapCreationPolicy, x.MaximumPlayerCount, x.EnterDuration, x.GameDuration, x.ExitDuration) = ("Kanturu", MiniGameMapCreationPolicy.Shared, 15, TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(135), TimeSpan.FromMinutes(1));
            (x.MinimumCharacterLevel, x.MinimumSpecialCharacterLevel, x.AllowParty) = (0, 0, true);
        });
        this.World.Configuration.MiniGameDefinitions.Add(this._definition);
        this._stored = new() { Id = Guid.NewGuid(), TypeId = typeof(KanturuStartPlugIn).GUID, IsActive = true };
        this.World.Configuration.PlugInConfigurations.Add(this._stored);
        using (var context = this.World.PersistenceContextProvider.CreateNewContext())
        {
            var row = context.CreateNew<PlugInConfiguration>();
            ((Model.PlugInConfiguration)row).Id = this._stored.Id;
            await context.SaveChangesAsync().ConfigureAwait(false);
        }

        this._start = new() { Configuration = KanturuStartConfiguration.Default };
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IPeriodicMiniGameStartPlugIn>(this._start);
        this.World.PlugInManager.RegisterPlugIn<IPlayerTalkToNpcPlugIn, KanturuGatewayPlugIn>();
        this.Game.ServerTimeZone = TimeZoneInfo.Utc;
    }

    /// <summary>Sets the language back.</summary>
    [TearDown]
    public void ResetCulture() => PlayerMessage.Culture = null;

    /// <summary>The usual settings are the ones of the specification, and the settings without values have no messages.</summary>
    [Test]
    public void DefaultSettings()
    {
        var start = (KanturuStartConfiguration)new KanturuStartPlugIn().CreateDefaultConfig();
        Assert.That((start.PreStartMessageDelay, start.TaskDuration, start.TowerOpenDuration, start.TowerOpenUntilUtc, start.EventDefinition), Is.EqualTo((TimeSpan.Zero, TimeSpan.FromHours(6), TimeSpan.FromHours(23), (DateTime?)null, (KanturuEventDefinition?)null)));
        Assert.That(start.Timetable, Is.EqualTo(new TimeOnly[] { new(3, 0), new(11, 0), new(19, 0) }));
        var bare = new KanturuEventDefinition();
        Assert.That((bare.IntroSpawnWaveNumber, bare.IntroMessageKey, bare.DefeatMessageKey, bare.Phases.Count, bare.BarrierAreas.Count), Is.EqualTo(((byte?)null, string.Empty, string.Empty, 0, 0)));
        Assert.That((bare.IntroState, bare.IntroDetailState, bare.IntroDuration, bare.MayaAttackInterval), Is.EqualTo((KanturuState.MayaBattle, 2, TimeSpan.FromSeconds(3), TimeSpan.FromSeconds(15))));
        Assert.That((bare.VictoryCinematicDuration, bare.TowerOfRefinementDuration, bare.TowerClosingWarningOffset), Is.EqualTo((TimeSpan.FromSeconds(2), TimeSpan.FromHours(23), TimeSpan.FromMinutes(5))));
        var settings = KanturuEventDefinition.CreateDefault();
        Assert.That(settings.Phases.Select(x => $"{x.Kind} {(int)x.State}/{x.DetailState} {x.TimeLimit?.TotalMinutes} {x.TimeLimitGroup} {x.SpawnWaveNumber} {x.KillTarget} {string.Join('+', x.CountedMonsters.Select(y => y.Number))} {x.StartDelay.TotalSeconds} {x.Duration?.TotalSeconds} {x.StandbyDuration.TotalSeconds}"), Is.EqualTo(new[]
        {
            "MonsterWave 2/3 15 MayaLeftHand 1 40 354+360 0  0",
            "MonsterWave 2/4  MayaLeftHand 2 1 362 0  120",
            "MonsterWave 2/8 15 MayaRightHand 3 40 354+360 0  0",
            "MonsterWave 2/9  MayaRightHand 4 1 363 0  120",
            "MonsterWave 2/13 20 MayaBothHands 5 20 360+359 0  0",
            "MonsterWave 2/14  MayaBothHands 6 2 362+363 0  10",
            "Transition 2/16    0  0  0",
            "MonsterWave 3/1 20 Nightmare 7 45 357+360+358 0 3 0",
            "Nightmare 3/2  Nightmare 8 1 361 3  0",
        }));
        var nightmare = settings.Phases[^1].Nightmare!;
        Assert.That((nightmare.SpawnTimeout, nightmare.HealthCheckInterval, nightmare.TeleportDelay, nightmare.SpecialAttackSkillNumber, nightmare.SpecialAttackInterval, nightmare.BattleDetailState), Is.EqualTo((TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(1), TimeSpan.FromMilliseconds(500), 14, TimeSpan.FromSeconds(20), 3)));
        Assert.That(nightmare.HpPhases.Select(x => $"{x.HealthPercentage} {x.TeleportTargetX}/{x.TeleportTargetY} {x.SummonWaveNumber}"), Is.EqualTo(new[] { "75 79/100 9", "50 78/124 10", "25 78/141 11" }));
    }

    /// <summary>The settings with an own event survive the storage.</summary>
    [Test]
    public void StoredSettings()
    {
        var settings = KanturuStartConfiguration.Default;
        (settings.TowerOpenUntilUtc, settings.EventDefinition) = (new DateTime(2026, 12, 22, 2, 30, 0, DateTimeKind.Utc), new() { DefeatMessageKey = "x", BarrierAreas = { new() { EndX = 4 } }, Phases = { new() { Nightmare = new() { HpPhases = { new() { HealthPercentage = 12.5f } } } } } });
        this._stored.SetConfiguration(settings);
        var result = this._stored.GetConfiguration<KanturuStartConfiguration>()!;
        Assert.That((result.TowerOpenUntilUtc, result.TowerOpenUntilUtc!.Value.Kind, result.EventDefinition!.DefeatMessageKey, result.EventDefinition.BarrierAreas[0].EndX, result.EventDefinition.Phases[0].Nightmare!.HpPhases[0].HealthPercentage), Is.EqualTo((settings.TowerOpenUntilUtc, DateTimeKind.Utc, "x", 4, 12.5f)));
    }

    /// <summary>SMS-15 of the vectors, and everything which the players see until the Nightmare comes.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task FightAgainstMayaAsync()
    {
        this._start.Configuration!.EventDefinition = this.WithoutMaya();
        var (player, views, game) = await this.OpenAsync().ConfigureAwait(false);
        await this.BeginBattleAsync(player).ConfigureAwait(false);
        Assert.That(Numbers(game), Is.EqualTo(new[] { (int)Body }));
        Assert.That(Take(views), Is.EqualTo(new[] { "Maya awakes!", "kanturu 2/2" }));
        await this.PassAsync(3 * Second).ConfigureAwait(false);
        await this.SeesAsync(views, "kanturu 2/3", "kanturu time 900", "kanturu left 40/1", "The first part of the battle begins. Kill all monsters!").ConfigureAwait(false);

        await this.LetPassAsync(Minute).ConfigureAwait(false);
        await this.KillAllAsync(game, player, Fighters).ConfigureAwait(false);
        await this.UntilAsync(() => views.Lines.Contains("GoldenCenter: The left hand of Maya has appeared!")).ConfigureAwait(false);
        var log = Take(views);
        Assert.That(log.Take(40), Is.EqualTo(Enumerable.Range(0, 40).Reverse().Select(x => $"kanturu left {x}/1")));
        Assert.That(log.Skip(40), Is.EqualTo(new[] { "kanturu 2/4", "kanturu time 840", "kanturu left 1/1", "The left hand of Maya has appeared!" }));
        await this.KillAllAsync(game, player, LeftHand).ConfigureAwait(false);
        await this.SeesAsync(views, "kanturu left 0/1", "kanturu 2/0", "The first part of the battle is won!").ConfigureAwait(false);
        await this.PassAsync(2 * Minute).ConfigureAwait(false);
        await this.SeesAsync(views, "kanturu 2/8", "kanturu time 900", "kanturu left 40/1", "The second part of the battle begins. Kill all monsters!").ConfigureAwait(false);

        await this.KillAllAsync(game, player, Fighters).ConfigureAwait(false);
        await this.UntilAsync(() => views.Lines.Contains("GoldenCenter: The right hand of Maya has appeared!")).ConfigureAwait(false);
        Assert.That(Take(views).Skip(40), Is.EqualTo(new[] { "kanturu 2/9", "kanturu time 900", "kanturu left 1/1", "The right hand of Maya has appeared!" }));
        await this.KillAllAsync(game, player, RightHand).ConfigureAwait(false);
        await this.SeesAsync(views, "kanturu left 0/1", "kanturu 2/0", "The second part of the battle is won!").ConfigureAwait(false);
        await this.PassAsync(2 * Minute).ConfigureAwait(false);
        await this.SeesAsync(views, "kanturu 2/13", "kanturu time 1200", "kanturu left 20/1", "The third part of the battle begins. Kill all monsters!").ConfigureAwait(false);

        await this.KillAllAsync(game, player, Fighters).ConfigureAwait(false);
        await this.UntilAsync(() => views.Lines.Contains("GoldenCenter: Both hands of Maya have appeared!")).ConfigureAwait(false);
        Assert.That(Take(views).Skip(20), Is.EqualTo(new[] { "kanturu 2/14", "kanturu time 1200", "kanturu left 2/1", "Both hands of Maya have appeared!" }));
        await this.KillAllAsync(game, player, LeftHand, RightHand).ConfigureAwait(false);
        await this.SeesAsync(views, "kanturu left 1/1", "kanturu left 0/1", "kanturu 2/0", "The hands of Maya have been destroyed!").ConfigureAwait(false);
        await this.PassAsync(10 * Second).ConfigureAwait(false);
        await this.SeesAsync(views, "kanturu 2/16").ConfigureAwait(false);
        await this.UntilWaitingAsync(10 * Second).ConfigureAwait(false);
        Assert.That(player.Position, Is.EqualTo(new Point(10, 12)));
        await this.PassAsync(10 * Second).ConfigureAwait(false);
        await this.UntilWaitingAsync(200).ConfigureAwait(false);
        Assert.That((player.Position, views.Lines.Contains("map failed")), Is.EqualTo((new Point(79, 98), false)));
        await this.PassAsync(200).ConfigureAwait(false);
        await this.UntilAsync(() => views.Lines.Contains("GoldenCenter: The guardians of Nightmare have appeared!")).ConfigureAwait(false);
        Assert.That(Take(views, "teleported", "map failed"), Is.EqualTo(new[] { "map failed", "kanturu 3/1", "kanturu time 1200", "kanturu left 45/1", "The guardians of Nightmare have appeared!" }));
        await this.PassAsync(3 * Second).ConfigureAwait(false);
        await this.SeesAsync(views, "kanturu 3/2", "kanturu time 1197").ConfigureAwait(false);
        await this.PassAsync(3 * Second).ConfigureAwait(false);
        await this.SeesAsync(views, "kanturu 3/3", "kanturu left 45/1", "Nightmare has appeared!").ConfigureAwait(false);
        await this.KillAllAsync(game, player, 357).ConfigureAwait(false);
        await this.UntilAsync(() => views.Lines.Contains("kanturu left 30/1")).ConfigureAwait(false);
        Assert.That(this.World.Logger.Errors, Is.Empty);
    }

    /// <summary>The Nightmare flees when its health is below a limit. SMS-15 of the vectors: after 75 % and 50 % the waves 9 and 10 have come.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task NightmareFleesAsync()
    {
        var (player, views, game, boss) = await this.MeetNightmareAsync().ConfigureAwait(false);
        await HurtAsync(boss, player, 25).ConfigureAwait(false);
        await this.PassAsync(Second).ConfigureAwait(false);
        await this.UntilWaitingAsync(Second).ConfigureAwait(false);
        Assert.That(this.World.Clock.IsWaiting(500), Is.False, "exactly 75 %");
        await HurtAsync(boss, player, 1).ConfigureAwait(false);
        Take(views);
        await this.PassAsync(Second).ConfigureAwait(false);
        await this.UntilWaitingAsync(500).ConfigureAwait(false);
        var before = boss.Position;
        Assert.That((Numbers(game).Length, before), Is.Not.EqualTo((9, new Point(79, 100))));
        await this.PassAsync(500).ConfigureAwait(false);
        await this.SeesAsync(views, "kanturu left 7/1", "Nightmare flees to a second place!").ConfigureAwait(false);
        Assert.That((boss.Position, boss.CurrentHealth), Is.EqualTo((new Point(79, 100), 74)));

        await HurtAsync(boss, player, 25).ConfigureAwait(false);
        await this.PassAsync(500).ConfigureAwait(false);
        await this.PassAsync(500).ConfigureAwait(false);
        await this.SeesAsync(views, "kanturu left 14/1", "Nightmare flees to a third place!").ConfigureAwait(false);
        Assert.That((boss.Position, game.IsSpawnWaveActive(9), Numbers(game).Length), Is.EqualTo((new Point(78, 124), false, 16)), "No wave counts as active.");

        // Nothing comes again after a recovery.
        boss.Heal(50);
        await this.PassAsync(500).ConfigureAwait(false);
        await this.UntilWaitingAsync(Second).ConfigureAwait(false);
        await HurtAsync(boss, player, 60).ConfigureAwait(false);
        await this.PassAsync(Second).ConfigureAwait(false);
        await this.UntilWaitingAsync(Second).ConfigureAwait(false);
        Assert.That((this.World.Clock.IsWaiting(500), Take(views).Length), Is.EqualTo((false, 0)));
    }

    /// <summary>Of two limits only the lowest counts.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task NightmareSkipsALimitAsync()
    {
        var (player, views, game, boss) = await this.MeetNightmareAsync().ConfigureAwait(false);
        await HurtAsync(boss, player, 76).ConfigureAwait(false);
        await this.PassAsync(Second).ConfigureAwait(false);
        await this.PassAsync(500).ConfigureAwait(false);
        await this.SeesAsync(views, "kanturu left 7/1", "Nightmare flees to its last place!").ConfigureAwait(false);
        await this.PassAsync(500).ConfigureAwait(false);
        await this.UntilWaitingAsync(Second).ConfigureAwait(false);
        Assert.That((boss.Position, Take(views).Length), Is.EqualTo((new Point(78, 141), 0)));
    }

    /// <summary>If the Nightmare dies before it flees, no helpers come.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task NightmareDiesBeforeItFleesAsync()
    {
        var (player, views, game, boss) = await this.MeetNightmareAsync().ConfigureAwait(false);
        await HurtAsync(boss, player, 26).ConfigureAwait(false);
        await this.PassAsync(Second).ConfigureAwait(false);
        await this.UntilWaitingAsync(500).ConfigureAwait(false);
        await KillAsync(boss, player).ConfigureAwait(false);
        await this.PassAsync(500).ConfigureAwait(false);
        await this.UntilAsync(() => views.Lines.Contains("kanturu 3/4")).ConfigureAwait(false);
        await Task.Delay(30).ConfigureAwait(false);
        Assert.That((game.IsSpawnWaveActive(9), Take(views).Any(x => x.Contains("flees", StringComparison.Ordinal))), Is.EqualTo((false, false)));
    }

    /// <summary>The special attack is left out while the Nightmare flees.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task NoSpecialAttackDuringTheFlightAsync()
    {
        var (player, views, _, boss) = await this.MeetNightmareAsync(x => x.SpecialAttackInterval = TimeSpan.FromMilliseconds(1200)).ConfigureAwait(false);
        await HurtAsync(boss, player, 26).ConfigureAwait(false);
        await this.PassAsync(Second).ConfigureAwait(false);
        await this.UntilWaitingAsync(500).ConfigureAwait(false);
        await this.PassAsync(200).ConfigureAwait(false);
        await this.UntilWaitingAsync(1200).ConfigureAwait(false);
        Assert.That(views.Lines.Any(x => x.Contains(" uses 14", StringComparison.Ordinal)), Is.False);
        await this.PassAsync(300).ConfigureAwait(false);
        await this.UntilAsync(() => views.Lines.Contains("GoldenCenter: Nightmare flees to a second place!")).ConfigureAwait(false);
        await this.PassAsync(900).ConfigureAwait(false);
        await this.UntilAsync(() => views.Lines.Any(x => x.Contains(" uses 14", StringComparison.Ordinal))).ConfigureAwait(false);
    }

    /// <summary>The special attack is only a picture.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task SpecialAttackAsync()
    {
        var (player, views, _, _) = await this.MeetNightmareAsync().ConfigureAwait(false);
        var health = player.Attributes![Stats.CurrentHealth];
        for (var i = 0; i < 19; i++)
        {
            await this.PassAsync(Second).ConfigureAwait(false);
        }

        await this.UntilWaitingAsync(Second).ConfigureAwait(false);
        Assert.That(Animations(), Is.Zero);
        await this.PassAsync(Second).ConfigureAwait(false);
        await this.UntilAsync(() => Animations() == 1).ConfigureAwait(false);
        Assert.That(player.Attributes[Stats.CurrentHealth], Is.EqualTo(health));

        int Animations() => views.Lines.Count(x => x.Contains(" uses 14", StringComparison.Ordinal));
    }

    /// <summary>Without the Nightmare the fight goes on until the time is over.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task NightmareIsMissingAsync()
    {
        this.EventMap.MonsterSpawns.Remove(this.EventMap.MonsterSpawns.Single(x => x.WaveNumber == 8));
        var (player, views, game) = await this.ReachNightmareAsync().ConfigureAwait(false);
        for (var i = 0; i < 5; i++)
        {
            await this.PassAsync(Second).ConfigureAwait(false);
        }

        await this.SeesAsync(views, "kanturu left 0/1", "Nightmare has appeared!").ConfigureAwait(false);
        await this.PassAsync((20 * Minute) - (11 * Second)).ConfigureAwait(false);
        await this.SeesAsync(views, "The battle in Kanturu is lost.", "kanturu won False").ConfigureAwait(false);
        Assert.That((game.State, player.CurrentMiniGame, this.TowerEnd), Is.EqualTo((MiniGameState.Ended, game, (DateTime?)null)));
    }

    /// <summary>Maya attacks every 15 seconds, not in a pause. The two pictures alternate, and a pause also counts.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task MayaAttacksAsync()
    {
        var (player, views, game) = await this.OpenAsync().ConfigureAwait(false);
        await this.BeginBattleAsync(player).ConfigureAwait(false);
        await this.PassAsync(3 * Second).ConfigureAwait(false);
        await this.UntilWaitingAsync(15 * Second).ConfigureAwait(false);
        Take(views);
        await this.RoundAsync(views, "kanturu storm").ConfigureAwait(false);
        await this.RoundAsync(views, "kanturu stones").ConfigureAwait(false);
        await this.KillAllAsync(game, player, Fighters).ConfigureAwait(false);
        await this.UntilAsync(() => Numbers(game).Contains(LeftHand)).ConfigureAwait(false);
        await this.KillAllAsync(game, player, LeftHand).ConfigureAwait(false);
        await this.UntilAsync(() => views.Lines.Contains("GoldenCenter: The first part of the battle is won!")).ConfigureAwait(false);
        await this.UntilWaitingAsync(2 * Minute).ConfigureAwait(false);
        Take(views);
        for (var i = 0; i < 7; i++)
        {
            await this.PassAsync(15 * Second).ConfigureAwait(false);
            await Task.Delay(30).ConfigureAwait(false);
        }

        await this.UntilWaitingAsync(15 * Second).ConfigureAwait(false);
        Assert.That(Take(views, "kanturu"), Is.Empty);

        // The end of the pause and the 8th round come together.
        await this.PassAsync(15 * Second).ConfigureAwait(false);
        await this.UntilAsync(() => views.Lines.Contains("kanturu left 40/1")).ConfigureAwait(false);
        await this.UntilWaitingAsync(15 * Second).ConfigureAwait(false);
        Take(views);
        await this.RoundAsync(views, "kanturu storm").ConfigureAwait(false);
        Assert.That(player.IsAlive, Is.True);
    }

    /// <summary>An attack of Maya hurts everybody, and whoever wears no pendant dies. The attacker is a hand, if there is one.</summary>
    /// <param name="hand">The number of the hand which is there; 0 without one.</param>
    /// <returns>The task.</returns>
    [TestCase(LeftHand)]
    [TestCase(RightHand)]
    [TestCase((short)0)]
    public async Task MayaKillsAsync(short hand)
    {
        this.EventMap.MonsterSpawns.Where(x => x.WaveNumber is 0 or 1).ToList().ForEach(x => this.EventMap.MonsterSpawns.Remove(x));
        this.Wave(1, (354, 2));
        if (hand > 0)
        {
            this.Wave(1, (hand, 1));
        }

        var (player, views, game) = await this.OpenAsync().ConfigureAwait(false);
        var (other, _) = await this.JoinMoreAsync("Other").ConfigureAwait(false);
        await this.BeginBattleAsync(player, other).ConfigureAwait(false);
        await this.PassAsync(3 * Second).ConfigureAwait(false);
        await this.UntilWaitingAsync(15 * Second).ConfigureAwait(false);
        this.WearPendant(other, -1);
        await this.PassAsync(15 * Second).ConfigureAwait(false);
        await this.UntilAsync(() => other.LastDeath is not null).ConfigureAwait(false);
        Assert.That((player.IsAlive, ((Monster)other.LastDeath!.Killer).Definition.Number), Is.EqualTo((true, hand > 0 ? hand : (short)354)));
        Assert.That(views.Lines, Does.Contain("kanturu storm"));
        await this.LetPassAsync(5 * Second).ConfigureAwait(false);
        await this.UntilAsync(() => game.PlayerCount == 1).ConfigureAwait(false);
    }

    /// <summary>Without any monster there is only the picture.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task MayaIsAloneAsync()
    {
        this.EventMap.MonsterSpawns.Clear();
        var (player, views, _) = await this.OpenAsync().ConfigureAwait(false);
        await this.BeginBattleAsync(player).ConfigureAwait(false);
        await this.PassAsync(3 * Second).ConfigureAwait(false);
        await this.UntilWaitingAsync(15 * Second).ConfigureAwait(false);
        this.WearPendant(player, -1);
        var health = player.Attributes![Stats.CurrentHealth];
        Take(views);
        await this.RoundAsync(views, "kanturu storm").ConfigureAwait(false);
        await this.UntilWaitingAsync(15 * Second).ConfigureAwait(false);
        Assert.That(player.Attributes[Stats.CurrentHealth], Is.EqualTo(health));
    }

    /// <summary>If the time of a group is over, the game is lost. The time of the first phase counts on in the second.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task TimeOverAsync()
    {
        this._start.Configuration!.EventDefinition = this.WithoutMaya();
        var (player, views, game) = await this.OpenAsync().ConfigureAwait(false);
        await this.BeginBattleAsync(player).ConfigureAwait(false);
        await this.PassAsync(3 * Second).ConfigureAwait(false);
        await this.UntilWaitingAsync(15 * Minute).ConfigureAwait(false);
        await this.LetPassAsync(14 * Minute).ConfigureAwait(false);
        await this.KillAllAsync(game, player, Fighters).ConfigureAwait(false);
        await this.UntilAsync(() => views.Lines.Contains("kanturu time 60")).ConfigureAwait(false);
        await this.UntilAsync(() => views.Lines.Contains("GoldenCenter: The left hand of Maya has appeared!")).ConfigureAwait(false);
        Take(views);
        await this.PassAsync(Minute).ConfigureAwait(false);
        await this.SeesAsync(views, "The battle in Kanturu is lost.", "kanturu won False").ConfigureAwait(false);
        Assert.That((game.State, Numbers(game).Length, player.CurrentMap), Is.EqualTo((MiniGameState.Ended, 0, game.Map)));
        await this.LeavesAsync(player).ConfigureAwait(false);
        await player.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
        Assert.That(player.CurrentMap!.Definition, Is.SameAs(this._outside));
        Assert.That(this.World.Logger.Errors, Is.Empty);
    }

    /// <summary>If the remaining time of a group runs out before the next phase waits for kills, the game still ends as lost instead of hanging.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task TimeOverWithoutWaitingAsync()
    {
        this._start.Configuration!.EventDefinition = this.WithoutMaya();
        var (player, views, game) = await this.OpenAsync().ConfigureAwait(false);
        await this.BeginBattleAsync(player).ConfigureAwait(false);
        await this.PassAsync(3 * Second).ConfigureAwait(false);
        await this.UntilWaitingAsync(15 * Minute).ConfigureAwait(false);
        await this.LetPassAsync(14 * Minute).ConfigureAwait(false);
        await this.KillAllAsync(game, player, Fighters).ConfigureAwait(false);
        await this.UntilAsync(() => views.Lines.Contains("GoldenCenter: The left hand of Maya has appeared!")).ConfigureAwait(false);
        Take(views);

        // Advance without waiting for WaitForKillsAsync, matching what happens when WearOffAsync already holds the 1-minute delay.
        this.World.Clock.Advance(Minute);
        await this.SeesAsync(views, "The battle in Kanturu is lost.", "kanturu won False").ConfigureAwait(false);
        Assert.That((game.State, this.World.Logger.Errors), Is.EqualTo((MiniGameState.Ended, Array.Empty<string>())));
    }

    /// <summary>Without a limit of the time a phase goes on until all monsters are dead.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task WithoutLimitAsync()
    {
        var settings = this.WithoutMaya();
        settings.Phases = [settings.Phases[0], settings.Phases[1]];
        foreach (var phase in settings.Phases)
        {
            (phase.TimeLimit, phase.TimeLimitGroup) = (null, null);
        }

        this._start.Configuration!.EventDefinition = settings;
        var (player, views, game) = await this.OpenAsync().ConfigureAwait(false);
        await this.BeginBattleAsync(player).ConfigureAwait(false);
        Take(views);
        await this.PassAsync(3 * Second).ConfigureAwait(false);
        await this.SeesAsync(views, "kanturu 2/3", "kanturu left 40/1", "The first part of the battle begins. Kill all monsters!").ConfigureAwait(false);
        await this.LetPassAsync(30 * Minute).ConfigureAwait(false);
        Assert.That((Take(views).Length, Numbers(game).Contains(LeftHand)), Is.EqualTo((0, false)));
        await this.KillAllAsync(game, player, Fighters).ConfigureAwait(false);
        await this.UntilAsync(() => Numbers(game).Contains(LeftHand)).ConfigureAwait(false);
    }

    /// <summary>If the time of the whole game is over, it's lost, too.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task GameTimeOverAsync()
    {
        this._start.Configuration!.EventDefinition = this.WithoutMaya();
        this._definition.GameDuration = TimeSpan.FromMinutes(10);
        var (player, views, game) = await this.OpenAsync().ConfigureAwait(false);
        await this.BeginBattleAsync(player).ConfigureAwait(false);
        await this.PassAsync(3 * Second).ConfigureAwait(false);
        await this.UntilAsync(() => views.Lines.Contains("kanturu left 40/1")).ConfigureAwait(false);
        Take(views);
        await this.PassAsync((10 * Minute) - (3 * Second)).ConfigureAwait(false);
        await this.SeesAsync(views, "The battle in Kanturu is lost.", "kanturu won False").ConfigureAwait(false);
        Assert.That(game.State, Is.EqualTo(MiniGameState.Ended));
    }

    /// <summary>The game ends with its last player.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task LastPlayerLeavesAsync()
    {
        var (player, _, game) = await this.OpenAsync().ConfigureAwait(false);
        await this.BeginBattleAsync(player).ConfigureAwait(false);
        await player.WarpToAsync(this._outside.ExitGates.First()).ConfigureAwait(false);
        await this.UntilAsync(() => game.State == MiniGameState.Ended).ConfigureAwait(false);
        Assert.That(this.TowerEnd, Is.Null);
    }

    /// <summary>Nobody can enter during the fight, except in the pauses. Whoever has lost the connection gets the state at once.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task EnterInAPauseAsync()
    {
        this._start.Configuration!.EventDefinition = this.WithoutMaya();
        var (player, _, game) = await this.OpenAsync().ConfigureAwait(false);
        var (lost, _) = await this.JoinMoreAsync("Lost").ConfigureAwait(false);
        await this.BeginBattleAsync(player, lost).ConfigureAwait(false);
        await this.PassAsync(3 * Second).ConfigureAwait(false);
        await this.UntilWaitingAsync(15 * Minute).ConfigureAwait(false);
        await this.LetPassAsync(Minute).ConfigureAwait(false);
        var character = lost.SelectedCharacter!;
        await lost.MoveAsync(new(33, 44)).ConfigureAwait(false);
        await lost.DisconnectAsync().ConfigureAwait(false);
        await KillAsync(Monsters(game, 354)[0], player).ConfigureAwait(false);
        var (back, seen) = await this.ComeBackAsync(character).ConfigureAwait(false);
        await this.UntilAsync(() => Peek(seen, "kanturu").Length == 3).ConfigureAwait(false);
        Assert.That((back.CurrentMiniGame, back.Position), Is.EqualTo((game, new Point(33, 44))));
        Assert.That(Peek(seen, "kanturu"), Is.EqualTo(new[] { "kanturu 2/3", "kanturu time 840", "kanturu left 39/2" }));
        this.WearPendant(back);

        var visitor = await this.EnterAsync("Visitor").ConfigureAwait(false);
        this.WearPendant(visitor);
        Assert.That((game.AllowEnterWhilePlaying, await game.TryEnterAsync(visitor).ConfigureAwait(false)), Is.EqualTo((false, EnterResult.NotOpen)));
        await this.KillAllAsync(game, player, Fighters).ConfigureAwait(false);
        await this.UntilAsync(() => Numbers(game).Contains(LeftHand)).ConfigureAwait(false);
        await this.KillAllAsync(game, player, LeftHand).ConfigureAwait(false);
        await this.UntilAsync(() => game.AllowEnterWhilePlaying).ConfigureAwait(false);
        Assert.That(game.SkipMapEntryRequirements, Is.False);
        Assert.That(await game.TryEnterAsync(visitor).ConfigureAwait(false), Is.EqualTo(EnterResult.Success));
        await this.PassAsync(2 * Minute).ConfigureAwait(false);
        await this.UntilAsync(() => !game.AllowEnterWhilePlaying).ConfigureAwait(false);
    }

    /// <summary>The pendant loses a point each minute. When it breaks, its owner has to go.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task PendantBreaksAsync()
    {
        this._start.Configuration!.EventDefinition = this.WithoutMaya();
        var (player, views, game) = await this.OpenAsync().ConfigureAwait(false);
        var (other, otherViews) = await this.JoinMoreAsync("Other").ConfigureAwait(false);
        await this.AddPendantAsync(player, 2).ConfigureAwait(false);
        await this.AddPendantAsync(other, 5).ConfigureAwait(false);
        var ring = await this.AddPendantAsync(player, 7, 10, Stats.DefenseBase).ConfigureAwait(false);
        await this.BeginBattleAsync(player, other).ConfigureAwait(false);
        await this.PassAsync(3 * Second).ConfigureAwait(false);
        await this.PassAsync(57 * Second).ConfigureAwait(false);
        await this.UntilAsync(() => views.Lines.Contains("durability 1")).ConfigureAwait(false);
        await this.PassAsync(Minute).ConfigureAwait(false);
        await this.UntilAsync(() => player.CurrentMiniGame is null).ConfigureAwait(false);
        Assert.That(views.Lines, Does.Contain("BlueNormal: The item which you need for Kanturu is broken: Pendant").And.Contain($"removed {PendantSlot}"));
        await player.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
        Assert.That((player.Inventory!.GetItem(PendantSlot), ring.Durability, player.CurrentMap!.Definition), Is.EqualTo(((Item?)null, 7d, this._outside)));
        await this.UntilAsync(() => otherViews.Lines.Contains("durability 3")).ConfigureAwait(false);
        Assert.That((other.CurrentMiniGame, game.State), Is.EqualTo((game, MiniGameState.Playing)));
    }

    /// <summary>Without any time for the tower, it closes at once.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task VictoryWithoutTowerAsync()
    {
        this._start.Configuration!.TowerOpenDuration = TimeSpan.Zero;
        var (player, views, game, boss) = await this.MeetNightmareAsync().ConfigureAwait(false);
        await KillAsync(boss, player).ConfigureAwait(false);
        await this.PassAsync(2 * Second).ConfigureAwait(false);
        await this.UntilAsync(() => views.Lines.Contains("kanturu 4/2")).ConfigureAwait(false);
        Assert.That(game.AllowEnterWhilePlaying, Is.False);
    }

    /// <summary>SMS-16 of the vectors: the victory opens the barrier and the tower for 23 hours, longer than the game itself. Then all is closed again.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task VictoryAsync()
    {
        var (player, views, game, boss) = await this.MeetNightmareAsync().ConfigureAwait(false);
        await this.AddPendantAsync(player, 30).ConfigureAwait(false);
        var (visitor, visitorViews) = await this.EnterOutsideAsync("Visitor").ConfigureAwait(false);
        Take(views);
        var victory = this.World.Clock.UtcNow;
        await KillAsync(boss, player).ConfigureAwait(false);
        await this.SeesAsync(views, "kanturu left 0/1", "The barrier in Kanturu opens.", "kanturu left 0/1", "kanturu 3/4").ConfigureAwait(false);
        Assert.That((this.TowerEnd, game.AllowEnterWhilePlaying, game.Map.Terrain.WalkMap[73, 144]), Is.EqualTo((victory.AddHours(23), false, false)));
        Assert.That((await this.GetStoredAsync().ConfigureAwait(false)).TowerOpenUntilUtc, Is.EqualTo(victory.AddHours(23)));
        await this.PassAsync(2 * Second).ConfigureAwait(false);
        await this.SeesAsync(views, "kanturu won True", "kanturu 4/1", "-NoGround (73, 144, 90, 195)", "Nightmare is defeated. The battle in Kanturu is won!", "The tower of Kanturu is open.").ConfigureAwait(false);
        Assert.That((game.Map.Terrain.WalkMap[73, 144], game.Map.Terrain.WalkMap[90, 195], game.Map.Terrain.WalkMap[91, 195], game.Map.Terrain.WalkMap[73, 143]), Is.EqualTo((true, true, false, false)));

        // The game itself would be over long ago.
        await this.LetPassAsync(3 * Hour).ConfigureAwait(false);
        await Task.Delay(30).ConfigureAwait(false);
        Assert.That((game.State, player.Inventory!.GetItem(PendantSlot)!.Durability), Is.EqualTo((MiniGameState.Playing, 30)));
        await this.TalkAsync(visitor).ConfigureAwait(false);
        await this.UntilAsync(() => Peek(visitorViews, "kanturu").Length == 1).ConfigureAwait(false);
        Assert.That(Peek(visitorViews, "kanturu"), Is.EqualTo(new[] { $"kanturu info 4/1 True 1 {(20 * 3600) - 2}" }));
        Take(visitorViews);
        await new KanturuGatewayAction().TryEnterAsync(visitor).ConfigureAwait(false);
        await visitor.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
        await this.UntilAsync(() => Peek(visitorViews, "kanturu").Length == 2).ConfigureAwait(false);
        Assert.That((visitor.CurrentMiniGame, visitor.Position), Is.EqualTo((game, new Point(79, 98))));
        Assert.That(Take(visitorViews, "kanturu", "-NoGround"), Is.EqualTo(new[] { "-NoGround (73, 144, 90, 195)", "kanturu 4/1", "kanturu left 0/2" }));
        await this.UntilAsync(() => views.Lines.Contains("kanturu left 0/2")).ConfigureAwait(false);
        Take(views);

        await this.PassAsync((20 * Hour) - (5 * Minute) - (2 * Second)).ConfigureAwait(false);
        await this.SeesAsync(views, "The tower of Kanturu closes soon.").ConfigureAwait(false);
        await this.PassAsync(5 * Minute).ConfigureAwait(false);
        await this.SeesAsync(views, "kanturu 4/2", "The tower of Kanturu is closed.", "kanturu 4/3").ConfigureAwait(false);
        await this.UntilAsync(() => game.State == MiniGameState.Ended).ConfigureAwait(false);
        Assert.That((this.TowerEnd, (await this.GetStoredAsync().ConfigureAwait(false)).TowerOpenUntilUtc), Is.EqualTo(((DateTime?)null, (DateTime?)null)));
        await this.LeavesAsync(player).ConfigureAwait(false);
        Assert.That((Take(views).Contains("kanturu won False"), this.World.Logger.Errors.Count), Is.EqualTo((false, 0)));
    }

    /// <summary>ELT-31 of the vectors: after a restart the open tower gets a game of its own when somebody asks for it. Nobody needs a pendant.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task TowerOnDemandAsync()
    {
        this._start.Configuration!.TowerOpenUntilUtc = this.World.Clock.UtcNow.AddHours(2);
        var (player, views) = await this.EnterOutsideAsync("Tester").ConfigureAwait(false);
        Assert.That(this.Game.MiniGames.Maps, Is.Empty);
        await this.TalkAsync(player).ConfigureAwait(false);
        await this.UntilAsync(() => Peek(views, "kanturu").Length == 1).ConfigureAwait(false);
        Assert.That(Take(views, "kanturu"), Is.EqualTo(new[] { "kanturu info 4/1 True 0 7200" }));
        var game = (KanturuGame)this.Game.MiniGames.GetRunningMiniGames(MiniGameType.Kanturu).Single();
        await this.UntilAsync(() => game.State == MiniGameState.Playing).ConfigureAwait(false);
        await this.UntilAsync(() => game.Map.Terrain.WalkMap[80, 150]).ConfigureAwait(false);
        Assert.That((game.SkipMapEntryRequirements, Numbers(game).Length), Is.EqualTo((true, 0)));
        await new KanturuGatewayAction().TryEnterAsync(player).ConfigureAwait(false);
        await player.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
        Assert.That((player.CurrentMap!.Definition.Number, player.Position, player.OpenedNpc), Is.EqualTo((39, new Point(79, 98), (NonPlayerCharacter?)null)));
        await this.UntilAsync(() => Peek(views, "kanturu").Length == 2).ConfigureAwait(false);
        Assert.That(Take(views, "kanturu", "-NoGround"), Is.EqualTo(new[] { "-NoGround (73, 144, 90, 195)", "kanturu 4/1", "kanturu left 0/1" }));

        // Without a pendant things can still be taken off here.
        var ring = await this.AddPendantAsync(player, 7, 10, Stats.DefenseBase).ConfigureAwait(false);
        await new MoveItemAction().MoveItemAsync(player, 10, Storages.Inventory, 20, Storages.Inventory).ConfigureAwait(false);
        Assert.That(ring.ItemSlot, Is.EqualTo(20));

        await this.PassAsync(5 * Minute).ConfigureAwait(false);
        await Task.Delay(30).ConfigureAwait(false);
        Assert.That(game.State, Is.EqualTo(MiniGameState.Playing));

        // The last player leaves. The next one gets a new game, also if the old one isn't gone yet.
        await player.WarpToAsync(this._outside.ExitGates.First()).ConfigureAwait(false);
        await player.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
        await this.UntilAsync(() => game.State == MiniGameState.Ended).ConfigureAwait(false);
        await this.TalkAsync(player).ConfigureAwait(false);
        await this.UntilAsync(() => Peek(views, "kanturu").Length == 1).ConfigureAwait(false);
        Assert.That(Take(views, "kanturu"), Is.EqualTo(new[] { "kanturu info 4/1 True 0 6900" }));
        Assert.That((game.State, this.Game.MiniGames.Maps.Count, this.TowerEnd is null), Is.EqualTo((MiniGameState.Disposed, 1, false)));
        Assert.That(this.World.Logger.Errors, Is.Empty);
    }

    /// <summary>A tower which nobody enters ends after five minutes, but its time runs on.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ForgottenTowerAsync()
    {
        this._start.Configuration!.TowerOpenUntilUtc = this.World.Clock.UtcNow.AddMinutes(8);
        var game = (KanturuGame)(await this._start.GetMiniGameContextAsync(this.Game, this._definition).ConfigureAwait(false))!;
        await this.UntilAsync(() => game.State == MiniGameState.Playing).ConfigureAwait(false);
        await this.UntilWaitingAsync(3 * Minute).ConfigureAwait(false);
        await this.PassAsync(5 * Minute).ConfigureAwait(false);
        await this.UntilAsync(() => game.State == MiniGameState.Ended).ConfigureAwait(false);
        Assert.That(this.TowerEnd > this.World.Clock.UtcNow, Is.True);
        this.World.Clock.Advance(3 * Minute);
        Assert.That(await this._start.GetMiniGameContextAsync(this.Game, this._definition).ConfigureAwait(false), Is.Null.Or.SameAs(game));
    }

    /// <summary>SMS-16 of the vectors: the timetable is left out as long as the tower is open. A forced start closes the tower.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task TimetableAsync()
    {
        this.World.Clock.Advance((10 * Hour) + (59 * Minute));
        this._start.Configuration!.TowerOpenUntilUtc = this.World.Clock.UtcNow.AddHours(5);
        var tower = (KanturuGame)(await this._start.GetMiniGameContextAsync(this.Game, this._definition).ConfigureAwait(false))!;
        this.World.Clock.Advance(Minute);
        for (var i = 0; i < 3; i++)
        {
            await this._start.ExecuteTaskAsync(this.Game).ConfigureAwait(false);
        }

        Assert.That(this.Game.MiniGames.GetRunningMiniGames(MiniGameType.Kanturu), Is.EqualTo(new[] { tower }));
        this._start.ForceStart();
        await this._start.ExecuteTaskAsync(this.Game).ConfigureAwait(false);
        Assert.That((tower.State, this.TowerEnd, (await this.GetStoredAsync().ConfigureAwait(false)).TowerOpenUntilUtc), Is.EqualTo((MiniGameState.Disposed, (DateTime?)null, (DateTime?)null)));
        await this._start.ExecuteTaskAsync(this.Game).ConfigureAwait(false);
        var game = (KanturuGame)this.Game.MiniGames.GetRunningMiniGames(MiniGameType.Kanturu).Single();
        Assert.That((game.State, game.SkipMapEntryRequirements), Is.EqualTo((MiniGameState.Open, false)));

        // A running fight isn't disturbed.
        this._start.ForceStart();
        for (var i = 0; i < 4; i++)
        {
            await this._start.ExecuteTaskAsync(this.Game).ConfigureAwait(false);
        }

        Assert.That(this.Game.MiniGames.GetRunningMiniGames(MiniGameType.Kanturu), Is.EqualTo(new[] { game }));
    }

    /// <summary>The times of the timetable open the event without a message.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ScheduledStartAsync()
    {
        var (_, views) = await this.EnterOutsideAsync("Tester").ConfigureAwait(false);
        this.World.Clock.Advance(11 * Hour);
        await this._start.ExecuteTaskAsync(this.Game).ConfigureAwait(false);
        await this._start.ExecuteTaskAsync(this.Game).ConfigureAwait(false);
        Assert.That(this._start.IsEventActive(this.Game), Is.True);
        Assert.That(Take(views, "Golden"), Is.Empty);
    }

    /// <summary>What the gateway says before and during the event.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task GatewayAsync()
    {
        this._start.Configuration!.EventDefinition = this.WithoutMaya();
        var (asker, views) = await this.EnterOutsideAsync("Asker").ConfigureAwait(false);
        await this.TalkAsync(asker).ConfigureAwait(false);
        await this.SaysAsync(views, "kanturu info 1/1 False 0 10800").ConfigureAwait(false);
        Assert.That(asker.OpenedNpc, Is.Not.Null);
        var (player, _, game) = await this.OpenAsync().ConfigureAwait(false);
        await this.AsksAsync(asker, views, "kanturu info 2/1 True 1 0").ConfigureAwait(false);
        await this.PassMinutesAsync(5).ConfigureAwait(false);
        await this.UntilAsync(() => game.State == MiniGameState.Closed).ConfigureAwait(false);
        await this.AsksAsync(asker, views, "kanturu info 2/0 False 1 0").ConfigureAwait(false);
        await this.PassAsync(Minute).ConfigureAwait(false);
        await this.PassAsync(3 * Second).ConfigureAwait(false);
        await this.UntilAsync(() => Numbers(game).Length == 41).ConfigureAwait(false);
        await this.AsksAsync(asker, views, "kanturu info 2/3 False 1 0").ConfigureAwait(false);
        await this.KillAllAsync(game, player, Fighters).ConfigureAwait(false);
        await this.UntilAsync(() => Numbers(game).Contains(LeftHand)).ConfigureAwait(false);
        await this.KillAllAsync(game, player, LeftHand).ConfigureAwait(false);
        await this.UntilAsync(() => game.AllowEnterWhilePlaying).ConfigureAwait(false);
        await this.AsksAsync(asker, views, "kanturu info 2/1 True 1 0").ConfigureAwait(false);

        // Too far away: the dialog closes without an answer.
        await asker.MoveAsync(new((byte)(asker.OpenedNpc!.Position.X + 4), (byte)(asker.OpenedNpc.Position.Y + 4))).ConfigureAwait(false);
        await new KanturuGatewayAction().ShowInfoAsync(asker).ConfigureAwait(false);
        Assert.That((asker.OpenedNpc, asker.PlayerState.CurrentState, Take(views, "kanturu").Length), Is.EqualTo(((NonPlayerCharacter?)null, PlayerState.EnteredWorld, 0)));
        await new KanturuGatewayAction().TryEnterAsync(asker).ConfigureAwait(false);
        Assert.That(Take(views, "kanturu"), Is.Empty);
    }

    /// <summary>ELT-30 of the vectors: 5.5 tiles are near enough, and without the pendant nobody enters. The reason is said.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task RefusalAsync()
    {
        var (player, views) = await this.EnterOutsideAsync("Tester").ConfigureAwait(false);
        await this.TalkAsync(player, 5, 2).ConfigureAwait(false);
        await this.SaysAsync(views, "kanturu info 1/1 False 0 10800").ConfigureAwait(false);
        this.WearPendant(player);
        await this.IsRefusedAsync(player, views, "Kanturu isn't open now.").ConfigureAwait(false);
        await this.Game.MiniGames.GetOrCreateAsync(this._definition, null).ConfigureAwait(false);
        this.WearPendant(player, -1);
        await this.IsRefusedAsync(player, views, "You are missing something to enter this map:", "BlueNormal: ").ConfigureAwait(false);
        this.WearPendant(player);
        this._definition.MinimumCharacterLevel = this._definition.MinimumSpecialCharacterLevel = 350;
        await this.IsRefusedAsync(player, views, "Your level is too low to enter. You need at least level 350.").ConfigureAwait(false);
        this._definition.MinimumCharacterLevel = this._definition.MinimumSpecialCharacterLevel = 0;
        this._definition.MaximumPlayerCount = 0;
        await this.IsRefusedAsync(player, views, null).ConfigureAwait(false);
        this._definition.MaximumPlayerCount = 15;
        await new KanturuGatewayAction().TryEnterAsync(player).ConfigureAwait(false);
        Assert.That((player.CurrentMiniGame is KanturuGame, Take(views, "kanturu", "Blue").Length), Is.EqualTo((true, 0)));
    }

    /// <summary>Too far away nobody can talk to the gateway, and without the event there is no answer.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task NoAnswerAsync()
    {
        var (player, views) = await this.EnterOutsideAsync("Tester").ConfigureAwait(false);
        await this.TalkAsync(player, 5, 3).ConfigureAwait(false);
        Assert.That((player.OpenedNpc, Take(views, "kanturu").Length), Is.EqualTo(((NonPlayerCharacter?)null, 0)));
        this._definition.IsActive = false;
        await this.TalkAsync(player).ConfigureAwait(false);
        await new KanturuGatewayAction().TryEnterAsync(player).ConfigureAwait(false);
        await this.UntilAsync(() => Peek(views, "kanturu").Length == 1).ConfigureAwait(false);
        Assert.That(Take(views, "says"), Is.EqualTo(new[] { "says You couldn't enter the event.", "kanturu enter False" }));
    }

    private static string[] Peek(PlayerViews views, params string[] beginnings) => [.. views.Lines.Where(x => beginnings.Any(y => x.StartsWith(y, StringComparison.Ordinal)))];

    /// <summary>Takes the lines of the event.</summary>
    private static string[] Take(PlayerViews views, params string[] beginnings)
        => [.. views.TakeLog().Where(x => x.StartsWith("kanturu", StringComparison.Ordinal) || x.StartsWith("GoldenCenter: ", StringComparison.Ordinal) || beginnings.Any(y => x.StartsWith(y, StringComparison.Ordinal))).Select(x => x.Replace("GoldenCenter: ", string.Empty, StringComparison.Ordinal))];

    private static async Task HurtAsync(Monster boss, Player player, uint damage) => await boss.TakeHitAsync(new HitResult(new HitInfo(damage, 0, 0)), player).ConfigureAwait(false);

    private static Monster[] Monsters(MiniGameContext game, params short[] numbers) => [.. game.Map.GetObjects().OfType<Monster>().Where(x => x.IsAlive && numbers.Contains(x.Definition.Number))];

    private KanturuEventDefinition WithoutMaya()
    {
        var result = KanturuEventDefinition.CreateDefault();
        result.MayaAttackInterval = TimeSpan.Zero;
        return result;
    }

    /// <summary>Lets monsters come with a wave.</summary>
    private void Wave(byte wave, params (short Number, short Count)[] monsters)
    {
        foreach (var (number, count) in monsters)
        {
            this.Spawn(number, SpawnTrigger.OnceAtWaveStart, wave, count);
            if (number == Body)
            {
                this.EventMap.MonsterSpawns.Last().MonsterDefinition!.ObjectKind = NpcObjectKind.PassiveNpc;
            }
        }
    }

    /// <summary>Changes whether a player has the attribute of the pendant.</summary>
    private void WearPendant(Player player, int change = 1) => player.Attributes!.AddElement(new SimpleElement(change, AggregateType.AddRaw), Stats.MoonstonePendantEquipped);

    /// <summary>Puts something on.</summary>
    private async Task<Item> AddPendantAsync(Player player, double durability, byte slot = PendantSlot, AttributeDefinition? attribute = null)
    {
        var kind = new Model.ItemDefinition { Id = Guid.NewGuid(), Name = "Pendant", Width = 1, Height = 1, Durability = 100, Group = 13, Number = 38 };
        kind.BasePowerUpAttributes.Add(ModelBuilder.BaseValue(attribute ?? Stats.MoonstonePendantEquipped, 1));
        var item = ModelBuilder.Item(kind);
        item.Durability = durability;
        Assert.That(await player.Inventory!.AddItemAsync(slot, item).ConfigureAwait(false), Is.True);
        return item;
    }

    private async Task<(Player Player, PlayerViews Views)> EnterOutsideAsync(string name)
    {
        var player = await this.EnterAsync(name).ConfigureAwait(false);
        var views = (PlayerViews)player.ViewPlugIns;
        views.TakeLog();
        return (player, views);
    }

    private async Task<(Player Player, PlayerViews Views)> JoinMoreAsync(string name)
    {
        var (player, views) = await this.EnterOutsideAsync(name).ConfigureAwait(false);
        this.WearPendant(player);
        var game = (await this.Game.MiniGames.GetOrCreateAsync(this._definition, player).ConfigureAwait(false))!;
        Assert.That(await game.TryEnterAsync(player).ConfigureAwait(false), Is.EqualTo(EnterResult.Success));
        Assert.That(await player.WarpToAsync(this._definition.Entrance!).ConfigureAwait(false), Is.True);
        await player.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
        Assert.That(player.CurrentMap, Is.SameAs(game.Map));
        return (player, views);
    }

    private async Task<(Player Player, PlayerViews Views, KanturuGame Game)> OpenAsync()
    {
        var (player, views) = await this.JoinMoreAsync("Tester").ConfigureAwait(false);
        return (player, views, (KanturuGame)player.CurrentMiniGame!);
    }

    private async Task PassMinutesAsync(int count)
    {
        for (var i = 0; i < count; i++)
        {
            await this.PassAsync(Minute).ConfigureAwait(false);
        }
    }

    /// <summary>Lets the battle begin. The logs then begin with it.</summary>
    private async Task BeginBattleAsync(params Player[] players)
    {
        var game = players[0].CurrentMiniGame!;
        await this.PassMinutesAsync(5).ConfigureAwait(false);
        await this.UntilAsync(() => game.State == MiniGameState.Closed).ConfigureAwait(false);
        await this.UntilWaitingAsync(Minute).ConfigureAwait(false);
        foreach (var player in players)
        {
            ((PlayerViews)player.ViewPlugIns).TakeLog();
        }

        await this.PassAsync(Minute).ConfigureAwait(false);
        await this.UntilWaitingAsync(3 * Second).ConfigureAwait(false);
        await this.UntilAsync(() => ((PlayerViews)players[0].ViewPlugIns).Lines.Contains("kanturu 2/2")).ConfigureAwait(false);
    }

    /// <summary>Begins with the last three phases. The guardians aren't there.</summary>
    private async Task<(Player Player, PlayerViews Views, KanturuGame Game)> ReachNightmareAsync(Action<KanturuNightmareDefinition>? change = null)
    {
        var settings = KanturuEventDefinition.CreateDefault();
        settings.Phases = [settings.Phases[^3], settings.Phases[^2], settings.Phases[^1]];
        change?.Invoke(settings.Phases[^1].Nightmare!);
        this._start.Configuration!.EventDefinition = settings;
        foreach (var area in this.EventMap.MonsterSpawns.Where(x => x.WaveNumber == 7).ToList())
        {
            this.EventMap.MonsterSpawns.Remove(area);
        }

        var (player, views, game) = await this.OpenAsync().ConfigureAwait(false);
        await this.BeginBattleAsync(player).ConfigureAwait(false);
        await this.PassAsync(3 * Second).ConfigureAwait(false);
        await this.PassAsync(10 * Second).ConfigureAwait(false);
        await this.PassAsync(200).ConfigureAwait(false);
        await this.UntilAsync(() => views.Lines.Contains("kanturu 3/1")).ConfigureAwait(false);
        await this.PassAsync(3 * Second).ConfigureAwait(false);
        await this.UntilAsync(() => views.Lines.Contains("kanturu time 1197")).ConfigureAwait(false);
        await this.UntilWaitingAsync(3 * Second).ConfigureAwait(false);
        Take(views);
        await this.PassAsync(3 * Second).ConfigureAwait(false);
        return (player, views, game);
    }

    private async Task<(Player Player, PlayerViews Views, KanturuGame Game, Monster Boss)> MeetNightmareAsync(Action<KanturuNightmareDefinition>? change = null)
    {
        var (player, views, game) = await this.ReachNightmareAsync(change).ConfigureAwait(false);
        await this.SeesAsync(views, "kanturu 3/3", "kanturu left 0/1", "Nightmare has appeared!").ConfigureAwait(false);
        await this.UntilWaitingAsync(Second).ConfigureAwait(false);
        return (player, views, game, Monsters(game, Nightmare).Single());
    }

    /// <summary>Lets a character come back whose connection was lost.</summary>
    private async Task<(Player Player, PlayerViews Views)> ComeBackAsync(Character character)
    {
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
        return (player, views);
    }

    /// <summary>Lets time pass for which nobody waits exactly.</summary>
    private async Task LetPassAsync(double milliseconds)
    {
        await Task.Delay(30).ConfigureAwait(false);
        this.World.Clock.Advance(milliseconds);
        await Task.Delay(30).ConfigureAwait(false);
    }

    /// <summary>Lets the time after the end pass until a player has to go.</summary>
    private async Task LeavesAsync(Player player)
    {
        for (var i = 0; i < 20 && player.CurrentMiniGame is not null; i++)
        {
            await this.LetPassAsync(10 * Second).ConfigureAwait(false);
        }

        await this.UntilAsync(() => player.CurrentMiniGame is null).ConfigureAwait(false);
    }

    private async Task KillAllAsync(KanturuGame game, Player player, params short[] numbers)
    {
        await this.UntilAsync(() => Monsters(game, numbers).Length > 0).ConfigureAwait(false);
        foreach (var monster in Monsters(game, numbers))
        {
            await KillAsync(monster, player).ConfigureAwait(false);
        }
    }

    /// <summary>Waits for the last of some lines and compares them all.</summary>
    private async Task SeesAsync(PlayerViews views, params string[] lines)
    {
        await this.UntilAsync(() => views.Lines.Any(x => x.EndsWith(lines[^1], StringComparison.Ordinal))).ConfigureAwait(false);
        Assert.That(Take(views, "-NoGround"), Is.EqualTo(lines));
    }

    private async Task RoundAsync(PlayerViews views, string line)
    {
        await this.PassAsync(15 * Second).ConfigureAwait(false);
        await this.SeesAsync(views, line).ConfigureAwait(false);
    }

    /// <summary>Lets a player talk to a gateway at a distance.</summary>
    private async Task TalkAsync(Player player, int x = 1, int y = 0)
    {
        var definition = Npc(367);
        (definition.ObjectKind, definition.NpcWindow) = (NpcObjectKind.PassiveNpc, NpcWindow.Undefined);
        var npc = new NonPlayerCharacter(new Model.MonsterSpawnArea(), definition, player.CurrentMap!) { Position = new((byte)(player.Position.X + x), (byte)(player.Position.Y + y)) };
        await new TalkNpcAction().TalkToNpcAsync(player, npc).ConfigureAwait(false);
    }

    private async Task SaysAsync(PlayerViews views, string line)
    {
        await this.UntilAsync(() => Peek(views, "kanturu info").Length > 0).ConfigureAwait(false);
        Assert.That(Take(views), Is.EqualTo(new[] { line }));
    }

    private async Task AsksAsync(Player player, PlayerViews views, string line)
    {
        await new KanturuGatewayAction().ShowInfoAsync(player).ConfigureAwait(false);
        await this.SaysAsync(views, line).ConfigureAwait(false);
    }

    private async Task IsRefusedAsync(Player player, PlayerViews views, string? reason, string beginning = "says ")
    {
        await new KanturuGatewayAction().TryEnterAsync(player).ConfigureAwait(false);
        await this.UntilAsync(() => Peek(views, "kanturu enter").Length > 0).ConfigureAwait(false);
        var log = Take(views, "BlueNormal", "says");
        if (reason is null)
        {
            Assert.That(log, Is.EqualTo(new[] { "kanturu enter False" }));
            return;
        }

        Assert.That((log.Length, log[1], player.CurrentMiniGame), Is.EqualTo((2, "kanturu enter False", (MiniGameContext?)null)));
        Assert.That(log[0], Does.StartWith(beginning + reason));
    }

    private async Task<KanturuStartConfiguration> GetStoredAsync()
    {
        using var context = this.World.PersistenceContextProvider.CreateNewContext();
        return (await context.GetByIdAsync<PlugInConfiguration>(this._stored.Id).ConfigureAwait(false))!.GetConfiguration<KanturuStartConfiguration>()!;
    }
}
