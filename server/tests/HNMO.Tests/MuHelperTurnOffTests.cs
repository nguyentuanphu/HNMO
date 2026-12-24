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

        public void Tick() => this._timers.ForEach(t => t.Callback(t.State));

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            this._timers.Add((callback, state));
            return new Mock<ITimer>().Object;
        }
    }
}
