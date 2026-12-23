// <copyright file="GuildWarTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.Guilds;

using HNMO.GameLogic.GuildWar;
using HNMO.GameLogic.PlayerActions.Duel;
using HNMO.GameLogic.PlayerActions.Guild;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Tests.Players;
using HNMO.Interfaces;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests for wars between guilds. A leads the guild 1, B the guild 2, and the others are members.</summary>
[TestFixture]
internal partial class GuildWarTests
{
    private readonly Dictionary<string, (Player Player, PlayerViews Views)> _all = [];
    private PlayerWorld _world = null!;

    [SetUp]
    public async Task SetUpAsync()
    {
        this._world = new() { SkillRules = new SkillRules(false) };
        this._all.Clear();
        foreach (var (name, guild) in new[] { ("A", 1u), ("a", 1u), ("a2", 1u), ("B", 2u), ("b", 2u), ("c", 3u), ("d", 0u) })
        {
            var character = this._world.Character();
            character.Name = name;
            var (player, views) = await this._world.EnterAsync(character).ConfigureAwait(false);
            this._all.Add(name, (player, views));
            this._world.Players.Add(player);
            player.GuildStatus = guild == 0 ? null : new(guild, char.IsUpper(name[0]) ? GuildPosition.GuildMaster : GuildPosition.NormalMember);
        }

        this._world.Servers.Answers["GetGuildIdByNameAsync"] = args => args[0] switch { "Lions" => 1u, "Bears" => 2u, "Cats" => 3u, _ => 0u };
        this._world.Servers.Answers["GetGuildAsync"] = args => new Guild { Name = args[0] switch { 1u => "Lions", 2u => "Bears", _ => "Cats" } };
        this._world.PlugInManager.RegisterPlugIn<IAttackableGotKilledPlugIn, GuildWarKillScorePlugIn>();
        this.TakeLogs();
    }

    [TearDown]
    public async Task TearDownAsync()
    {
        foreach (var (player, _) in this._all.Values)
        {
            await player.DisposeAsync().ConfigureAwait(false);
        }

        Assert.That(this._world.Logger.Errors, Is.Empty);
        Assert.That(() => this._world.Clock.RunningDelays, Is.Zero.After(2000, 5));
    }

    /// <summary>GGW-19: four kills of the guild master and twelve of members lead to 20 points and the victory.</summary>
    [Test]
    public void ScoreOfNormalWar()
    {
        var score = new GuildWarScore(20);
        for (var i = 0; i < 16; i++)
        {
            Assert.That((score.HasEnded, score.AddPoints(GuildWarTeam.First, i < 4 ? 2 : 1)), Is.EqualTo((false, true)));
        }

        Assert.That((score.FirstGuildScore, score.SecondGuildScore, score.HasEnded, score.Winners), Is.EqualTo((20, 0, true, GuildWarTeam.First)));
        Assert.That((score.AddPoints(GuildWarTeam.Second, 50), score.SecondGuildScore, score.Winners), Is.EqualTo((false, 0, GuildWarTeam.First)));
    }

    /// <summary>GGW-20: the points of the goals, with more than the maximum at the end.</summary>
    [Test]
    public void ScoreOfSoccer()
    {
        var score = new GuildWarScore(100);
        score.AddPoints(GuildWarTeam.First, 1);
        score.AddPoints(GuildWarTeam.Second, 20);
        score.AddPoints(GuildWarTeam.Second, 20);
        for (var i = 0; i < 5; i++)
        {
            Assert.That(score.HasEnded, Is.False);
            score.AddPoints(GuildWarTeam.First, 20);
        }

        Assert.That((score.FirstGuildScore, score.SecondGuildScore, score.Winners), Is.EqualTo((101, 40, GuildWarTeam.First)));
    }

