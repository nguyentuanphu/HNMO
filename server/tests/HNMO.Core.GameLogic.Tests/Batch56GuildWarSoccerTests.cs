// <copyright file="Batch56GuildWarSoccerTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.GuildWar;
using HNMO.GameLogic.PlayerActions.Guild;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Tests.Players;
using HNMO.Interfaces;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Deterministic regression tests for Batch #56 Track A Group 1 Points 3 and 4 (guild war victory retry, final score, battle soccer lifecycle).</summary>
[TestFixture]
internal sealed class Batch56GuildWarSoccerTests
{
    private readonly Dictionary<string, (Player Player, PlayerViews Views)> _all = [];
    private PlayerWorld _world = null!;
    private SoccerGameMap _field = null!;

    /// <summary>Initializes players, guilds, and soccer field.</summary>
    /// <returns>The task.</returns>
    [SetUp]
    public async Task SetUpAsync()
    {
        this._world = new() { SkillRules = new SkillRules(false) };
        this._all.Clear();
        foreach (var (name, guild) in new[] { ("A", 1u), ("a", 1u), ("B", 2u), ("b", 2u), ("c", 3u) })
        {
            var character = this._world.Character();
            character.Name = name;
            var (player, views) = await this._world.EnterAsync(character).ConfigureAwait(false);
            this._all.Add(name, (player, views));
            this._world.Players.Add(player);
            player.GuildStatus = new(guild, char.IsUpper(name[0]) ? GuildPosition.GuildMaster : GuildPosition.NormalMember);
        }

        this._world.Servers.Answers["GetGuildIdByNameAsync"] = args => args[0] switch { "Lions" => 1u, "Bears" => 2u, _ => 0u };
        this._world.Servers.Answers["GetGuildAsync"] = args => new Guild { Name = args[0] switch { 1u => "Lions", 2u => "Bears", _ => "Cats" } };
        this._world.PlugInManager.RegisterPlugIn<IAttackableGotKilledPlugIn, GuildWarKillScorePlugIn>();
        this.TakeLogs();
    }

    /// <summary>Disposes all test players.</summary>
    /// <returns>The task.</returns>
    [TearDown]
    public async Task TearDownAsync()
    {
        foreach (var (player, _) in this._all.Values)
        {
            await player.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Point 3: Final score is shown even when a normal guild war ends by a master leaving; victory save retries once after a failure.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task Point3_NormalWarShowsFinalScoreAndRetriesVictorySaveOnceAsync()
    {
        var scoreCalls = 0;
        this._world.Servers.Answers["IncreaseGuildScoreAsync"] = _ =>
        {
            if (++scoreCalls == 1)
            {
                throw new InvalidOperationException("transient guild server error");
            }

            return null;
        };

        this._world.PartyManager.CreateParty(this["B"], this["b"]);
        this["B"].Party!.Add(this["c"]); // Different guild -> excluded.
        await new GuildWarRequestAction().RequestWarAsync(this["A"], "Bears").ConfigureAwait(false);
        await new GuildWarAnswerAction().ProcessAnswerAsync(this["B"], true).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(this["b"].GuildWarContext, Is.Not.Null);
            Assert.That(this["c"].GuildWarContext, Is.Null);
        });

        this.TakeLogs();
        var killed = this._world.PlugInManager.GetPlugInPoint<IAttackableGotKilledPlugIn>()!;
        for (var i = 0; i < 10; i++)
        {
            await killed.AttackableGotKilledAsync(this["A"], this["b"]).ConfigureAwait(false);
        }

        Assert.That(() => scoreCalls, Is.EqualTo(2).After(2000, 10));
        var winLogs = this.TakeLogs();
        Assert.Multiple(() =>
        {
            Assert.That(winLogs["A"].TakeLast(2), Is.EqualTo(new[] { "war 20:0", "Lost against Bears" }));
            Assert.That(winLogs["B"].TakeLast(2), Is.EqualTo(new[] { "war 20:0", "Won against Lions" }));
            Assert.That(this._world.Logger.Errors, Has.Count.EqualTo(1));
        });

        // War ended by master leaving also shows the final score before the result.
        await new GuildWarRequestAction().RequestWarAsync(this["A"], "Bears").ConfigureAwait(false);
        await new GuildWarAnswerAction().ProcessAnswerAsync(this["B"], true).ConfigureAwait(false);
        await killed.AttackableGotKilledAsync(this["b"], this["A"]).ConfigureAwait(false);
        this.TakeLogs();

        await this["B"].RemoveFromGameAsync().ConfigureAwait(false);
        var cancelLogs = this.TakeLogs();
        Assert.That(cancelLogs["A"].TakeLast(2), Is.EqualTo(new[] { "war 0:1", "OtherGuildMasterCancelledWar against Bears" }));
    }

