// <copyright file="GuildWarTests.Soccer.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.Guilds;

using HNMO.DataModel.Configuration;
using HNMO.GameLogic.GuildWar;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlayerActions.Guild;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Tests.Bridge;
using HNMO.GameLogic.Tests.Players;
using HNMO.Interfaces;
using HNMO.Pathfinding;
using Model = HNMO.Persistence.BasicModel;

/// <content>Tests for soccer matches. The ground is 60/60 to 100/80, with a goal at each end.</content>
internal partial class GuildWarTests
{
    private SoccerGameMap _field = null!;

    private SoccerBall Ball => this._field.GetObjects().OfType<SoccerBall>().Single();

    /// <summary>Both teams come to their side, and the ball to the center.</summary>
    [Test]
    public async Task SoccerBeginsAsync()
    {
        this.AddField();
        this._world.PartyManager.CreateParty(this["B"], this["b"]);
        await this.PlayAsync().ConfigureAwait(false);
        Assert.That((this["A"].Position, this["B"].Position, this["b"].Position), Is.EqualTo((new Point(95, 71), new Point(65, 70), new Point(65, 70))));
        Assert.That(this["a"].CurrentMap, Is.EqualTo(this._world.FirstMap));
        Assert.That((this._field.IsBattleOngoing, this.Ball.Position, this.Ball.IsAlive), Is.EqualTo((true, new Point(80, 70), true)));
    }

    /// <summary>Without a stored place, a team begins anywhere on the ground.</summary>
    [Test]
    public async Task SoccerWithoutPlaceAsync()
    {
        this.AddField().LeftTeamSpawnPointX = null;
        await this.PlayAsync().ConfigureAwait(false);
        Assert.That(this["B"].Position.X, Is.InRange(60, 100));
        Assert.That(this["B"].Position.Y, Is.InRange(60, 80));
    }

    /// <summary>GGW-21: a hit moves the ball by two tiles, a skill by three. It stops before a tile which isn't free, or is safe.</summary>
    /// <param name="hasSkill">Whether it's a skill.</param>
    /// <param name="blocked">The coordinate of a tile which isn't free.</param>
    /// <param name="safe">The coordinate of a safe tile.</param>
    /// <param name="moved">How far it moves.</param>
    [TestCase(false, 0, 0, 2)]
    [TestCase(true, 0, 0, 3)]
    [TestCase(false, 82, 0, 1)]
    [TestCase(true, 0, 82, 1)]
    [TestCase(true, 81, 0, 0)]
    public async Task KickAsync(bool hasSkill, int blocked, int safe, int moved)
    {
        this.AddField(blocked, safe);
        await this.PlayAsync().ConfigureAwait(false);
        await this["A"].MoveAsync(new(78, 70)).ConfigureAwait(false);
        this.TakeLogs();
        foreach (var attribute in new[] { Attributes.Stats.MinimumPhysBaseDmg, Attributes.Stats.MaximumPhysBaseDmg, Attributes.Stats.AttackRatePvm, Attributes.Stats.AttackDamageIncrease, Attributes.Stats.SkillMultiplier })
        {
            this["A"].Attributes!.AddElement(new HNMO.AttributeSystem.SimpleElement(attribute == Attributes.Stats.AttackRatePvm ? 10000 : 50, HNMO.AttributeSystem.AggregateType.AddRaw), attribute);
        }

        var ball = this.Ball;
        var hit = await this["A"].AttackAsync(ball, hasSkill ? new AttackSkill(DamageType.Physical, 100) : null).ConfigureAwait(false);
        Assert.That((ball.Position, hit!.Value.Hit.TotalDamage, ball.IsAlive, ball.CurrentHealth), Is.EqualTo((new Point((byte)(80 + moved), 70), 0u, true, 1)));
        Assert.That((ball.LastDeath, ball.Damages.Count), Is.EqualTo(((DeathInformation?)null, 0)));
        Assert.That(this["A"].GuildWarContext!.Score.FirstGuildScore, Is.Zero);
    }

