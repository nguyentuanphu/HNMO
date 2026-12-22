// <copyright file="LicenceConcurrencyL6Tests.NewComputer.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading.Tasks;
using HNMO.GameLogic;
using HNMO.Integrity;
using HNMO.Interfaces;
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
        Assert.That(LicensedPlayerLimit.ApplyLicence(licence, DateTime.UtcNow + Grace - TimeSpan.FromHours(1)), Is.EqualTo(50));
        Assert.That(LicensedPlayerLimit.ApplyLicence(licence, DateTime.UtcNow + Grace + TimeSpan.FromHours(1)), Is.EqualTo(10));
        Assert.That(LicensedPlayerLimit.IsWaitingForConfirmation, Is.True);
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
        Assert.That(DeveloperHub.NewComputerNoted(DeveloperHub.LicenceFile), Is.Null);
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
            });
        }

        return licence;
    }
}
