// <copyright file="LicenceConcurrencyL6Tests.InDoubt.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using HNMO.GameLogic;
using HNMO.Integrity;
using HNMO.Interfaces;
using HNMO.Startup;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using NUnit.Framework;

/// <summary>
/// When in doubt a paying host keeps the plan: no network, a hub that doesn't answer, a wrong clock, a restored backup, an update
/// from an earlier version, a file that can't be read for a moment. Only something certain ends it: a signature that isn't valid, a
/// signed withdrawal, a licence that ended, 14 days offline.
/// </summary>
public partial class LicenceConcurrencyL6Tests
{
    private static readonly TimeSpan Grace = TimeSpan.FromDays(DeveloperHub.HubOfflineGraceDays);

    /// <summary>No network, or a hub that answers nothing useful: the plan stays on for the days the owner gave, however often it is asked.</summary>
    /// <param name="answer">The hub's status; 0: no connection at all.</param>
    [TestCase(0)]
    [TestCase(200)]
    [TestCase(403)]
    [TestCase(429)]
    [TestCase(500)]
    [TestCase(503)]
    public async Task InDoubt_NoNetworkOrNoAnswer_KeepsThePlanAsync(int answer)
    {
        this.UsePlan("lic-net");
        Assert.That((await this.BeatAsync("lic-net", DateTimeOffset.UtcNow).ConfigureAwait(false)).Verified, Is.True);
        using var client = new HttpClient(answer == 0 ? new OfflineHandler() : new RecordingHandler((HttpStatusCode)answer, "{}"));
        for (var i = 0; i < 3; i++)
        {
            Assert.That((await DeveloperHub.SendLicenceHeartbeatAsync(client, hasRealMachineIdOverride: true).ConfigureAwait(false)).Verified, Is.False);
            Assert.That(LicensedPlayerLimit.ReevaluateAndEnforce(DateTime.UtcNow), Is.EqualTo(50));
        }

        Assert.That(LicensedPlayerLimit.ReevaluateAndEnforce(DateTime.UtcNow + Grace - TimeSpan.FromHours(1)), Is.EqualTo(50));
    }

    /// <summary>A computer that was switched off for weeks wasn't offline for weeks: it starts with the plan and has the full days again.</summary>
    /// <param name="wasOfflineBefore">Whether the last run ended without a network.</param>
    [TestCase(false)]
    [TestCase(true)]
    public async Task InDoubt_SwitchedOffForWeeks_KeepsThePlanAsync(bool wasOfflineBefore)
    {
        var licence = this.UsePlan("lic-off");
        var lastRun = DateTimeOffset.UtcNow.AddDays(-30);
        Assert.That(LicenceHighWaterStore.TryAdvance("lic-off", RealMachine, lastRun, localUtc: lastRun), Is.True);
        if (wasOfflineBefore)
        {
            LicenceHighWaterStore.MarkUnconfirmed("lic-off", RealMachine, lastRun.AddHours(1));
            DeveloperHub.ChangeState(s => (s.FirstHubUnreachableUtc, s.LastHubFailedUtc) = (lastRun.UtcDateTime.AddHours(1), lastRun.UtcDateTime.AddHours(1)));
        }

        DeveloperHub.BeginHubContact(DateTime.UtcNow);
        Assert.That(LicensedPlayerLimit.ApplyLicence(licence), Is.EqualTo(50));

        // Still no network at the first try.
        using var client = new HttpClient(new OfflineHandler());
        await DeveloperHub.SendLicenceHeartbeatAsync(client, hasRealMachineIdOverride: true).ConfigureAwait(false);
        Assert.That(LicensedPlayerLimit.ReevaluateAndEnforce(DateTime.UtcNow), Is.EqualTo(50));
    }

    /// <summary>14 days without any confirmation, tried all the time, end the plan until the hub is reached; deleting the save folder's state changes nothing.</summary>
    [Test]
    public async Task Certain_FourteenDaysOffline_EndsThePlanUntilConfirmedAsync()
    {
        var licence = this.UsePlan("lic-14");
        var start = DateTimeOffset.UtcNow - Grace - TimeSpan.FromHours(1);
        Assert.That(LicenceHighWaterStore.TryAdvance("lic-14", RealMachine, start, localUtc: start), Is.True);
        for (var at = start.AddMinutes(1); at < DateTimeOffset.UtcNow; at = at.AddHours(13))
        {
            LicenceHighWaterStore.MarkUnconfirmed("lic-14", RealMachine, at);
        }

        DeveloperHub.BeginHubContact(DateTime.UtcNow);
        Assert.That(LicensedPlayerLimit.ApplyLicence(licence), Is.EqualTo(50), "this run hasn't tried yet");
        using (var client = new HttpClient(new OfflineHandler()))
        {
            await DeveloperHub.SendLicenceHeartbeatAsync(client, hasRealMachineIdOverride: true).ConfigureAwait(false);
        }

        Assert.That(LicensedPlayerLimit.ReevaluateAndEnforce(DateTime.UtcNow), Is.EqualTo(10));
        Assert.That(LicensedPlayerLimit.IsWaitingForConfirmation, Is.True);
        File.Delete(DeveloperHub.StateFile!);
        DeveloperHub.ResetHubContact();
        Assert.That(LicensedPlayerLimit.ReevaluateAndEnforce(DateTime.UtcNow), Is.EqualTo(10));

        Assert.That((await this.BeatAsync("lic-14", DateTimeOffset.UtcNow).ConfigureAwait(false)).Verified, Is.True);
        Assert.That(LicensedPlayerLimit.ReevaluateAndEnforce(DateTime.UtcNow), Is.EqualTo(50));
    }

