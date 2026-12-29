// <copyright file="IllusionTempleTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.World;

using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.MiniGames;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlayerActions;
using HNMO.GameLogic.PlayerActions.Items;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Tests.Bridge;
using HNMO.GameLogic.Tests.Players;
using HNMO.Pathfinding;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests for the Illusion Temple. The random source of the test keeps the order of the players.</summary>
[TestFixture]
internal class IllusionTempleTests : MiniGameRunTestBase
{
    private const short Protection = 210;
    private const short Restraint = 211;
    private const short Tracking = 212;
    private const short Weaken = 213;

    /// <summary>The preparation comes on top of the 20 minutes.</summary>
    private const double TempleTime = 1_220_000;

    private TestRandom _random = null!;
    private Model.ItemDefinition _relic = null!;

    /// <summary>Makes the relic, the statue, the storages, and a game whose chances the test decides.</summary>
    /// <returns>The task.</returns>
    [SetUp]
    public async Task SetUpTempleAsync()
    {
        this._relic = new() { Id = Guid.NewGuid(), Group = 14, Number = 64, Name = "Relic", Width = 1, Height = 1, Durability = 1 };
        this.World.Configuration.Items.Add(this._relic);
        this.World.Class.BaseAttributeValues.Add(new Model.ConstValueAttribute(100, ModelBuilder.Stored(Stats.MaximumHealth)) { Id = Guid.NewGuid() });
        this.World.Class.BaseAttributeValues.Add(new Model.ConstValueAttribute(1, ModelBuilder.Stored(Stats.DamageReceiveDecrement)) { Id = Guid.NewGuid() });
        this.World.Class.BaseAttributeValues.Add(new Model.ConstValueAttribute(2000, ModelBuilder.Stored(Stats.MaximumShield)) { Id = Guid.NewGuid() });
        this.World.Configuration.ItemDropDuration = TimeSpan.FromMinutes(1);
        this.World.HasStoredStates = false;
        this.World.StoredValues.Add((Stats.CurrentShield, 0));
        foreach (var (number, x, y) in new (short, byte, byte)[] { (380, 0, 0), (383, 141, 59), (384, 194, 113) })
        {
            var npc = Npc(number);
            npc.ObjectKind = NpcObjectKind.PassiveNpc;
            this.World.Configuration.Monsters.Add(npc);
            if (x > 0)
            {
                this.EventMap.MonsterSpawns.Add(new Model.MonsterSpawnArea { Id = Guid.NewGuid(), GameMap = this.EventMap, MonsterDefinition = npc, X1 = x, X2 = x, Y1 = y, Y2 = y, Quantity = 1 });
            }
        }

        this.World.PlugInManager.RegisterPlugIn<IPlayerTalkToNpcPlugIn, IllusionTempleStoneStatueTalkPlugIn>();
        this.World.PlugInManager.RegisterPlugIn<IPlayerTalkToNpcPlugIn, IllusionTempleAllianceStorageTalkPlugIn>();
        this.World.PlugInManager.RegisterPlugIn<IPlayerTalkToNpcPlugIn, IllusionTempleIllusionStorageTalkPlugIn>();
        this.World.PlugInManager.RegisterPlugIn<IPlayerSpawnGateSelectionPlugIn, MiniGameSpawnGatePlugIn>();
        await this.Game.DisposeAsync().ConfigureAwait(false);
        this._random = new();
        this.Game = new(this.World.Configuration, this.World.PersistenceContextProvider, this.World.PlugInManager, this.World, RealmKind.SeasonSix, this.World.Clock) { MiniGameRandomizer = this._random };
    }

    /// <summary>A team needs two points, and more than the other.</summary>
    [TestCase(0, 0, null)]
    [TestCase(1, 0, null)]
    [TestCase(0, 1, null)]
    [TestCase(2, 0, IllusionTempleTeam.AlliedForces)]
    [TestCase(2, 2, null)]
    [TestCase(3, 2, IllusionTempleTeam.AlliedForces)]
    [TestCase(2, 7, IllusionTempleTeam.IllusionForces)]
    public void LeadingTeam(int allied, int illusion, IllusionTempleTeam? expected)
        => Assert.That(IllusionTempleGame.GetLeadingTeam(allied, illusion), Is.EqualTo(expected));

