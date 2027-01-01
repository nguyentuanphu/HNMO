// <copyright file="Batch70PlannedRestartTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using HNMO.GameLogic.ActivityLog;
using HNMO.GameLogic.Administration;

/// <summary>Tests Batch #70 Point 2: planned restart holds when any player save fails and clears banner on clean restart.</summary>
[TestFixture]
internal sealed class Batch70PlannedRestartTests
{
    /// <summary>When one player fails to save, restart waits without disconnecting, logs held notice, and tells the host who failed.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task SaveFailureHoldsRestartAndReportsWhoFailedAsync()
    {
        var log = new ActivityLogService();
        var disconnected = false;
        var restarted = false;
        var cleared = false;

        var res = await HostRestartTracker.ExecutePlannedRestartSafeAsync(
            new PlannedRestartRequest(MinutesUntilRestart: 5, SaveAllPlayers: true, Reason: "update"),
            "admin",
            () => new ValueTask<IReadOnlyList<string>>(["Alice", "Bob"]),
            (_, _) => default,
            () => { disconnected = true; return default; },
            () => { restarted = true; return default; },
            () => cleared = true,
            log).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(res.AbortedForSaveFailure, Is.True);
            Assert.That(res.FailedPlayers, Is.EqualTo(new[] { "Alice", "Bob" }));
            Assert.That((disconnected, restarted, cleared), Is.EqualTo((false, false, false)));
            Assert.That(log.Query(new ActivityLogQuery { Kind = ActivityEventKind.AdminNotice }).Single().Details, Does.Contain("Alice, Bob"));
        });
    }

    /// <summary>When every player saves cleanly, players disconnect, restart triggers, and restart banner clears.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task CleanSaveDisconnectsRestartsAndClearsBannerAsync()
    {
        var tracker = new HostRestartTracker();
        var initial = new Dictionary<string, string?> { ["DatabaseHost"] = "127.0.0.1" };
        var updated = new Dictionary<string, string?> { ["DatabaseHost"] = "10.0.0.9" };
        tracker.CaptureBaseline(initial);
        Assert.That(tracker.EvaluateBanner(updated).ShowBanner, Is.True);

        var restarted = false;
        var res = await HostRestartTracker.ExecutePlannedRestartSafeAsync(
            new PlannedRestartRequest(MinutesUntilRestart: 0, SaveAllPlayers: true, Reason: "update"),
            "admin",
            () => new ValueTask<IReadOnlyList<string>>([]),
            (_, _) => default,
            () => default,
            () => { restarted = true; return default; },
            () => tracker.ResetBaseline(updated)).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That((res.AbortedForSaveFailure, res.RestartRequested, res.BannerCleared, restarted), Is.EqualTo((false, true, true, true)));
            Assert.That(tracker.EvaluateBanner(updated).ShowBanner, Is.False);
        });
    }
}