    /// <summary>The hub switched off by the host counts as offline from the day it was switched off.</summary>
    [Test]
    public void Certain_HubSwitchedOffForFourteenDays_EndsThePlan()
    {
        var licence = this.UsePlan("lic-hub-off");
        var start = new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);
        Assert.That(LicenceHighWaterStore.TryAdvance("lic-hub-off", RealMachine, start, localUtc: start), Is.True);
        Environment.SetEnvironmentVariable(DeveloperHubAddress.EnvironmentVariableName, "off");
        for (var day = 1; day < 1 + DeveloperHub.HubOfflineGraceDays; day++)
        {
            Assert.That(LicensedPlayerLimit.ApplyLicence(licence, start.AddDays(day).UtcDateTime), Is.EqualTo(50), $"day {day}");
        }

        Assert.That(LicensedPlayerLimit.ApplyLicence(licence, start.AddDays(1 + DeveloperHub.HubOfflineGraceDays).UtcDateTime), Is.EqualTo(10));
    }

    /// <summary>The save folder restored from a backup made during an outage a month ago: the computer knows the plan was confirmed since.</summary>
    [Test]
    public void InDoubt_OlderSaveFolderRestored_KeepsThePlan()
    {
        var licence = this.UsePlan("lic-old-save");
        var now = DateTimeOffset.UtcNow;
        Assert.That(LicenceHighWaterStore.TryAdvance("lic-old-save", RealMachine, now.AddHours(-2), revision: 5, localUtc: now.AddHours(-2)), Is.True);
        DeveloperHub.ChangeState(s =>
        {
            s.HeartbeatLicenceId = "lic-old-save";
            s.HeartbeatRevision = 3;
            s.LastHeartbeatUtc = now.UtcDateTime.AddDays(-46);
            s.FirstHubUnreachableUtc = now.UtcDateTime.AddDays(-45);
            s.LastHubFailedUtc = now.UtcDateTime.AddDays(-30);
        });

        Assert.That(LicensedPlayerLimit.ApplyLicence(licence), Is.EqualTo(50));

        // The hub switched off yesterday doesn't bring the old outage back.
        Environment.SetEnvironmentVariable(DeveloperHubAddress.EnvironmentVariableName, "off");
        Assert.That(LicensedPlayerLimit.ApplyLicence(licence), Is.EqualTo(50));
    }

    /// <summary>The computer restored from a backup made during an outage, with a newer save folder: the later confirmation counts.</summary>
    [Test]
    public void InDoubt_OlderComputerRestored_KeepsThePlan()
    {
        var licence = this.UsePlan("lic-old-pc");
        var now = DateTimeOffset.UtcNow;
        Assert.That(LicenceHighWaterStore.TryAdvance("lic-old-pc", RealMachine, now.AddDays(-40), localUtc: now.AddDays(-40)), Is.True);
        for (var day = -40; day <= -5; day += 5)
        {
            LicenceHighWaterStore.MarkUnconfirmed("lic-old-pc", RealMachine, now.AddDays(day));
        }

        Assert.That(LicensedPlayerLimit.ApplyLicence(licence), Is.EqualTo(10), "without the newer save folder");
        DeveloperHub.ChangeState(s => (s.HeartbeatLicenceId, s.HeartbeatRevision, s.LastHeartbeatUtc) = ("lic-old-pc", 1, now.UtcDateTime.AddHours(-3)));
        Assert.That(LicensedPlayerLimit.ApplyLicence(licence), Is.EqualTo(50));
    }

    /// <summary>A withdrawal the developer took back since stays taken back when either place is restored from before that.</summary>
    /// <param name="isSaveFolderOlder">Whether the save folder is the older one; else the computer.</param>
    [TestCase(true)]
    [TestCase(false)]
    public async Task InDoubt_WithdrawalFromAnOlderBackup_DoesNotCountAsync(bool isSaveFolderOlder)
    {
        var licence = this.UsePlan("lic-back2");
        var now = DateTimeOffset.UtcNow;
        var (stored, saved) = isSaveFolderOlder ? (5, 3) : (3, 5);
        Assert.That(LicenceHighWaterStore.TryAdvance("lic-back2", RealMachine, now.AddDays(-1), withdrawnExtras: !isSaveFolderOlder, revision: stored, localUtc: now.AddDays(-1)), Is.True);
        DeveloperHub.ChangeState(s =>
        {
            s.HeartbeatLicenceId = "lic-back2";
            s.HeartbeatRevision = saved;
            s.HeartbeatWithdrawnExtras = isSaveFolderOlder;
            if (isSaveFolderOlder)
            {
                s.WithdrawnLicences.Add("lic-back2");
            }
        });

        Assert.That(LicensedPlayerLimit.ApplyLicence(licence), Is.EqualTo(50));

        // The hub's next answer has the revision it had before the restore.
        Assert.That((await this.BeatAsync("lic-back2", now, revision: 5).ConfigureAwait(false)).WithdrawnExtras, Is.False);
        Assert.That(LicensedPlayerLimit.ReevaluateAndEnforce(DateTime.UtcNow), Is.EqualTo(50));
        Assert.That(LicenceHighWaterStore.Read("lic-back2", RealMachine).Record!.WithdrawnExtras, Is.False);
        Assert.That(DeveloperHub.ReadState().WithdrawnLicences, Is.Empty);
    }

    /// <summary>A signed withdrawal ends the plan at once and stays through a restart.</summary>
    [Test]
    public async Task Certain_SignedWithdrawal_EndsThePlanAsync()
    {
        var licence = this.UsePlan("lic-gone");
        Assert.That((await this.BeatAsync("lic-gone", DateTimeOffset.UtcNow, "withdrawn-extras", withdrawn: true, revision: 2).ConfigureAwait(false)).WithdrawnExtras, Is.True);
        DeveloperHub.BeginHubContact(DateTime.UtcNow);
        Assert.That(LicensedPlayerLimit.ApplyLicence(licence), Is.EqualTo(10));
        File.Delete(DeveloperHub.StateFile!);
        Assert.That(LicensedPlayerLimit.ApplyLicence(licence), Is.EqualTo(10));
    }

    /// <summary>A changed licence file and one for another computer give no plan.</summary>
    [Test]
    public void Certain_InvalidSignatureOrOtherComputer_GivesNoPlan()
    {
        var licence = this.UsePlan("lic-sig");
        var envelope = JsonNode.Parse(licence)!.AsObject();
        var payload = Encoding.UTF8.GetString(Convert.FromBase64String(envelope["payload"]!.GetValue<string>())).Replace("50", "500", StringComparison.Ordinal);
        envelope["payload"] = Convert.ToBase64String(Encoding.UTF8.GetBytes(payload));
        Assert.That(LicensedPlayerLimit.ApplyLicence(Encoding.UTF8.GetBytes(envelope.ToJsonString())), Is.EqualTo(10));
        Assert.That(LicensedPlayerLimit.ApplyLicence(this.SignLicenceJson("""{"id":"lic-sig","licensee":"Host","maxPlayers":50,"machine":"0000000000000001"}""")), Is.EqualTo(10));
    }

    /// <summary>A clock years off doesn't end a licence early, whether it is wrong now or was at the last contact; one that ended by the hub's time has ended.</summary>
    [Test]
    public void WrongClock_DoesNotEndALicenceEarly()
    {
        var hub = new DateTimeOffset(2026, 12, 20, 12, 0, 0, TimeSpan.Zero);
        var licence = this.UseLicence(this.SignLicenceJson($$"""{"id":"lic-end","licensee":"Host","maxPlayers":50,"expires":"2026-12-31","machine":"{{RealMachine}}"}"""), hub.UtcDateTime);

        // Two years ahead, then put right.
        var ahead = hub.AddYears(2);
        Assert.That(LicenceHighWaterStore.TryAdvance("lic-end", RealMachine, hub, localUtc: ahead), Is.True);
        Assert.That(LicensedPlayerLimit.ApplyLicence(licence, ahead.AddHours(1).UtcDateTime), Is.EqualTo(50));
        Assert.That(LicensedPlayerLimit.ApplyLicence(licence, hub.AddHours(2).UtcDateTime), Is.EqualTo(50));
        Assert.That(LicensedPlayerLimit.ApplyLicence(licence, ahead.AddDays(13).UtcDateTime), Is.EqualTo(10), "ended meanwhile");

        // Two years behind, then put right.
        var behind = hub.AddYears(-2);
        Assert.That(LicenceHighWaterStore.TryAdvance("lic-end", RealMachine, hub.AddMinutes(1), localUtc: behind), Is.True);
        Assert.That(LicensedPlayerLimit.ApplyLicence(licence, behind.AddHours(1).UtcDateTime), Is.EqualTo(50));
        Assert.That(LicensedPlayerLimit.ApplyLicence(licence, hub.AddHours(3).UtcDateTime), Is.EqualTo(50));

        // Ended by the hub's own time.
        Assert.That(LicenceHighWaterStore.TryAdvance("lic-end", RealMachine, hub.AddDays(20), localUtc: behind.AddDays(1)), Is.True);
        Assert.That(LicensedPlayerLimit.ApplyLicence(licence, behind.AddDays(1).UtcDateTime), Is.EqualTo(10));
    }

    /// <summary>A clock that jumps ahead while the server runs, without any contact to the hub meanwhile, doesn't end a licence; the hub's time does.</summary>
    [Test]
    public void WrongClock_JumpsAheadWhileRunning_DoesNotEndALicence()
    {
        var now = DateTime.UtcNow;
        var licence = this.UseLicence(this.SignLicenceJson($$"""{"id":"lic-jump","licensee":"Host","maxPlayers":50,"expires":"{{now.AddDays(30):yyyy-MM-dd}}","machine":"{{RealMachine}}"}"""));
        Assert.That(LicenceHighWaterStore.TryAdvance("lic-jump", RealMachine, now, localUtc: now), Is.True);
        DeveloperHub.BeginHubContact(now);
        Assert.That(LicensedPlayerLimit.ApplyLicence(licence, now.AddYears(1)), Is.EqualTo(50));
        Assert.That(LicenceHighWaterStore.TryAdvance("lic-jump", RealMachine, now.AddDays(40), localUtc: now), Is.True);
        Assert.That(LicensedPlayerLimit.ApplyLicence(licence, now), Is.EqualTo(10), "ended by the hub's time");
    }

    /// <summary>
    /// The day follows a corrected clock: one that was far behind at the start counts after a day of running, also when it is
    /// corrected again later; a jump back counts at once, and the day is never behind the hub's time.
    /// </summary>
    [Test]
    public void LicenceDay_FollowsACorrectedClock()
    {
        var licence = $$"""{"payload":"{{Convert.ToBase64String("""{"id":"lic-day"}"""u8)}}"}""";
        var right = new DateTime(2026, 12, 20, 12, 0, 0, DateTimeKind.Utc);
        var behind = right.AddDays(-300);
        DeveloperHub.BeginHubContact(behind);
        Assert.That(DeveloperHub.LicenceDay(licence, right), Is.EqualTo(DateOnly.FromDateTime(behind)));
        DeveloperHub.RunOnForTests(TimeSpan.FromHours(23));
        Assert.That(DeveloperHub.LicenceDay(licence, right.AddHours(23)), Is.EqualTo(DateOnly.FromDateTime(behind.AddHours(23))));
        DeveloperHub.RunOnForTests(TimeSpan.FromHours(2));
        Assert.That(DeveloperHub.LicenceDay(licence, right.AddHours(25)), Is.EqualTo(DateOnly.FromDateTime(right.AddHours(25))), "after a day of running");

        Assert.That(DeveloperHub.LicenceDay(licence, right.AddYears(1)), Is.EqualTo(DateOnly.FromDateTime(right.AddHours(25))), "a new jump waits as well");
        Assert.That(DeveloperHub.LicenceDay(licence, right.AddHours(26)), Is.EqualTo(DateOnly.FromDateTime(right.AddHours(25))));
        DeveloperHub.RunOnForTests(TimeSpan.FromHours(30));
        Assert.That(DeveloperHub.LicenceDay(licence, right.AddHours(55)), Is.EqualTo(DateOnly.FromDateTime(right.AddHours(55))));

        DeveloperHub.BeginHubContact(behind);
        Assert.That(LicenceHighWaterStore.TryAdvance("lic-day", RealMachine, right, localUtc: right), Is.True);
        Assert.That(DeveloperHub.LicenceDay(licence, right.AddHours(1)), Is.EqualTo(DateOnly.FromDateTime(right)), "never behind the hub's time");
    }

    /// <summary>A computer that sleeps for longer than the 14 days with a failed try noted wakes up with its plan, before any new try.</summary>
    /// <param name="hasRecord">Whether the hub confirmed the plan on this computer before (the computer's record then has the note, too).</param>
    [TestCase(false)]
    [TestCase(true)]
    public async Task InDoubt_WakesFromSleepWithAFailedTryNoted_KeepsThePlanAsync(bool hasRecord)
    {
        var licence = this.UsePlan("lic-sleep");
        var now = DateTime.UtcNow;
        if (hasRecord)
        {
            await this.BeatAsync("lic-sleep", DateTimeOffset.UtcNow).ConfigureAwait(false);
        }

        DeveloperHub.BeginHubContact(now);
        using var client = new HttpClient(new OfflineHandler());
        await DeveloperHub.SendLicenceHeartbeatAsync(client, hasRealMachineIdOverride: true).ConfigureAwait(false);
        Assert.That(DeveloperHub.ReadState().FirstHubUnreachableUtc, Is.Not.Null);
        Assert.That(LicensedPlayerLimit.ApplyLicence(licence, now.AddDays(15)), Is.EqualTo(50));
    }

    /// <summary>A plan that can't be confirmed is one line in the log per reason, without the hub's address or its own text.</summary>
    [Test]
    public async Task HeartbeatFailures_AreLoggedOncePerReasonAsync()
    {
        this.UsePlan("lic-log");
        var servers = new Mock<IServerProvider>();
        servers.SetupGet(s => s.Servers).Returns([]);
        var logger = new LineLogger();
        var service = new DeveloperHubWeeklyService(servers.Object, new Mock<IHostLicenseProvider>().Object, logger, isPrimaryHub: () => true);
        async Task BeatsAsync(HttpMessageHandler handler)
        {
            using var client = new HttpClient(handler);
            for (var i = 0; i < 3; i++)
            {
                await service.SendLicenceHeartbeatAsync(client, hasRealMachineIdOverride: true).ConfigureAwait(false);
            }
        }

        await BeatsAsync(new OfflineHandler()).ConfigureAwait(false);
        Assert.That(logger.Lines, Has.Count.EqualTo(1));
        await BeatsAsync(new RecordingHandler(HttpStatusCode.Forbidden, """{"error":"see https://hub.example/secret?token=1"}""")).ConfigureAwait(false);
        Assert.That(logger.Lines, Has.Count.EqualTo(2));
        await BeatsAsync(new RecordingHandler(HttpStatusCode.OK, this.SignLeaseJson(
            "lic-log", RealMachine, ContinuityBootId, DateTimeOffset.UtcNow, "active", false, 1, 1, false, false, false, string.Empty, string.Empty, 1))).ConfigureAwait(false);
        Assert.That(logger.Lines, Has.Count.EqualTo(3));
        Assert.That(string.Join('\n', logger.Lines), Does.Not.Contain("hub.example").And.Not.Contain("token").And.Not.Contain("no network"));
    }

    /// <summary>A state file that may not be opened for a moment is tried again as well.</summary>
    [Test]
    public async Task LinkState_RefusedForAMoment_IsReadAgainAsync()
    {
        // A directory in its place refuses the access, on every system and as every user.
        var path = Directory.CreateDirectory(Path.Combine(this._tempDir.FullName, "refused.json")).FullName;
        var release = Task.Run(async () =>
        {
            await Task.Delay(150).ConfigureAwait(false);
            Directory.Delete(path);
            File.WriteAllText(path, "{}");
        });
        Assert.That(HostAccountLinkStore.ReadRootPatiently(path), Is.Empty);
        await release.ConfigureAwait(false);
    }

    /// <summary>A heartbeat refused because of the computer's clock is sent again with the hub's time.</summary>
    [Test]
    public async Task WrongClock_HeartbeatIsSentAgainWithTheHubsTimeAsync()
    {
        this.UsePlan("lic-sent");
        var hubNow = DateTimeOffset.UtcNow.AddDays(3);
        var handler = new ClockCheckingHandler(hubNow, this.SignLeaseJson("lic-sent", RealMachine, ContinuityBootId, hubNow, "active", false, 1, 1, false, false, false, string.Empty, string.Empty, 1));
        using var client = new HttpClient(handler);
        Assert.That((await DeveloperHub.SendLicenceHeartbeatAsync(client, hasRealMachineIdOverride: true).ConfigureAwait(false)).Verified, Is.True);
        Assert.That(handler.Calls, Is.EqualTo(2));
        Assert.That(LicensedPlayerLimit.ReevaluateAndEnforce(DateTime.UtcNow), Is.EqualTo(50));
    }

    /// <summary>
    /// The first start after an update from 1.0.7 or 1.0.8: no record of this version yet, state files without its fields, a licence
    /// with or without an id, for the real or the old computer id.
    /// </summary>
    /// <param name="stateJson">The state file 1.0.7 or 1.0.8 left; null: none.</param>
    /// <param name="isOldId">Whether the licence is bound to the old computer id.</param>
    /// <param name="hasLicenceId">Whether the licence has an id.</param>
    [TestCase(null, true, false)]
    [TestCase(null, false, true)]
    [TestCase("{}", true, true)]
    [TestCase("""{"LastWeeklyUtc":"2026-11-01T00:00:00Z","WithdrawnLicences":[]}""", true, true)]
    [TestCase("""{"LastHubReachUtc":"2026-10-01T00:00:00Z","FirstHubUnreachableUtc":"2026-10-02T00:00:00Z"}""", true, true)]
    [TestCase("""{"LastHubReachUtc":"2026-10-01T00:00:00Z","FirstHubUnreachableUtc":"2026-10-02T00:00:00Z"}""", false, false)]
    public async Task InDoubt_FirstStartAfterAnUpdate_KeepsThePlanAsync(string? stateJson, bool isOldId, bool hasLicenceId)
    {
        if (stateJson is not null)
        {
            File.WriteAllText(DeveloperHub.StateFile!, stateJson);
        }

        DeveloperHub.BeginHubContact(DateTime.UtcNow);
        var id = hasLicenceId ? "\"id\":\"lic-107\"," : string.Empty;
        var licence = this.UseLicence(this.SignLicenceJson($$"""{{{id}}"licensee":"Host","maxPlayers":50,"expires":"2099-12-31","machine":"{{(isOldId ? LegacyMachine : RealMachine)}}"}"""));
        Assert.That(LicensedPlayerLimit.Maximum, Is.EqualTo(50));

        // The first try fails, too.
        using var client = new HttpClient(new OfflineHandler());
        await DeveloperHub.SendLicenceHeartbeatAsync(client, hasRealMachineIdOverride: true).ConfigureAwait(false);
        Assert.That(LicensedPlayerLimit.ApplyLicence(licence), Is.EqualTo(50));
    }

    /// <summary>The licence file from before the move to the real computer id, restored from a backup, still works on that computer.</summary>
    [Test]
    public async Task InDoubt_LicenceFileFromBeforeTheMoveRestored_KeepsThePlanAsync()
    {
        var old = this.SignLicenceJson($$"""{"id":"lic-restore","licensee":"Host","maxPlayers":50,"expires":"2099-12-31","machine":"{{LegacyMachine}}","revision":1}""");
        var moved = Encoding.UTF8.GetString(this.SignLicenceJson($$"""{"id":"lic-restore","licensee":"Host","maxPlayers":50,"expires":"2099-12-31","machine":"{{RealMachine}}","legacyAllowed":false,"revision":2}"""));
        this.UseLicence(old);
        var path = Path.Combine(this._tempDir.FullName, "license.hnmo");
        var status = new LicenseStatusInfo(50, "ok", RealMachine, path, true, true, "Host");
        var licences = new Mock<IHostLicenseProvider>();
        licences.Setup(l => l.Check(It.IsAny<byte[]>())).Returns(status);
        licences.Setup(l => l.GetStatus(It.IsAny<string?>())).Returns(status);
        licences.Setup(l => l.Apply(It.IsAny<string?>())).Returns(status);
        var servers = new Mock<IServerProvider>();
        servers.SetupGet(s => s.Servers).Returns([]);
        var service = new DeveloperHubWeeklyService(servers.Object, licences.Object, NullLogger<DeveloperHubWeeklyService>.Instance, isPrimaryHub: () => true);
        using var client = new HttpClient(new RecordingHandler(HttpStatusCode.OK, this.SignLeaseJson(
            "lic-restore", RealMachine, ContinuityBootId, DateTimeOffset.UtcNow, "active", false, 1, 1, false, true, true, string.Empty, string.Empty, 2, migratedLicence: moved)));
        await service.SendLicenceHeartbeatAsync(client, hasRealMachineIdOverride: true).ConfigureAwait(false);
        Assert.That(FolderLicenceFiles.ReadStored(DeveloperHub.StateFile!), Is.EqualTo(moved));

        this.UseLicence(old);
        Assert.That(LicensedPlayerLimit.Maximum, Is.EqualTo(50));
    }

    /// <summary>An old computer id the hub refused (the licence belongs to another computer now) stays refused.</summary>
    [Test]
    public async Task Certain_OldComputerIdRefusedByTheHub_GivesNoPlanAsync()
    {
        var old = this.SignLicenceJson($$"""{"id":"lic-refused","licensee":"Host","maxPlayers":50,"expires":"2099-12-31","machine":"{{LegacyMachine}}","revision":1}""");
        this.UseLicence(old);
        using var client = new HttpClient(new RecordingHandler(HttpStatusCode.OK, this.SignLeaseJson(
            "lic-refused", RealMachine, ContinuityBootId, DateTimeOffset.UtcNow, "legacy-rejected", false, 1, 0, false, false, true, string.Empty, string.Empty, 2)));
        Assert.That((await DeveloperHub.SendLicenceHeartbeatAsync(client, hasRealMachineIdOverride: true).ConfigureAwait(false)).Verified, Is.True);
        Assert.That(LicensedPlayerLimit.ApplyLicence(old), Is.EqualTo(10));
    }

    /// <summary>A licence file another program holds during the start doesn't stop the server; the plan comes on once it can be read.</summary>
    [Test]
    public void InDoubt_LicenceFileHeldAtTheStart_ThePlanComesOnByItself()
    {
        var licence = this.UsePlan("lic-held");
        LicensedPlayerLimit.ResetVerification();
        DeveloperHub.LicenceFile = null;
        DeveloperHub.ChangeState(s => s.LastLicenceFile = null); // the first start after the update: no copy yet
        this.UseEvaluator();

        var held = Path.Combine(this._tempDir.FullName, "held.hnmo");
        File.WriteAllBytes(held, licence);
        using var holder = new FileStream(held, FileMode.Open, FileAccess.Read, FileShare.None);
        Assert.That(FolderLicence.Read([held], out var isUnreadable, TimeSpan.Zero), Is.Null);
        Assert.That(isUnreadable, Is.True);

        var isReadable = false;
        LicensedPlayerLimit.ConfigureLicenceReader(() => isReadable ? licence : throw new IOException("in use"), isUnreadable);
        Assert.That(LicensedPlayerLimit.ApplyLicence(null), Is.EqualTo(10));
        isReadable = true;
        LicensedPlayerLimit.ConfigureLicenceReader(() => isReadable ? licence : throw new IOException("in use"), isUnreadable);
        Assert.That(LicensedPlayerLimit.ReevaluateAndEnforce(DateTime.UtcNow), Is.EqualTo(50));
        Assert.That(DeveloperHub.LicenceFile, Is.EqualTo(Encoding.UTF8.GetString(licence)));
    }

    /// <summary>The plan stays on from the last copy for 48 hours, counted over restarts, then it ends; it is back once the file can be read.</summary>
    [Test]
    public void InDoubt_LicenceFileHeld_KeepsThePlanFor48Hours()
    {
        var licence = this.UsePlan("lic-48");
        var start = DateTime.UtcNow;
        Assert.That(this.StartWithHeldFile(start), Is.EqualTo(50));
        Assert.That(LicensedPlayerLimit.LicenceHeldUntil(start), Is.EqualTo(start.AddHours(48)).Within(TimeSpan.FromSeconds(1)));
        Assert.That(this.StartWithHeldFile(start.AddHours(47)), Is.EqualTo(50), "a restart doesn't begin the hours again");
        Assert.That(LicensedPlayerLimit.ReevaluateAndEnforce(start.AddHours(49)), Is.EqualTo(10));
        Assert.That(LicensedPlayerLimit.Reason, Is.EqualTo(HNMO.Security.Core.EntitlementReason.LicenceUnreadable));
        Assert.That(LicensedPlayerLimit.IsLicenceFileHeld, Is.True);
        Assert.That(LicensedPlayerLimit.LicenceHeldUntil(start.AddHours(49)), Is.Null);
        Assert.That(this.StartWithHeldFile(start.AddHours(50)), Is.EqualTo(10));

        LicensedPlayerLimit.ConfigureLicenceReader(() => licence, true);
        Assert.That(LicensedPlayerLimit.ReevaluateAndEnforce(start.AddHours(51)), Is.EqualTo(50));
        Assert.That(LicensedPlayerLimit.IsLicenceFileHeld, Is.False);
        Assert.That(DeveloperHub.ReadState().LicenceUnreadableSinceUtc, Is.Null);
        Assert.That(this.StartWithHeldFile(start.AddHours(100)), Is.EqualTo(50), "held another time: the full hours");
    }

    /// <summary>Where the start of the hours can't be written down, they still run out, and nothing stops the start or a login.</summary>
    [Test]
    [Platform("Win", Reason = "Only Windows refuses to replace a file marked as read-only.")]
    public void InDoubt_LicenceFileHeldAndNothingCanBeSaved_TheHoursStillRunOut()
    {
        this.UsePlan("lic-ro-held");
        var start = DateTime.UtcNow;
        File.SetAttributes(DeveloperHub.StateFile!, FileAttributes.ReadOnly);
        try
        {
            Assert.That(this.StartWithHeldFile(start), Is.EqualTo(50));
            Assert.That(DeveloperHub.ReadState().LicenceUnreadableSinceUtc, Is.Null, "it can't be written down");
            Assert.That(LicensedPlayerLimit.ReevaluateAndEnforce(start.AddHours(47)), Is.EqualTo(50));
            Assert.That(LicensedPlayerLimit.ReevaluateAndEnforce(start.AddHours(49)), Is.EqualTo(10));
        }
        finally
        {
            File.SetAttributes(DeveloperHub.StateFile!, FileAttributes.Normal);
        }
    }

    /// <summary>The copy passes the same checks as the file: withdrawn or no longer genuine, it gives nothing.</summary>
    /// <param name="isWithdrawn">Whether it was withdrawn with a signature; else the signature isn't valid.</param>
    [TestCase(true)]
    [TestCase(false)]
    public async Task Certain_LicenceFileHeld_TheCopyIsCheckedTooAsync(bool isWithdrawn)
    {
        this.UsePlan(ListedId);
        if (isWithdrawn)
        {
            Assert.That(await this.WeeklyAsync(this.SignWithdrawals(5, [ListedId])).ConfigureAwait(false), Is.True);
        }
        else
        {
            DeveloperHub.ChangeState(s => s.LastLicenceFile = "{\"payload\":\"e30=\",\"signature\":\"AAAA\"}");
        }

        Assert.That(this.StartWithHeldFile(DateTime.UtcNow), Is.EqualTo(10));
    }

    /// <summary>A file that was taken away isn't a held one, and one that can be read counts as it is, until it is a valid one again.</summary>
    /// <param name="isGone">Whether the file is gone; else it holds something else.</param>
    [TestCase(true)]
    [TestCase(false)]
    public void Certain_LicenceFileGoneOrReadable_TheCopyDoesNotCount(bool isGone)
    {
        var licence = this.UsePlan("lic-gone");
        Assert.That(this.StartWithHeldFile(DateTime.UtcNow), Is.EqualTo(50));
        LicensedPlayerLimit.ConfigureLicenceReader(() => isGone ? null : Encoding.UTF8.GetBytes("half written"), true);
        Assert.That(LicensedPlayerLimit.ReevaluateAndEnforce(DateTime.UtcNow), Is.EqualTo(10));
        Assert.That(LicensedPlayerLimit.IsLicenceFileHeld, Is.False);
        Assert.That(LicensedPlayerLimit.ReevaluateAndEnforce(DateTime.UtcNow), Is.EqualTo(10), "also between two tries");

        LicensedPlayerLimit.ConfigureLicenceReader(() => licence, true);
        Assert.That(LicensedPlayerLimit.ReevaluateAndEnforce(DateTime.UtcNow), Is.EqualTo(50));
    }

    private int StartWithHeldFile(DateTime nowUtc)
    {
        LicensedPlayerLimit.ResetVerification();
        this.UseEvaluator();
        DeveloperHub.LicenceFile = DeveloperHub.HeldLicence(nowUtc)?.Licence;
        LicensedPlayerLimit.ConfigureLicenceReader(() => throw new IOException("in use"), true);
        return LicensedPlayerLimit.ApplyLicence(null, nowUtc);
    }

    /// <summary>A licence file that is read at the second try is read.</summary>
    [Test]
    public async Task LicenceFile_HeldForAMoment_IsReadAsync()
    {
        var path = Path.Combine(this._tempDir.FullName, "moment.hnmo");
        File.WriteAllText(path, "content");
        var holder = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None);
        var release = Task.Run(async () =>
        {
            await Task.Delay(150).ConfigureAwait(false);
            await holder.DisposeAsync().ConfigureAwait(false);
        });

        Assert.That(FolderLicence.Read([path], out var isUnreadable, TimeSpan.FromMilliseconds(500)), Is.Not.Null);
        Assert.That(isUnreadable, Is.False);
        await release.ConfigureAwait(false);
    }

    /// <summary>A licence file missing for a moment (it is being replaced) isn't taken away; one that stays missing is.</summary>
    [Test]
    public async Task LicenceFile_MissingForAMoment_IsNotTakenAwayAsync()
    {
        var state = LicencePickupService.LicenceFileState.Present("A");
        var licences = new Mock<IHostLicenseProvider>();
        licences.Setup(l => l.GetStatus(It.IsAny<string?>())).Returns(new LicenseStatusInfo(50, "ok", "machine", "license.hnmo", true, true, "Host"));
        licences.Setup(l => l.Apply(It.IsAny<string?>())).Returns(new LicenseStatusInfo(10, "none", "machine", "license.hnmo", false));
        var service = new LicencePickupService(licences.Object, NullLogger<LicencePickupService>.Instance, TimeProvider.System, _ => state, isPrimaryHub: () => false);
        await service.RunOnceAsync(DateTime.UtcNow).ConfigureAwait(false);

        state = LicencePickupService.LicenceFileState.Missing();
        await service.RunOnceAsync(DateTime.UtcNow).ConfigureAwait(false);
        state = LicencePickupService.LicenceFileState.Present("A");
        await service.RunOnceAsync(DateTime.UtcNow).ConfigureAwait(false);
        licences.Verify(l => l.Apply(It.IsAny<string?>()), Times.Never);

        state = LicencePickupService.LicenceFileState.Missing();
        await service.RunOnceAsync(DateTime.UtcNow).ConfigureAwait(false);
        await service.RunOnceAsync(DateTime.UtcNow).ConfigureAwait(false);
        licences.Verify(l => l.Apply(It.IsAny<string?>()), Times.Once);
    }

    /// <summary>The computer's id that can't be read at the first try isn't replaced by the old one.</summary>
    [Test]
    public void MachineId_UnreadableForAMoment_IsReadAgain()
    {
        var tries = 0;
        var (id, isReal) = HostMachineIdentity.ReadMachineId(() => ++tries < 3 ? throw new IOException("busy") : "0123456789abcdef0123456789abcdef", TimeSpan.Zero);
        Assert.That(isReal, Is.True);
        Assert.That(id, Is.EqualTo(HostMachineIdentity.MachineIdOf("0123456789abcdef0123456789abcdef")));
        Assert.That(HostMachineIdentity.ReadMachineId(() => null, TimeSpan.Zero), Is.EqualTo((HostMachineIdentity.LegacyMachineId, false)));
        Assert.That(HostMachineIdentity.ReadMachineId(() => throw new IOException("gone"), TimeSpan.Zero), Is.EqualTo((HostMachineIdentity.LegacyMachineId, false)));
    }

    /// <summary>The hub's state file that can't be read or is damaged doesn't lower the plan.</summary>
    [Test]
    public void InDoubt_StateFileUnreadableOrDamaged_KeepsThePlan()
    {
        var licence = this.UsePlan("lic-state");
        File.WriteAllText(DeveloperHub.StateFile!, "{\"FirstHubUnre");
        Assert.That(LicensedPlayerLimit.ApplyLicence(licence), Is.EqualTo(50));
        File.Delete(DeveloperHub.StateFile!);
        Directory.CreateDirectory(DeveloperHub.StateFile!);
        Assert.That(LicensedPlayerLimit.ApplyLicence(licence), Is.EqualTo(50));
    }

    /// <summary>A state file another program holds for a moment doesn't look like an unlinked host at the start.</summary>
    [Test]
    public async Task LinkState_HeldForAMoment_IsReadAgainAsync()
    {
        var path = Path.Combine(this._tempDir.FullName, "link-state.json");
        File.WriteAllText(path, "{}");
        var held = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        var release = Task.Run(async () =>
        {
            await Task.Delay(150).ConfigureAwait(false);
            await held.DisposeAsync().ConfigureAwait(false);
        });

        var status = HostAccountLinkStore.ReadStatus(path, RealMachine, LegacyMachine, "folder");
        await release.ConfigureAwait(false);
        Assert.That(status.IsLinked, Is.False);
        Assert.That(status.ToString(), Does.Contain("Not linked").And.Not.Contain("Unable to read"));
    }

    /// <summary>The seasons go with the linked Hub account, not with the plan: a linked host keeps all four on the free tier, an unlinked one has one.</summary>
    [Test]
    public async Task Seasons_LinkedHostKeepsAllOnTheFreeTier_UnlinkedHasOneAsync()
    {
        this.UsePlan("lic-seasons");
        await this.BeatAsync("lic-seasons", DateTimeOffset.UtcNow, "withdrawn-extras", withdrawn: true, revision: 2).ConfigureAwait(false);
        Assert.That(LicensedPlayerLimit.Maximum, Is.EqualTo(10));

        var settings = new HostSettings { SeasonSixEnabled = true, SeasonNineEnabled = true, ArenaEnabled = true, ClassicEnabled = true };
        var linked = SeasonAdmissionService.EvaluateUnattendedBoot(settings, new HostHubLinkStatus(true, "h***@example.com", "account", ["google"], DateTimeOffset.UtcNow, "ok"));
        var unlinked = SeasonAdmissionService.EvaluateUnattendedBoot(settings, new HostHubLinkStatus(false, null, null, [], null, "Not linked"));
        Assert.Multiple(() =>
        {
            Assert.That(linked.PermittedSeasons, Is.EquivalentTo(new[] { HnmoSeasonInstance.SeasonSix, HnmoSeasonInstance.SeasonNine, HnmoSeasonInstance.Arena, HnmoSeasonInstance.Classic }));
            Assert.That(unlinked.PermittedSeasons, Has.Count.EqualTo(1));
        });
    }

    private sealed class LineLogger : ILogger<DeveloperHubWeeklyService>
    {
        public List<string> Lines { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            => this.Lines.Add(formatter(state, exception));
    }

    private sealed class OfflineHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => throw new HttpRequestException("no network");
    }

    /// <summary>A hub that refuses a message whose time is more than five minutes from its own.</summary>
    private sealed class ClockCheckingHandler(DateTimeOffset now, string lease) : HttpMessageHandler
    {
        public int Calls { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            this.Calls++;
            var body = JsonNode.Parse(await request.Content!.ReadAsStringAsync(cancellationToken).ConfigureAwait(false))!;
            var sent = DateTimeOffset.Parse(body["sentAtUtc"]!.GetValue<string>(), CultureInfo.InvariantCulture);
            var isFine = (sent - now).Duration() < TimeSpan.FromMinutes(5);
            var response = new HttpResponseMessage(isFine ? HttpStatusCode.OK : HttpStatusCode.BadRequest) { Content = new StringContent(isFine ? lease : "{}", Encoding.UTF8, "application/json") };
            response.Headers.Date = now;
            return response;
        }
    }
}
