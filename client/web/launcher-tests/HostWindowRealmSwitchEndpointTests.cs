// <copyright file="HostWindowRealmSwitchEndpointTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Launcher.Tests;

using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using HNMO.Interfaces;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;

/// <summary>
/// Host window v3 (H7): <c>POST /api/control/host-window/realm-enabled</c> ("Starts with HNMO") goes through the same
/// realm rules as the admin panel's Seasons page, explains refusals in EN and VI, and writes only allowed changes.
/// </summary>
[TestFixture]
[NonParallelizable]
public class HostWindowRealmSwitchEndpointTests
{
    private static readonly string Secret = Convert.ToHexString(Enumerable.Repeat((byte)0xCD, 32).ToArray()).ToLowerInvariant();

    [Test]
    public async Task RealmSwitch_RequiresHostKey_AndRejectsUnknownRealmAsync()
    {
        await WithBridgeAsync(new HostSettings { SeasonSixEnabled = true, SeasonNineEnabled = false, ArenaEnabled = false, ClassicEnabled = false }, async (anon, host, settingsPath) =>
        {
            var forbidden = await anon.PostAsJsonAsync("/api/control/host-window/realm-enabled", new { season = "s9", enabled = true });
            Assert.That(forbidden.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));

            var unknown = await host.PostAsJsonAsync("/api/control/host-window/realm-enabled", new { season = "mars", enabled = true });
            Assert.That(unknown.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            Assert.That(HostSettingsStore.TryLoad(settingsPath)!.SeasonNineEnabled, Is.False);
        });
    }

