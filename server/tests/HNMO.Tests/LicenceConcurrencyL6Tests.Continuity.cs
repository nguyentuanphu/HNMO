// <copyright file="LicenceConcurrencyL6Tests.Continuity.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using HNMO.GameLogic;
using HNMO.Integrity;
using HNMO.Interfaces;
using HNMO.Startup;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using NUnit.Framework;

/// <summary>
/// A paying host keeps the plan's limit through disk errors, a wrong clock, an update and a folder of several realms, and gets it
/// back by itself; a free host is never held up.
/// </summary>
public partial class LicenceConcurrencyL6Tests
{
    private const string ContinuityBootId = "99999999-9999-4999-8999-999999999999";

    /// <summary>A record that doesn't verify (a backup from elsewhere, a lost key) is in doubt: the plan stays on, the next verified answer writes it again.</summary>
    [Test]
    public async Task StoredTime_NotVerified_KeepsThePlanAndIsReplacedByTheNextVerifiedAnswerAsync()
    {
        this.UsePlan("lic-heal");
        LicenceHighWaterStore.ForceUnixFormatForTests = true;
        LicenceHighWaterStore.UnixSecretOverrideForTests = () => Encoding.UTF8.GetBytes("continuity-secret-one-32-bytes!!");
        var first = DateTimeOffset.UtcNow;
        Assert.That((await this.BeatAsync("lic-heal", first).ConfigureAwait(false)).Verified, Is.True);
        Assert.That(DeveloperHub.IsPlanRecordUnusable(DeveloperHub.LicenceFile), Is.False);

        LicenceHighWaterStore.UnixSecretOverrideForTests = () => Encoding.UTF8.GetBytes("continuity-secret-two-32-bytes!!");
        LicenceHighWaterStore.ClearReadCache();
        Assert.That(LicenceHighWaterStore.Read("lic-heal", RealMachine).IsTampered, Is.True);
        Assert.That(LicensedPlayerLimit.ReevaluateAndEnforce(DateTime.UtcNow), Is.EqualTo(50));
        Assert.That(DeveloperHub.IsPlanRecordUnusable(DeveloperHub.LicenceFile), Is.True);

        // Not signed by the hub, or older than what the hub confirmed before: the record isn't written.
        using (var client = new HttpClient(new RecordingHandler(HttpStatusCode.OK, "{}")))
        {
            Assert.That((await DeveloperHub.SendLicenceHeartbeatAsync(client, hasRealMachineIdOverride: true).ConfigureAwait(false)).Verified, Is.False);
        }

        Assert.That((await this.BeatAsync("lic-heal", first.AddHours(-1)).ConfigureAwait(false)).Verified, Is.False);
        Assert.That(LicenceHighWaterStore.Read("lic-heal", RealMachine).IsValid, Is.False);

        Assert.That((await this.BeatAsync("lic-heal", first.AddMinutes(1)).ConfigureAwait(false)).Verified, Is.True);
        Assert.That(LicenceHighWaterStore.Read("lic-heal", RealMachine).IsValid, Is.True);
        Assert.That(LicensedPlayerLimit.ReevaluateAndEnforce(DateTime.UtcNow), Is.EqualTo(50));
        Assert.That(DeveloperHub.IsPlanRecordUnusable(DeveloperHub.LicenceFile), Is.False);
    }

    /// <summary>A stored time that can't be read (power cut, disk error, lost key) counts as none and is written again.</summary>
    /// <param name="content">The file's content; null: the key beside it is lost.</param>
    [TestCase("")]
    [TestCase("\0\0\0\0\0\0\0\0")]
    [TestCase("{\"payloadBase64\":\"eyJ2")]
    [TestCase(null)]
    public void StoredTime_Unreadable_KeepsThePlansLimit(string? content)
    {
        LicenceHighWaterStore.ForceUnixFormatForTests = true;
        var licence = this.UsePlan("lic-damaged");
        var now = DateTimeOffset.UtcNow;
        Assert.That(LicenceHighWaterStore.TryAdvance("lic-damaged", RealMachine, now), Is.True);
        var directory = LicenceHighWaterStore.StoreDirectoryOverrideForTests!;
        if (content is null)
        {
            File.Delete(Path.Combine(directory, ".hw.key"));
        }
        else
        {
            File.WriteAllText(Directory.GetFiles(directory, "*.json").Single(), content);
        }

        Assert.That(LicensedPlayerLimit.ApplyLicence(licence, now.UtcDateTime), Is.EqualTo(50));
        Assert.That(LicenceHighWaterStore.TryAdvance("lic-damaged", RealMachine, now.AddHours(1)), Is.True);
        Assert.That(LicenceHighWaterStore.Read("lic-damaged", RealMachine).Record?.LastHubUtc, Is.EqualTo(now.AddHours(1)));
    }