    /// <summary>The two guild masters know the war at once, the others when it begins.</summary>
    [Test]
    public async Task AcceptAsync()
    {
        this._world.PartyManager.CreateParty(this["A"], this["a"]);
        this["A"].Party!.Add(this["c"]);
        this["A"].Party!.Add(this["d"]);
        this.TakeLogs();
        await this.RequestAsync("A", "Bears").ConfigureAwait(false);
        this.AssertLogs(("A", ["war RequestSentToGuildMaster"]), ("B", ["Normal war with Lions?"]));
        Assert.That((this["A"].GuildWarContext!.Team, this["A"].GuildWarContext!.EnemyGuildName, this["A"].GuildWarContext!.State), Is.EqualTo((GuildWarTeam.Second, "Bears", GuildWarState.Requested)));
        Assert.That((this["B"].GuildWarContext!.Team, this["B"].GuildWarContext!.EnemyGuildName, this["B"].GuildWarContext!.WarType), Is.EqualTo((GuildWarTeam.First, "Lions", GuildWarType.Normal)));
        Assert.That((this["a"].GuildWarContext, this["A"].IsGuildWarOpponent(this["B"])), Is.EqualTo(((GuildWarContext?)null, false)));

        await this.AnswerAsync("A", true).ConfigureAwait(false);
        await this.AnswerAsync("a", true).ConfigureAwait(false);
        await this.AnswerAsync("A", false).ConfigureAwait(false);
        this.AssertLogs();
        await this.AnswerAsync("B", true).ConfigureAwait(false);

        // GGW-23: whoever is in another guild or in none doesn't take part.
        this.AssertLogs(("A", ["war with Bears", "war 0:0"]), ("a", ["war with Bears", "war 0:0"]), ("B", ["war with Lions", "war 0:0"]));
        Assert.That(this._all.Where(x => x.Value.Player.GuildWarContext is not null).Select(x => x.Key), Is.EqualTo(new[] { "A", "a", "B" }));
        Assert.That((this["a"].GuildWarContext, this["B"].GuildWarContext!.State, this["B"].GuildWarContext!.Score.MaximumScore), Is.EqualTo((this["A"].GuildWarContext, GuildWarState.Started, 20)));
        await this.AnswerAsync("B", true).ConfigureAwait(false);
        await this.AnswerAsync("B", false).ConfigureAwait(false);
        this._world.Clock.Advance(100_000);
        this.AssertLogs();
        Assert.That(this["A"].GuildWarContext!.State, Is.EqualTo(GuildWarState.Started));
    }

    /// <summary>Only the kills of opponents count, two points for a guild master, until 20.</summary>
    [Test]
    public async Task KillsAsync()
    {
        await this.StartAsync(this["b"]).ConfigureAwait(false);
        await this.KillAsync("A", "b").ConfigureAwait(false);
        this.AssertLogs(("A", ["war 0:1"]), ("B", ["war 0:1"]), ("b", ["war 0:1"]));
        await this.KillAsync("b", "A").ConfigureAwait(false);
        Assert.That(this.TakeLogs()["B"], Is.EqualTo(new[] { "war 2:1" }));

        // The own guild, somebody who doesn't take part, and a monster.
        await this.KillAsync("b", "B").ConfigureAwait(false);
        await this.KillAsync("A", "a").ConfigureAwait(false);
        await this.KillAsync("a", "b").ConfigureAwait(false);
        await this.KilledAsync(this["b"], TestCombatant.Monster()).ConfigureAwait(false);
        this.AssertLogs();
        for (var i = 0; i < 9; i++)
        {
            Assert.That(this["A"].GuildWarContext!.State, Is.EqualTo(GuildWarState.Started));
            await this.KillAsync("b", "A").ConfigureAwait(false);
        }

        await this.KillAsync("b", "A").ConfigureAwait(false);
        var logs = this.TakeLogs();
        Assert.That(logs["A"].TakeLast(2), Is.EqualTo(new[] { "war 20:1", "Lost against Bears" }));
        Assert.That(logs["B"].TakeLast(2), Is.EqualTo(new[] { "war 20:1", "Won against Lions" }));
        Assert.That(logs["b"], Is.EqualTo(logs["B"]));
        Assert.That(this._world.Servers.TakeLog(), Is.EqualTo(new[] { "IncreaseGuildScoreAsync 2 1" }));
        Assert.That((this["A"].GuildWarContext!.State, this["A"].IsInGuildWar, this["A"].IsGuildWarOpponent(this["B"])), Is.EqualTo((GuildWarState.Ended, false, false)));

        // The next war is possible, also in the other direction.
        await this.RequestAsync("B", "Lions").ConfigureAwait(false);
        await this.AnswerAsync("A", true).ConfigureAwait(false);
        await this.KillAsync("B", "A").ConfigureAwait(false);
        Assert.That(this.TakeLogs()["A"], Is.EqualTo(new[] { "Normal war with Bears?", "war with Bears", "war 0:0", "war 0:2" }));
    }