    [Test]
    public async Task RealmSwitch_RefusesWhatTheAdminPanelRefuses_WithEnAndViReasonsAsync()
    {
        await WithBridgeAsync(new HostSettings { SeasonSixEnabled = true, SeasonNineEnabled = false, ArenaEnabled = false, ClassicEnabled = false }, async (_, host, settingsPath) =>
        {
            // i324: Season 6.3 alone satisfies Arena's dependency rule, so Arena is no longer refused with
            // "arenaRequiresBoth"; on a folder not linked to HNMO Hub it is refused as a second season instead.
            var arena = await host.PostAsJsonAsync("/api/control/host-window/realm-enabled", new { season = "arena", enabled = true });
            Assert.That(arena.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
            using (var doc = JsonDocument.Parse(await arena.Content.ReadAsStringAsync()))
            {
                Assert.That(doc.RootElement.GetProperty("ok").GetBoolean(), Is.False);
                Assert.That(doc.RootElement.GetProperty("messageKey").GetString(), Is.EqualTo(SeasonAdmissionRules.HubLinkRequiredErrorKey));
                Assert.That(doc.RootElement.GetProperty("messageEn").GetString(), Is.Not.Empty);
                Assert.That(doc.RootElement.GetProperty("messageVi").GetString(), Is.Not.Empty);
            }

            Assert.That(HostSettingsStore.TryLoad(settingsPath)!.ArenaEnabled, Is.False);

            // A second season while this folder is not linked to HNMO Hub.
            var s9 = await host.PostAsJsonAsync("/api/control/host-window/realm-enabled", new { season = "s9", enabled = true });
            Assert.That(s9.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
            using (var doc = JsonDocument.Parse(await s9.Content.ReadAsStringAsync()))
            {
                Assert.That(doc.RootElement.GetProperty("messageKey").GetString(), Is.EqualTo(SeasonAdmissionRules.HubLinkRequiredErrorKey));
            }

            // The last playable season cannot be turned off.
            var s6 = await host.PostAsJsonAsync("/api/control/host-window/realm-enabled", new { season = "s6", enabled = false });
            Assert.That(s6.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
            using (var doc = JsonDocument.Parse(await s6.Content.ReadAsStringAsync()))
            {
                Assert.That(doc.RootElement.GetProperty("messageKey").GetString(), Is.EqualTo("atLeastOneSeasonRequired"));
            }

            var saved = HostSettingsStore.TryLoad(settingsPath)!;
            Assert.That(saved.SeasonSixEnabled, Is.True);
            Assert.That(saved.SeasonNineEnabled, Is.False);
            Assert.That(saved.ArenaEnabled, Is.False);
        });
    }

    [Test]
    public async Task RealmSwitch_AllowedChange_IsSavedAndReturnsSwitchesWithReasonsAsync()
    {
        await WithBridgeAsync(new HostSettings { SeasonSixEnabled = true, SeasonNineEnabled = false, ArenaEnabled = false, ClassicEnabled = true }, async (_, host, settingsPath) =>
        {
            var off = await host.PostAsJsonAsync("/api/control/host-window/realm-enabled", new { season = "classic", enabled = false });
            var text = await off.Content.ReadAsStringAsync();
            Assert.That(off.StatusCode, Is.EqualTo(HttpStatusCode.OK), text);

            var saved = HostSettingsStore.TryLoad(settingsPath)!;
            Assert.That(saved.ClassicEnabled, Is.False);
            Assert.That(saved.SeasonSixEnabled, Is.True);

            using var doc = JsonDocument.Parse(text);
            var switches = doc.RootElement.GetProperty("realmSwitches").EnumerateArray().ToList();
            Assert.That(switches.Select(s => s.GetProperty("season").GetString()), Is.EquivalentTo(new[] { "s6", "s9", "classic", "arena" }));
            var s6 = switches.Single(s => s.GetProperty("season").GetString() == "s6");
            Assert.That(s6.GetProperty("enabled").GetBoolean(), Is.True);
            Assert.That(s6.GetProperty("canToggle").GetBoolean(), Is.False, "Last playable season cannot be switched off");
            Assert.That(s6.GetProperty("reasonEn").GetString(), Is.Not.Empty);
            Assert.That(s6.GetProperty("reasonVi").GetString(), Is.Not.Empty);
        });
    }

    /// <summary>
    /// The host changes another setting in the admin panel while a season starts, and the season doesn't start: only the
    /// switch goes back, the other setting stays.
    /// </summary>
    [Test]
    public async Task ApplyAsync_SyncRefused_KeepsWhatWasSavedMeanwhileAsync()
    {
        await WithSettingsAsync(new HostSettings { SeasonSixEnabled = true, ClassicEnabled = true, WebPort = 8123 }, async (save, settingsPath) =>
        {
            var decision = await HostWindowSupport.ApplyAsync(
                settingsPath,
                "classic",
                enabled: false,
                new HNMO.Integrity.SeasonAdmissionService(save),
                () => new HashSet<string>(StringComparer.OrdinalIgnoreCase),
                seasonNineDataAvailable: true,
                _ =>
                {
                    var panel = HostSettingsStore.TryLoad(settingsPath)!;
                    panel.WebPort = 8124;
                    HostSettingsStore.Save(settingsPath, panel);
                    return Task.FromResult(new RealmActionOutcome(false, 409, "test", "Test", "Test"));
                },
                CancellationToken.None);

            Assert.That(decision.Allowed, Is.False);
            var saved = HostSettingsStore.TryLoad(settingsPath)!;
            Assert.That((saved.ClassicEnabled, saved.WebPort), Is.EqualTo((true, 8124)));
        });
    }

    /// <summary>#753 review: a sync that throws writes the old settings back and drops the cache.</summary>
    [Test]
    public async Task ApplyAsync_SyncThrows_RollsBackSettingsAndClearsCacheAsync()
    {
        await WithSettingsAsync(new HostSettings { SeasonSixEnabled = true, ClassicEnabled = true }, async (save, settingsPath) =>
        {
            var decision = await HostWindowSupport.ApplyAsync(
                settingsPath,
                "classic",
                enabled: false,
                new HNMO.Integrity.SeasonAdmissionService(save),
                () => new HashSet<string>(StringComparer.OrdinalIgnoreCase),
                seasonNineDataAvailable: true,
                _ =>
                {
                    Assert.That(HostSettingsStore.TryLoad(settingsPath)!.ClassicEnabled, Is.False, "Saved before the sync");
                    HostWindowSupport.Cached("probe", TimeSpan.FromHours(1), () => "during-sync");
                    throw new InvalidOperationException("realm program missing");
                },
                CancellationToken.None);

            Assert.That(decision.Allowed, Is.False);
            Assert.That(decision.StatusCode, Is.EqualTo(500));
            Assert.That(decision.ReasonKey, Is.EqualTo("syncFailed"));
            Assert.That(decision.ReasonVi, Does.StartWith("Không thể áp dụng thay đổi"));
            Assert.That(HostSettingsStore.TryLoad(settingsPath)!.ClassicEnabled, Is.True, "Rolled back");
            Assert.That(HostWindowSupport.Cached("probe", TimeSpan.FromHours(1), () => "fresh"), Is.EqualTo("fresh"), "Cache dropped on rollback");
        });
    }

    /// <summary>#753 review: a refused sync rolls back, drops the cache and passes the launcher's EN/VI reason on.</summary>
    [Test]
    public async Task ApplyAsync_SyncRefused_RollsBackAndKeepsReasonAsync()
    {
        await WithSettingsAsync(new HostSettings { SeasonSixEnabled = true, ClassicEnabled = true }, async (save, settingsPath) =>
        {
            var decision = await HostWindowSupport.ApplyAsync(
                settingsPath,
                "s6",
                enabled: false,
                new HNMO.Integrity.SeasonAdmissionService(save),
                () => new HashSet<string>(StringComparer.OrdinalIgnoreCase),
                seasonNineDataAvailable: true,
                _ =>
                {
                    HostWindowSupport.Cached("probe", TimeSpan.FromHours(1), () => "during-sync");
                    return Task.FromResult(new RealmActionOutcome(false, 409, "realmBusy", "Season 6.3 is busy.", "Season 6.3 đang bận."));
                },
                CancellationToken.None);

            Assert.That(decision.Allowed, Is.False);
            Assert.That(decision.StatusCode, Is.EqualTo(409));
            Assert.That(decision.ReasonKey, Is.EqualTo("realmBusy"));
            Assert.That(decision.ReasonVi, Is.EqualTo("Season 6.3 đang bận."));
            var saved = HostSettingsStore.TryLoad(settingsPath)!;
            Assert.That(saved.SeasonSixEnabled, Is.True, "Rolled back");
            Assert.That(saved.ClassicEnabled, Is.True);
            Assert.That(HostWindowSupport.Cached("probe", TimeSpan.FromHours(1), () => "fresh"), Is.EqualTo("fresh"));
        });
    }

    /// <summary>#753 review: HNMO shutting down mid-sync rolls back instead of leaving the half-made change saved.</summary>
    [Test]
    public async Task ApplyAsync_SyncCancelled_RollsBackAsync()
    {
        await WithSettingsAsync(new HostSettings { SeasonSixEnabled = true, ClassicEnabled = true }, async (save, settingsPath) =>
        {
            using var stopping = new CancellationTokenSource();
            var decision = await HostWindowSupport.ApplyAsync(
                settingsPath,
                "classic",
                enabled: false,
                new HNMO.Integrity.SeasonAdmissionService(save),
                () => new HashSet<string>(StringComparer.OrdinalIgnoreCase),
                seasonNineDataAvailable: true,
                ct =>
                {
                    stopping.Cancel();
                    ct.ThrowIfCancellationRequested();
                    return Task.FromResult(new RealmActionOutcome(true, 200, "ok", "ok", "ok"));
                },
                stopping.Token);

            Assert.That(decision.Allowed, Is.False);
            Assert.That(decision.StatusCode, Is.EqualTo(503));
            Assert.That(decision.ReasonKey, Is.EqualTo("syncCancelled"));
            Assert.That(decision.ReasonEn, Does.Contain("shutting down"));
            Assert.That(decision.ReasonVi, Does.Contain("đang tắt"));
            Assert.That(HostSettingsStore.TryLoad(settingsPath)!.ClassicEnabled, Is.True, "Rolled back");
        });
    }

    /// <summary>#753 review: the running realms are read after the switch lock is taken, not before.</summary>
    [Test]
    public async Task ApplyAsync_ReadsRunningRealmsInsideTheSwitchLockAsync()
    {
        await WithSettingsAsync(new HostSettings { SeasonSixEnabled = true, ClassicEnabled = true }, async (save, firstPath) =>
        {
            var secondPath = Path.Combine(save, "second-" + HostSettingsStore.FileName);
            HostSettingsStore.Save(secondPath, new HostSettings { SeasonSixEnabled = true, ClassicEnabled = true });
            var admission = new HNMO.Integrity.SeasonAdmissionService(save);
            var releaseFirst = new TaskCompletionSource<RealmActionOutcome>(TaskCreationOptions.RunContinuationsAsynchronously);
            var firstInSync = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var secondReadRunning = 0;

            var first = HostWindowSupport.ApplyAsync(
                firstPath,
                "classic",
                enabled: false,
                admission,
                () => new HashSet<string>(StringComparer.OrdinalIgnoreCase),
                seasonNineDataAvailable: true,
                _ =>
                {
                    firstInSync.TrySetResult();
                    return releaseFirst.Task;
                },
                CancellationToken.None);
            await firstInSync.Task.WaitAsync(TimeSpan.FromSeconds(10));

            var second = HostWindowSupport.ApplyAsync(
                secondPath,
                "classic",
                enabled: false,
                admission,
                () =>
                {
                    Interlocked.Increment(ref secondReadRunning);
                    return new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                },
                seasonNineDataAvailable: true,
                _ => Task.FromResult(new RealmActionOutcome(true, 200, "ok", "ok", "ok")),
                CancellationToken.None);

            await Task.Delay(200);
            Assert.That(Volatile.Read(ref secondReadRunning), Is.Zero, "Second change waits for the lock before reading the running realms");

            releaseFirst.SetResult(new RealmActionOutcome(true, 200, "ok", "ok", "ok"));
            Assert.That((await first.WaitAsync(TimeSpan.FromSeconds(10))).Allowed, Is.True);
            Assert.That((await second.WaitAsync(TimeSpan.FromSeconds(10))).Allowed, Is.True);
            Assert.That(Volatile.Read(ref secondReadRunning), Is.EqualTo(1));
        });
    }

    /// <summary>#753 review: Season 9 cannot be switched on when its data pack is not in the install (EN and VI reason).</summary>
    [Test]
    public void Evaluate_SeasonNineDataMissing_IsRefusedWithEnAndVi()
    {
        var current = new HostSettings { SeasonSixEnabled = true, SeasonNineEnabled = false };
        var proposed = new HostSettings { SeasonSixEnabled = true, SeasonNineEnabled = true };
        var root = Path.Combine(Path.GetTempPath(), "hnmo-s9-missing-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var decision = HostWindowSupport.Evaluate(current, proposed, new HNMO.Integrity.SeasonAdmissionService(root), new HashSet<string>(), seasonNineDataAvailable: false, isHubLinked: true, currentlyBoundPorts: null, checkPorts: false);
            Assert.That(decision.Allowed, Is.False);
            Assert.That(decision.ReasonKey, Is.EqualTo("seasonNineDataMissing"));
            Assert.That(decision.ReasonEn, Does.Contain("Data/packs/s9"));
            Assert.That(decision.ReasonVi, Does.Contain("Data/packs/s9").And.Contain("không thể bật Season 9"));
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    /// <summary>#753 review: a settings error comes back with a real Vietnamese reason, not the English one twice.</summary>
    [Test]
    public void Evaluate_SettingsInvalid_HasEnglishAndVietnameseReasons()
    {
        var current = new HostSettings { SeasonSixEnabled = true, WebPort = 18080, AdminPort = 18080 };
        var proposed = new HostSettings { SeasonSixEnabled = true, WebPort = 18080, AdminPort = 18080 };
        var root = Path.Combine(Path.GetTempPath(), "hnmo-settings-invalid-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var decision = HostWindowSupport.Evaluate(current, proposed, new HNMO.Integrity.SeasonAdmissionService(root), new HashSet<string>(), seasonNineDataAvailable: true, isHubLinked: false, currentlyBoundPorts: new HashSet<int> { 18080 }, checkPorts: true);
            Assert.That(decision.Allowed, Is.False);
            Assert.That(decision.ReasonKey, Is.EqualTo("settingsInvalid"));
            Assert.That(decision.ReasonEn, Does.Contain("Port 18080 is assigned to both"));
            Assert.That(decision.ReasonVi, Does.Contain("Cổng 18080 được gán cho cả"));
            Assert.That(decision.ReasonVi, Is.Not.EqualTo(decision.ReasonEn));
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    /// <summary>HostWindowSupport.Evaluate defers multi-season gating to admission so unlinked+ON is allowed and linked+OFF returns severalSeasonsDisabled.</summary>
    [Test]
    public void Evaluate_RespectsSeveralSeasonsSwitchViaAdmission()
    {
        var current = new HostSettings { SeasonSixEnabled = true, SeasonNineEnabled = false };
        var proposed = new HostSettings { SeasonSixEnabled = true, SeasonNineEnabled = true };

        var allowAdmission = new StubAdmission(new SeasonAdmissionDecision(true, "allowed", "All 4 seasons are unlocked.", "Đã mở khóa 4 season."));
        var allowedDecision = HostWindowSupport.Evaluate(current, proposed, allowAdmission, new HashSet<string>(), seasonNineDataAvailable: true, isHubLinked: false, currentlyBoundPorts: null, checkPorts: false);
        Assert.That(allowedDecision.Allowed, Is.True);

        var denyAdmission = new StubAdmission(new SeasonAdmissionDecision(
            false,
            SeasonAdmissionRules.SeveralSeasonsDisabledErrorKey,
            SeasonAdmissionRules.SeveralSeasonsDisabledMessageEn,
            SeasonAdmissionRules.SeveralSeasonsDisabledMessageVi));
        var deniedDecision = HostWindowSupport.Evaluate(current, proposed, denyAdmission, new HashSet<string>(), seasonNineDataAvailable: true, isHubLinked: true, currentlyBoundPorts: null, checkPorts: false);
        Assert.That(deniedDecision.Allowed, Is.False);
        Assert.That(deniedDecision.ReasonKey, Is.EqualTo(SeasonAdmissionRules.SeveralSeasonsDisabledErrorKey));
        Assert.That(deniedDecision.ReasonEn, Is.EqualTo(SeasonAdmissionRules.SeveralSeasonsDisabledMessageEn));
        Assert.That(deniedDecision.ReasonVi, Is.EqualTo(SeasonAdmissionRules.SeveralSeasonsDisabledMessageVi));
    }

    /// <summary>Classic 0.97d runs alone: with Classic on, Season 6.3 can be switched off from the host window.</summary>
    [Test]
    public async Task RealmSwitch_ClassicStandalone_AllowsTurningSeasonSixOffAsync()
    {
        await WithBridgeAsync(new HostSettings { SeasonSixEnabled = true, SeasonNineEnabled = false, ArenaEnabled = false, ClassicEnabled = true }, async (_, host, settingsPath) =>
        {
            var off = await host.PostAsJsonAsync("/api/control/host-window/realm-enabled", new { season = "s6", enabled = false });
            var text = await off.Content.ReadAsStringAsync();
            Assert.That(off.StatusCode, Is.EqualTo(HttpStatusCode.OK), text);
            var saved = HostSettingsStore.TryLoad(settingsPath)!;
            Assert.That(saved.SeasonSixEnabled, Is.False);
            Assert.That(saved.ClassicEnabled, Is.True);
        });
    }

    /// <summary>When a realm's pre-1.0.8 database probe failed (NotKnown), EvaluateSwitches returns the probe-failed EN/VI message instead of the Hub limit.</summary>
    [Test]
    public void EvaluateSwitches_WithUnknownProbeSeasons_ReturnsProbeFailedEnViInsteadOfHubLimit()
    {
        var current = new HostSettings { SeasonSixEnabled = true, SeasonNineEnabled = false, ArenaEnabled = false, ClassicEnabled = false };
        var root = Path.Combine(Path.GetTempPath(), "hnmo-switch-unknown-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var admission = new HNMO.Integrity.SeasonAdmissionService(
                root,
                linkStatusReader: () => new HostHubLinkStatus(false, null, null, [], null, "not-linked"));
            var unknown = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { HnmoSeasonInstance.SeasonNine };

            var switches = HostWindowSupport.EvaluateSwitches(current, admission, new HashSet<string>(), seasonNineDataAvailable: true, unknownProbeSeasons: unknown);
            var s9 = switches.Single(s => s.Season == HnmoSeasonInstance.SeasonNine);
            var classic = switches.Single(s => s.Season == HnmoSeasonInstance.Classic);

            Assert.Multiple(() =>
            {
                Assert.That(s9.CanToggle, Is.False);
                Assert.That(s9.ReasonKey, Is.EqualTo(SeasonAdmissionRules.GrandfatherProbeFailedErrorKey));
                Assert.That(s9.ReasonEn, Is.EqualTo(SeasonAdmissionRules.GrandfatherProbeFailedMessageEn));
                Assert.That(s9.ReasonVi, Is.EqualTo(SeasonAdmissionRules.GrandfatherProbeFailedMessageVi));
                Assert.That(s9.ReasonEn, Does.Not.Contain("Only 1 season"));

                Assert.That(classic.CanToggle, Is.False);
                Assert.That(classic.ReasonKey, Is.EqualTo(SeasonAdmissionRules.HubLinkRequiredErrorKey));
            });
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    /// <summary>
    /// The fourth program makes two of the other three restart, Season 6.3 only if the database's limit isn't known. The
    /// switch says so before. Taking one away restarts none.
    /// </summary>
    [Test]
    public void EvaluateSwitches_NamesTheSeasonsWhichRestart()
    {
        var root = Path.Combine(Path.GetTempPath(), "hnmo-switch-restarts-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var admission = new HNMO.Integrity.SeasonAdmissionService(root, linkStatusReader: () => new HostHubLinkStatus(true, null, null, [], null, "linked"));
            IReadOnlyList<string> Restarts(string off, string season, Dictionary<string, int> started, bool nineData = true, int? limit = 300)
            {
                var current = new HostSettings { SeasonSixEnabled = off != "s6", SeasonNineEnabled = off != "s9", ArenaEnabled = off != "arena", ClassicEnabled = off != "classic" };
                return HostWindowSupport.EvaluateSwitches(current, admission, started.Keys.ToHashSet(), nineData, startedForPrograms: started, maxConnections: limit).Single(s => s.Season == season).Restarts;
            }

            var four = new Dictionary<string, int> { ["s6"] = 4, ["s9"] = 4, ["arena"] = 4, ["classic"] = 4 };
            foreach (var season in four.Keys)
            {
                var others = four.Keys.Where(k => k != season).ToArray();
                var three = others.ToDictionary(k => k, _ => 3);
                Assert.That(Restarts(season, season, three), Is.EqualTo(others.Skip(1)), $"{season} on");
                Assert.That(Restarts(season, season, three, limit: null), Is.EqualTo(others), $"{season} on, limit not known");
                Assert.That(Restarts(season, season, three, limit: 350), Is.Empty, $"{season} on, room for all");
                Assert.That(Restarts(season, season, others.ToDictionary(k => k, _ => 4)), Is.Empty, $"{season} on again");
                Assert.That(Restarts("none", season, four), Is.Empty, $"{season} off");
            }

            Assert.Multiple(() =>
            {
                Assert.That(Restarts("classic", "arena", new() { ["s6"] = 3, ["s9"] = 3, ["arena"] = 3 }), Is.Empty, "three to two");
                Assert.That(Restarts("none", "classic", new() { ["s6"] = 4, ["s9"] = 4 }), Is.Empty, "two have crashed");
                Assert.That(Restarts("classic", "classic", new() { ["s6"] = 2, ["arena"] = 2 }, nineData: false), Is.Empty, "Season 9 has no data and doesn't run");
                Assert.That(Restarts("classic", "classic", []), Is.Empty, "nothing runs");
            });
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    /// <summary>#753 review: the summary's hostAccountReady is <c>false</c> when the admin panel still needs its first account.</summary>
    [Test]
    public async Task ProbeHostAccountReady_IsFalse_WhenTheAdminPanelNeedsTheFirstAccountAsync()
    {
        var save = Path.Combine(Path.GetTempPath(), "hnmo-host-account-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(save);
        try
        {
            var body = """{"databaseReady":true,"needsFirstAccount":true}""";
            using var http = new HttpClient(new FixedJsonHandler(() => body));
            var options = new LauncherOptions { HostSetupToken = Secret, SavePath = save };
            Assert.That(await HostAccountEndpoints.ProbeHostAccountReadyAsync(http, options, "http://127.0.0.1:18095", save, null, CancellationToken.None), Is.False);
            Assert.That(File.Exists(Path.Combine(save, HostAccountEndpoints.HostAccountReadyFileName)), Is.False);

            body = """{"databaseReady":true,"needsFirstAccount":false}""";
            Assert.That(await HostAccountEndpoints.ProbeHostAccountReadyAsync(http, options, "http://127.0.0.1:18095", save, null, CancellationToken.None), Is.True);
        }
        finally
        {
            Directory.Delete(save, true);
        }
    }

    [Test]
    public void Evaluate_AllowsUnlinkedWithSeveralSeasonsOn_WhenCheckPortsIsTrue()
    {
        var current = new HostSettings { SeasonSixEnabled = true, ClassicEnabled = false };
        var proposed = new HostSettings { SeasonSixEnabled = true, ClassicEnabled = true };
        var allowedDecision = new SeasonAdmissionDecision(
            true,
            "ok",
            "ok",
            "ok",
            LinkStatus: new HostHubLinkStatus(false, null, null, [], null, "Not linked"));

        var result = HostWindowSupport.Evaluate(
            current,
            proposed,
            new StubAdmission(allowedDecision),
            new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "s6" },
            seasonNineDataAvailable: true,
            isHubLinked: false,
            currentlyBoundPorts: null,
            checkPorts: true);

        Assert.That(result.Allowed, Is.True);
        Assert.That(result.StatusCode, Is.EqualTo(200));
    }

    private static async Task WithSettingsAsync(HostSettings initial, Func<string, string, Task> body)
    {
        var root = Path.Combine(Path.GetTempPath(), "hnmo-realm-apply-" + Guid.NewGuid().ToString("N"));
        var save = Path.Combine(root, "save");
        Directory.CreateDirectory(save);
        var settingsPath = Path.Combine(save, HostSettingsStore.FileName);
        HostSettingsStore.Save(settingsPath, initial);
        HostWindowSupport.ClearCache();
        try
        {
            await body(save, settingsPath);
        }
        finally
        {
            HostWindowSupport.ClearCache();
            try
            {
                Directory.Delete(root, true);
            }
            catch (IOException)
            {
            }
        }
    }

    private sealed class StubAdmission(SeasonAdmissionDecision decision) : ISeasonAdmissionService
    {
        public HostHubLinkStatus GetLinkStatus() => decision.LinkStatus ?? new HostHubLinkStatus(false, null, null, [], null, "Not linked");
        public SeasonAdmissionDecision EvaluateSave(HostSettings proposed, HostSettings? current, IReadOnlySet<string>? runningRealms = null, HostHubLinkStatus? overrideLinkStatus = null) => decision;
        public SeasonAdmissionDecision EvaluateStart(HostSettings settings, string? targetSeason = null, IReadOnlySet<string>? runningRealms = null, HostHubLinkStatus? overrideLinkStatus = null) => decision;
    }

    private sealed class FixedJsonHandler(Func<string> body) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body(), System.Text.Encoding.UTF8, "application/json") });
    }

    private static async Task WithBridgeAsync(HostSettings initial, Func<HttpClient, HttpClient, string, Task> body)
    {
        var root = Path.Combine(Path.GetTempPath(), "hnmo-realm-switch-" + Guid.NewGuid().ToString("N"));
        var save = Path.Combine(root, "save");
        Directory.CreateDirectory(save);
        var settingsPath = Path.Combine(save, HostSettingsStore.FileName);
        HostSettingsStore.Save(settingsPath, initial);
        HostWindowSupport.ClearCache();

        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddHttpClient();
        await using var app = builder.Build();
        using var http = new HttpClient();
        var options = new LauncherOptions { HostSetupToken = Secret, SavePath = save, SettingsFilePath = settingsPath };
        ControlEndpoints.Map(app, null, null, options, root, root, http, NullLogger.Instance);
        try
        {
            await app.StartAsync();
            var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
            using var anon = new HttpClient { BaseAddress = new Uri(address) };
            using var host = new HttpClient { BaseAddress = new Uri(address) };
            host.DefaultRequestHeaders.Add(HostSetupSecret.HeaderName, Secret);
            await body(anon, host, settingsPath);
        }
        finally
        {
            await app.StopAsync();
            try
            {
                Directory.Delete(root, true);
            }
            catch (IOException)
            {
            }
        }
    }
}
