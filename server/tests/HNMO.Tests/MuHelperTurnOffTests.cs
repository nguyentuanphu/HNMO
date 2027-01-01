// <copyright file="MuHelperTurnOffTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Reflection;
using System.Threading;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.MuHelper;
using HNMO.GameLogic.PlayerActions.MuHelper;
using HNMO.GameLogic.Views.MuHelper;
using Moq;

/// <summary>
/// Tests for the helper when the host changes its settings while the players use it.
/// </summary>
[TestFixture]
public class MuHelperTurnOffTests
{
    /// <summary>
    /// A player can stop the running helper after the host turned the feature off, but can't start it again.
    /// </summary>
    [Test]
    public async ValueTask RunningHelperCanBeStoppedWhenTheFeatureIsOffAsync()
    {
        var (player, plugIn) = await CreatePlayerAsync(new MuHelperConfiguration { MinLevel = 0, CostPerStage = new List<int> { 1 } }).ConfigureAwait(false);
        var action = new ChangeMuHelperStateAction();
        await action.ChangeHelperStateAsync(player, MuHelperStatus.Enabled).ConfigureAwait(false);
        Assert.That(IsRunning(player), Is.True);

        plugIn.Configuration = new MuHelperConfiguration { Enabled = false, MinLevel = 0 };
        await action.ChangeHelperStateAsync(player, MuHelperStatus.Disabled).ConfigureAwait(false);

        Assert.That(IsRunning(player), Is.False);
        Mock.Get(player.ViewPlugIns.GetPlugIn<IMuHelperStatusUpdatePlugIn>()!).Verify(view => view.StopAsync(), Times.Once);

        await action.ChangeHelperStateAsync(player, MuHelperStatus.Enabled).ConfigureAwait(false);
        Assert.That(IsRunning(player), Is.False);
    }

    /// <summary>
    /// When the host turns the feature off, the running helper stops at the next payment, without taking it.
    /// </summary>
    [Test]
    public async ValueTask RunningHelperStopsWithoutPaymentWhenTheFeatureIsOffAsync()
    {
        var (player, plugIn) = await CreatePlayerAsync(new MuHelperConfiguration { MinLevel = 0, CostPerStage = new List<int> { 1 }, PayInterval = TimeSpan.FromSeconds(1) }).ConfigureAwait(false);
        var clock = new PaymentClock();
        player.MuHelper.Clock = clock;
        Assert.That(await player.MuHelper.TryStartAsync().ConfigureAwait(false), Is.True);
        var moneyAfterStart = player.Money;

        plugIn.Configuration = new MuHelperConfiguration { Enabled = false };
        clock.Tick();

        await WaitUntilStoppedAsync(player).ConfigureAwait(false);
        Assert.That(player.Money, Is.EqualTo(moneyAfterStart));
    }

    /// <summary>
    /// A helper which can't be paid any more ends completely, so that the player can start it again.
    /// </summary>
    [Test]
    public async ValueTask HelperEndsWhenTheMoneyRunsOutAsync()
    {
        var (player, _) = await CreatePlayerAsync(new MuHelperConfiguration { MinLevel = 0, CostPerStage = new List<int> { 1 } }).ConfigureAwait(false);
        var clock = new PaymentClock();
        player.MuHelper.Clock = clock;
        Assert.That(await player.MuHelper.TryStartAsync().ConfigureAwait(false), Is.True);
        player.Money = 0;
        clock.Tick();

        await WaitUntilStoppedAsync(player).ConfigureAwait(false);

        player.Money = 1000;
        Assert.That(await player.MuHelper.TryStartAsync().ConfigureAwait(false), Is.True);
        await player.MuHelper.StopAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(false);
    }

    /// <summary>
    /// A helper which costs nothing keeps running over the payments.
    /// </summary>
    [Test]
    public async ValueTask FreeHelperKeepsRunningAsync()
    {
        var (player, plugIn) = await CreatePlayerAsync(new MuHelperConfiguration { MinLevel = 0, CostPerStage = new List<int> { 0 } }).ConfigureAwait(false);
        var clock = new PaymentClock();
        player.MuHelper.Clock = clock;
        Assert.That(await player.MuHelper.TryStartAsync().ConfigureAwait(false), Is.True);
        clock.Tick();
        await Task.Delay(300).ConfigureAwait(false);
        Assert.That(IsRunning(player), Is.True);

        // The loop still works: it sees the change at the next payment.
        plugIn.Configuration = new MuHelperConfiguration { Enabled = false };
        clock.Tick();
        await WaitUntilStoppedAsync(player).ConfigureAwait(false);
        Assert.That(player.Money, Is.EqualTo(1000));
    }

