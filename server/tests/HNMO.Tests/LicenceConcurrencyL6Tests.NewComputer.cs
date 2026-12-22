// <copyright file="LicenceConcurrencyL6Tests.NewComputer.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading.Tasks;
using HNMO.GameLogic;
using HNMO.Integrity;
using HNMO.Interfaces;
using HNMO.Startup;
using HNMO.Web.AdminPanel.Services;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using NUnit.Framework;

/// <summary>
/// A reinstalled computer has a new id and a new key: the paying host keeps the plan for 14 days and confirms the computer on the
/// hub (owner, 22 Dec 2026).
/// </summary>
public partial class LicenceConcurrencyL6Tests
{
    private const string FormerMachine = "0f0f0f0f0f0f0f0f";
    private const string Refused = """{"error":"machine-mismatch"}""";

    /// <summary>The plan stays on for 14 days, with a notice and the hub's button; a restart and a new check don't start them again.</summary>
    [Test]
    public async Task NewComputer_KeepsThePlanForFourteenDaysAsync()
    {
        var licence = this.UsePlanOfFormerComputer("lic-new");
        Assert.That(LicensedPlayerLimit.ApplyLicence(licence), Is.EqualTo(50), "before the hub answered");
        await RefuseAsync(Refused).ConfigureAwait(false);
        Assert.That(LicensedPlayerLimit.ReevaluateAndEnforce(DateTime.UtcNow), Is.EqualTo(50));
        Assert.That(LicensedPlayerLimit.HasVerifiedEntitlement, Is.True);

        var state = DeveloperHub.ReadState();
        Assert.That(state.HeartbeatStatus, Is.EqualTo(DeveloperHub.ConfirmComputerStatus));

        DeveloperHub.BeginHubContact(DateTime.UtcNow);
        DeveloperHub.RunOnForTests(Grace - TimeSpan.FromHours(1));
        Assert.That(LicensedPlayerLimit.ApplyLicence(licence, DateTime.UtcNow + Grace - TimeSpan.FromHours(1)), Is.EqualTo(50));
        DeveloperHub.RunOnForTests(TimeSpan.FromHours(2));
        Assert.That(LicensedPlayerLimit.ApplyLicence(licence, DateTime.UtcNow + Grace + TimeSpan.FromHours(1)), Is.EqualTo(10));
        Assert.That(LicensedPlayerLimit.IsWaitingForConfirmation, Is.True);
    }

    /// <summary>A clock that jumps ahead while the server runs doesn't end the days, whether this run or an earlier one noted the first use.</summary>
    /// <param name="wasRestarted">Whether an earlier run noted it.</param>
    [TestCase(true)]
    [TestCase(false)]
    public void NewComputer_ClockJumpsAheadWhileRunning_KeepsThePlan(bool wasRestarted)
    {
        var licence = this.UsePlanOfFormerComputer("lic-new-jump");
        var now = DateTime.UtcNow;
        DeveloperHub.BeginHubContact(now);
        Assert.That(LicensedPlayerLimit.ApplyLicence(licence, now), Is.EqualTo(50));
        if (wasRestarted)
        {
            DeveloperHub.ResetMemoryState();
            DeveloperHub.BeginHubContact(now);
        }

        Assert.That(LicensedPlayerLimit.ApplyLicence(licence, now.AddDays(60)), Is.EqualTo(50));
        Assert.That(LicensedPlayerLimit.ApplyLicence(licence, now.AddMinutes(1)), Is.EqualTo(50), "clock put right");

        DeveloperHub.RunOnForTests(Grace + TimeSpan.FromHours(1));
        Assert.That(LicensedPlayerLimit.ApplyLicence(licence, now + Grace + TimeSpan.FromHours(1)), Is.EqualTo(10), "the days are over");
    }

    /// <summary>A day the computer slept doesn't use up the wait for a clock that jumps ahead later.</summary>
    [Test]
    public void NewComputer_ClockJumpsAheadAfterTheComputerSlept_KeepsThePlan()
    {
        var licence = this.UsePlanOfFormerComputer("lic-new-slept");
        var now = DateTime.UtcNow;
        DeveloperHub.BeginHubContact(now);
        Assert.That(LicensedPlayerLimit.ApplyLicence(licence, now), Is.EqualTo(50));
        DeveloperHub.ResetMemoryState();
        DeveloperHub.BeginHubContact(now);
        Assert.That(LicensedPlayerLimit.ApplyLicence(licence, now.AddDays(1.2)), Is.EqualTo(50), "woke up");

        DeveloperHub.RunOnForTests(TimeSpan.FromHours(25));
        Assert.That(LicensedPlayerLimit.ApplyLicence(licence, now.AddDays(400)), Is.EqualTo(50), "the clock jumped");
        DeveloperHub.RunOnForTests(TimeSpan.FromHours(25));
        Assert.That(LicensedPlayerLimit.ApplyLicence(licence, now.AddDays(401)), Is.EqualTo(10), "a clock that stays there counts after a day");
    }