    /// <summary>A damaged key beside the stored time is replaced by the next verified answer, too.</summary>
    [Test]
    public void StoredTime_DamagedKey_IsReplaced()
    {
        LicenceHighWaterStore.ForceUnixFormatForTests = true;
        var now = DateTimeOffset.UtcNow;
        Assert.That(LicenceHighWaterStore.TryAdvance("lic-key", RealMachine, now), Is.True);
        File.WriteAllBytes(Path.Combine(LicenceHighWaterStore.StoreDirectoryOverrideForTests!, ".hw.key"), new byte[5]);

        Assert.That(LicenceHighWaterStore.TryAdvance("lic-key", RealMachine, now.AddHours(1)), Is.True);
        Assert.That(LicenceHighWaterStore.Read("lic-key", RealMachine).IsValid, Is.True);
    }

    /// <summary>The days offline are measured on this computer's own clock: a wrong one neither ends them early nor makes them longer.</summary>
    /// <param name="clockOffsetHours">How far the clock is from the hub's.</param>
    [TestCase(-1)]
    [TestCase(-72)]
    [TestCase(24 * 20)]
    public void WrongClock_NeitherEndsNorExtendsTheGrace(int clockOffsetHours)
    {
        var licence = this.UsePlan("lic-clock");
        var hub = new DateTimeOffset(2026, 12, 20, 12, 0, 0, TimeSpan.Zero);
        var local = hub.AddHours(clockOffsetHours);
        Assert.That(LicenceHighWaterStore.TryAdvance("lic-clock", RealMachine, hub, localUtc: local), Is.True);
        foreach (var day in new[] { 0, 5, 10 })
        {
            LicenceHighWaterStore.MarkUnconfirmed("lic-clock", RealMachine, local.AddDays(day));
        }

        Assert.Multiple(() =>
        {
            Assert.That(LicensedPlayerLimit.ApplyLicence(licence, local.AddMinutes(1).UtcDateTime), Is.EqualTo(50));
            Assert.That(LicensedPlayerLimit.ApplyLicence(licence, local.AddDays(DeveloperHub.HubOfflineGraceDays).AddMinutes(-1).UtcDateTime), Is.EqualTo(50));
            Assert.That(LicensedPlayerLimit.ApplyLicence(licence, local.AddDays(DeveloperHub.HubOfflineGraceDays).UtcDateTime), Is.EqualTo(10));
        });
    }

    /// <summary>A hub without the endpoint (404, 405, 501) starts no grace; a hub that fails does.</summary>
    /// <param name="status">The hub's answer.</param>
    /// <param name="startsGrace">Whether the hub-offline days start.</param>
    [TestCase(HttpStatusCode.NotFound, false)]
    [TestCase(HttpStatusCode.MethodNotAllowed, false)]
    [TestCase(HttpStatusCode.NotImplemented, false)]
    [TestCase(HttpStatusCode.InternalServerError, true)]
    public async Task MissingEndpoint_IsNotAnUnreachableHubAsync(HttpStatusCode status, bool startsGrace)
    {
        this.UsePlan("lic-404");
        using var client = new HttpClient(new RecordingHandler(status, "<html>Not here</html>"));
        var result = await DeveloperHub.SendLicenceHeartbeatAsync(client, hasRealMachineIdOverride: true).ConfigureAwait(false);

        Assert.That(result.Verified, Is.False);
        Assert.That(result.Error, Is.EqualTo(startsGrace ? "http-500" : "not-supported"));
        Assert.That(DeveloperHub.ReadState().FirstHubUnreachableUtc.HasValue, Is.EqualTo(startsGrace));
        Assert.That(DeveloperHub.IsHeartbeatDue(DateTime.UtcNow), Is.True);
    }