    /// <summary>
    /// The current settings count at the start, also when the helper of the player was created before the change.
    /// </summary>
    [Test]
    public async ValueTask StartUsesTheCurrentSettingsAsync()
    {
        var (player, plugIn) = await CreatePlayerAsync(new MuHelperConfiguration { MinLevel = 0, CostPerStage = new List<int> { 1 } }).ConfigureAwait(false);
        var helper = player.MuHelper;
        var money = player.Money;

        plugIn.Configuration = new MuHelperConfiguration { MinLevel = 0, CostPerStage = new List<int> { 5 } };
        Assert.That(await helper.TryStartAsync().ConfigureAwait(false), Is.True);

        Assert.That(player.Money, Is.EqualTo(money - (5 * player.Level)));
        await helper.StopAsync().ConfigureAwait(false);
    }

    /// <summary>
    /// While a trade or crafting dialog is open, no fee is taken and the helper goes on; afterwards the fee is taken again.
    /// </summary>
    [Test]
    public async ValueTask TheFeeWaitsWhileTheMoneyHasABackupAsync()
    {
        var (player, _) = await CreatePlayerAsync(new MuHelperConfiguration { MinLevel = 0, CostPerStage = new List<int> { 1 }, PayInterval = TimeSpan.FromMilliseconds(100) }).ConfigureAwait(false);
        Assert.That(await player.MuHelper.TryStartAsync().ConfigureAwait(false), Is.True);
        await player.RunPersistenceExclusiveAsync(() =>
        {
            player.BackupInventory = new BackupItemStorage(player.Inventory!.ItemStorage);
            return ValueTask.CompletedTask;
        }).ConfigureAwait(false);
        var money = player.Money;

        await Task.Delay(600).ConfigureAwait(false);
        Assert.That(player.Money, Is.EqualTo(money));
        Assert.That(IsRunning(player), Is.True);

        player.BackupInventory = null;
        Assert.That(() => player.Money, Is.LessThan(money).After(10_000, 50));
        await player.MuHelper.StopAsync().ConfigureAwait(false);
        Assert.That(IsRunning(player), Is.False);
    }

    /// <summary>The helper can't be started while a trade or crafting dialog is open.</summary>
    [Test]
    public async ValueTask TheHelperDoesNotStartWhileTheMoneyHasABackupAsync()
    {
        var (player, _) = await CreatePlayerAsync(new MuHelperConfiguration { MinLevel = 0, CostPerStage = new List<int> { 1 } }).ConfigureAwait(false);
        var money = player.Money;
        player.BackupInventory = new BackupItemStorage(player.Inventory!.ItemStorage);

        Assert.That(await player.MuHelper.TryStartAsync().ConfigureAwait(false), Is.False);
        Assert.That(player.Money, Is.EqualTo(money));
    }

    /// <summary>A change of the settings right after the start doesn't change the interval of the running helper.</summary>
    [Test]
    public async ValueTask TheIntervalOfTheStartCountsAsync()
    {
        for (var i = 0; i < 20; i++)
        {
            var (player, plugIn) = await CreatePlayerAsync(new MuHelperConfiguration { MinLevel = 0, CostPerStage = new List<int> { 1 }, PayInterval = TimeSpan.FromMilliseconds(50) }).ConfigureAwait(false);
            Assert.That(await player.MuHelper.TryStartAsync().ConfigureAwait(false), Is.True);
            plugIn.Configuration = new MuHelperConfiguration { Enabled = false, PayInterval = TimeSpan.FromHours(1) };

            Assert.That(() => IsRunning(player), Is.False.After(5_000, 20));
        }
    }

