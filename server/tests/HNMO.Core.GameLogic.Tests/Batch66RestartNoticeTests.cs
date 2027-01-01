// <copyright file="Batch66RestartNoticeTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using HNMO.GameLogic.ActivityLog;
using HNMO.GameLogic.Administration;

/// <summary>Tests for Topic 2 of Batch #66: restart notice classification, baseline banner, live apply, and planned countdown.</summary>
[TestFixture]
internal sealed class Batch66RestartNoticeTests
{
    /// <summary>Baseline comparison shows one deduplicated yellow banner only while startup-only settings differ, and clears on revert.</summary>
    [Test]
    public void BaselineBannerDeduplicatesPersistsAndClearsOnRevert()
    {
        var tracker = new HostRestartTracker();
        var baseline = new Dictionary<string, string?>
        {
            ["NetworkPorts"] = "44405",
            ["DatabaseHost"] = "127.0.0.1",
            ["DatabasePort"] = "5432",
            ["HostTimeZone"] = "UTC",
        };
        tracker.CaptureBaseline(baseline);

        // Live-only change must NOT show restart banner.
        var liveOnly = new Dictionary<string, string?>(baseline) { ["WindowTheme"] = "dark" };
        Assert.That(tracker.EvaluateBanner(liveOnly).ShowBanner, Is.False);

        // Multiple database fields + port collapse into ONE deduplicated warning banner.
        var changed = new Dictionary<string, string?>(baseline)
        {
            ["DatabaseHost"] = "10.0.0.2",
            ["DatabasePort"] = "5433",
            ["NetworkPorts"] = "44406",
        };
        var banner = tracker.EvaluateBanner(changed, databasePasswordChanged: true);
        Assert.Multiple(() =>
        {
            Assert.That(banner.ShowBanner, Is.True);
            Assert.That(banner.Severity, Is.EqualTo("warning"));
            Assert.That(banner.ChangedDomains, Is.EqualTo(new[] { "database", "network" }));
            Assert.That(HostRestartTracker.Classify("PublicDisplayAddress"), Is.EqualTo(HostSettingApplicability.Live));
            Assert.That(HostRestartTracker.Classify("ActiveSeasons"), Is.EqualTo(HostSettingApplicability.StartupOnly));
        });

        // Reverting back to starting values hides the banner automatically.
        Assert.That(tracker.EvaluateBanner(baseline).ShowBanner, Is.False);
    }

    /// <summary>Live apply fails closed with bilingual notice when hook is missing or fails.</summary>
    [Test]
    public void LiveApplyFailsClosedWithoutOverwritingPreviousConfig()
    {
        var activeTheme = "light";
        var missingHook = HostRestartTracker.TryApplyLive("WindowTheme", "dark", null);
        var failingHook = HostRestartTracker.TryApplyLive("WindowTheme", "dark", _ => false);
        var throwingHook = HostRestartTracker.TryApplyLive("WindowTheme", "dark", _ => throw new InvalidOperationException("boom"));
        var startupKey = HostRestartTracker.TryApplyLive("DatabaseHost", "10.0.0.2", _ => true);
        var okHook = HostRestartTracker.TryApplyLive("WindowTheme", "dark", v =>
        {
            activeTheme = v;
            return true;
        });

        Assert.Multiple(() =>
        {
            Assert.That((missingHook.Applied, missingHook.PreviousConfigRetained), Is.EqualTo((false, true)));
            Assert.That((failingHook.Applied, failingHook.PreviousConfigRetained), Is.EqualTo((false, true)));
            Assert.That((throwingHook.Applied, throwingHook.PreviousConfigRetained), Is.EqualTo((false, true)));
            Assert.That((startupKey.Applied, startupKey.PreviousConfigRetained), Is.EqualTo((false, true)));
            Assert.That((okHook.Applied, activeTheme), Is.EqualTo((true, "dark")));
            Assert.That(missingHook.MessageVi, Is.Not.Empty);
        });
    }

    /// <summary>Planned restart handles omitted notice, countdown, immediate (0), save-all, disconnect, and activity log entry.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task PlannedRestartBroadcastsSavesLogsAndDisconnectsAsync()
    {
        var log = new ActivityLogService();
        var events = new List<string>();
        var res = await HostRestartTracker.ExecutePlannedRestartSafeAsync(
            new PlannedRestartRequest(MinutesUntilRestart: 5, SaveAllPlayers: true, Reason: "patch"),
            "admin",
            () => { events.Add("save"); return new ValueTask<IReadOnlyList<string>>([]); },
            (en, _) => { events.Add($"notice:{en}"); return default; },
            () => { events.Add("disconnect"); return default; },
            requestRestartAsync: null,
            onRestartCompleted: null,
            log,
            delayAsync: (_, _) => Task.CompletedTask).ConfigureAwait(false);

        var immediateRes = await HostRestartTracker.ExecutePlannedRestartAsync(
            new PlannedRestartRequest(MinutesUntilRestart: 0, SaveAllPlayers: false, Reason: "hotfix"),
            "admin",
            () => { events.Add("save-skip"); return default; },
            (en, _) => { events.Add($"now:{en}"); return default; },
            () => { events.Add("disconnect-now"); return default; },
            log).ConfigureAwait(false);

        var silentRes = await HostRestartTracker.ExecutePlannedRestartAsync(
            new PlannedRestartRequest(MinutesUntilRestart: null, SaveAllPlayers: true, Reason: "silent"),
            "admin",
            () => { events.Add("save-silent"); return default; },
            (en, _) => { events.Add($"unexpected:{en}"); return default; },
            () => { events.Add("disconnect-silent"); return default; },
            log).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That((res.SentNotice, res.Immediate, res.SavedAllPlayers), Is.EqualTo((true, false, true)));
            Assert.That((immediateRes.SentNotice, immediateRes.Immediate, immediateRes.SavedAllPlayers), Is.EqualTo((true, true, false)));
            Assert.That((silentRes.SentNotice, silentRes.Immediate, silentRes.SavedAllPlayers), Is.EqualTo((false, false, true)));
            Assert.That(events, Does.Not.Contain("save-skip"));
            Assert.That(events.Any(e => e.StartsWith("unexpected:", StringComparison.Ordinal)), Is.False);
            Assert.That(events[1], Is.EqualTo("notice:Server will restart for maintenance in 3 minute(s)."));
            Assert.That(events[4], Is.EqualTo("save"));
            Assert.That(events[5], Is.EqualTo("disconnect"));
            Assert.That(log.Query(new ActivityLogQuery { Kind = ActivityEventKind.AdminNotice }), Has.Count.EqualTo(3));
        });
    }
}
