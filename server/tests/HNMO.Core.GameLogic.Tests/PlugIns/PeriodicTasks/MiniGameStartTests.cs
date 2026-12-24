// <copyright file="MiniGameStartTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.PlugIns.PeriodicTasks;

using HNMO.DataModel.Configuration;
using HNMO.GameLogic.MiniGames;
using HNMO.GameLogic.PlugIns.PeriodicTasks;
using HNMO.GameLogic.Tests.Players;
using HNMO.GameLogic.Tests.World;

/// <summary>Tests for opening mini games by the timetable. The clock begins at midnight.</summary>
[TestFixture]
internal class MiniGameStartTests : MiniGameRunTestBase
{
    private DevilSquareStartPlugIn _start = null!;
    private MiniGameDefinition _definition = null!;

    /// <summary>Makes a devil square.</summary>
    [SetUp]
    public void SetUpStart()
    {
        this._start = new() { Configuration = DevilSquareStartConfiguration.Default };
        this._start.Configuration.EntranceOpenedMessage = "open {0}";
        this._start.Configuration.EntranceClosedMessage = "closed";
        this._definition = this.Define(MiniGameType.DevilSquare, x => (x.MapCreationPolicy, x.EnterDuration) = (MiniGameMapCreationPolicy.Shared, TimeSpan.FromMinutes(3)));
        this.World.Configuration.MiniGameDefinitions.Add(this._definition);
        this.Game.ServerTimeZone = TimeZoneInfo.Utc;
    }

    /// <summary>It opens in time, everybody hears of each minute, and after its duration it waits for the next time.</summary>
    [Test]
    public async Task CourseAsync()
    {
        var views = (PlayerViews)(await this.EnterAsync().ConfigureAwait(false)).ViewPlugIns;
        views.TakeLog();
        await this.TickAsync().ConfigureAwait(false);
        Assert.That((this._start.IsEventActive(this.Game), Golden(views)), Is.EqualTo((false, string.Empty)));
        await this.TickAsync().ConfigureAwait(false);
        var game = (HostedMiniGame)(await this._start.GetMiniGameContextAsync(this.Game, this._definition).ConfigureAwait(false))!;
        Assert.That((game, this._start.IsEventActive(this.Game), Golden(views)), Is.EqualTo((this.Game.MiniGames.TryGetRunningMiniGame(this._definition, null), true, "open 3")));
        Assert.That(await this._start.GetDurationUntilNextStartAsync(this.Game, this._definition).ConfigureAwait(false), Is.EqualTo(TimeSpan.Zero));

        await this.UntilWaitingAsync(Minute).ConfigureAwait(false);
        this.World.Clock.Advance(Minute - 1);
        await this.TickAsync().ConfigureAwait(false);
        Assert.That(Golden(views), Is.Empty);
        this.World.Clock.Advance(1);
        await this.TickAsync().ConfigureAwait(false);
        await this.TickAsync().ConfigureAwait(false);
        Assert.That(Golden(views), Is.EqualTo("open 2"));
        await this.PassAsync(Minute).ConfigureAwait(false);
        await this.TickAsync().ConfigureAwait(false);
        Assert.That(Golden(views), Is.EqualTo("open 1"));
        await this.PassAsync(Minute).ConfigureAwait(false);
        await this.UntilAsync(() => this.Game.MiniGames.Maps.Count == 0).ConfigureAwait(false);
        await this.TickAsync().ConfigureAwait(false);
        await this.TickAsync().ConfigureAwait(false);
        Assert.That(Golden(views), Is.EqualTo("closed"));
        Assert.That(await this._start.GetDurationUntilNextStartAsync(this.Game, this._definition).ConfigureAwait(false), Is.EqualTo(TimeSpan.FromMinutes(237)));

        this.World.Clock.Advance(237 * Minute);
        foreach (var isActive in new[] { false, false, true })
        {
            await this.TickAsync().ConfigureAwait(false);
            Assert.That(this._start.IsEventActive(this.Game), Is.EqualTo(isActive));
        }
    }