    /// <summary>A helper which became free goes on.</summary>
    [Test]
    public async ValueTask AFreeHelperGoesOnAsync()
    {
        var (player, _) = await CreatePlayerAsync(new MuHelperConfiguration { MinLevel = 0, CostPerStage = new List<int> { 0 }, PayInterval = TimeSpan.FromMilliseconds(50) }).ConfigureAwait(false);
        Assert.That(await player.MuHelper.TryStartAsync().ConfigureAwait(false), Is.True);

        await Task.Delay(500).ConfigureAwait(false);
        Assert.That(IsRunning(player), Is.True);
        Assert.That(player.Money, Is.EqualTo(1000));
        await player.MuHelper.StopAsync().ConfigureAwait(false);
    }

    /// <summary>A helper whose fee can't be paid any more stops and tells the client.</summary>
    [Test]
    public async ValueTask TheHelperStopsWhenTheFeeCannotBePaidAsync()
    {
        var (player, _) = await CreatePlayerAsync(new MuHelperConfiguration { MinLevel = 0, CostPerStage = new List<int> { 1 }, PayInterval = TimeSpan.FromMilliseconds(100) }).ConfigureAwait(false);
        Assert.That(await player.MuHelper.TryStartAsync().ConfigureAwait(false), Is.True);
        player.Money = 0;

        Assert.That(() => IsRunning(player), Is.False.After(5_000, 50));
        Mock.Get(player.ViewPlugIns.GetPlugIn<IMuHelperStatusUpdatePlugIn>()!).Verify(view => view.StopAsync(), Times.Once);
    }

    /// <summary>
    /// The helper is started and stopped by requests which hold the player's lock: the running helper waits for that lock
    /// like anyone else, and a stop doesn't wait for a payment which waits for the lock.
    /// </summary>
    [Test]
    public async ValueTask TheFeeRespectsTheLockOfThePlayerAsync()
    {
        var (player, _) = await CreatePlayerAsync(new MuHelperConfiguration { MinLevel = 0, CostPerStage = new List<int> { 1 }, PayInterval = TimeSpan.FromMilliseconds(100) }).ConfigureAwait(false);
        await player.RunPersistenceExclusiveAsync(async () =>
        {
            Assert.That(await player.MuHelper.TryStartAsync().ConfigureAwait(false), Is.True);
            var money = player.Money;
            await Task.Delay(500).ConfigureAwait(false);
            Assert.That(player.Money, Is.EqualTo(money), "the lock is held");
            await player.MuHelper.StopAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
        }).ConfigureAwait(false);
        Assert.That(IsRunning(player), Is.False);
    }

    /// <summary>Row 132: ZenPerMinute charges via TryRemoveMoney and stops with one chat line when money runs out.</summary>
    [Test]
    public async ValueTask ZenPerMinute_ChargesAndStopsWithChatLineWhenOutOfMoneyAsync()
    {
        MuHelper.ResetDailyUsageForTests();
        var config = new MuHelperConfiguration
        {
            MinLevel = 0,
            CostPerStage = [],
            PayInterval = TimeSpan.FromMinutes(1),
            ZenPerMinute = 200,
        };
        var (player, _) = await CreatePlayerAsync(config).ConfigureAwait(false);
        player.Money = 350;
        var clock = new PaymentClock();
        player.MuHelper.Clock = clock;

        Assert.That(await player.MuHelper.TryStartAsync().ConfigureAwait(false), Is.True);
        Assert.That(player.Money, Is.EqualTo(150));

        clock.Tick();
        await WaitUntilStoppedAsync(player).ConfigureAwait(false);
        Assert.That(player.Money, Is.EqualTo(150));

        Mock.Get(player.ViewPlugIns.GetPlugIn<HNMO.GameLogic.Views.IShowMessagePlugIn>()!)
            .Verify(v => v.ShowMessageAsync(It.Is<string>(m => m.Contains("not enough Zen", StringComparison.OrdinalIgnoreCase)), HNMO.Interfaces.MessageType.BlueNormal), Times.Once);
    }