    /// <summary>The limit comes back without a restart once the hub is reached again; who is in the game stays in.</summary>
    [Test]
    public void LimitFallsAndComesBack_PlayersStayIn()
    {
        this.UsePlan("lic-back");
        var now = DateTime.UtcNow;
        for (var i = 0; i < 20; i++)
        {
            Assert.That(LicensedPlayerLimit.TryAdmit(null, $"player{i}"), Is.True);
        }

        DeveloperHub.ChangeState(s => s.FirstHubUnreachableUtc = now.AddDays(-DeveloperHub.HubOfflineGraceDays));
        Assert.That(LicensedPlayerLimit.TryAdmit(null, "late"), Is.False);
        Assert.Multiple(() =>
        {
            Assert.That(LicensedPlayerLimit.Maximum, Is.EqualTo(10));
            Assert.That(LicensedPlayerLimit.IsWaitingForConfirmation, Is.True);
            Assert.That(LicensedPlayerLimit.Count, Is.EqualTo(20));
            Assert.That(LicensedPlayerLimit.TryAdmit(null, "player3"), Is.True, "an account that is in may log in again");
        });

        DeveloperHub.ChangeState(s => s.FirstHubUnreachableUtc = null);
        Assert.Multiple(() =>
        {
            Assert.That(LicensedPlayerLimit.TryAdmit(null, "late"), Is.True);
            Assert.That(LicensedPlayerLimit.Maximum, Is.EqualTo(50));
            Assert.That(LicensedPlayerLimit.IsWaitingForConfirmation, Is.False);
        });
    }

    /// <summary>Asking for the limit doesn't read the stored time from the disk each time; a verified answer counts at once.</summary>
    [Test]
    public void StoredTime_IsAnsweredFromMemoryForAMoment()
    {
        var now = DateTimeOffset.UtcNow;
        Assert.That(LicenceHighWaterStore.TryAdvance("lic-cache", RealMachine, now), Is.True);
        Assert.That(LicenceHighWaterStore.ReadCached("lic-cache", RealMachine).Record?.LastHubUtc, Is.EqualTo(now));

        Directory.Delete(LicenceHighWaterStore.StoreDirectoryOverrideForTests!, recursive: true);
        Assert.That(LicenceHighWaterStore.ReadCached("lic-cache", RealMachine).IsValid, Is.True);

        Assert.That(LicenceHighWaterStore.TryAdvance("lic-cache", RealMachine, now.AddHours(1)), Is.True);
        Assert.That(LicenceHighWaterStore.ReadCached("lic-cache", RealMachine).Record?.LastHubUtc, Is.EqualTo(now.AddHours(1)));
    }

    /// <summary>A program that can't write the computer's state folder keeps the time in its own, and the newest one counts.</summary>
    [Test]
    public void StoredTime_ReadOnlySystemFolder_UsesTheUsersOwn()
    {
        var blocker = Path.Combine(this._tempDir.FullName, "not-a-folder");
        File.WriteAllText(blocker, "x");
        var system = Path.Combine(this._tempDir.FullName, "system");
        var user = Path.Combine(this._tempDir.FullName, "user");
        var now = DateTimeOffset.UtcNow;

        LicenceHighWaterStore.CandidateDirectoriesOverrideForTests = [system];
        Assert.That(LicenceHighWaterStore.TryAdvance("lic-dirs", RealMachine, now.AddDays(-20)), Is.True);
        LicenceHighWaterStore.CandidateDirectoriesOverrideForTests = [Path.Combine(blocker, "hw"), user];
        Assert.That(LicenceHighWaterStore.TryAdvance("lic-dirs", RealMachine, now), Is.True);

        LicenceHighWaterStore.CandidateDirectoriesOverrideForTests = [system, user];
        Assert.That(LicenceHighWaterStore.Read("lic-dirs", RealMachine).Record?.LastHubUtc, Is.EqualTo(now));
    }

    /// <summary>The proof key: a damaged one is made again, one with open permissions stays the same key.</summary>
    [Test]
    public void ProofKey_DamagedIsReplaced_OpenPermissionsAreClosed()
    {
        var key = LicenceBeatKeyStore.GetOrCreatePublicKeySpkiBase64(RealMachine);
        Assert.That(key, Is.Not.Null);
        var file = Directory.GetFiles(LicenceBeatKeyStore.StoreDirectoryOverrideForTests!).Single(file => !file.EndsWith(".lock", StringComparison.Ordinal));
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(file, (UnixFileMode)0b110_100_100);
            Assert.That(LicenceBeatKeyStore.GetOrCreatePublicKeySpkiBase64(RealMachine), Is.EqualTo(key));
            Assert.That(File.GetUnixFileMode(file), Is.EqualTo(UnixFileMode.UserRead | UnixFileMode.UserWrite));
        }