    /// <summary>
    /// A first use noted with a clock that is behind, but not behind the hub's last confirmation: when the clock is put right during
    /// that run, the note moves with it, so the host has all 14 days, also after a restart and in the folder's other realms.
    /// </summary>
    [Test]
    public void NewComputer_ClockPutRightDuringTheRun_MovesTheFirstUse()
    {
        var licence = this.UsePlanOfFormerComputer("lic-behind");
        var right = DateTime.UtcNow;
        var behind = right.AddDays(-15);
        DeveloperHub.BeginHubContact(behind);
        Assert.That(LicensedPlayerLimit.ApplyLicence(licence, behind), Is.EqualTo(50));

        DeveloperHub.RunOnForTests(TimeSpan.FromHours(1));
        Assert.That(LicensedPlayerLimit.ApplyLicence(licence, right.AddHours(1)), Is.EqualTo(50), "clock put right");
        Assert.Multiple(() =>
        {
            Assert.That(DeveloperHub.ReadState().NewComputerSinceUtc, Is.EqualTo(right).Within(TimeSpan.FromMinutes(1)));
            Assert.That(LicenceHighWaterStore.Read("lic-behind", RealMachine).Record?.NewComputerSinceUtc?.UtcDateTime, Is.EqualTo(right).Within(TimeSpan.FromMinutes(1)));
        });

        DeveloperHub.RunOnForTests(TimeSpan.FromDays(2));
        Assert.That(LicensedPlayerLimit.ApplyLicence(licence, right.AddDays(2).AddHours(1)), Is.EqualTo(50), "the corrected clock counts now");

        DeveloperHub.ResetMemoryState();
        DeveloperHub.BeginHubContact(right.AddDays(3));
        Assert.That(LicensedPlayerLimit.ApplyLicence(licence, right.AddDays(3)), Is.EqualTo(50), "after a restart");
        DeveloperHub.RunOnForTests(TimeSpan.FromDays(12));
        Assert.That(LicensedPlayerLimit.ApplyLicence(licence, right.AddDays(15)), Is.EqualTo(10), "the days are over");
    }

    /// <summary>A realm that read the first use another realm noted takes it over again when that realm put it right.</summary>
    [Test]
    public void NewComputer_FirstUsePutRightByAnotherRealm_Counts()
    {
        var licence = this.UsePlanOfFormerComputer("lic-behind-other");
        var right = DateTime.UtcNow;
        var behind = right.AddDays(-15);
        Assert.That(LicensedPlayerLimit.ApplyLicence(licence, behind), Is.EqualTo(50));
        DeveloperHub.ResetMemoryState();
        DeveloperHub.BeginHubContact(behind);
        Directory.Delete(LicenceHighWaterStore.StoreDirectoryOverrideForTests!, recursive: true);
        Assert.That(LicensedPlayerLimit.ApplyLicence(licence, behind), Is.EqualTo(50), "read from the save folder and noted for the computer");

        DeveloperHub.ChangeState(s => s.NewComputerSinceUtc = right);
        Assert.That(LicenceHighWaterStore.NoteNewComputer("lic-behind-other", RealMachine, right, misnotedUtc: behind), Is.EqualTo(new DateTimeOffset(right)));
        DeveloperHub.RunOnForTests(TimeSpan.FromDays(2));
        Assert.That(LicensedPlayerLimit.ApplyLicence(licence, right.AddHours(1)), Is.EqualTo(50));
        Assert.That(LicensedPlayerLimit.ApplyLicence(licence, right.AddHours(1)), Is.EqualTo(50));
        DeveloperHub.RunOnForTests(TimeSpan.FromDays(2));
        Assert.That(LicensedPlayerLimit.ApplyLicence(licence, right.AddDays(2)), Is.EqualTo(50));
        Assert.That(DeveloperHub.ReadState().NewComputerSinceUtc, Is.EqualTo(right));
    }

    /// <summary>The first day on this computer counts, wherever one of the two notes of it was lost.</summary>
    /// <param name="loseState">Whether the note in the save folder is lost; otherwise the computer's.</param>
    [TestCase(true)]
    [TestCase(false)]
    public void NewComputer_FirstDayIsRemembered(bool loseState)
    {
        var licence = this.UsePlanOfFormerComputer("lic-first-day");
        var start = DateTime.UtcNow.AddDays(-10);
        Assert.That(LicensedPlayerLimit.ApplyLicence(licence, start), Is.EqualTo(50));
        if (loseState)
        {
            DeveloperHub.ChangeState(s => (s.NewComputerLicenceId, s.NewComputerMachine, s.NewComputerSinceUtc) = (null, null, null));
        }
        else
        {
            Directory.Delete(LicenceHighWaterStore.StoreDirectoryOverrideForTests!, recursive: true);
        }

        Assert.That(LicensedPlayerLimit.ApplyLicence(licence, start.AddDays(13)), Is.EqualTo(50));
        Assert.That(LicensedPlayerLimit.ApplyLicence(licence, start.AddDays(14).AddMinutes(1)), Is.EqualTo(10));
    }

