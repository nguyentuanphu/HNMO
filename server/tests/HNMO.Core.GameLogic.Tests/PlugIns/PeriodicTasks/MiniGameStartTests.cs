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

    /// <summary>A forced start doesn't need the timetable, but it waits for the end of the last game.</summary>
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
    [TestCase("", "", true)]
    [TestCase("3 4", "", true)]
    [TestCase("4", "", false)]
    [TestCase("", "3", false)]
    [TestCase("", "4", true)]
    [TestCase("3", "3", false)]
    public async Task ServersAsync(string allowed, string excluded, bool isEnabled)
    {
        this._start.Configuration!.AllowedServerIds = Parse(allowed);
        this._start.Configuration.ExcludedServerIds = Parse(excluded);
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
}