    /// <summary>Four players are two teams of two. The battle begins after 20 seconds.</summary>
    [Test]
    public async Task StartAsync()
    {
        var (game, all) = await this.JoinAllAsync(4).ConfigureAwait(false);
        await this.BeginAsync(game, TempleTime).ConfigureAwait(false);
        Assert.That(all.Select(x => game.GetTeam(x.Player)), Is.EqualTo(new IllusionTempleTeam?[] { IllusionTempleTeam.AlliedForces, IllusionTempleTeam.IllusionForces, IllusionTempleTeam.AlliedForces, IllusionTempleTeam.IllusionForces }));
        Assert.That(all.Select(x => x.Player.Position), Is.EqualTo(new Point[] { new(141, 41), new(194, 124), new(142, 41), new(195, 124) }));
        Assert.That(all.Select(x => game.GetSkillPoints(x.Player)), Has.All.EqualTo(10));
        Assert.That((all[0].Player.Party, all[1].Player.Party), Is.EqualTo((all[2].Player.Party, all[3].Player.Party)));
        Assert.That(all[0].Player.Party, Is.Not.Null.And.Not.SameAs(all[1].Player.Party));
        Assert.That(Temple(all[0].Views), Is.EqualTo(new[] { "temple points 10", "temple event 1 Preparation" }));
        Assert.That((game.IsBattleRunning, Statues(game).Length), Is.EqualTo((false, 0)));
        Assert.That(game.RemainingTime, Is.EqualTo(TimeSpan.FromMinutes(20)));

        all[0].Views.TakeLog();
        await this.PassAsync(20_000).ConfigureAwait(false);
        await this.UntilWaitingAsync(1000).ConfigureAwait(false);
        var log = all[0].Views.TakeLog();
        Assert.That(log, Does.Contain("temple event 1 BattleStarted"));
        Assert.That(log, Does.Contain("GoldenCenter: " + PlayerMessage.IllusionTempleBattleStartedMessage));
        Assert.That(log, Does.Contain("GoldenCenter: " + PlayerMessage.IllusionTempleStatueSpawnedMessage));
        Assert.That((game.IsBattleRunning, Statues(game).Single().Position), Is.EqualTo((true, new Point(134, 121))));
        await this.TickAsync().ConfigureAwait(false);
        Assert.That(Temple(all[0].Views), Is.EqualTo(new[] { $"temple 1199 0:0 AlliedForces [{all[2].Player.Id}@11/142/41] " }));
        Assert.That(Temple(all[1].Views).Last(), Is.EqualTo($"temple 1199 0:0 IllusionForces [{all[3].Player.Id}@11/195/124] "));
        Assert.That(this.World.Logger.Errors, Is.Empty);
    }

    /// <summary>The doors are closed in the terrain, and open for both teams when the battle begins.</summary>
    [Test]
    public async Task DoorsAsync()
    {
        const int headerLength = 3;
        const int sideLength = 256;
        var terrain = new byte[headerLength + (sideLength * sideLength)];
        var doors = (from x in Enumerable.Range(141, 4) from y in Enumerable.Range(51, 3) select (X: x, Y: y))
            .Concat(from x in Enumerable.Range(195, 4) from y in Enumerable.Range(117, 4) select (X: x, Y: y)).Append((X: 5, Y: 7)).ToList();
        doors.ForEach(tile => terrain[headerLength + (tile.Y * sideLength) + tile.X] = (byte)TerrainAttributeType.Water);
        this.EventMap.TerrainData = terrain;
        var (game, all) = await this.JoinAllAsync(2).ConfigureAwait(false);
        await this.BeginAsync(game, TempleTime).ConfigureAwait(false);
        Assert.That(doors.Select(tile => game.Map.Terrain.WalkMap[tile.X, tile.Y]), Has.All.False);
        await this.PassAsync(20_000).ConfigureAwait(false);
        await this.UntilWaitingAsync(1000).ConfigureAwait(false);
        Assert.That(doors.Select(tile => game.Map.Terrain.WalkMap[tile.X, tile.Y]), Has.All.True);
        Assert.That(all.SelectMany(x => x.Views.TakeLog()).Where(x => x.Contains("Water", StringComparison.Ordinal)), Is.Empty);
    }

    /// <summary>The order of the players is mixed, and the statue is at one of two places.</summary>
    [Test]
    public async Task MixAsync()
    {
        this._random.Draw = (min, _) => min;
        var (game, all) = await this.BattleAsync(4).ConfigureAwait(false);

        // The first one is exchanged with the fourth, the third and the second.
        Assert.That(all.OrderBy(x => game.GetTeam(x.Player)).ThenBy(x => x.Player.Position.X).Select(x => x.Player.Name), Is.EqualTo(new[] { "P2", "P4", "P3", "P1" }));
        Assert.That(this._random.Ranges, Is.EqualTo(new[] { (0, 4), (0, 3), (0, 2), (0, 2) }));
        Assert.That(Statues(game).Single().Position, Is.EqualTo(new Point(207, 47)));
    }