    /// <summary>Row 132: DailyHoursLimit stops with a chat line when reached and refuses restart on the same day.</summary>
    [Test]
    public async ValueTask DailyHoursLimit_StopsAndRefusesRestartSameDayAsync()
    {
        MuHelper.ResetDailyUsageForTests();
        var config = new MuHelperConfiguration
        {
            MinLevel = 0,
            CostPerStage = [0],
            PayInterval = TimeSpan.FromMinutes(30),
            DailyHoursLimit = 1.0,
        };
        var (player, _) = await CreatePlayerAsync(config).ConfigureAwait(false);
        var clock = new PaymentClock();
        player.MuHelper.Clock = clock;

        Assert.That(await player.MuHelper.TryStartAsync().ConfigureAwait(false), Is.True);
        clock.Advance(TimeSpan.FromMinutes(30));
        clock.Tick();
        await Task.Delay(100).ConfigureAwait(false);
        Assert.That(IsRunning(player), Is.True);

        clock.Advance(TimeSpan.FromMinutes(30));
        clock.Tick();
        await WaitUntilStoppedAsync(player).ConfigureAwait(false);

        Assert.That(await player.MuHelper.TryStartAsync().ConfigureAwait(false), Is.False);
        Mock.Get(player.ViewPlugIns.GetPlugIn<HNMO.GameLogic.Views.IShowMessagePlugIn>()!)
            .Verify(v => v.ShowMessageAsync(It.Is<string>(m => m.Contains("time limit", StringComparison.OrdinalIgnoreCase)), HNMO.Interfaces.MessageType.BlueNormal), Times.Exactly(2));
    }

    /// <summary>Row 132: AllowedMapNumbers blocks disallowed maps at start and stops if the character moves to one.</summary>
    [Test]
    public async ValueTask AllowedMapNumbers_BlocksDisallowedMapAtStartAndStopsOnTickAsync()
    {
        MuHelper.ResetDailyUsageForTests();
        var config = new MuHelperConfiguration
        {
            MinLevel = 0,
            CostPerStage = [0],
            PayInterval = TimeSpan.FromMinutes(1),
            AllowedMapNumbers = [2],
        };
        var (player, _) = await CreatePlayerAsync(config).ConfigureAwait(false);
        var clock = new PaymentClock();
        player.MuHelper.Clock = clock;

        // Player starts on map 0 (Lorencia), which is not in [2].
        Assert.That(await player.MuHelper.TryStartAsync().ConfigureAwait(false), Is.False);

        // Allow map 0, start, then disallow map 0 to simulate moving onto a disallowed map.
        config.AllowedMapNumbers = [0];
        Assert.That(await player.MuHelper.TryStartAsync().ConfigureAwait(false), Is.True);

        config.AllowedMapNumbers = [2];
        clock.Tick();
        await WaitUntilStoppedAsync(player).ConfigureAwait(false);

        Mock.Get(player.ViewPlugIns.GetPlugIn<HNMO.GameLogic.Views.IShowMessagePlugIn>()!)
            .Verify(v => v.ShowMessageAsync(It.Is<string>(m => m.Contains("map", StringComparison.OrdinalIgnoreCase)), HNMO.Interfaces.MessageType.BlueNormal), Times.Exactly(2));
    }

    private static async ValueTask<(Player Player, MuHelperFeaturePlugIn PlugIn)> CreatePlayerAsync(MuHelperConfiguration configuration)
    {
        var gameContext = GameContextTestHelper.CreateGameContext();
        var plugIn = gameContext.FeaturePlugIns.GetPlugIn<MuHelperFeaturePlugIn>()!;
        plugIn.Configuration = configuration;
        var player = await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);
        player.Attributes![Stats.Level] = 10;
        player.Money = 1000;
        return (player, plugIn);
    }

    private static bool IsRunning(Player player)
        => typeof(MuHelper).GetField("_runTask", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(player.MuHelper) is not null;

    /// <summary>
    /// Waits without blocking a thread. The time of the payment comes from the test, so the limit only ends a test which hangs.
    /// </summary>
    private static async Task WaitUntilStoppedAsync(Player player)
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromMinutes(1));
        while (IsRunning(player))
        {
            Assert.That(limit.IsCancellationRequested, Is.False, "The helper still runs.");
            await Task.Delay(10).ConfigureAwait(false);
        }
    }

    /// <summary>A clock whose timers only run when the test says so.</summary>
    private sealed class PaymentClock : TimeProvider
    {
        private readonly List<(TimerCallback Callback, object? State)> _timers = [];
        private DateTimeOffset _utcNow = new(2026, 12, 1, 10, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => this._utcNow;

        public void Advance(TimeSpan duration) => this._utcNow = this._utcNow.Add(duration);

        public void Tick() => this._timers.ForEach(t => t.Callback(t.State));

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            this._timers.Add((callback, state));
            return new Mock<ITimer>().Object;
        }
    }
}