    /// <summary>The computer's own note keeps the first use. Only one in the future, made while the clock was wrong, is replaced.</summary>
    [Test]
    public void NewComputer_NoteKeepsTheFirstUse()
    {
        var first = DateTimeOffset.UtcNow.AddDays(-5);
        Assert.Multiple(() =>
        {
            Assert.That(LicenceHighWaterStore.NoteNewComputer("lic-note", RealMachine, first), Is.EqualTo(first));
            Assert.That(LicenceHighWaterStore.NoteNewComputer("lic-note", RealMachine, first.AddDays(4)), Is.EqualTo(first));
            Assert.That(LicenceHighWaterStore.Read("lic-note", RealMachine).Record?.NewComputerSinceUtc, Is.EqualTo(first));
            Assert.That(LicenceHighWaterStore.NoteNewComputer("lic-note", RealMachine, first.AddDays(-1)), Is.EqualTo(first.AddDays(-1)));
        });
    }

    /// <summary>The note alone is no confirmation by the hub: one without the endpoint is still no failed try.</summary>
    [Test]
    public async Task NewComputer_HubWithoutTheEndpoint_IsNoFailedTryAsync()
    {
        this.UsePlan("lic-note-404");
        Assert.That(LicenceHighWaterStore.NoteNewComputer("lic-note-404", RealMachine, DateTimeOffset.UtcNow.AddDays(-1)), Is.Not.Null);
        using var client = new HttpClient(new RecordingHandler(HttpStatusCode.NotFound, string.Empty));
        var result = await DeveloperHub.SendLicenceHeartbeatAsync(client, hasRealMachineIdOverride: true).ConfigureAwait(false);
        Assert.That(result.Error, Is.EqualTo("not-supported"));
        Assert.That(DeveloperHub.ReadState().FirstHubUnreachableUtc, Is.Null);
    }

    /// <summary>Confirmed on the hub: its answer for this computer clears the notice, and the replacement licence holds without days.</summary>
    [Test]
    public async Task NewComputer_ConfirmedOnTheHub_EndsTheNoticeAsync()
    {
        this.UsePlanOfFormerComputer("lic-confirmed");
        await RefuseAsync(Refused).ConfigureAwait(false);
        Assert.That((await this.BeatAsync("lic-confirmed", DateTimeOffset.UtcNow, revision: 2).ConfigureAwait(false)).Verified, Is.True);
        Assert.That(DeveloperHub.ReadState().HeartbeatStatus, Is.EqualTo("active"));

        this.UsePlan("lic-confirmed");
        Assert.That(LicensedPlayerLimit.ReevaluateAndEnforce(DateTime.UtcNow), Is.EqualTo(50));
        Assert.That(LicensedPlayerLimit.ReevaluateAndEnforce(DateTime.UtcNow + Grace + Grace), Is.EqualTo(50));
    }

    /// <summary>A signed withdrawal ends the plan at once, also in these days.</summary>
    [Test]
    public async Task NewComputer_SignedWithdrawal_EndsThePlanAsync()
    {
        var licence = this.UsePlanOfFormerComputer("lic-new-withdrawn");
        Assert.That(LicensedPlayerLimit.ApplyLicence(licence), Is.EqualTo(50));
        await this.BeatAsync("lic-new-withdrawn", DateTimeOffset.UtcNow, "withdrawn-extras", withdrawn: true, revision: 2).ConfigureAwait(false);
        Assert.That(LicensedPlayerLimit.ReevaluateAndEnforce(DateTime.UtcNow), Is.EqualTo(10));
    }

    /// <summary>The licence file alone, in a folder in which the hub never confirmed it, is another computer's licence as before.</summary>
    [Test]
    public async Task OtherComputersLicence_InAnotherFolder_StaysRefusedAsync()
    {
        var licence = this.UsePlanOfFormerComputer("lic-foreign", wasConfirmedHere: false);
        Assert.That(LicensedPlayerLimit.ApplyLicence(licence), Is.EqualTo(10));
        await RefuseAsync(Refused).ConfigureAwait(false);
        Assert.That(LicensedPlayerLimit.ReevaluateAndEnforce(DateTime.UtcNow), Is.EqualTo(10));
        Assert.That(DeveloperHub.ReadState().HeartbeatStatus, Is.EqualTo("machine-mismatch"));
        Assert.That(DeveloperHub.NewComputerNoted(DeveloperHub.LicenceFile, DateTime.UtcNow), Is.Null);
    }