    /// <summary>Somebody alone in a team is in no party, and old parties end.</summary>
    [Test]
    public async Task ThreePlayersAsync()
    {
        var (game, all) = await this.JoinAllAsync(3).ConfigureAwait(false);
        Assert.That(this.Game.PartyManager.CreateParty(all[0].Player, all[1].Player), Is.Not.Null);
        await this.BeginAsync(game, TempleTime).ConfigureAwait(false);
        Assert.That(all.Select(x => x.Player.Party is not null), Is.EqualTo(new[] { true, false, true }));
        Assert.That(all[0].Player.Party, Is.SameAs(all[2].Player.Party));
    }

    /// <summary>The relic comes from the statue, and goes to the own storage. The next statue comes after five seconds.</summary>
    [Test]
    public async Task ScoreAsync()
    {
        var (game, all) = await this.BattleAsync(4).ConfigureAwait(false);
        var (carrier, other) = (all[0], all[1]);
        await TalkAsync(game, carrier.Player, 383).ConfigureAwait(false);
        Assert.That(game.GetPoints(IllusionTempleTeam.AlliedForces), Is.Zero);

        await TalkAsync(game, carrier.Player, 380).ConfigureAwait(false);
        Assert.That((HasRelic(carrier.Player), Statues(game).Length), Is.EqualTo((true, 0)));
        var log = other.Views.TakeLog();
        Assert.That(log, Does.Contain("GoldenCenter: " + string.Format(PlayerMessage.Culture, PlayerMessage.IllusionTempleRelicPickedUpFormat, "P1")));
        Assert.That(log, Does.Contain($"temple relic {carrier.Player.Id} P1"));
        await this.TickAsync().ConfigureAwait(false);
        Assert.That(Temple(other.Views).Last(), Does.EndWith($" ({carrier.Player.Id}, {carrier.Player.Position.X}, {carrier.Player.Position.Y})"));

        await TalkAsync(game, carrier.Player, 384).ConfigureAwait(false);
        Assert.That((HasRelic(carrier.Player), game.GetPoints(IllusionTempleTeam.IllusionForces)), Is.EqualTo((true, 0)));
        await TalkAsync(game, carrier.Player, 383).ConfigureAwait(false);
        Assert.That((HasRelic(carrier.Player), game.GetPoints(IllusionTempleTeam.AlliedForces)), Is.EqualTo((false, 1)));
        await this.UntilWaitingAsync(5000).ConfigureAwait(false);
        this.World.Clock.Advance(4999);
        await Task.Delay(30).ConfigureAwait(false);
        Assert.That(Statues(game), Is.Empty);
        this.World.Clock.Advance(1);
        await this.UntilAsync(() => Statues(game).Length == 1).ConfigureAwait(false);

        await TalkAsync(game, other.Player, 380).ConfigureAwait(false);
        await TalkAsync(game, other.Player, 384).ConfigureAwait(false);
        Assert.That((game.GetPoints(IllusionTempleTeam.AlliedForces), game.GetPoints(IllusionTempleTeam.IllusionForces)), Is.EqualTo((1, 1)));
        Assert.That(this.World.Logger.Errors, Is.Empty);
    }

    /// <summary>Whoever has no place for the relic doesn't get it, and the statue stays for others.</summary>
    [Test]
    public async Task FullBagAsync()
    {
        var (game, all) = await this.BattleAsync(2).ConfigureAwait(false);
        await this.FillAsync(all[0].Player).ConfigureAwait(false);
        await TalkAsync(game, all[0].Player, 380).ConfigureAwait(false);
        Assert.That((HasRelic(all[0].Player), Statues(game).Length), Is.EqualTo((false, 1)));
        Assert.That(all[0].Views.TakeLog(), Does.Contain("BlueNormal: " + PlayerMessage.InventoryFull));
        await TalkAsync(game, all[1].Player, 380).ConfigureAwait(false);
        Assert.That((HasRelic(all[1].Player), Statues(game).Length), Is.EqualTo((true, 0)));
    }

