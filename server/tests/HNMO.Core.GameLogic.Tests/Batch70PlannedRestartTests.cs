// <copyright file="Batch70PlannedRestartTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using HNMO.GameLogic.ActivityLog;
using HNMO.GameLogic.Administration;

/// <summary>Tests Batch #70 Point 2: planned restart countdown waits, notices, cancel, save-failure hold, banner persistence, and original field names.</summary>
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
            log,
            delayAsync: (_, _) => Task.CompletedTask).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(res.AbortedForSaveFailure, Is.True);
            Assert.That(res.FailedPlayers, Is.EqualTo(new[] { "Alice", "Bob" }));
            Assert.That((disconnected, restarted, cleared), Is.EqualTo((false, false, false)));
            Assert.That(log.Query(new ActivityLogQuery { Kind = ActivityEventKind.AdminNotice }).Single().Details, Does.Contain("Alice, Bob"));
        });
    }

    /// <summary>Requesting a stop disconnects players and triggers restart WITHOUT clearing the restart banner; only a new process clears it.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task CleanSaveDisconnectsAndRestartsWithoutClearingBannerAsync()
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
            onRestartCompleted: null).ConfigureAwait(false);

        var newProcessTracker = new HostRestartTracker();
        newProcessTracker.CaptureBaseline(updated);

        Assert.Multiple(() =>
        {
            Assert.That((res.AbortedForSaveFailure, res.RestartRequested, res.BannerCleared, res.Cancelled, restarted), Is.EqualTo((false, true, false, false, true)));
            Assert.That(res.NoticeEn, Does.Contain("restarting now"));
            Assert.That(res.NoticeVi, Does.Contain("khởi động lại ngay"));
            Assert.That(tracker.EvaluateBanner(updated).ShowBanner, Is.True);
            Assert.That(newProcessTracker.EvaluateBanner(updated).ShowBanner, Is.False);
        });
    }

    /// <summary>A 10-minute countdown waits for each interval and broadcasts repeat notices at 5 min, 3 min, 1 min, and 30 s.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task CountdownWaitsAndRepeatsNoticesAt5m3m1m30sAsync()
    {
        var waits = new List<TimeSpan>();
        var notices = new List<string>();
        var events = new List<string>();

        var res = await HostRestartTracker.ExecutePlannedRestartSafeAsync(
            new PlannedRestartRequest(MinutesUntilRestart: 10, SaveAllPlayers: true, Reason: "maintenance"),
            "admin",
            () => { events.Add("save"); return new ValueTask<IReadOnlyList<string>>([]); },
            (en, _) => { notices.Add(en); return default; },
            () => { events.Add("disconnect"); return default; },
            () => { events.Add("restart"); return default; },
            onRestartCompleted: null,
            activityLog: null,
            delayAsync: (span, _) => { waits.Add(span); return Task.CompletedTask; }).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(waits, Is.EqualTo(new[]
            {
                TimeSpan.FromSeconds(300),
                TimeSpan.FromSeconds(120),
                TimeSpan.FromSeconds(120),
                TimeSpan.FromSeconds(30),
                TimeSpan.FromSeconds(30),
            }));
            Assert.That(notices, Is.EqualTo(new[]
            {
                "Server will restart for maintenance in 10 minute(s).",
                "Server will restart for maintenance in 5 minute(s).",
                "Server will restart for maintenance in 3 minute(s).",
                "Server will restart for maintenance in 1 minute(s).",
                "Server will restart for maintenance in 30 seconds.",
            }));
            Assert.That(events, Is.EqualTo(new[] { "save", "disconnect", "restart" }));
            Assert.That((res.SentNotice, res.Immediate, res.Cancelled, res.RestartRequested, res.BannerCleared), Is.EqualTo((true, false, false, true, false)));
        });
    }

    /// <summary>Cancelling an active planned restart during the countdown broadcasts cancellation and never saves, disconnects, or stops.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task CancelDuringCountdownAbortsWithoutSavingOrStoppingAsync()
    {
        var tracker = new HostRestartTracker();
        var log = new ActivityLogService();
        Assert.That(tracker.TryBeginPlannedRestart(out var cts), Is.True);
        var notices = new List<string>();
        var saved = false;
        var disconnected = false;
        var restarted = false;

        try
        {
            var res = await HostRestartTracker.ExecutePlannedRestartSafeAsync(
                new PlannedRestartRequest(MinutesUntilRestart: 5, SaveAllPlayers: true, Reason: "patch"),
                "admin",
                () => { saved = true; return new ValueTask<IReadOnlyList<string>>([]); },
                (en, _) => { notices.Add(en); return default; },
                () => { disconnected = true; return default; },
                () => { restarted = true; return default; },
                onRestartCompleted: null,
                log,
                delayAsync: (span, ct) =>
                {
                    if (notices.Count == 2)
                    {
                        Assert.That(tracker.CancelPlannedRestart(), Is.True);
                    }

                    ct.ThrowIfCancellationRequested();
                    return Task.CompletedTask;
                },
                cancellationToken: cts!.Token).ConfigureAwait(false);

            Assert.Multiple(() =>
            {
                Assert.That(res.Cancelled, Is.True);
                Assert.That(res.RestartRequested, Is.False);
                Assert.That((saved, disconnected, restarted), Is.EqualTo((false, false, false)));
                Assert.That(res.NoticeEn, Does.Contain("cancelled"));
                Assert.That(res.NoticeVi, Does.Contain("hủy"));
                Assert.That(notices[^1], Is.EqualTo(res.NoticeEn));
                Assert.That(log.Query(new ActivityLogQuery { Kind = ActivityEventKind.AdminNotice }).Single().ItemSummary, Is.EqualTo("PlannedRestartCancelled"));
            });
        }
        finally
        {
            tracker.EndPlannedRestart(cts!);
        }
    }
}