    /// <summary>A reinstalled computer often starts with a wrong clock: once it is right, the 14 days start, in both places they are noted in.</summary>
    [Test]
    public void NewComputer_FirstUseNotedWithAWrongClock_StillHasFourteenDays()
    {
        var licence = this.UsePlanOfFormerComputer("lic-wrong-clock");
        var wrong = new DateTime(2020, 1, 1, 0, 5, 0, DateTimeKind.Utc);
        var right = DateTime.UtcNow;
        Assert.That(LicensedPlayerLimit.ApplyLicence(licence, wrong), Is.EqualTo(50));
        Assert.That(LicensedPlayerLimit.ApplyLicence(licence, wrong.AddHours(1)), Is.EqualTo(50));
        Assert.That(LicensedPlayerLimit.ApplyLicence(licence, right), Is.EqualTo(50), "clock put right");
        Assert.Multiple(() =>
        {
            Assert.That(DeveloperHub.ReadState().NewComputerSinceUtc, Is.EqualTo(right));
            Assert.That(LicenceHighWaterStore.Read("lic-wrong-clock", RealMachine).Record?.NewComputerSinceUtc?.UtcDateTime, Is.EqualTo(right));
        });
        Assert.That(LicensedPlayerLimit.ApplyLicence(licence, right + Grace - TimeSpan.FromHours(1)), Is.EqualTo(50));
        Assert.That(LicensedPlayerLimit.ApplyLicence(licence, right + Grace + TimeSpan.FromHours(1)), Is.EqualTo(10));
    }

    /// <summary>An outage the former computer noted in the save folder doesn't shorten the days of the new one.</summary>
    [Test]
    public async Task NewComputer_OutageOfTheFormerComputer_DoesNotCountAsync()
    {
        var licence = this.UsePlanOfFormerComputer("lic-old-outage");
        var now = DateTime.UtcNow;
        DeveloperHub.ChangeState(s => (s.FirstHubUnreachableUtc, s.LastHubFailedUtc) = (now.AddDays(-13), now.AddDays(-1)));
        DeveloperHub.BeginHubContact(now);
        Assert.That(LicensedPlayerLimit.ApplyLicence(licence, now), Is.EqualTo(50));
        await RefuseAsync(Refused).ConfigureAwait(false);
        Assert.That(LicensedPlayerLimit.ApplyLicence(licence, now.AddDays(2)), Is.EqualTo(50));
    }