    /// <summary>After a no, or without an answer for a minute, both can ask again.</summary>
    [TestCase(true)]
    [TestCase(false)]
    public async Task NoWarAsync(bool isAnswered)
    {
        await this.RequestAsync("A", "Bears").ConfigureAwait(false);
        this.TakeLogs();
        if (isAnswered)
        {
            await this.AnswerAsync("B", false).ConfigureAwait(false);
        }
        else
        {
            this._world.Clock.Advance(59_999);
            Assert.That(this["B"].IsInGuildWar, Is.True);
            this._world.Clock.Advance(1);
            Assert.That(() => this["A"].GuildWarContext, Is.Null.After(2000, 5));
        }

        this.AssertLogs(("A", ["war Failed"]));
        Assert.That((this["A"].GuildWarContext, this["B"].GuildWarContext), Is.EqualTo(((GuildWarContext?)null, (GuildWarContext?)null)));
        await this.AnswerAsync("B", true).ConfigureAwait(false);
        this.AssertLogs();
        await this.RequestAsync("B", "Lions").ConfigureAwait(false);
        this.AssertLogs(("A", ["Normal war with Bears?"]), ("B", ["war RequestSentToGuildMaster"]));
    }

    /// <summary>The reasons why nobody is asked.</summary>
    [TestCase("d", "Bears", "NotInGuild")]
    [TestCase("a", "Bears", "NotTheGuildMaster")]
    [TestCase("A", "Dogs", "GuildNotFound")]
    [TestCase("A", "Lions", "Failed")]
    [TestCase("A", "Cats", "GuildMasterOffline")]
    public async Task RequestFailsAsync(string name, string target, string expected)
    {
        await this.RequestAsync(name, target).ConfigureAwait(false);
        this.AssertLogs((name, [$"war {expected}"]));
        Assert.That(this["A"].GuildWarContext, Is.Null);
    }

    /// <summary>Whoever is asked, has asked, or fights can't be asked and can't ask.</summary>
    [TestCase(true)]
    [TestCase(false)]
    public async Task AlreadyInWarAsync(bool isStarted)
    {
        this["c"].GuildStatus = new(3, GuildPosition.GuildMaster);
        await this.RequestAsync("A", "Bears").ConfigureAwait(false);
        if (isStarted)
        {
            await this.AnswerAsync("B", true).ConfigureAwait(false);
        }

        this.TakeLogs();
        await this.RequestAsync("A", "Cats").ConfigureAwait(false);
        await this.RequestAsync("B", "Cats").ConfigureAwait(false);
        await this.RequestAsync("c", "Bears").ConfigureAwait(false);
        this.AssertLogs(("A", ["war AlreadyInWar"]), ("B", ["war AlreadyInWar"]), ("c", ["war AlreadyInWar"]));
        Assert.That(this["c"].GuildWarContext, Is.Null);
    }

