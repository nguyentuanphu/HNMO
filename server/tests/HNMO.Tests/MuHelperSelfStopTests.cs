// <copyright file="MuHelperSelfStopTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Reflection;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.MuHelper;

/// <summary>
/// Tests for the helper which stops itself in its own pay loop, because the player can't pay any more.
/// </summary>
[TestFixture]
public class MuHelperSelfStopTests
{
    /// <summary>
    /// The helper doesn't wait for itself: a later stop (of the player or of the logout) returns, and it can be started again.
    /// </summary>
    [Test]
    public async Task HelperWhichStoppedItselfCanBeStoppedAndStartedAgainAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var helper = player.MuHelper;
        var configuration = (MuHelperConfiguration)typeof(MuHelper)
            .GetField("_configuration", BindingFlags.Instance | BindingFlags.NonPublic)!
            .GetValue(helper)!;
        var runTask = typeof(MuHelper).GetField("_runTask", BindingFlags.Instance | BindingFlags.NonPublic)!;
        player.Attributes![Stats.Level] = 10;
        configuration.CostPerStage = new List<int> { 1 };
        player.Money = player.Level; // enough for the start, but not for the next interval
        configuration.PayInterval = TimeSpan.FromMilliseconds(20);
        configuration.MinLevel = 0;

        Assert.That(await helper.TryStartAsync().ConfigureAwait(false), Is.True);
        var loop = (Task?)runTask.GetValue(helper);
        if (loop is not null)
        {
            await loop.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
        }

        await helper.StopAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);

        configuration.PayInterval = TimeSpan.FromMinutes(5);
        player.Money = player.Level;
        Assert.That(await helper.TryStartAsync().ConfigureAwait(false), Is.True);
        await helper.StopAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
    }

    /// <summary>
    /// The host can make the helper free, with an empty cost list or with a cost of 0: it keeps running after the pay interval.
    /// </summary>
    /// <param name="withEmptyList">Whether the cost list is empty instead of having a 0.</param>
    [TestCase(true)]
    [TestCase(false)]
    public async Task FreeHelperKeepsRunningAsync(bool withEmptyList)
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var helper = player.MuHelper;
        var configuration = (MuHelperConfiguration)typeof(MuHelper)
            .GetField("_configuration", BindingFlags.Instance | BindingFlags.NonPublic)!
            .GetValue(helper)!;
        var runTask = typeof(MuHelper).GetField("_runTask", BindingFlags.Instance | BindingFlags.NonPublic)!;
        configuration.CostPerStage = withEmptyList ? new List<int>() : new List<int> { 0 };
        configuration.PayInterval = TimeSpan.FromMilliseconds(20);
        configuration.MinLevel = 0;
        var money = player.Money;

        Assert.That(await helper.TryStartAsync().ConfigureAwait(false), Is.True);
        await Task.Delay(TimeSpan.FromMilliseconds(500)).ConfigureAwait(false);

        Assert.That(runTask.GetValue(helper), Is.InstanceOf<Task>().With.Property(nameof(Task.IsCompleted)).False);
        Assert.That(player.Money, Is.EqualTo(money));
        await helper.StopAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
    }
}