    /// <summary>With seven points it's over. The winners get the experience at the end, and the rest when they ask for it.</summary>
    [Test]
    public async Task VictoryAsync()
    {
        this.World.SecondMap.Definition.Number = 2;
        this.World.Configuration.Maps.Add(this.World.SecondMap.Definition);
        var (game, all) = await this.BattleAsync(
            4,
            x =>
            {
                x.GameLevel = 6;
                x.Rewards.Add(new Model.MiniGameReward { Id = Guid.NewGuid(), RewardType = MiniGameRewardType.Experience, RewardAmount = 600_000, RequiredSuccess = MiniGameSuccessFlags.Winner });
                x.Rewards.Add(new Model.MiniGameReward { Id = Guid.NewGuid(), RewardType = MiniGameRewardType.Money, RewardAmount = 300, RequiredSuccess = MiniGameSuccessFlags.Winner });
            }).ConfigureAwait(false);
        var (winner, loser) = (all[1], all[0]);
        var before = winner.Player.SelectedCharacter!.Experience;
        for (var i = 1; i <= 7; i++)
        {
            await this.UntilAsync(() => Statues(game).Length == 1).ConfigureAwait(false);
            Assert.That(game.State, Is.EqualTo(MiniGameState.Playing));
            await TalkAsync(game, winner.Player, 380).ConfigureAwait(false);
            await TalkAsync(game, winner.Player, 384).ConfigureAwait(false);
            Assert.That(game.GetPoints(IllusionTempleTeam.IllusionForces), Is.EqualTo(i));
            if (i < 7)
            {
                await this.PassAsync(5000).ConfigureAwait(false);
            }
        }

        await this.UntilAsync(() => game.State == MiniGameState.Ended).ConfigureAwait(false);
        await this.UntilWaitingAsync(30_000).ConfigureAwait(false);
        var gained = winner.Player.SelectedCharacter.Experience - before;
        Assert.That(gained, Is.GreaterThan(0));
        var log = Temple(loser.Views);
        Assert.That(log.TakeLast(2), Is.EqualTo(new[] { $"temple result 0:7 P1 11 AlliedForces {Class(loser)} 0, P2 11 IllusionForces {Class(winner)} {gained}, P3 11 AlliedForces {Class(loser)} 0, P4 11 IllusionForces {Class(winner)} {gained}", "temple event 6 Ended" }));
        Assert.That((game.Winner, winner.Player.Money, loser.Player.SelectedCharacter!.Experience), Is.EqualTo((winner.Player, 0, before)));

        await game.ClaimRewardAsync(winner.Player).ConfigureAwait(false);
        await game.ClaimRewardAsync(winner.Player).ConfigureAwait(false);
        await game.ClaimRewardAsync(loser.Player).ConfigureAwait(false);
        Assert.That((winner.Player.Money, loser.Player.Money, winner.Player.SelectedCharacter.Experience), Is.EqualTo((300, 0, before + gained)));
        foreach (var (player, _) in new[] { winner, loser })
        {
            await player.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
            Assert.That((player.CurrentMap?.Definition.Number, player.CurrentMiniGame), Is.EqualTo(((short?)2, (MiniGameContext?)null)));
        }

        Assert.That(this.World.Logger.Errors, Is.Empty);

        static int Class((Player Player, PlayerViews Views) x) => x.Player.SelectedCharacter!.CharacterClass!.Number;
    }