    /// <summary>A forced start doesn't need the timetable, but it is lost while a game is running or while the server is left out.</summary>
    [Test]
    public async Task ForceAsync()
    {
        this.World.Clock.Advance(Minute);
        await this.TickAsync().ConfigureAwait(false);
        await this.TickAsync().ConfigureAwait(false);
        Assert.That(this._start.IsEventActive(this.Game), Is.False);
        this._start.ForceStart();
        await this.TickAsync().ConfigureAwait(false);
        await this.TickAsync().ConfigureAwait(false);
        var game = this.Game.MiniGames.TryGetRunningMiniGame(this._definition, null);
        Assert.That(game, Is.Not.Null);
        this._start.ForceStart();
        for (var i = 0; i < 4; i++)
        {
            await this.TickAsync().ConfigureAwait(false);
        }

        Assert.That(this.Game.MiniGames.TryGetRunningMiniGame(this._definition, null), Is.SameAs(game));
        await this._start.DisposeRunningGamesAsync(this.Game).ConfigureAwait(false);
        Assert.That((game!.State, this._start.IsEventActive(this.Game)), Is.EqualTo((MiniGameState.Disposed, false)));
        await this.TickAsync().ConfigureAwait(false);
        await this.TickAsync().ConfigureAwait(false);
        Assert.That(this._start.IsEventActive(this.Game), Is.False);
        this._start.ForceStart();
        await this.TickAsync().ConfigureAwait(false);
        await this.TickAsync().ConfigureAwait(false);
        Assert.That(this._start.IsEventActive(this.Game), Is.True);
    }

    /// <summary>With a delay the task waits before it begins.</summary>
    [Test]
    public async Task DelayAsync()
    {
        this._start.Configuration!.PreStartMessageDelay = TimeSpan.FromSeconds(3);
        await this.TickAsync().ConfigureAwait(false);
        this.World.Clock.Advance(2_999);
        await this.TickAsync().ConfigureAwait(false);
        Assert.That(this._start.IsEventActive(this.Game), Is.False);
        this.World.Clock.Advance(1);
        await this.TickAsync().ConfigureAwait(false);
        Assert.That(this._start.IsEventActive(this.Game), Is.True);
    }

    /// <summary>A start which was forced on a server that is left out doesn't come later.</summary>
    [Test]
    public async Task ForceOnOtherServerAsync()
    {
        var start = new LimitedStart { Configuration = this._start.Configuration };
        this.World.Clock.Advance(Minute);
        await start.ExecuteTaskAsync(this.Game).ConfigureAwait(false);
        start.ForceStart();
        foreach (var isLeftOut in new[] { true, false, false })
        {
            start.IsLeftOut = isLeftOut;
            await start.ExecuteTaskAsync(this.Game).ConfigureAwait(false);
        }

        Assert.That(start.IsEventActive(this.Game), Is.False);
        start.ForceStart();
        foreach (var isLeftOut in new[] { false, true })
        {
            // What has begun goes on.
            start.IsLeftOut = isLeftOut;
            await start.ExecuteTaskAsync(this.Game).ConfigureAwait(false);
        }

        Assert.That(start.IsEventActive(this.Game), Is.True);
    }

    /// <summary>The next start closes a game which has ended, sends its players back and opens a new one.</summary>
    [Test]
    public async Task ReplaceEndedAsync()
    {
        this._definition.EnterDuration = TimeSpan.FromMinutes(1);
        this._start.ForceStart();
        await this.TickAsync().ConfigureAwait(false);
        await this.TickAsync().ConfigureAwait(false);
        var (player, _, game) = await this.JoinAsync(this._definition).ConfigureAwait(false);
        await this.BeginAsync(game).ConfigureAwait(false);
        game.FinishEvent();
        await this.UntilAsync(() => game.State == MiniGameState.Ended).ConfigureAwait(false);
        await this.TickAsync().ConfigureAwait(false);
        this.World.Clock.Shift += TimeSpan.FromHours(1);
        await this.TickAsync().ConfigureAwait(false);
        Assert.That(this.Game.MiniGames.TryGetRunningMiniGame(this._definition, null), Is.SameAs(game));
        this._start.ForceStart();
        await this.TickAsync().ConfigureAwait(false);
        await this.TickAsync().ConfigureAwait(false);
        var next = this.Game.MiniGames.TryGetRunningMiniGame(this._definition, null);
        Assert.That((game.State, next?.State, player.CurrentMiniGame), Is.EqualTo((MiniGameState.Disposed, (MiniGameState?)MiniGameState.Open, (MiniGameContext?)null)));
        Assert.That(player.CurrentMap, Is.Not.SameAs(game.Map));
    }