    /// <summary>Whoever is on another map when the match ends stays there. The dead of the match would come back anywhere on the ground.</summary>
    [Test]
    public async Task IsElsewhereAtEndAsync()
    {
        this.AddField();
        await this.PlayAsync().ConfigureAwait(false);
        var args = new SpawnGateSelectionArgs();
        await new SoccerSpawnGatePlugIn().SelectSpawnGateAsync(this["A"], args).ConfigureAwait(false);
        Assert.That((args.Gate!.X1, args.Gate.X2, args.Gate.Y1, args.Gate.Y2, args.Gate.Map), Is.EqualTo(((byte)60, (byte)100, (byte)60, (byte)80, this._field.Definition)));
        await this["A"].WarpToAsync(PlayerWorld.Gate(this._world.SecondMap, 30, 30, 30, 30)).ConfigureAwait(false);
        await this["A"].ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
        this["B"].GuildStatus = null;
        await this.ArriveAsync("B").ConfigureAwait(false);
        await Task.Delay(100).ConfigureAwait(false);
        Assert.That((this["A"].CurrentMap, this["A"].Position, this["A"].IsInGuildWar), Is.EqualTo((this._world.SecondMap, new Point(30, 30), false)));
    }

    /// <summary>They play on the map with the lowest number which has a ground for soccer.</summary>
    [Test]
    public async Task ManyFieldsAsync()
    {
        this.AddField();
        foreach (var (number, type) in new[] { (9, BattleType.Soccer), (2, BattleType.Normal) })
        {
            var map = new Model.GameMapDefinition { Id = Guid.NewGuid(), Number = (short)number, TerrainData = this._field.Definition.TerrainData };
            map.BattleZone = new Model.BattleZoneDefinition { Id = Guid.NewGuid(), Type = type, Ground = this._field.BattleZone.Ground };
            this._world.Configuration.Maps.Add(map);
            this._world.AddMap(new SoccerGameMap(map, map.BattleZone, logger: this._world.Logger));
        }

        await this.PlayAsync().ConfigureAwait(false);
        Assert.That(this["A"].CurrentMap, Is.SameAs(this._field));
    }

    /// <summary>It's a goal as soon as the ball reaches the first tile of it, also if the kick would carry it on.</summary>
    [Test]
    public async Task GoalInTheMiddleOfKickAsync()
    {
        this.AddField();
        await this.PlayAsync().ConfigureAwait(false);
        await this["A"].MoveAsync(new(70, 70)).ConfigureAwait(false);
        foreach (var isSkill in new[] { true, false, false, false, false, false, false, true })
        {
            await this.Ball.TakeHitAsync(new HitResult(default) { IsFromSkill = isSkill }, this["A"]).ConfigureAwait(false);
        }

        // It was on the tile 95. The first tile of the goal is 96.
        Assert.That((this["A"].GuildWarContext!.Score.SecondGuildScore, this.Ball.Position), Is.EqualTo((0, new Point(80, 70))));
        Assert.That(this["A"].GuildWarContext!.Score.FirstGuildScore, Is.EqualTo(20));
    }

    /// <summary>On the same tile, the ball moves to where the player looks. From another map nothing happens. A pet kicks for its owner.</summary>
    [Test]
    public async Task KickFromSameTileAsync()
    {
        this.AddField();
        await this.PlayAsync().ConfigureAwait(false);
        await this["A"].MoveAsync(new(80, 70)).ConfigureAwait(false);
        this["A"].Rotation = Direction.SouthEast;
        await this.Ball.TakeHitAsync(default, this["A"]).ConfigureAwait(false);
        Assert.That((this.Ball.Position, this.Ball.Rotation), Is.EqualTo((new Point(82, 70), Direction.SouthEast)));
        await this.Ball.TakeHitAsync(default, this["c"]).ConfigureAwait(false);
        await this.Ball.TakeHitAsync(default, TestCombatant.Monster()).ConfigureAwait(false);
        Assert.That(this.Ball.Position, Is.EqualTo(new Point(82, 70)));
        await this.Ball.TakeHitAsync(default, new TestCombatant(CombatantKind.Pet) { Owner = this["A"] }).ConfigureAwait(false);
        Assert.That(this.Ball.Position, Is.EqualTo(new Point(84, 70)));
    }