    /// <summary>When a guild master leaves the game or the guild, the question or the war ends. A member only leaves alone.</summary>
    [TestCase(true)]
    [TestCase(false)]
    public async Task LeaveAsync(bool leavesGame)
    {
        await this.StartAsync(this["b"]).ConfigureAwait(false);
        await LeaveAsync(this["b"]).ConfigureAwait(false);
        Assert.That((this["b"].GuildWarContext, this["B"].GuildWarContext!.State), Is.EqualTo(((GuildWarContext?)null, GuildWarState.Started)));
        this.TakeLogs();
        await LeaveAsync(this["B"]).ConfigureAwait(false);
        var logs = this.TakeLogs();
        Assert.That((logs["A"].Where(x => x.Contains("against")), logs["b"].Where(x => x.Contains("against"))), Is.EqualTo((new[] { "OtherGuildMasterCancelledWar against Bears" }, Array.Empty<string>())));
        Assert.That((this["B"].GuildWarContext, this["A"].IsInGuildWar), Is.EqualTo(((GuildWarContext?)null, false)));
        Assert.That(this._world.Servers.TakeLog().Where(x => x.StartsWith("Increase")), Is.Empty);

        async Task LeaveAsync(Player player)
        {
            if (leavesGame)
            {
                await player.RemoveFromGameAsync().ConfigureAwait(false);
            }
            else
            {
                player.GuildStatus = null;
            }
        }
    }

    /// <summary>The members of a guild whose master leaves are told so, whoever wanted the war.</summary>
    [TestCase("B", "CancelledWar against Lions")]
    [TestCase("A", "OtherGuildMasterCancelledWar against Lions")]
    public async Task MasterLeavesAsync(string name, string expected)
    {
        await this.StartAsync(this["b"]).ConfigureAwait(false);
        this["b"].GuildStatus = new(2, GuildPosition.AssistantMaster);
        Assert.That(this["b"].IsInGuildWar, Is.True);
        await this[name].RemoveFromGameAsync().ConfigureAwait(false);
        Assert.That(this.TakeLogs()["b"], Does.Contain(expected));
    }

    /// <summary>In another guild a player doesn't take part any more.</summary>
    [Test]
    public async Task OtherGuildAsync()
    {
        await this.StartAsync(this["b"]).ConfigureAwait(false);
        this["b"].GuildStatus = new(3, GuildPosition.NormalMember);
        Assert.That((this["b"].GuildWarContext, this["b"].GuildStatus!.GuildId), Is.EqualTo(((GuildWarContext?)null, 3u)));
        await this.KillAsync("A", "b").ConfigureAwait(false);
        Assert.That(this["A"].GuildWarContext!.Score.SecondGuildScore, Is.Zero);
    }

    /// <summary>What a pet kills counts for its owner.</summary>
    [Test]
    public async Task PetKillsAsync()
    {
        await this.StartAsync(this["b"]).ConfigureAwait(false);
        await this.KilledAsync(this["A"], new TestCombatant(CombatantKind.Pet) { Owner = this["b"] }).ConfigureAwait(false);
        Assert.That(this["A"].GuildWarContext!.Score.FirstGuildScore, Is.EqualTo(2));
    }

    /// <summary>An open question ends when one of both leaves.</summary>
    [TestCase("A")]
    [TestCase("B")]
    public async Task LeaveBeforeAnswerAsync(string name)
    {
        await this.RequestAsync("A", "Bears").ConfigureAwait(false);
        await this[name].RemoveFromGameAsync().ConfigureAwait(false);
        Assert.That((this["A"].GuildWarContext, this["B"].GuildWarContext), Is.EqualTo(((GuildWarContext?)null, (GuildWarContext?)null)));
        await this.AnswerAsync("B", true).ConfigureAwait(false);
        Assert.That(this["A"].GuildWarContext, Is.Null);
    }

    /// <summary>GGW-22: without a free soccer field the match doesn't begin.</summary>
    [Test]
    public async Task SoccerWithoutFieldAsync()
    {
        await new GuildWarRequestAction().RequestBattleSoccerAsync(this["A"], "Bears").ConfigureAwait(false);
        Assert.That(this["A"].GuildWarContext!.Score.MaximumScore, Is.EqualTo(100));
        this.AssertLogs(("A", ["war RequestSentToGuildMaster"]), ("B", ["Soccer war with Lions?"]));
        await this.AnswerAsync("B", true).ConfigureAwait(false);
        this.AssertLogs(("A", ["war Failed"]));
        Assert.That((this["A"].GuildWarContext, this["B"].GuildWarContext), Is.EqualTo(((GuildWarContext?)null, (GuildWarContext?)null)));
    }

