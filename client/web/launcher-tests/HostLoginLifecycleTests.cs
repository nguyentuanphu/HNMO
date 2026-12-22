// <copyright file="HostLoginLifecycleTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Launcher.Tests;

using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using HNMO.Integrity;
using HNMO.Interfaces;
using HNMO.Security.Core;
using NUnit.Framework;

/// <summary>
/// The host sign-in renewal in the launcher, with real (fake realm) processes: restricted starts one realm, the start lock
/// refuses starts and restarts but keeps running realms and the admin panel, and the sign-in opens what waited.
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class HostLoginLifecycleTests
{
    private HostLoginState _state;

    /// <summary>A state for every save folder of this fixture.</summary>
    [SetUp]
    public void SetUp()
    {
        this._state = HostLoginState.Active;
        HostLoginRenewalStore.OverrideForTests = _ => new HostLoginStatus(this._state, true, 45, HostLoginDays.Default);
    }

    /// <summary>Restores.</summary>
    [TearDown]
    public void TearDown() => HostLoginRenewalStore.OverrideForTests = null;

    /// <summary>The reminders change nothing: all four realms start.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task RemindersStartEverythingAsync()
    {
        this._state = HostLoginState.Reminder;
        await using var env = await AllFourAsync().ConfigureAwait(false);
        await StartAsync(env, "s6", "s9", "arena", "classic").ConfigureAwait(false);
        Assert.That(await OpenAsync(env).ConfigureAwait(false), Is.EqualTo(new[] { "s6", "s9", "arena", "classic" }));
    }

    /// <summary>Restricted boots the primary realm alone; a second realm and the Arena are refused with both languages.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task RestrictedBootsOneRealmAsync()
    {
        this._state = HostLoginState.Restricted;
        await using var env = await AllFourAsync().ConfigureAwait(false);
        await StartAsync(env, "s6").ConfigureAwait(false);
        Assert.That(await OpenAsync(env).ConfigureAwait(false), Is.EqualTo(new[] { "s6" }));
        foreach (var realm in new[] { "s9", "classic" })
        {
            using var refused = await env.Http.PostAsJsonAsync($"/api/control/realms/{realm}/start", new { }).ConfigureAwait(false);
            Assert.That(refused.StatusCode, Is.EqualTo(HttpStatusCode.Conflict), realm);
            Assert.That(await refused.Content.ReadAsStringAsync().ConfigureAwait(false), Does.Contain(SeasonAdmissionRules.HostLoginOneRealmErrorKey), realm);
        }

        // The sign-in opens what waited, and what runs is not touched.
        var before = await env.ReadCurrentPidAsync("s6").ConfigureAwait(false);
        Assert.That(await env.Launcher.StartRealmsWaitingForHostLoginAsync().ConfigureAwait(false), Is.Zero);
        this._state = HostLoginState.Active;
        Assert.That(await env.Launcher.StartRealmsWaitingForHostLoginAsync().ConfigureAwait(false), Is.EqualTo(3));
        Assert.That(await OpenAsync(env).ConfigureAwait(false), Is.EqualTo(new[] { "s6", "s9", "arena", "classic" }));
        Assert.That(await env.ReadCurrentPidAsync("s6").ConfigureAwait(false), Is.EqualTo(before));
    }

    /// <summary>
    /// The lock comes while all four realms run: none is stopped, no restart, countdown or update stops them, and after a
    /// stop by the host the next start waits.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task TheStartLockNeverStopsARunningRealmAsync()
    {
        await using var env = await AllFourAsync().ConfigureAwait(false);
        await StartAsync(env, "s6", "s9", "arena", "classic").ConfigureAwait(false);
        var before = new Dictionary<string, int>();
        foreach (var realm in new[] { "s6", "s9", "arena", "classic" })
        {
            before[realm] = await env.ReadCurrentPidAsync(realm).ConfigureAwait(false);
        }

        this._state = HostLoginState.StartLocked;
        Assert.That(await env.Launcher.StartRealmsWaitingForHostLoginAsync().ConfigureAwait(false), Is.Zero);
        Assert.That((await env.Launcher.RestartGameOutcomeAsync().ConfigureAwait(false)).State, Is.EqualTo(RealmOperationState.Failed));
        foreach (var realm in before.Keys)
        {
            Assert.That((await env.Launcher.RestartRealmOutcomeAsync(realm).ConfigureAwait(false)).State, Is.EqualTo(RealmOperationState.Failed), realm);
        }

        using var countdown = await env.Http.PostAsJsonAsync("/api/control/host-window/restart-countdown", new { minutes = 5 }).ConfigureAwait(false);
        Assert.That(countdown.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
        Assert.That(await countdown.Content.ReadAsStringAsync().ConfigureAwait(false), Does.Contain(SeasonAdmissionRules.HostLoginRequiredErrorKey));

        Assert.That(await OpenAsync(env).ConfigureAwait(false), Is.EqualTo(new[] { "s6", "s9", "arena", "classic" }));
        foreach (var (realm, pid) in before)
        {
            Assert.That(await env.ReadCurrentPidAsync(realm).ConfigureAwait(false), Is.EqualTo(pid), realm);
        }

        Assert.That(await env.Launcher.StopRealmAsync(HnmoSeasonInstance.Classic).ConfigureAwait(false), Is.True);
        using var refused = await env.Http.PostAsJsonAsync("/api/control/realms/classic/start", new { }).ConfigureAwait(false);
        Assert.That(refused.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
        Assert.That(await OpenAsync(env).ConfigureAwait(false), Is.EqualTo(new[] { "s6", "s9", "arena" }));
    }

    /// <summary>A start under the lock is refused, and still brings up the admin panel of the primary realm's program.</summary>
    /// <param name="s6">Season 6.3 on.</param>
    /// <param name="s9">Season 9 on.</param>
    /// <param name="arena">Arena on.</param>
    /// <param name="classic">Classic on.</param>
    /// <param name="primary">The realm whose admin panel comes up.</param>
    /// <returns>A task.</returns>
    [TestCase(true, true, true, true, "s6")]
    [TestCase(true, false, false, false, "s6")]
    [TestCase(false, true, false, false, "s9")]
    [TestCase(false, false, false, true, "classic")]
    public async Task ALockedStartKeepsTheAdminPanelAsync(bool s6, bool s9, bool arena, bool classic, string primary)
    {
        this._state = HostLoginState.StartLocked;
        await using var env = await RealmLifecycleControlTests.TestHostEnv.CreateAsync(s6, s9, arena, classicEnabled: classic).ConfigureAwait(false);
        var outcome = await env.Launcher.StartGameOutcomeAsync().ConfigureAwait(false);
        Assert.That(outcome.State, Is.EqualTo(RealmOperationState.Failed));
        Assert.That(outcome.MessageKey, Is.EqualTo(SeasonAdmissionRules.HostLoginRequiredErrorKey));
        Assert.That(await env.QueryLiveAdminPidAsync(primary).ConfigureAwait(false), Is.Not.Null, "the host can sign in");
        foreach (var realm in new[] { "s6", "s9", "arena", "classic" }.Where(r => r != primary))
        {
            Assert.That(await env.QueryLiveAdminPidAsync(realm).ConfigureAwait(false), Is.Null, realm);
        }

        var status = await env.Http.GetFromJsonAsync<JsonElement>("/api/control/status").ConfigureAwait(false);
        Assert.That(status.GetRawText(), Does.Contain(SeasonAdmissionRules.HostLoginRequiredDownReason).Or.Contain(SeasonAdmissionRules.HostLoginRequiredErrorKey));

        this._state = HostLoginState.Active;
        await env.Launcher.StartRealmsWaitingForHostLoginAsync().ConfigureAwait(false);
        var expected = new[] { ("s6", s6), ("s9", s9), ("arena", arena), ("classic", classic) }.Where(r => r.Item2).Select(r => r.Item1).ToList();
        Assert.That(await OpenAsync(env).ConfigureAwait(false), Is.EqualTo(expected));
    }

    /// <summary>Realms which waited never start by themselves when that restarts a running one with players on it.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task WaitingRealmsNeverRestartARunningOneAsync()
    {
        await using var env = await AllFourAsync().ConfigureAwait(false);
        Assert.That((await env.Launcher.StartRealmOutcomeAsync(HnmoSeasonInstance.SeasonSix).ConfigureAwait(false)).State, Is.EqualTo(RealmOperationState.Done));
        var before = await env.ReadCurrentPidAsync("s6").ConfigureAwait(false);
        this._state = HostLoginState.Restricted;
        foreach (var realm in new[] { HnmoSeasonInstance.SeasonNine, HnmoSeasonInstance.Classic, HnmoSeasonInstance.Arena })
        {
            Assert.That((await env.Launcher.StartRealmOutcomeAsync(realm).ConfigureAwait(false)).State, Is.EqualTo(RealmOperationState.Failed), realm);
        }

        this._state = HostLoginState.Active;
        await env.Launcher.StartRealmsWaitingForHostLoginAsync().ConfigureAwait(false);
        Assert.That(await env.ReadCurrentPidAsync("s6").ConfigureAwait(false), Is.EqualTo(before));
        Assert.That(await OpenAsync(env).ConfigureAwait(false), Is.EqualTo(new[] { "s6", "s9", "classic" }), "the fourth one is the host's to start");
        Assert.That(await env.Launcher.StartRealmsWaitingForHostLoginAsync().ConfigureAwait(false), Is.Zero);
    }

    /// <summary>An update waits for the sign-in under the start lock, because it stops the running game.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task TheAutomaticUpdateWaitsUnderTheStartLockAsync()
    {
        this._state = HostLoginState.StartLocked;
        var started = 0;
        using var http = new HttpClient();
        var actions = new LauncherHostUpdateActions(
            null!,
            Path.GetTempPath(),
            () => [],
            string.Empty,
            http,
            () =>
            {
                started++;
                return (true, string.Empty);
            },
            () => TimeZoneInfo.Utc,
            Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance);
        var prepared = await actions.PrepareAsync(CancellationToken.None).ConfigureAwait(false);
        var installed = await actions.InstallAsync(CancellationToken.None).ConfigureAwait(false);
        Assert.That(prepared, Is.EqualTo(installed));
        Assert.That(prepared.ToString(), Does.Contain("sign in").And.Contain("đăng nhập"));
        Assert.That(started, Is.Zero);
    }

    /// <summary>The primary realm crashes under the start lock: its admin panel comes back, and the other realms run on.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task TheAdminPanelComesBackUnderTheStartLockAsync()
    {
        await using var env = await AllFourAsync().ConfigureAwait(false);
        await StartAsync(env, "s6", "s9", "arena", "classic").ConfigureAwait(false);
        this._state = HostLoginState.StartLocked;
        var (s6, s9, classic) = (
            await env.ReadCurrentPidAsync("s6").ConfigureAwait(false),
            await env.ReadCurrentPidAsync("s9").ConfigureAwait(false),
            await env.ReadCurrentPidAsync("classic").ConfigureAwait(false));
        using (var process = Process.GetProcessById(s6))
        {
            process.Kill(entireProcessTree: true);
            await process.WaitForExitAsync().ConfigureAwait(false);
        }

        int? admin = null;
        for (var i = 0; i < 300 && (admin is null || admin == s6); i++)
        {
            await Task.Delay(200).ConfigureAwait(false);
            admin = await env.QueryLiveAdminPidAsync("s6").ConfigureAwait(false);
        }

        Assert.That(admin, Is.Not.Null.And.Not.EqualTo(s6));
        Assert.That(await env.ReadCurrentPidAsync("s9").ConfigureAwait(false), Is.EqualTo(s9));
        Assert.That(await env.ReadCurrentPidAsync("classic").ConfigureAwait(false), Is.EqualTo(classic));
    }

    /// <summary>A realm which crashes while restricted comes back: its players are not lost.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task ACrashedRealmComesBackWhileRestrictedAsync()
    {
        await using var env = await AllFourAsync().ConfigureAwait(false);
        await StartAsync(env, "s6", "s9", "arena", "classic").ConfigureAwait(false);
        this._state = HostLoginState.Restricted;
        var pid = await env.ReadCurrentPidAsync("classic").ConfigureAwait(false);
        using (var process = Process.GetProcessById(pid))
        {
            process.Kill(entireProcessTree: true);
            await process.WaitForExitAsync().ConfigureAwait(false);
        }

        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(5);
        while (DateTime.UtcNow < deadline && CrashWatchStore.ListIncidents(env.SaveDir).Count == 0)
        {
            await Task.Delay(50).ConfigureAwait(false);
        }

        await env.Launcher.TryAutoRestartSecondaryForTestAsync(HnmoSeasonInstance.Classic).ConfigureAwait(false);
        Assert.That(await env.ReadNewPidAsync("classic", pid).ConfigureAwait(false), Is.Not.EqualTo(pid));
        Assert.That(await OpenAsync(env).ConfigureAwait(false), Is.EqualTo(new[] { "s6", "s9", "arena", "classic" }));
    }

    private static Task<RealmLifecycleControlTests.TestHostEnv> AllFourAsync()
        => RealmLifecycleControlTests.TestHostEnv.CreateAsync(s6Enabled: true, s9Enabled: true, arenaEnabled: true, classicEnabled: true);

    /// <summary>Starts HNMO and waits for the realms; on a busy computer the start outlasts the launcher's own answer.</summary>
    private static async Task StartAsync(RealmLifecycleControlTests.TestHostEnv env, params string[] realms)
    {
        var outcome = await env.Launcher.StartGameOutcomeAsync().ConfigureAwait(false);
        Assert.That(outcome.State, Is.Not.EqualTo(RealmOperationState.Failed), outcome.MessageEn);
        for (var i = 0; i < 300 && !(await OpenAsync(env).ConfigureAwait(false)).SequenceEqual(realms); i++)
        {
            await Task.Delay(200).ConfigureAwait(false);
        }

        Assert.That(await OpenAsync(env).ConfigureAwait(false), Is.EqualTo(realms));
    }

    private static async Task<List<string>> OpenAsync(RealmLifecycleControlTests.TestHostEnv env)
    {
        var open = new List<string>();
        foreach (var realm in new[] { "s6", "s9", "arena", "classic" })
        {
            if (await GameLauncher.IsPortOpenAsync(env.ConnectPortFor(realm), CancellationToken.None).ConfigureAwait(false))
            {
                open.Add(realm);
            }
        }

        return open;
    }
}