        File.WriteAllBytes(file, new byte[7]);
        var replaced = LicenceBeatKeyStore.GetOrCreatePublicKeySpkiBase64(RealMachine);
        Assert.That(replaced, Is.Not.Null.And.Not.EqualTo(key));
        Assert.That(LicenceBeatKeyStore.GetOrCreatePublicKeySpkiBase64(RealMachine), Is.EqualTo(replaced));
    }

    /// <summary>A folder whose seasons 1.0.8 recorded keeps them after the update; its own record stays for a step back.</summary>
    [Test]
    public void SeasonsRecordedBy108_AreKeptAfterTheUpdate()
    {
        GrandfatherSealStore.ForceUnixFormatForTests = true;
        var saveDir = Directory.CreateDirectory(Path.Combine(this._tempDir.FullName, "save-108")).FullName;
        var previousFile = this.WriteSealOf108(saveDir, [HnmoSeasonInstance.SeasonSix, HnmoSeasonInstance.SeasonNine]);
        var previousContent = File.ReadAllText(previousFile);

        Assert.That(GrandfatherSealStore.IsChecked(saveDir), Is.True);
        Assert.That(GrandfatherSealStore.EvaluateOrRecordFirstStart(saveDir, _ => []), Is.EqualTo(new[] { HnmoSeasonInstance.SeasonSix, HnmoSeasonInstance.SeasonNine }));
        Assert.That(File.ReadAllText(previousFile), Is.EqualTo(previousContent));

        // Recorded in this version's format as well.
        File.Delete(previousFile);
        Assert.That(GrandfatherSealStore.EvaluateOrRecordFirstStart(saveDir, _ => []), Is.EqualTo(new[] { HnmoSeasonInstance.SeasonSix, HnmoSeasonInstance.SeasonNine }));
    }

    /// <summary>
    /// The check couldn't be finished after an update, the host went back to 1.0.8, which finished it, and updated again:
    /// the finished record counts, not the note of the unfinished check.
    /// </summary>
    [Test]
    public void SeasonsFinishedBy108AfterAStepBack_AreKept()
    {
        GrandfatherSealStore.ForceUnixFormatForTests = true;
        var saveDir = Directory.CreateDirectory(Path.Combine(this._tempDir.FullName, "save-108-back")).FullName;
        GrandfatherSealStore.EvaluateOrRecordFirstStartWithStatus(saveDir, null, _ => new Pre108ProbeResult([HnmoSeasonInstance.SeasonSix], [HnmoSeasonInstance.SeasonNine]));
        Assert.That(GrandfatherSealStore.IsChecked(saveDir), Is.False);

        this.WriteSealOf108(saveDir, [HnmoSeasonInstance.SeasonSix, HnmoSeasonInstance.SeasonNine]);
        for (var start = 1; start <= 2; start++)
        {
            Assert.That(GrandfatherSealStore.EvaluateOrRecordFirstStart(saveDir, _ => []), Is.EqualTo(new[] { HnmoSeasonInstance.SeasonSix, HnmoSeasonInstance.SeasonNine }), $"start {start}");
        }
    }

    /// <summary>A folder 1.0.8 checked without a grant gets none after the update either.</summary>
    [Test]
    public void CheckedBy108WithoutAGrant_StaysWithoutOne()
    {
        GrandfatherSealStore.ForceUnixFormatForTests = true;
        var saveDir = Directory.CreateDirectory(Path.Combine(this._tempDir.FullName, "save-108-none")).FullName;
        this.WriteSealOf108(saveDir, []);

        Assert.That(GrandfatherSealStore.EvaluateOrRecordFirstStart(saveDir, _ => [HnmoSeasonInstance.SeasonSix, HnmoSeasonInstance.SeasonNine]), Is.Empty);
        Assert.That(GrandfatherSealStore.IsChecked(saveDir), Is.True);
    }

    /// <summary>Without any folder to write seats in, one folder still takes players; only a second one that really runs waits.</summary>
    [Test]
    public void FolderSeat_NoWritableFolder_FirstFolderTakesPlayers()
    {
        if (OperatingSystem.IsMacOS())
        {
            Assert.Ignore("macOS has no computer-wide slots; the fallback folder is used there.");
        }

        var machine = Guid.NewGuid().ToString("N")[..16];
        var blocker = Path.Combine(this._tempDir.FullName, "seats-blocker");
        File.WriteAllText(blocker, "x");
        FolderSeat.Configure(new FolderSeats(blocker, machine, "folder-a", this._tempDir.FullName), null);

        Assert.That(ComputerWideSlot.TryTake(FolderSeat.SlotNameOf(machine, 0), "other", out var other), Is.EqualTo(ComputerWideSlot.Outcome.Taken));
        using (other)
        {
            Assert.That(FolderSeat.Evaluate(DateTime.UtcNow).IsBlocked, Is.True);
        }

        Assert.That(FolderSeat.Evaluate(DateTime.UtcNow).HasSeat, Is.True);
        Assert.That(ComputerWideSlot.TryTake(FolderSeat.SlotNameOf(machine, 0), "other", out _), Is.EqualTo(ComputerWideSlot.Outcome.HeldElsewhere));
    }

    /// <summary>A folder that got two seats of the plan gives the higher one back at the next beat, so another folder can have it.</summary>
    [Test]
    public void FolderSeat_NoWritableFolder_KeepsOnlyOneSeat()
    {
        if (OperatingSystem.IsMacOS())
        {
            Assert.Ignore("macOS has no computer-wide slots; the fallback folder is used there.");
        }

        var machine = Guid.NewGuid().ToString("N")[..16];
        var blocker = Path.Combine(this._tempDir.FullName, "seats-blocker");
        File.WriteAllText(blocker, "x");
        var plan = new PlayerLicense(true, 50, "Host", null, "ok", Folders: 2);
        DeveloperHub.LicenceFile = "plan";
        EntitlementAuthority.AnswerForTests = null; // the plan is made up
        LicensedPlayerLimit.ConfigureBuildIntegrity(() => IntegrityStatus.Ok, (_, _) => plan);
        FolderSeat.Configure(new FolderSeats(blocker, machine, "aaaa", this._tempDir.FullName), null);
        var (lower, higher) = (FolderSeat.SlotNameOf(machine, 0), FolderSeat.SlotNameOf(machine, 1));

        Assert.That(ComputerWideSlot.TryTake(lower, "bbbb", out var other), Is.EqualTo(ComputerWideSlot.Outcome.Taken));
        Assert.That(FolderSeat.Evaluate(DateTime.UtcNow).HasSeat, Is.True);
        other!.Dispose();

        // Another realm of this folder took the lower one.
        Assert.That(ComputerWideSlot.TryTake(lower, "aaaa", out var realm), Is.EqualTo(ComputerWideSlot.Outcome.Taken));
        Assert.That(ComputerWideSlot.TryTake(higher, "bbbb", out _), Is.EqualTo(ComputerWideSlot.Outcome.HeldElsewhere));
        Assert.That(FolderSeat.Evaluate(DateTime.UtcNow).HasSeat, Is.True);
        Assert.That(ComputerWideSlot.TryTake(higher, "bbbb", out var free), Is.EqualTo(ComputerWideSlot.Outcome.Taken));
        free!.Dispose();
        realm!.Dispose();
        Assert.That(ComputerWideSlot.TryTake(lower, "bbbb", out _), Is.EqualTo(ComputerWideSlot.Outcome.HeldElsewhere), "the folder still has the lower one");
    }

    /// <summary>When the replacement licence can't be installed, the licence in use keeps working.</summary>
    [Test]
    public async Task LegacyMove_NotInstalled_KeepsTheLicenceInUseAsync()
    {
        var current = this.SignLicenceJson($$"""{"id":"lic-move","licensee":"Host","maxPlayers":50,"expires":"2099-12-31","machine":"{{LegacyMachine}}","revision":1}""");
        var migrated = Encoding.UTF8.GetString(this.SignLicenceJson($$"""{"id":"lic-move","licensee":"Host","maxPlayers":50,"expires":"2099-12-31","machine":"{{RealMachine}}","legacyAllowed":false,"revision":2}"""));
        this.UseLicence(current);
        var licences = new Mock<IHostLicenseProvider>();
        licences.Setup(l => l.Check(It.IsAny<byte[]>())).Returns(new LicenseStatusInfo(10, "no", RealMachine, string.Empty, true, false, null));
        var servers = new Mock<IServerProvider>();
        servers.SetupGet(s => s.Servers).Returns([]);
        var service = new DeveloperHubWeeklyService(servers.Object, licences.Object, NullLogger<DeveloperHubWeeklyService>.Instance, isPrimaryHub: () => true);

        using var client = new HttpClient(new RecordingHandler(HttpStatusCode.OK, this.SignLeaseJson(
            "lic-move", RealMachine, ContinuityBootId, DateTimeOffset.UtcNow, "active", false, 1, 1, false, true, true, string.Empty, string.Empty, 2, migratedLicence: migrated)));
        Assert.That((await service.SendLicenceHeartbeatAsync(client, hasRealMachineIdOverride: true).ConfigureAwait(false)).Verified, Is.True);

        Assert.That(DeveloperHub.IsLegacyRetired("lic-move"), Is.False);
        Assert.That(LicensedPlayerLimit.Maximum, Is.EqualTo(50));
    }

    /// <summary>Another realm of the folder takes the replaced licence file by itself once its own copy no longer holds.</summary>
    [Test]
    public void LegacyMove_OtherRealms_TakeTheReplacedFile()
    {
        var current = this.SignLicenceJson($$"""{"id":"lic-realms","licensee":"Host","maxPlayers":50,"expires":"2099-12-31","machine":"{{LegacyMachine}}","revision":1}""");
        var migrated = this.SignLicenceJson($$"""{"id":"lic-realms","licensee":"Host","maxPlayers":50,"expires":"2099-12-31","machine":"{{RealMachine}}","legacyAllowed":false,"revision":2}""");
        this.UseLicence(current);
        LicensedPlayerLimit.ConfigureLicenceReader(() => migrated);
        Assert.That(LicensedPlayerLimit.Maximum, Is.EqualTo(50));
        Assert.That(DeveloperHub.LicenceFile, Is.EqualTo(Encoding.UTF8.GetString(current)));

        // What the realm which talks to the hub writes into the shared state.
        DeveloperHub.ChangeState(s => s.RetiredLegacyLicenceIds.Add("lic-realms"));
        Assert.That(LicensedPlayerLimit.ReevaluateAndEnforce(DateTime.UtcNow), Is.EqualTo(50));
        Assert.That(DeveloperHub.LicenceFile, Is.EqualTo(Encoding.UTF8.GetString(migrated)));
    }

    /// <summary>A new licence isn't judged by what the hub said about the one before it.</summary>
    [Test]
    public async Task NewLicence_StartsWithoutTheOldOnesNoticesAsync()
    {
        this.UsePlan("lic-one");
        Assert.That((await this.BeatAsync("lic-one", DateTimeOffset.UtcNow, "withdrawn-extras", withdrawn: true, revision: 9).ConfigureAwait(false)).WithdrawnExtras, Is.True);
        Assert.That(LicensedPlayerLimit.Maximum, Is.EqualTo(10));

        this.UsePlan("lic-two");
        var result = await this.BeatAsync("lic-two", DateTimeOffset.UtcNow).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(result.WithdrawnExtras, Is.False);
            Assert.That(result.Status, Is.EqualTo("active"));
            Assert.That(DeveloperHub.ReadState().HeartbeatWithdrawnExtras, Is.False);
            Assert.That(LicensedPlayerLimit.Maximum, Is.EqualTo(50));
        });
    }

    /// <summary>Times written while the clock was ahead don't hold the heartbeats back.</summary>
    [Test]
    public void Heartbeat_IsDueAfterTheClockWasPutRight()
    {
        this.UsePlan("lic-due");
        var now = DateTime.UtcNow;
        DeveloperHub.ChangeState(s => s.LastHeartbeatUtc = now.AddDays(90));
        Assert.That(DeveloperHub.IsHeartbeatDue(now), Is.True);
        DeveloperHub.ChangeState(s => (s.LastHeartbeatUtc, s.HeartbeatNextUtc) = (null, now.AddDays(90)));
        Assert.That(DeveloperHub.IsHeartbeatDue(now), Is.True);
        DeveloperHub.ChangeState(s => s.HeartbeatNextUtc = now.AddMinutes(5));
        Assert.That(DeveloperHub.IsHeartbeatDue(now), Is.False);
    }

    /// <summary>A save folder that can't be written doesn't stop a login.</summary>
    [Test]
    public void ReadOnlySaveFolder_DoesNotStopALogin()
    {
        Environment.SetEnvironmentVariable(DeveloperHubAddress.EnvironmentVariableName, "off");
        var blocker = Path.Combine(this._tempDir.FullName, "save-blocker");
        File.WriteAllText(blocker, "x");
        DeveloperHub.StateFile = Path.Combine(blocker, "developer-hub.json");
        this.UsePlan("lic-ro");

        Assert.That(LicensedPlayerLimit.TryAdmit(null, "player"), Is.True);
        Assert.That(LicensedPlayerLimit.Maximum, Is.EqualTo(50));
    }

    /// <summary>A heartbeat that fails doesn't hold up the other reports.</summary>
    [Test]
    public async Task FailedHeartbeat_DoesNotStopTheReportsAsync()
    {
        Environment.SetEnvironmentVariable(DeveloperHubAddress.EnvironmentVariableName, "http://127.0.0.1:9");
        this.UsePlan("lic-throws");
        LicenceBeatKeyStore.StoreDirectoryOverrideForTests = "bad\0folder";
        var servers = new Mock<IServerProvider>();
        servers.SetupGet(s => s.Servers).Returns([]);
        var service = new DeveloperHubWeeklyService(servers.Object, Mock.Of<IHostLicenseProvider>(), NullLogger<DeveloperHubWeeklyService>.Instance, isPrimaryHub: () => true);

        Assert.That(await service.RunOnceIfPrimaryAsync().ConfigureAwait(false), Is.True);
        Assert.That(DeveloperHub.ReadState().SetupTriedUtc, Is.Not.Null);
    }

    private byte[] UsePlan(string id)
        => this.UseLicence(this.SignLicenceJson($$"""{"id":"{{id}}","licensee":"Host","maxPlayers":50,"expires":"2099-12-31","machine":"{{RealMachine}}"}"""));

    private byte[] UseLicence(byte[] licence, DateTime? nowUtc = null)
    {
        DeveloperHub.BootIdOverrideForTests = ContinuityBootId;
        DeveloperHub.LicenceFile = Encoding.UTF8.GetString(licence);
        this.UseEvaluator();
        Assert.That(LicensedPlayerLimit.ApplyLicence(licence, nowUtc), Is.EqualTo(50));
        return licence;
    }

    private void UseEvaluator()
        => LicensedPlayerLimit.ConfigureBuildIntegrity(
            () => IntegrityStatus.Ok,
            (b, d) => PlayerLicense.Check(b, this._hubPubPem, RealMachine, d, LegacyMachine, season: null, legacyRetired: DeveloperHub.IsLegacyRetired(DeveloperHub.LicenceIdOf(Encoding.UTF8.GetString(b!)))));

    private async Task<DeveloperHub.LicenceHeartbeatResult> BeatAsync(string id, DateTimeOffset hubUtc, string status = "active", bool withdrawn = false, long revision = 1)
    {
        using var client = new HttpClient(new RecordingHandler(HttpStatusCode.OK, this.SignLeaseJson(
            id, RealMachine, ContinuityBootId, hubUtc, status, withdrawn, 1, 1, false, false, false, string.Empty, string.Empty, revision)));
        return await DeveloperHub.SendLicenceHeartbeatAsync(client, hasRealMachineIdOverride: true).ConfigureAwait(false);
    }

    /// <summary>Writes the record 1.0.8 kept of a folder's seasons (its Unix format).</summary>
    private string WriteSealOf108(string saveDir, string[] seasons)
    {
        var folder = OperatingSystem.IsWindows() ? saveDir.ToLowerInvariant() : saveDir;
        var key = SHA256.HashData(Encoding.UTF8.GetBytes($"HNMO-GRANDFATHER-SEAL-V2|{RealMachine}|{folder}"));
        var payload = Encoding.UTF8.GetBytes(new JsonObject
        {
            ["version"] = 2,
            ["checked"] = true,
            ["seasons"] = new JsonArray(seasons.Select(s => (JsonNode?)s).ToArray()),
            ["checkedUtc"] = "2026-12-20T00:00:00Z",
        }.ToJsonString());
        var directory = Directory.CreateDirectory(GrandfatherSealStore.StoreDirectoryOverrideForTests!).FullName;
        var file = Path.Combine(directory, $"{Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(folder)))[..24]}.json");
        File.WriteAllText(file, new JsonObject
        {
            ["payloadBase64"] = Convert.ToBase64String(payload),
            ["hmacHex"] = Convert.ToHexStringLower(HMACSHA256.HashData(key, payload)),
        }.ToJsonString());
        return file;
    }
}