    /// <summary>Neither poison nor anything else has an effect on the ball.</summary>
    [Test]
    public async Task NoEffectAsync()
    {
        this.AddField();
        await this.PlayAsync().ConfigureAwait(false);
        var effect = new Model.MagicEffectDefinition { Id = Guid.NewGuid(), Number = 1 };
        await this.Ball.MagicEffectList.AddEffectAsync(new MagicEffect(effect, TimeSpan.FromSeconds(10), [])).ConfigureAwait(false);
        Assert.That(this.Ball.MagicEffectList.ActiveEffects, Is.Empty);
    }

    /// <summary>GGW-20: five goals on the right side and one kill are 101 points for the first guild, two on the left side 40 for the second.</summary>
    [Test]
    public async Task GoalsAsync()
    {
        this.AddField();
        this._world.PartyManager.CreateParty(this["A"], this["a"]);
        await this.PlayAsync().ConfigureAwait(false);
        await this.KillAsync("B", "a").ConfigureAwait(false);
        await this.GoalAsync(false).ConfigureAwait(false);
        await this.GoalAsync(false).ConfigureAwait(false);
        var score = this["A"].GuildWarContext!.Score;
        Assert.That((score.FirstGuildScore, score.SecondGuildScore), Is.EqualTo((1, 40)));
        for (var i = 0; i < 4; i++)
        {
            await this.GoalAsync(true).ConfigureAwait(false);
        }

        Assert.That((score.FirstGuildScore, score.HasEnded, this.Ball.Position), Is.EqualTo((81, false, new Point(80, 70))));
        this._world.Servers.TakeLog();
        this.TakeLogs();
        await this.GoalAsync(true, true).ConfigureAwait(false);
        Assert.That((score.FirstGuildScore, score.Winners), Is.EqualTo((101, GuildWarTeam.First)));
        Assert.That(this._world.Servers.TakeLog(), Is.EqualTo(new[] { "IncreaseGuildScoreAsync 2 1" }));
        Assert.That(this.TakeLogs()["B"].Where(x => x.Contains("against")), Is.EqualTo(new[] { "Won against Lions" }));

        // Everybody leaves the ground, and others can play.
        await this.ArriveAsync("A", "a", "B").ConfigureAwait(false);
        Assert.That(new[] { "A", "a", "B" }.Select(x => this[x].Position), Is.All.EqualTo(new Point(120, 120)));
        Assert.That(() => this._field.GetObjects().OfType<SoccerBall>(), Is.Empty.After(2000, 5));
        Assert.That(this._field.IsBattleOngoing, Is.False);
        await this.PlayAsync().ConfigureAwait(false);
        Assert.That(this.Ball.Position, Is.EqualTo(new Point(80, 70)));
    }