    /// <summary>A state file that is held or damaged while the server runs doesn't end the plan; a damaged one is kept aside before it is written anew.</summary>
    /// <param name="isDamaged">Whether it is damaged; otherwise another program holds it.</param>
    [TestCase(true)]
    [TestCase(false)]
    public void NewComputer_StateFileHeldOrDamaged_KeepsThePlan(bool isDamaged)
    {
        var licence = this.UsePlanOfFormerComputer("lic-state-lost");
        Assert.That(LicensedPlayerLimit.ApplyLicence(licence), Is.EqualTo(50));
        if (!isDamaged)
        {
            using var held = new FileStream(DeveloperHub.StateFile!, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            Assert.That(LicensedPlayerLimit.ReevaluateAndEnforce(DateTime.UtcNow), Is.EqualTo(50));
            return;
        }

        File.WriteAllText(DeveloperHub.StateFile!, "{\"x");
        Assert.That(LicensedPlayerLimit.ReevaluateAndEnforce(DateTime.UtcNow), Is.EqualTo(50));

        // The next write keeps what the state had, and the damaged file.
        DeveloperHub.ChangeState(s => s.SetupTriedUtc = DateTime.UtcNow);
        Assert.That(DeveloperHub.ReadState().PlanConfirmedMachine, Is.EqualTo(FormerMachine));
        Assert.That(File.ReadAllText(DeveloperHub.StateFile + ".damaged"), Is.EqualTo("{\"x"));
        Assert.That(LicensedPlayerLimit.ReevaluateAndEnforce(DateTime.UtcNow), Is.EqualTo(50));
    }

    /// <summary>A state file found damaged or lost at a restart: this computer's own note of the first use keeps the plan, and its days go on.</summary>
    /// <param name="content">What the file has now; null: it is gone.</param>
    [TestCase("{\"x")]
    [TestCase(null)]
    public void NewComputer_StateFileDamagedAtARestart_KeepsThePlan(string? content)
    {
        var licence = this.UsePlanOfFormerComputer("lic-state-restart");
        var start = DateTime.UtcNow.AddDays(-10);
        Assert.That(LicensedPlayerLimit.ApplyLicence(licence, start), Is.EqualTo(50));
        if (content is null)
        {
            File.Delete(DeveloperHub.StateFile!);
        }
        else
        {
            File.WriteAllText(DeveloperHub.StateFile!, content);
        }

        DeveloperHub.ResetMemoryState();
        LicenceHighWaterStore.ClearReadCache();
        Assert.That(LicensedPlayerLimit.ApplyLicence(licence, start.AddDays(13)), Is.EqualTo(50));
        Assert.That(LicensedPlayerLimit.ApplyLicence(licence, start.AddDays(14).AddMinutes(1)), Is.EqualTo(10));
    }

    /// <summary>
    /// Once the hub confirmed this computer, the plan stays, also when the replacement licence didn't come or can't be saved, after a
    /// restart and with one of the two places lost.
    /// </summary>
    /// <param name="lose">What is lost before the restart.</param>
    [TestCase("nothing")]
    [TestCase("state")]
    [TestCase("record")]
    public async Task NewComputer_ConfirmedWithoutAReplacement_KeepsThePlanAsync(string lose)
    {
        var licence = this.UsePlanOfFormerComputer("lic-no-replacement");
        var now = DateTime.UtcNow;
        Assert.That(LicensedPlayerLimit.ApplyLicence(licence, now.AddDays(-13)), Is.EqualTo(50));
        Assert.That((await this.BeatAsync("lic-no-replacement", DateTimeOffset.UtcNow, revision: 2).ConfigureAwait(false)).Verified, Is.True);
        Assert.That(ServerPlanText.HeartbeatAlert(DeveloperHub.ReadState()), Is.Null);
        Assert.That(LicensedPlayerLimit.ApplyLicence(licence, now.AddDays(2)), Is.EqualTo(50));

        if (lose == "state")
        {
            File.Delete(DeveloperHub.StateFile!);
        }
        else if (lose == "record")
        {
            Directory.Delete(LicenceHighWaterStore.StoreDirectoryOverrideForTests!, recursive: true);
        }

        DeveloperHub.ResetMemoryState();
        LicenceHighWaterStore.ClearReadCache();
        Assert.That(LicensedPlayerLimit.ApplyLicence(licence, now.AddDays(40)), Is.EqualTo(50));
    }

    /// <summary>The replacement for this computer is taken at the same revision, too; never an older one, a withdrawn one or one for yet another computer.</summary>
    [Test]
    public void NewComputer_ReplacementAtTheSameRevision_MayReplace()
    {
        string Licence(string machine, int revision) => Encoding.UTF8.GetString(this.SignLicenceJson($$"""{"id":"lic-same-revision","licensee":"Host","maxPlayers":50,"machine":"{{machine}}","revision":{{revision}}}"""));
        var former = Licence(FormerMachine, 3);
        var here = Licence(RealMachine, 3);
        Assert.Multiple(() =>
        {
            Assert.That(DeveloperHub.MayReplace(former, here), Is.True);
            Assert.That(DeveloperHub.MayReplace(former, Licence(RealMachine, 2)), Is.False, "older");
            Assert.That(DeveloperHub.MayReplace(former, Licence("1111111111111111", 3)), Is.False, "yet another computer");
            Assert.That(DeveloperHub.MayReplace(here, former), Is.False, "back to the former computer");
            Assert.That(DeveloperHub.MayReplace(here, here), Is.False, "the same again");
        });

        DeveloperHub.ChangeState(s => s.WithdrawnLicences.Add("lic-same-revision"));
        Assert.That(DeveloperHub.MayReplace(former, here), Is.False, "withdrawn");
    }

    /// <summary>
    /// What the hub sends is installed over the licence bound to the former computer (revision 3): one for this computer at the same
    /// revision, or another licence id, whose revisions start low again; never an older revision of the same id.
    /// </summary>
    /// <param name="id">The id of the licence the hub sends.</param>
    /// <param name="revision">Its revision.</param>
    /// <param name="isInstalled">Whether it is saved and used.</param>
    [TestCase("lic-installed", 3, true)]
    [TestCase("lic-installed", 2, false)]
    [TestCase("lic-another-id", 1, true)]
    public async Task NewComputer_ReplacementFromTheHub_IsInstalledByIdAndRevisionAsync(string id, int revision, bool isInstalled)
    {
        string Licence(string licenceId, string machine, int number) => Encoding.UTF8.GetString(this.SignLicenceJson($$"""{"id":"{{licenceId}}","licensee":"Host","maxPlayers":50,"expires":"2099-12-31","machine":"{{machine}}","revision":{{number}}}"""));
        this.UsePlanOfFormerComputer("lic-installed");
        DeveloperHub.LicenceFile = Licence("lic-installed", FormerMachine, 3);
        var replacement = Licence(id, RealMachine, revision);
        var path = Path.Combine(this._tempDir.FullName, "license.hnmo");
        var status = new LicenseStatusInfo(50, "ok", RealMachine, path, true, true, "Host");
        var licences = new Mock<IHostLicenseProvider>();
        licences.Setup(l => l.Check(It.IsAny<byte[]>())).Returns(status);
        licences.Setup(l => l.GetStatus(It.IsAny<string?>())).Returns(status);
        licences.Setup(l => l.Apply(It.IsAny<string?>())).Returns(status);
        Assert.That(await HubLicenceInstaller.InstallAsync(replacement, licences.Object, NullLogger.Instance).ConfigureAwait(false), isInstalled ? Is.Not.Null : Is.Null);
        Assert.That(File.Exists(path) ? File.ReadAllText(path) : null, Is.EqualTo(isInstalled ? replacement : null));
    }

    /// <summary>The notice and the button are there from the first day, also when the hub didn't answer or answered something else.</summary>
    /// <param name="answer">The hub's status; 0: no connection.</param>
    [TestCase(0)]
    [TestCase(404)]
    [TestCase(500)]
    public async Task NewComputer_HubDidNotRefuse_StillShowsTheNoticeAsync(int answer)
    {
        var licence = this.UsePlanOfFormerComputer("lic-notice");
        var start = DateTime.UtcNow.AddDays(-5);
        Assert.That(LicensedPlayerLimit.ApplyLicence(licence, start), Is.EqualTo(50));
        using var client = new HttpClient(answer == 0 ? new OfflineHandler() : new RecordingHandler((HttpStatusCode)answer, string.Empty));
        await DeveloperHub.SendLicenceHeartbeatAsync(client, hasRealMachineIdOverride: true).ConfigureAwait(false);

        var state = DeveloperHub.ReadState();
        var until = start.AddDays(DeveloperHub.HubOfflineGraceDays).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        Assert.That(ServerPlanText.IsComputerToConfirm(state), Is.True);
        Assert.That(ServerPlanText.ConfirmComputerUrl, Is.Not.Empty);
        Assert.That(ServerPlanText.HeartbeatAlert(state)?.En, Does.Contain("Confirm this computer").And.Contain(until));
        Assert.That(ServerPlanText.HeartbeatAlert(state)?.Vi, Does.Contain("xác nhận máy này").And.Contain(until));
    }

    /// <summary>After the days the host is told to confirm the computer: being online again isn't enough.</summary>
    [Test]
    public void NewComputer_AfterTheDays_NoticeSaysToConfirm()
    {
        var licence = this.UsePlanOfFormerComputer("lic-days-over");
        LicensedPlayerLimit.ApplyLicence(licence, DateTime.UtcNow.AddDays(-15));
        Assert.That(LicensedPlayerLimit.ReevaluateAndEnforce(DateTime.UtcNow), Is.EqualTo(10));
        var state = DeveloperHub.ReadState();
        Assert.That(ServerPlanText.IsComputerToConfirm(state), Is.True);
        Assert.That(ServerPlanText.HeartbeatAlert(state)?.En, Does.Contain("Confirm this computer").And.Contain("10-player").And.Contain("then comes back"));
        Assert.That(ServerPlanText.HeartbeatAlert(state)?.Vi, Does.Contain("xác nhận máy này").And.Contain("10 người chơi").And.Contain("Sau đó gói tự trở lại"));
    }

    /// <summary>With the hub switched off a reinstalled computer keeps the plan 14 days as well; the host is told to switch it on and confirm.</summary>
    [Test]
    public void NewComputer_HubSwitchedOff_KeepsThePlanWithANotice()
    {
        var licence = this.UsePlanOfFormerComputer("lic-hub-off");
        Environment.SetEnvironmentVariable(DeveloperHubAddress.EnvironmentVariableName, "off");
        var now = DateTime.UtcNow;
        Assert.That(LicensedPlayerLimit.ApplyLicence(licence, now), Is.EqualTo(50));
        var state = DeveloperHub.ReadState();
        Assert.That(ServerPlanText.HeartbeatAlert(state)?.En, Does.Contain("The plan stays on until").And.Contain("switched off").And.Contain("Confirm this computer"));
        Assert.That(ServerPlanText.HeartbeatAlert(state)?.Vi, Does.Contain("Gói vẫn bật đến ngày").And.Contain("đang tắt").And.Contain("xác nhận máy này"));

        Assert.That(LicensedPlayerLimit.ApplyLicence(licence, now + Grace - TimeSpan.FromHours(1)), Is.EqualTo(50));
        Assert.That(LicensedPlayerLimit.ApplyLicence(licence, now + Grace + TimeSpan.FromHours(1)), Is.EqualTo(10));
        Assert.That(ServerPlanText.HeartbeatAlert(DeveloperHub.ReadState())?.En, Does.Contain("switched off").And.Contain("10-player"));
    }

    /// <summary>Where neither place can be written the days are counted all the same.</summary>
    [Test]
    public void NewComputer_NothingCanBeSaved_TheDaysStillCount()
    {
        var licence = this.UsePlanOfFormerComputer("lic-read-only");
        var blocker = Path.Combine(this._tempDir.FullName, "blocker");
        File.WriteAllText(blocker, string.Empty);
        LicenceHighWaterStore.StoreDirectoryOverrideForTests = Path.Combine(blocker, "store");
        LicenceHighWaterStore.ClearReadCache();

        // A name so long that the new text can't be written beside it, on every system and as every user.
        var content = File.ReadAllText(DeveloperHub.StateFile!);
        DeveloperHub.StateFile = Path.Combine(this._tempDir.FullName, new string('s', 250));
        File.WriteAllText(DeveloperHub.StateFile, content);

        var now = DateTime.UtcNow;
        Assert.That(LicensedPlayerLimit.ApplyLicence(licence, now), Is.EqualTo(50));
        Assert.That(LicensedPlayerLimit.ApplyLicence(licence, now + Grace - TimeSpan.FromHours(1)), Is.EqualTo(50));
        Assert.That(LicensedPlayerLimit.ApplyLicence(licence, now + Grace + TimeSpan.FromHours(1)), Is.EqualTo(10));
        Assert.That(File.ReadAllText(DeveloperHub.StateFile), Is.EqualTo(content), "nothing was saved");
    }

    /// <summary>The note in the save folder counts only for the computer it was made on.</summary>
    [Test]
    public void NewComputer_NoteInTheFolder_CountsOnlyForItsComputer()
    {
        var licence = this.UsePlanOfFormerComputer("lic-third");
        var now = DateTime.UtcNow;
        LicensedPlayerLimit.ApplyLicence(licence, now.AddDays(-15));
        Assert.That(LicensedPlayerLimit.ApplyLicence(licence, now), Is.EqualTo(10));
        DeveloperHub.MachineId = "1111111111111111";
        Assert.That(LicensedPlayerLimit.ApplyLicence(licence, now), Is.EqualTo(50));
        DeveloperHub.MachineId = RealMachine;
        Assert.That(LicensedPlayerLimit.ApplyLicence(licence, now), Is.EqualTo(10));
    }

    /// <summary>Only the hub's acceptance of the plan is a confirmation of the folder.</summary>
    /// <param name="status">The status in the hub's signed answer.</param>
    /// <param name="isWithdrawn">Whether it withdraws the plan.</param>
    /// <param name="expected">The players then.</param>
    [TestCase("active", false, 50)]
    [TestCase("concurrent-flagged", false, 50)]
    [TestCase("legacy-rejected", false, 10)]
    [TestCase("withdrawn-extras", true, 10)]
    public async Task OnlyAnAcceptedAnswerCountsAsConfirmationAsync(string status, bool isWithdrawn, int expected)
    {
        var licence = this.UsePlanOfFormerComputer("lic-accepted", wasConfirmedHere: false);
        Assert.That(LicensedPlayerLimit.ApplyLicence(licence), Is.EqualTo(10));
        Assert.That((await this.BeatAsync("lic-accepted", DateTimeOffset.UtcNow, status, isWithdrawn).ConfigureAwait(false)).Verified, Is.True);
        Assert.That(LicensedPlayerLimit.ApplyLicence(licence), Is.EqualTo(expected));
    }

    /// <summary>A hub answer keeps the first use in this computer's record.</summary>
    [Test]
    public void HubAnswer_KeepsTheFirstUseInTheComputersRecord()
    {
        var first = DateTimeOffset.UtcNow.AddDays(-3);
        Assert.That(LicenceHighWaterStore.NoteNewComputer("lic-kept-note", RealMachine, first), Is.EqualTo(first));
        Assert.That(LicenceHighWaterStore.TryAdvance("lic-kept-note", RealMachine, DateTimeOffset.UtcNow), Is.True);
        Assert.That(LicenceHighWaterStore.Read("lic-kept-note", RealMachine).Record?.NewComputerSinceUtc, Is.EqualTo(first));
    }

    /// <summary>A licence file that is only being checked (the host picks one in the admin panel) gets no 14 days; the folder's own does.</summary>
    [Test]
    public void LicenceOnlyBeingChecked_GetsNoDays()
    {
        var licence = this.UsePlanOfFormerComputer("lic-only-checked");
        var provider = new HNMO.Startup.Program.HostLicenseProvider((b, d) => PlayerLicense.Check(b, this._hubPubPem, RealMachine, d));
        DeveloperHub.LicenceFile = null;
        Assert.That(provider.Check(licence).IsValid, Is.False);
        Assert.That(DeveloperHub.ReadState().NewComputerSinceUtc, Is.Null);

        DeveloperHub.LicenceFile = Encoding.UTF8.GetString(licence);
        Assert.That(provider.Check(licence).IsValid, Is.True);
    }

    /// <summary>The first use is noted under the record's lock, so programs of the folder that start together don't lose each other's change.</summary>
    [Test]
    public async Task NewComputer_FirstUseWaitsForAnotherProgramsChangeAsync()
    {
        var now = DateTimeOffset.UtcNow;
        Assert.That(LicenceHighWaterStore.TryAdvance("lic-two-programs", RealMachine, now.AddDays(-1)), Is.True);
        var record = Directory.GetFiles(LicenceHighWaterStore.StoreDirectoryOverrideForTests!).Single(f => Path.GetExtension(f) is ".json" or ".bin");
        Task<DateTimeOffset?> noting;
        using (SharedStateFile.Lock(record))
        {
            noting = Task.Run(() => LicenceHighWaterStore.NoteNewComputer("lic-two-programs", RealMachine, now));
            await Task.Delay(300).ConfigureAwait(false);
            Assert.That(noting.IsCompleted, Is.False);
        }

        Assert.That(await noting.ConfigureAwait(false), Is.EqualTo(now));
    }

    /// <summary>At the start the log doesn't say the licence is refused when it is kept.</summary>
    [Test]
    public void NewComputer_LogAtTheStart_SaysThatThePlanIsKept()
    {
        var licence = this.UsePlanOfFormerComputer("lic-start-log");
        var refused = PlayerLicense.Check(licence, this._hubPubPem, RealMachine, DateOnly.FromDateTime(DateTime.UtcNow));
        Assert.That(refused.IsValid, Is.False);
        Assert.That(LicensedPlayerLimit.ApplyLicence(licence), Is.EqualTo(50));
        Assert.That(HNMO.Startup.Program.LicenceMessageAtStart(refused), Does.Contain("stays in use").And.Contain("50 players"));

        licence = this.UsePlanOfFormerComputer("lic-start-refused", wasConfirmedHere: false);
        refused = PlayerLicense.Check(licence, this._hubPubPem, RealMachine, DateOnly.FromDateTime(DateTime.UtcNow));
        Assert.That(LicensedPlayerLimit.ApplyLicence(licence), Is.EqualTo(10));
        Assert.That(HNMO.Startup.Program.LicenceMessageAtStart(refused), Is.EqualTo(refused.Message));
    }

    /// <summary>The same computer id with a new key (the key's file was lost): the plan stays on and the notice names the hub.</summary>
    [Test]
    public async Task NewKey_KeepsThePlanWithTheNoticeAsync()
    {
        this.UsePlan("lic-new-key");
        await this.BeatAsync("lic-new-key", DateTimeOffset.UtcNow).ConfigureAwait(false);
        await RefuseAsync("""{"error":"proof-key-mismatch"}""").ConfigureAwait(false);
        Assert.That(LicensedPlayerLimit.ReevaluateAndEnforce(DateTime.UtcNow), Is.EqualTo(50));
        Assert.That(DeveloperHub.ReadState().HeartbeatStatus, Is.EqualTo(DeveloperHub.ConfirmComputerStatus));
        Assert.That(LicensedPlayerLimit.ReevaluateAndEnforce(DateTime.UtcNow + Grace - TimeSpan.FromHours(1)), Is.EqualTo(50));
    }

    private static async Task RefuseAsync(string answer)
    {
        using var client = new HttpClient(new RecordingHandler(HttpStatusCode.Forbidden, answer));
        Assert.That((await DeveloperHub.SendLicenceHeartbeatAsync(client, hasRealMachineIdOverride: true).ConfigureAwait(false)).Verified, Is.False);
    }

    /// <summary>The folder's plan is bound to the id this computer had before it was reinstalled.</summary>
    private byte[] UsePlanOfFormerComputer(string id, bool wasConfirmedHere = true)
    {
        var licence = this.SignLicenceJson($$"""{"id":"{{id}}","licensee":"Host","maxPlayers":50,"expires":"2099-12-31","machine":"{{FormerMachine}}"}""");
        DeveloperHub.BootIdOverrideForTests = ContinuityBootId;
        DeveloperHub.LicenceFile = Encoding.UTF8.GetString(licence);
        this.UseEvaluator();
        LicensedPlayerLimit.SetBoundLicenseEvaluatorForTests((b, d, machine) => PlayerLicense.Check(b, this._hubPubPem, machine, d));
        if (wasConfirmedHere)
        {
            DeveloperHub.ChangeState(s =>
            {
                s.HeartbeatLicenceId = id;
                s.HeartbeatRevision = 1;
                s.LastHeartbeatHubUtc = DateTime.UtcNow.AddDays(-20);
                s.LastHeartbeatUtc = DateTime.UtcNow.AddDays(-20);
                s.PlanConfirmedHubUtc = DateTime.UtcNow.AddDays(-20);
                s.PlanConfirmedMachine = FormerMachine;
            });
        }

        return licence;
    }
}