    /// <summary>The first message names the whole minutes. An entrance which is open for less than a minute is only announced when it closes.</summary>
    [TestCase("open 2|open 1|closed", 60, 60, 30)]
    [TestCase("closed", 40)]
    public async Task AnnouncedMinutesAsync(string expected, params int[] steps)
    {
        this._definition.EnterDuration = TimeSpan.FromSeconds(steps.Sum());
        var views = (PlayerViews)(await this.EnterAsync().ConfigureAwait(false)).ViewPlugIns;
        views.TakeLog();
        this._start.ForceStart();
        await this.TickAsync().ConfigureAwait(false);
        await this.TickAsync().ConfigureAwait(false);
        var log = new List<string> { Golden(views) };
        foreach (var step in steps)
        {
            await this.PassAsync(step * 1000).ConfigureAwait(false);
            if (step == steps[^1])
            {
                await this.UntilAsync(() => this.Game.MiniGames.GetRunningMiniGames(MiniGameType.DevilSquare).All(x => x.State != MiniGameState.Open)).ConfigureAwait(false);
            }

            await this.TickAsync().ConfigureAwait(false);
            await this.TickAsync().ConfigureAwait(false);
            log.Add(Golden(views));
        }

        Assert.That(string.Join('|', log.Where(x => x.Length > 0)), Is.EqualTo(expected));
    }

    /// <summary>Only games for everybody open, which are switched on and part of the realm.</summary>
    [TestCase(true, MiniGameMapCreationPolicy.Shared, 1, true)]
    [TestCase(false, MiniGameMapCreationPolicy.Shared, 1, false)]
    [TestCase(true, MiniGameMapCreationPolicy.OnePerParty, 1, false)]
    [TestCase(true, MiniGameMapCreationPolicy.Shared, 5, false)]
    public async Task WhichGamesAsync(bool isActive, MiniGameMapCreationPolicy policy, int level, bool isOpen)
    {
        await this.Game.DisposeAsync().ConfigureAwait(false);
        this.Game = this.Create(realm: RealmKind.Classic);
        this.Game.ServerTimeZone = TimeZoneInfo.Utc;
        (this._definition.IsActive, this._definition.MapCreationPolicy, this._definition.GameLevel) = (isActive, policy, (byte)level);
        await this.TickAsync().ConfigureAwait(false);
        await this.TickAsync().ConfigureAwait(false);
        Assert.That(this.Game.MiniGames.Maps, Has.Count.EqualTo(isOpen ? 1 : 0));
    }

    /// <summary>The settings can leave servers out. The number of the test server is 3.</summary>
    [TestCase("", true)]
    [TestCase("3 4", true)]
    [TestCase("4", false)]
    public async Task ServersAsync(string allowed, bool isEnabled)
    {
        this._start.Configuration!.AllowedServerIds = Parse(allowed);
        Assert.That((this._start.IsEnabledOn(this.World), this._start.IsEnabledOn(this.Game)), Is.EqualTo((isEnabled, true)));
        Assert.That(await this._start.GetDurationUntilNextStartAsync(this.World, this._definition).ConfigureAwait(false) is not null, Is.EqualTo(isEnabled));

        static List<byte> Parse(string text) => [.. text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(byte.Parse)];
    }

    /// <summary>Each start has its type.</summary>
    [Test]
    public void Keys()
    {
        IPeriodicMiniGameStartPlugIn[] all = [new BloodCastleStartPlugIn(), new DevilSquareStartPlugIn(), new ChaosCastleStartPlugIn(), new IllusionTempleStartPlugIn()];
        Assert.That(all.Select(x => x.Key), Is.EqualTo(new[] { MiniGameType.BloodCastle, MiniGameType.DevilSquare, MiniGameType.ChaosCastle, MiniGameType.IllusionTemple }));
        Assert.That(all.All(x => x.GetNextStartUtc(DateTime.UtcNow, TimeZoneInfo.Utc) is not null), Is.True);
    }

    private static string Golden(PlayerViews views)
        => string.Join('|', views.TakeLog().Where(x => x.StartsWith("GoldenCenter: ", StringComparison.Ordinal)).Select(x => x["GoldenCenter: ".Length..]));

    private ValueTask TickAsync() => this._start.ExecuteTaskAsync(this.Game);

    /// <summary>The test server isn't a whole game, so the test says when it's left out.</summary>
    private sealed class LimitedStart : DevilSquareStartPlugIn
    {
        public bool IsLeftOut { get; set; }

        public override bool IsEnabledOn(IGameContext gameContext) => !this.IsLeftOut && base.IsEnabledOn(gameContext);
    }
}