    /// <summary>Whoever dies comes back to the ground while the match goes on.</summary>
    [Test]
    public async Task DiesAsync()
    {
        this.AddField();
        this._world.PlugInManager.RegisterPlugIn<IPlayerSpawnGateSelectionPlugIn, SoccerSpawnGatePlugIn>();
        await this.PlayAsync().ConfigureAwait(false);
        await this["A"].MoveAsync(new(70, 100)).ConfigureAwait(false);
        await this.HitDeadAsync("B", "A").ConfigureAwait(false);
        await this.HitDeadAsync("B", "c").ConfigureAwait(false);
        Assert.That(() => this._world.Clock.RunningDelays, Is.EqualTo(2).After(2000, 5));
        this._world.Clock.Advance(5000);
        Assert.That(() => (this["A"].LastDeath, this["c"].LastDeath), Is.EqualTo(((DeathInformation?)null, (DeathInformation?)null)).After(2000, 5));
        Assert.That(() => this["A"].PlayerState.CurrentState, Is.EqualTo(PlayerState.EnteredWorld).After(2000, 5));
        Assert.That((this["A"].CurrentMap, this["c"].CurrentMap), Is.EqualTo(((GameMap)this._field, this._world.FirstMap)));
        Assert.That(this["A"].Position.Y, Is.InRange(60, 80));

        // In battle soccer, a master leaving alone leaves the match running while another player remains on the field.
        this["B"].GuildStatus = null;
        await this.ArriveAsync("B").ConfigureAwait(false);
        Assert.That(this._field.IsBattleOngoing, Is.True);

        // Once the last remaining player leaves and the field is empty, the match ends.
        this["A"].GuildStatus = null;
        await this.ArriveAsync("A").ConfigureAwait(false);
        var args = new SpawnGateSelectionArgs();
        await new SoccerSpawnGatePlugIn().SelectSpawnGateAsync(this["A"], args).ConfigureAwait(false);
        Assert.That(args.Gate, Is.Null);
    }

    /// <summary>GGW-22: while two guilds play, no other match can begin.</summary>
    [Test]
    public async Task FieldIsBusyAsync()
    {
        this.AddField();
        this["c"].GuildStatus = new(3, GuildPosition.GuildMaster);
        this["d"].GuildStatus = new(4, GuildPosition.GuildMaster);
        await this.PlayAsync().ConfigureAwait(false);
        await new GuildWarRequestAction().RequestBattleSoccerAsync(this["d"], "Cats").ConfigureAwait(false);
        this.TakeLogs();
        await this.AnswerAsync("c", true).ConfigureAwait(false);
        this.AssertLogs(("d", ["war Failed"]));
        Assert.That((this["c"].GuildWarContext, this["d"].GuildWarContext, this._field.IsBattleOngoing), Is.EqualTo(((GuildWarContext?)null, (GuildWarContext?)null, true)));
        Assert.That(this.Ball.Position, Is.EqualTo(new Point(80, 70)));
    }

    /// <summary>Whoever leaves the guild has to leave the ground, the others play on.</summary>
    [Test]
    public async Task LeavesMatchAsync()
    {
        this.AddField();
        this._world.PartyManager.CreateParty(this["B"], this["b"]);
        await this.PlayAsync().ConfigureAwait(false);
        this["b"].GuildStatus = null;
        await this.ArriveAsync("b").ConfigureAwait(false);
        Assert.That((this["b"].Position, this["B"].Position, this._field.IsBattleOngoing), Is.EqualTo((new Point(120, 120), new Point(65, 70), true)));
    }

    /// <summary>Without a ball there is no match.</summary>
    [Test]
    public async Task NoBallAsync()
    {
        this.AddField();
        this._world.Configuration.Monsters.Clear();
        await new GuildWarRequestAction().RequestBattleSoccerAsync(this["A"], "Bears").ConfigureAwait(false);
        this.TakeLogs();
        await this.AnswerAsync("B", true).ConfigureAwait(false);
        this.AssertLogs(("A", ["war Failed"]));
        Assert.That((this._field.IsBattleOngoing, this._world.Logger.Errors.Count), Is.EqualTo((false, 1)));
        this._world.Logger.Errors.Clear();
    }

    /// <summary>Two kicks at the same time never count one goal twice.</summary>
    [Test]
    public async Task KicksAtTheSameTimeAsync()
    {
        this.AddField();
        await this.PlayAsync().ConfigureAwait(false);
        await this["A"].MoveAsync(new(70, 70)).ConfigureAwait(false);

        // It needs eight kicks to the right for each goal, wherever it's hit from the left side.
        await Task.WhenAll(Enumerable.Range(0, 32).Select(_ => Task.Run(() => this.Ball.TakeHitAsync(default, this["A"]).AsTask()))).ConfigureAwait(false);
        Assert.That((this["A"].GuildWarContext!.Score.FirstGuildScore, this.Ball.Position), Is.EqualTo((80, new Point(80, 70))));
    }