    /// <summary>The opponents can fight on a server which doesn't allow it otherwise. The members of hostile guilds don't become outlaws.</summary>
    [Test]
    public async Task FightsAsync()
    {
        var rules = this._world.SkillRules;
        Assert.That(rules.IsHostile(this["A"], this["B"]), Is.False);
        await this.StartAsync(this["b"]).ConfigureAwait(false);
        Assert.That(
            new[] { rules.IsHostile(this["A"], this["b"]), rules.IsHostile(this["b"], this["A"]), rules.IsHostile(this["b"], this["B"]), rules.IsHostile(this["b"], this["a"]), rules.IsHostile(this["d"], this["A"]) },
            Is.EqualTo(new[] { true, true, false, false, false }));
        Assert.That(rules.IsHostile(this["a"], this["c"]), Is.False);
        this._world.Rivals.Add((1, 3));
        Assert.That(rules.IsHostile(this["a"], this["c"]), Is.True);
        Assert.That(
            new[] { this["a"].IsGuildRival(this["c"]), this["a"].IsGuildRival(this["b"]), this["a"].IsGuildRival(this["d"]), this["d"].IsGuildRival(this["a"]) },
            Is.EqualTo(new[] { true, false, false, false }));
        await this.HitDeadAsync("a", "c").ConfigureAwait(false);
        Assert.That(this["a"].SelectedCharacter!.PlayerKillCount, Is.Zero);
        await this.HitDeadAsync("a", "d").ConfigureAwait(false);
        Assert.That(this["a"].SelectedCharacter!.PlayerKillCount, Is.EqualTo(1));

        // Both come back, so that no time is running at the end.
        this._world.Clock.Advance(5000);
    }

    /// <summary>There is no duel meanwhile, for both.</summary>
    [TestCase("A", "d")]
    [TestCase("d", "A")]
    public async Task NoDuelAsync(string name, string other)
    {
        this._world.Configuration.DuelConfiguration = new Model.DuelConfiguration { Id = Guid.NewGuid() };
        await this.RequestAsync("A", "Bears").ConfigureAwait(false);
        this.TakeLogs();
        await new DuelActions().HandleDuelRequestAsync(this[name], this[other]).ConfigureAwait(false);
        this.AssertLogs((name, ["BlueNormal: " + PlayerMessage.NoDuelDuringGuildWar]));
    }

    private Player this[string name] => this._all[name].Player;

    private async Task StartAsync(Player member)
    {
        this._world.PartyManager.CreateParty(this["B"], member);
        await this.RequestAsync("A", "Bears").ConfigureAwait(false);
        await this.AnswerAsync("B", true).ConfigureAwait(false);
        this._world.Servers.TakeLog();
        this.TakeLogs();
    }

    private Task RequestAsync(string name, string guild) => new GuildWarRequestAction().RequestWarAsync(this[name], guild).AsTask();

    private Task AnswerAsync(string name, bool isAccepted) => new GuildWarAnswerAction().ProcessAnswerAsync(this[name], isAccepted).AsTask();

    private Task KillAsync(string killer, string killed) => this.KilledAsync(this[killed], this[killer]);

    private Task KilledAsync(Player killed, ICombatant killer)
        => this._world.PlugInManager.GetPlugInPoint<IAttackableGotKilledPlugIn>()!.AttackableGotKilledAsync(killed, killer).AsTask();

    private async Task HitDeadAsync(string killer, string killed)
    {
        await this[killed].TakeHitAsync(new(new HitInfo(5000, 0, default)), this[killer]).ConfigureAwait(false);
        Assert.That(this[killed].IsAlive, Is.False);
    }

    private Dictionary<string, string[]> TakeLogs() => this._all.ToDictionary(x => x.Key, x => x.Value.Views.TakeLog().Where(y => !y.StartsWith("party")).ToArray());

    private void AssertLogs(params (string Name, string[] Log)[] expected)
        => Assert.That(this.TakeLogs().Where(x => x.Value.Length > 0).Select(x => $"{x.Key}: {string.Join(", ", x.Value)}"), Is.EquivalentTo(expected.Select(x => $"{x.Name}: {string.Join(", ", x.Log)}")));
}