    /// <summary>When no non-XP rewards are configured, winners receive the default 300,000 Zen and a random active drop item.</summary>
    [Test]
    public async Task DefaultWinnerPrizeAsync()
    {
        this.World.Configuration.MaximumInventoryMoney = 2_000_000_000;
        var prize = new Model.ItemDefinition { Id = Guid.NewGuid(), Group = 14, Number = 14, Name = "Jewel of Soul", Width = 1, Height = 1, Durability = 1, IsActive = true, DropsFromMonsters = true };
        this.World.Configuration.Items.Add(prize);
        this.World.SecondMap.Definition.Number = 2;
        this.World.Configuration.Maps.Add(this.World.SecondMap.Definition);
        var (game, all) = await this.BattleAsync(2, x => x.GameLevel = 6).ConfigureAwait(false);
        var (winner, loser) = (all[1], all[0]);
        await TalkAsync(game, winner.Player, 380).ConfigureAwait(false);
        await TalkAsync(game, winner.Player, 384).ConfigureAwait(false);
        await this.PassAsync(5000).ConfigureAwait(false);
        await this.UntilAsync(() => Statues(game).Length == 1).ConfigureAwait(false);
        await TalkAsync(game, winner.Player, 380).ConfigureAwait(false);
        await TalkAsync(game, winner.Player, 384).ConfigureAwait(false);
        game.FinishEvent();
        await this.UntilWaitingAsync(30_000).ConfigureAwait(false);

        await game.ClaimRewardAsync(winner.Player).ConfigureAwait(false);
        await game.ClaimRewardAsync(loser.Player).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(winner.Player.Money, Is.EqualTo(300_000));
            Assert.That(winner.Player.Inventory!.Items.Any(i => i.Definition == prize), Is.True);
            Assert.That(loser.Player.Money, Is.Zero);
        });
    }

    /// <summary>There is no reward before the end, and none with one point.</summary>
    [Test]
    public async Task NoWinnerAsync()
    {
        var (game, all) = await this.BattleAsync(2, x => x.Rewards.Add(new Model.MiniGameReward { Id = Guid.NewGuid(), RewardType = MiniGameRewardType.Money, RewardAmount = 300, RequiredSuccess = MiniGameSuccessFlags.Winner })).ConfigureAwait(false);
        await TalkAsync(game, all[0].Player, 380).ConfigureAwait(false);
        await TalkAsync(game, all[0].Player, 383).ConfigureAwait(false);
        await game.ClaimRewardAsync(all[0].Player).ConfigureAwait(false);
        Assert.That((all[0].Player.CurrentMiniGame, all[0].Player.Money), Is.EqualTo(((MiniGameContext?)game, 0)));
        game.FinishEvent();
        await this.UntilWaitingAsync(30_000).ConfigureAwait(false);
        await game.ClaimRewardAsync(all[0].Player).ConfigureAwait(false);
        Assert.That((game.Winner, all[0].Player.Money), Is.EqualTo(((Player?)null, 0)));
    }

    /// <summary>Whoever dies loses the relic, and comes back to its team. The opponent gets a point for skills.</summary>
    [Test]
    public async Task DeathAsync()
    {
        var (game, all) = await this.BattleAsync(4).ConfigureAwait(false);
        var (killer, victim, mate) = (all[0], all[1], all[3]);
        await TalkAsync(game, victim.Player, 380).ConfigureAwait(false);
        await victim.Player.MoveAsync(new(100, 100)).ConfigureAwait(false);
        killer.Views.TakeLog();
        await KillAsync(victim.Player, killer.Player).ConfigureAwait(false);
        var log = new List<string>();
        await this.UntilAsync(() =>
        {
            log.AddRange(killer.Views.TakeLog());
            return Drops(game).Length == 1 && log.Contains("temple points 11");
        }).ConfigureAwait(false);
        Assert.That((HasRelic(victim.Player), Drops(game).Single().Position), Is.EqualTo((false, new Point(100, 100))));
        Assert.That(log, Does.Contain("GoldenCenter: " + string.Format(PlayerMessage.Culture, PlayerMessage.IllusionTempleRelicDroppedFormat, "P2")));
        Assert.That(game.GetSkillPoints(killer.Player), Is.EqualTo(11));

        await this.PassAsync(Player.ReturnDelay.TotalMilliseconds).ConfigureAwait(false);
        await this.UntilAsync(() => victim.Player.IsAlive).ConfigureAwait(false);
        await victim.Player.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
        await this.UntilAsync(() => victim.Player.CurrentMap == game.Map).ConfigureAwait(false);
        Assert.That((victim.Player.CurrentMiniGame, game.GetTeam(victim.Player), game.GetSkillPoints(victim.Player)), Is.EqualTo(((MiniGameContext?)game, (IllusionTempleTeam?)IllusionTempleTeam.IllusionForces, 10)));
        Assert.That(((int)victim.Player.Position.X, (int)victim.Player.Position.Y), Is.EqualTo((Math.Clamp((int)victim.Player.Position.X, 194, 198), Math.Clamp((int)victim.Player.Position.Y, 124, 127))));
        Assert.That(this.Gate(game, all[0].Player), Is.EqualTo(((short)11, 141, 41, 146, 45)));
        Assert.That(this.Gate(game, victim.Player), Is.EqualTo(((short)11, 194, 124, 198, 127)));

        await mate.Player.MoveAsync(new(101, 100)).ConfigureAwait(false);
        await new PickupItemAction().PickupItemAsync(mate.Player, Drops(game).Single().Id).ConfigureAwait(false);
        Assert.That(killer.Views.TakeLog(), Does.Contain($"temple relic {mate.Player.Id} P4"));
        Assert.That(this.World.Logger.Errors, Is.Empty);
    }

    /// <summary>Nobody gets points for somebody of the own team.</summary>
    [Test]
    public async Task KillMateAsync()
    {
        var (game, all) = await this.BattleAsync(4).ConfigureAwait(false);
        await KillAsync(all[2].Player, all[0].Player).ConfigureAwait(false);
        await Task.Delay(30).ConfigureAwait(false);
        Assert.That(game.GetSkillPoints(all[0].Player), Is.EqualTo(10));
    }

    /// <summary>The monsters of the arena give two points, but nobody has more than 90.</summary>
    [TestCase(385, 1, 10)]
    [TestCase(386, 1, 12)]
    [TestCase(399, 1, 12)]
    [TestCase(400, 1, 10)]
    [TestCase(390, 40, 90)]
    [TestCase(390, 41, 90)]
    public async Task MonsterPointsAsync(int number, int count, int expected)
    {
        this.Spawn((short)number, SpawnTrigger.OnceAtEventStart, quantity: (short)count);
        var (game, all) = await this.BattleAsync(2).ConfigureAwait(false);
        foreach (var monster in game.Map.GetObjects().OfType<Monster>().ToList())
        {
            await KillAsync(monster, all[0].Player).ConfigureAwait(false);
        }

        await this.UntilAsync(() => game.GetSkillPoints(all[0].Player) == expected).ConfigureAwait(false);
        Assert.That(game.GetSkillPoints(all[1].Player), Is.EqualTo(10));
    }

    /// <summary>The skills which work for 15 seconds.</summary>
    [TestCase(Protection, 0, 0.5f, 0f)]
    [TestCase(Restraint, 1, 1f, 1f)]
    public async Task EffectAsync(short skill, int target, float damage, float frozen)
    {
        var (game, all) = await this.BattleAsync(2).ConfigureAwait(false);
        await all[1].Player.MoveAsync(new(147, 41)).ConfigureAwait(false);
        var affected = all[target].Player;
        all[0].Views.TakeLog();
        all[1].Views.TakeLog();
        Assert.That(await game.UseSkillAsync(all[0].Player, skill, all[1].Player.Id).ConfigureAwait(false), Is.True);
        Assert.That((affected.Attributes![Stats.DamageReceiveDecrement], affected.Attributes[Stats.IsFrozen], game.GetSkillPoints(all[0].Player)), Is.EqualTo((damage, frozen, 5)));
        Assert.That(all[0].Views.TakeLog(), Does.Contain($"temple skill True {skill} {all[0].Player.Id}>{affected.Id}"));
        Assert.That(Temple(all[1].Views), Is.Empty);
        await this.UntilWaitingAsync(15_000).ConfigureAwait(false);
        this.World.Clock.Advance(14_999);
        await Task.Delay(30).ConfigureAwait(false);
        Assert.That(Temple(all[1].Views).Where(x => x.Contains("end", StringComparison.Ordinal)), Is.Empty);
        this.World.Clock.Advance(1);
        await this.UntilAsync(() => affected.Attributes[Stats.IsFrozen] <= 0 && affected.Attributes[Stats.DamageReceiveDecrement] >= 1).ConfigureAwait(false);
        List<string> log = [];
        await this.UntilAsync(() =>
        {
            log.AddRange(all[1].Views.TakeLog());
            return log.Contains($"temple skill end {skill} {affected.Id}");
        }).ConfigureAwait(false);
        Assert.That(this.World.Logger.Errors, Is.Empty);
    }

    /// <summary>Used again, the skill lasts longer, and its end is told only once.</summary>
    [Test]
    public async Task EffectAgainAsync()
    {
        var (game, all) = await this.BattleAsync(2).ConfigureAwait(false);
        var player = all[0].Player;
        List<string> log = [];
        await game.UseSkillAsync(player, Protection, 0).ConfigureAwait(false);
        await this.UntilWaitingAsync(15_000).ConfigureAwait(false);
        this.World.Clock.Advance(5000);
        await game.UseSkillAsync(player, Protection, 0).ConfigureAwait(false);
        await this.UntilWaitingAsync(15_000).ConfigureAwait(false);
        this.World.Clock.Advance(10_000);
        await Task.Delay(30).ConfigureAwait(false);
        log.AddRange(all[1].Views.TakeLog());
        Assert.That((player.Attributes![Stats.DamageReceiveDecrement], log.Count(x => x.StartsWith("temple skill end", StringComparison.Ordinal))), Is.EqualTo((0.5f, 0)));
        this.World.Clock.Advance(5000);
        await this.UntilAsync(() =>
        {
            log.AddRange(all[1].Views.TakeLog());
            return log.Any(x => x.StartsWith("temple skill end", StringComparison.Ordinal));
        }).ConfigureAwait(false);
        Assert.That(player.Attributes[Stats.DamageReceiveDecrement], Is.EqualTo(1f));
    }

    /// <summary>Half of the shield is gone.</summary>
    [TestCase(1501, 750)]
    [TestCase(1500, 750)]
    [TestCase(1, 0)]
    public async Task WeakenAsync(int shield, int expected)
    {
        var (game, all) = await this.BattleAsync(2).ConfigureAwait(false);
        await all[1].Player.MoveAsync(new(141, 47)).ConfigureAwait(false);
        all[1].Player.Attributes![Stats.CurrentShield] = shield;
        Assert.That(await game.UseSkillAsync(all[0].Player, Weaken, all[1].Player.Id).ConfigureAwait(false), Is.True);
        Assert.That((all[1].Player.Attributes![Stats.CurrentShield], game.GetSkillPoints(all[0].Player)), Is.EqualTo(((float)expected, 5)));
    }

    /// <summary>An impossible skill costs nothing, and only the player hears about it.</summary>
    [TestCase(Restraint, 1, 148, 41)]
    [TestCase(Weaken, 1, 146, 45)]
    [TestCase(Weaken, 2, 142, 41)]
    [TestCase(Restraint, 0, 142, 41)]
    [TestCase(Tracking, 1, 142, 41)]
    [TestCase(209, 1, 142, 41)]
    [TestCase(214, 1, 142, 41)]
    public async Task ImpossibleSkillAsync(short skill, int target, int x, int y)
    {
        var (game, all) = await this.BattleAsync(3).ConfigureAwait(false);
        await all[1].Player.MoveAsync(new((byte)x, (byte)y)).ConfigureAwait(false);
        all[0].Views.TakeLog();
        all[1].Views.TakeLog();
        var id = all[target].Player.Id;
        Assert.That(await game.UseSkillAsync(all[0].Player, skill, id).ConfigureAwait(false), Is.False);
        Assert.That(game.GetSkillPoints(all[0].Player), Is.EqualTo(10));
        Assert.That(Temple(all[0].Views), Is.EqualTo(new[] { $"temple skill False {skill} {all[0].Player.Id}>{id}" }));
        Assert.That(Temple(all[1].Views), Is.Empty);
    }

    /// <summary>The way to the relic costs ten points. Whoever is held or has the relic can't go.</summary>
    [TestCase("", true)]
    [TestCase("frozen", false)]
    [TestCase("stunned", false)]
    [TestCase("carrier", false)]
    [TestCase("poor", false)]
    public async Task TrackingAsync(string how, bool isPossible)
    {
        var (game, all) = await this.BattleAsync(2).ConfigureAwait(false);
        var player = all[0].Player;
        await TalkAsync(game, how == "carrier" ? player : all[1].Player, 380).ConfigureAwait(false);
        await all[1].Player.MoveAsync(new(100, 100)).ConfigureAwait(false);
        switch (how)
        {
            case "frozen":
                player.Attributes!.AddElement(new AttributeSystem.ConstantElement(1), Stats.IsFrozen);
                break;
            case "stunned":
                player.Attributes!.AddElement(new AttributeSystem.ConstantElement(1), Stats.IsStunned);
                break;
            case "poor":
                await game.UseSkillAsync(player, Protection, 0).ConfigureAwait(false);
                break;
        }

        var before = (player.Position, Points: game.GetSkillPoints(player));
        Assert.That(await game.UseSkillAsync(player, Tracking, 0).ConfigureAwait(false), Is.EqualTo(isPossible));
        Assert.That((player.Position, game.GetSkillPoints(player)), Is.EqualTo(isPossible ? (new Point(100, 100), 0) : before));
    }

    /// <summary>Only the two teams fight each other. During the preparation only the client keeps them apart.</summary>
    [Test]
    public async Task OpponentsAsync()
    {
        var (game, all) = await this.JoinAllAsync(3).ConfigureAwait(false);
        Assert.That(SkillRules.Instance.IsHostile(all[0].Player, all[1].Player), Is.False);
        await this.BeginAsync(game, TempleTime).ConfigureAwait(false);
        Assert.That(game.IsBattleRunning, Is.False);
        Assert.That(await game.UseSkillAsync(all[0].Player, Protection, 0).ConfigureAwait(false), Is.True);
        Assert.That(await game.UseSkillAsync(all[0].Player, Tracking, 0).ConfigureAwait(false), Is.False);
        Assert.That((SkillRules.Instance.IsHostile(all[0].Player, all[1].Player), SkillRules.Instance.IsHostile(all[0].Player, all[2].Player)), Is.EqualTo((true, false)));
    }

    /// <summary>Who loses the connection loses the relic, the party and the team, also after coming back. With one player it's over.</summary>
    [Test]
    public async Task DisconnectAsync()
    {
        var (game, all) = await this.BattleAsync(3).ConfigureAwait(false);
        await TalkAsync(game, all[2].Player, 380).ConfigureAwait(false);
        await all[2].Player.DisconnectAsync().ConfigureAwait(false);
        await this.UntilAsync(() => Drops(game).Length == 1).ConfigureAwait(false);
        Assert.That((game.GetTeam(all[2].Player), all[2].Player.Party, all[0].Player.Party), Is.EqualTo(((IllusionTempleTeam?)null, (object?)null, (object?)null)));
        await this.TickAsync().ConfigureAwait(false);
        Assert.That(game.State, Is.EqualTo(MiniGameState.Playing));
        await all[1].Player.DisconnectAsync().ConfigureAwait(false);
        this.World.Clock.Advance(1000);
        await this.UntilAsync(() => game.State == MiniGameState.Ended).ConfigureAwait(false);
        Assert.That(this.World.Logger.Errors, Is.Empty);
    }

    /// <summary>Outside of the temple, and for other NPCs, the plug-ins do nothing.</summary>
    [Test]
    public async Task ElsewhereAsync()
    {
        var (game, _) = await this.JoinAllAsync(1).ConfigureAwait(false);
        var outside = await this.EnterAsync("Outside").ConfigureAwait(false);
        foreach (var (plugIn, number) in new (NpcTalkPlugInBase, short)[] { (new IllusionTempleStoneStatueTalkPlugIn(), 380), (new IllusionTempleAllianceStorageTalkPlugIn(), 383), (new IllusionTempleIllusionStorageTalkPlugIn(), 384) })
        {
            var args = new NpcTalkEventArgs();
            await plugIn.PlayerTalksToNpcAsync(outside, new NonPlayerCharacter(new Model.MonsterSpawnArea(), Npc(number), game.Map), args).ConfigureAwait(false);
            Assert.That(args.HasBeenHandled, Is.False);
        }

        var gate = new SpawnGateSelectionArgs();
        await new MiniGameSpawnGatePlugIn().SelectSpawnGateAsync(outside, gate).ConfigureAwait(false);
        Assert.That(gate.Gate, Is.Null);
    }

    private static string[] Temple(PlayerViews views) => [.. views.TakeLog().Where(x => x.StartsWith("temple", StringComparison.Ordinal))];

    private static NonPlayerCharacter[] Statues(MiniGameContext game) => [.. game.Map.GetObjects().OfType<NonPlayerCharacter>().Where(x => x.Definition.Number == 380)];

    private static DroppedItem[] Drops(MiniGameContext game) => [.. game.Map.GetObjects().OfType<DroppedItem>()];

    private static bool HasRelic(Player player) => player.Inventory!.Items.Any(x => x.Definition is { Group: 14, Number: 64 });

    private static async Task KillAsync(Player target, Player killer) => await target.TakeHitAsync(new HitResult(new HitInfo(100_000, 0, 0)), killer).ConfigureAwait(false);

    private static async Task TalkAsync(MiniGameContext game, Player player, short number)
    {
        var npc = game.Map.GetObjects().OfType<NonPlayerCharacter>().Single(x => x.Definition.Number == number);
        await player.MoveAsync(new((byte)(npc.Position.X + 1), npc.Position.Y)).ConfigureAwait(false);
        await new TalkNpcAction().TalkToNpcAsync(player, npc).ConfigureAwait(false);
        Assert.That(player.PlayerState.CurrentState, Is.EqualTo(PlayerState.EnteredWorld));
    }

    private async Task FillAsync(Player player)
    {
        while (await player.Inventory!.AddItemAsync(new Model.Item { Id = Guid.NewGuid(), Definition = new Model.ItemDefinition { Id = Guid.NewGuid(), Group = 12, Number = 15, Width = 1, Height = 1, Durability = 1 }, Durability = 1 }).ConfigureAwait(false))
        {
            // Until it's full.
        }
    }

    private (short Map, int X1, int Y1, int X2, int Y2) Gate(IllusionTempleGame game, Player player)
    {
        var args = new SpawnGateSelectionArgs();
        Assert.That(new MiniGameSpawnGatePlugIn().SelectSpawnGateAsync(player, args).IsCompleted, Is.True);
        Assert.That(args.Gate?.Map, Is.SameAs(game.Map.Definition));
        return (args.Gate!.Map!.Number, args.Gate.X1, args.Gate.Y1, args.Gate.X2, args.Gate.Y2);
    }

    private async Task TickAsync()
    {
        await this.PassAsync(1000).ConfigureAwait(false);
        await this.UntilWaitingAsync(1000).ConfigureAwait(false);
    }

    private async Task<(IllusionTempleGame Game, List<(Player Player, PlayerViews Views)> Players)> JoinAllAsync(int count, Action<Model.MiniGameDefinition>? change = null)
    {
        var definition = this.Define(MiniGameType.IllusionTemple, x => x.MapCreationPolicy = MiniGameMapCreationPolicy.Shared);
        change?.Invoke(definition);
        var players = new List<(Player, PlayerViews)>();
        HostedMiniGame? game = null;
        for (var i = 1; i <= count; i++)
        {
            (var player, var views, game) = await this.JoinAsync(definition, $"P{i}").ConfigureAwait(false);
            players.Add((player, views));
        }

        return ((IllusionTempleGame)game!, players);
    }

    private async Task<(IllusionTempleGame Game, List<(Player Player, PlayerViews Views)> Players)> BattleAsync(int count, Action<Model.MiniGameDefinition>? change = null)
    {
        var result = await this.JoinAllAsync(count, change).ConfigureAwait(false);
        await this.BeginAsync(result.Game, TempleTime).ConfigureAwait(false);
        await this.PassAsync(20_000).ConfigureAwait(false);
        await this.UntilWaitingAsync(1000).ConfigureAwait(false);
        return result;
    }

    /// <summary>The test decides what comes; by default the last of everything, which leaves the players in their order.</summary>
    private sealed class TestRandom : RandomSourceBase
    {
        public Func<int, int, int> Draw { get; set; } = (_, max) => max - 1;

        public List<(int Min, int Max)> Ranges { get; } = [];

        public override int NextInt(int min, int max)
        {
            this.Ranges.Add((min, max));
            return this.Draw(min, max);
        }

        public override double NextDouble() => throw new NotSupportedException();
    }
}