    private BattleZoneDefinition AddField(int blocked = 0, int safe = 0)
    {
        var terrain = new byte[3 + (256 * 256)];
        terrain[3 + (70 * 256) + blocked] = 4;
        terrain[3 + (70 * 256) + safe] |= 1;
        var definition = new Model.GameMapDefinition { Id = Guid.NewGuid(), Number = 6, TerrainData = terrain, ExpMultiplier = 1 };
        var zone = new Model.BattleZoneDefinition
        {
            Id = Guid.NewGuid(),
            Type = BattleType.Soccer,
            Ground = Area(60, 60, 100, 80),
            LeftGoal = Area(60, 68, 64, 72),
            RightGoal = Area(96, 68, 100, 72),
            LeftTeamSpawnPointX = 65,
            LeftTeamSpawnPointY = 70,
            RightTeamSpawnPointX = 95,
            RightTeamSpawnPointY = 71,
        };
        definition.BattleZone = zone;
        definition.ExitGates.Add(new Model.ExitGate { Id = Guid.NewGuid(), Map = definition, X1 = 10, X2 = 10, Y1 = 10, Y2 = 10 });
        definition.ExitGates.Add(new Model.ExitGate { Id = Guid.NewGuid(), Map = definition, X1 = 120, X2 = 120, Y1 = 120, Y2 = 120, IsSpawnGate = true });
        var ball = NPC.MonsterAttributeTests.CreateDefinition((Attributes.Stats.MaximumHealth, 1));
        ball.ObjectKind = NpcObjectKind.SoccerBall;
        this._world.Configuration.Monsters.Add(ball);
        this._world.Configuration.Maps.Add(definition);
        this._field = new(definition, zone, logger: this._world.Logger);
        this._world.AddMap(this._field);
        return zone;

        static Model.Rectangle Area(byte x1, byte y1, byte x2, byte y2) => new() { Id = Guid.NewGuid(), X1 = x1, Y1 = y1, X2 = x2, Y2 = y2 };
    }

    /// <summary>B is asked, so its guild is the first team.</summary>
    private async Task PlayAsync()
    {
        await new GuildWarRequestAction().RequestBattleSoccerAsync(this["A"], "Bears").ConfigureAwait(false);
        await this.AnswerAsync("B", true).ConfigureAwait(false);
        await this.ArriveAsync([.. this._all.Where(x => x.Value.Player.IsInGuildWar).Select(x => x.Key)]).ConfigureAwait(false);
        Assert.That(() => this._field.GetObjects().OfType<SoccerBall>().Count(), Is.EqualTo(1).After(2000, 5));
    }

    /// <summary>Waits until the players are sent somewhere, and lets their clients arrive.</summary>
    private async Task ArriveAsync(params string[] names)
    {
        foreach (var name in names)
        {
            Assert.That(() => this[name].PlayerState.CurrentState, Is.EqualTo(PlayerState.ChangingMap).After(2000, 5), name);
            await this[name].ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
        }
    }

    private async Task GoalAsync(bool isRight, bool isLast = false)
    {
        var ball = this.Ball;
        await this["A"].MoveAsync(new(isRight ? (byte)70 : (byte)90, 70)).ConfigureAwait(false);
        for (var i = 1; i < 8; i++)
        {
            await ball.TakeHitAsync(default, this["A"]).ConfigureAwait(false);
            Assert.That(ball.Position, Is.EqualTo(new Point((byte)(isRight ? 80 + (2 * i) : 80 - (2 * i)), 70)));
        }

        await ball.TakeHitAsync(default, this["A"]).ConfigureAwait(false);
        Assert.That(ball.Position, Is.EqualTo(new Point(80, 70)));
        Assert.That(this["A"].GuildWarContext!.State, Is.EqualTo(isLast ? GuildWarState.Ended : GuildWarState.Started));
    }
}
