// <copyright file="MuHelperSelfStopTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Reflection;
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
        configuration.CostPerStage = new List<int>();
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
        Assert.That(await helper.TryStartAsync().ConfigureAwait(false), Is.True);
        await helper.StopAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
    }
}