    /// <summary>
    /// Point 3: When saving a victory fails on both the initial attempt and the single retry, it stops after 2 calls and logs an error.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task Point3_VictorySaveFailureAfterRetryLogsErrorAsync()
    {
        var scoreCalls = 0;
        this._world.Servers.Answers["IncreaseGuildScoreAsync"] = _ =>
        {
            scoreCalls++;
            throw new InvalidOperationException("persistent guild server error");
        };

        await new GuildWarRequestAction().RequestWarAsync(this["A"], "Bears").ConfigureAwait(false);
        await new GuildWarAnswerAction().ProcessAnswerAsync(this["B"], true).ConfigureAwait(false);

        var killed = this._world.PlugInManager.GetPlugInPoint<IAttackableGotKilledPlugIn>()!;
        for (var i = 0; i < 10; i++)
        {
            await killed.AttackableGotKilledAsync(this["A"], this["B"]).ConfigureAwait(false);
        }

        Assert.That(() => scoreCalls, Is.EqualTo(2).After(2000, 10));
        Assert.That(() => this._world.Logger.Errors.Count, Is.EqualTo(2).After(2000, 10));
        this._world.Logger.Errors.Clear();
    }

    /// <summary>
    /// Point 4: Battle soccer continues when only a guild master leaves while other players remain on the field,
    /// and ends once the field is empty.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task Point4_BattleSoccerContinuesWhenOnlyMasterLeavesAndEndsWhenFieldEmptyAsync()
    {
        this.AddField();
        this._world.PartyManager.CreateParty(this["B"], this["b"]);
        await new GuildWarRequestAction().RequestBattleSoccerAsync(this["A"], "Bears").ConfigureAwait(false);
        await new GuildWarAnswerAction().ProcessAnswerAsync(this["B"], true).ConfigureAwait(false);
        await this.ArriveAsync("A", "B", "b").ConfigureAwait(false);

        // Master B leaves -> b and A are still on the field, so the match MUST continue!
        this["B"].GuildStatus = null;
        await this.ArriveAsync("B").ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(this._field.IsBattleOngoing, Is.True);
            Assert.That(this["B"].GuildWarContext, Is.Null);
            Assert.That(this["b"].IsInGuildWar, Is.True);
            Assert.That(this["A"].IsInGuildWar, Is.True);
        });

        // Member b leaves -> A still on the field -> match still continues.
        this["b"].GuildStatus = null;
        await this.ArriveAsync("b").ConfigureAwait(false);
        Assert.That(this._field.IsBattleOngoing, Is.True);

        // Last player A leaves -> field is empty -> match ends and frees the field.
        this["A"].GuildStatus = null;
        await this.ArriveAsync("A").ConfigureAwait(false);
        Assert.That(() => this._field.IsBattleOngoing, Is.False.After(2000, 10));
    }

    private Player this[string name] => this._all[name].Player;

    private void AddField()
    {
        var terrain = new byte[3 + (256 * 256)];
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
        definition.ExitGates.Add(new Model.ExitGate { Id = Guid.NewGuid(), Map = definition, X1 = 120, X2 = 120, Y1 = 120, Y2 = 120, IsSpawnGate = true });
        var ball = NPC.MonsterAttributeTests.CreateDefinition((Stats.MaximumHealth, 1));
        ball.ObjectKind = NpcObjectKind.SoccerBall;
        this._world.Configuration.Monsters.Add(ball);
        this._world.Configuration.Maps.Add(definition);
        this._field = new(definition, zone, logger: this._world.Logger);
        this._world.AddMap(this._field);

        static Model.Rectangle Area(byte x1, byte y1, byte x2, byte y2) => new() { Id = Guid.NewGuid(), X1 = x1, Y1 = y1, X2 = x2, Y2 = y2 };
    }

    private async Task ArriveAsync(params string[] names)
    {
        foreach (var name in names)
        {
            Assert.That(() => this[name].PlayerState.CurrentState, Is.EqualTo(PlayerState.ChangingMap).After(2000, 5), name);
            await this[name].ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
        }
    }

    private Dictionary<string, string[]> TakeLogs() => this._all.ToDictionary(x => x.Key, x => x.Value.Views.TakeLog().Where(y => !y.StartsWith("party", StringComparison.Ordinal)).ToArray());
}
