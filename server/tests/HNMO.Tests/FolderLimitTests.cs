// <copyright file="FolderLimitTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.IO;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using System.Threading;
using HNMO.GameLogic;
using HNMO.Integrity;
using HNMO.Interfaces;
using HNMO.Security.Core;
using Microsoft.Extensions.Logging;
using NUnit.Framework;
using Org.BouncyCastle.Crypto.Generators;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Crypto.Signers;
using Org.BouncyCastle.OpenSsl;
using Org.BouncyCastle.Security;

/// <summary>
/// The licence's folder limit: the folder code sent to the hub, the licence's <c>folders</c>, the seats of a computer,
/// and the hub's switch (off by default, relaxed when the hub can't be reached).
/// </summary>
[TestFixture]
[NonParallelizable]
public class FolderLimitTests
{
    private static readonly DateOnly Today = new(2026, 11, 28);
    private DirectoryInfo _dir = null!;
    private string? _previousHub;
    private string? _previousState;
    private string _previousMachine = string.Empty;
    private string _previousLegacyMachine = string.Empty;
    private string _previousFolder = string.Empty;
    private DateTime _now;

    /// <summary>A fresh directory, a stub hub address and the hub's state in memory.</summary>
    [SetUp]
    public void SetUp()
    {
        this._dir = Directory.CreateTempSubdirectory("hnmo-folders-");
        this._previousHub = Environment.GetEnvironmentVariable(DeveloperHubAddress.EnvironmentVariableName);
        Environment.SetEnvironmentVariable(DeveloperHubAddress.EnvironmentVariableName, "https://hub.example");
        this._previousState = DeveloperHub.StateFile;
        this._previousMachine = DeveloperHub.MachineId;
        this._previousLegacyMachine = DeveloperHub.LegacyMachineId;
        this._previousFolder = DeveloperHub.FolderCode;
        DeveloperHub.StateFile = null;
        DeveloperHub.ResetMemoryState();
        DeveloperHub.MachineId = "machine1";
        DeveloperHub.LegacyMachineId = string.Empty;
        LicensedPlayerLimit.Reset();
        LicensedPlayerLimit.ResetVerification();
        FolderSeat.Reset();
        this._now = new DateTime(2026, 11, 28, 1, 0, 0, DateTimeKind.Utc);
    }

    /// <summary>Puts everything back.</summary>
    [TearDown]
    public void TearDown()
    {
        FolderSeat.Reset();
        LicensedPlayerLimit.Reset();
        LicensedPlayerLimit.ResetVerification();
        DeveloperHub.StateFile = this._previousState;
        DeveloperHub.ResetMemoryState();
        DeveloperHub.MachineId = this._previousMachine;
        DeveloperHub.LegacyMachineId = this._previousLegacyMachine;
        DeveloperHub.FolderCode = this._previousFolder;
        Environment.SetEnvironmentVariable(DeveloperHubAddress.EnvironmentVariableName, this._previousHub);
        this._dir.Delete(recursive: true);
    }

    /// <summary>A state file that can't be read right now is never replaced by an empty state with only the new change.</summary>
    [Test]
    public void AChangeWhileTheStateFileIsUnreadableDoesNotReplaceIt()
    {
        var file = Path.Combine(this._dir.FullName, "developer-hub.json");
        DeveloperHub.StateFile = file;
        DeveloperHub.ChangeState(s => s.GraceStartedUtc = this._now);
        var before = File.ReadAllText(file);

        using (HoldFile(file))
        {
            Assert.DoesNotThrow(() => DeveloperHub.RememberFolderLimits(new System.Text.Json.Nodes.JsonObject { ["limits"] = new System.Text.Json.Nodes.JsonObject { ["enforce"] = true } }, this._now));
        }

        Assert.That(File.ReadAllText(file), Is.EqualTo(before), "the file keeps what was there");
        Assert.That(DeveloperHub.ReadState().GraceStartedUtc, Is.EqualTo(this._now));
    }

    /// <summary>A state file another program holds open is the same as no state: no exception, so the seat timer can't end the server.</summary>
    [Test]
    public void ALockedStateFileIsReadAsNoStateAndTheSeatCheckSurvives()
    {
        var file = Path.Combine(this._dir.FullName, "developer-hub.json");
        File.WriteAllText(file, "{}");
        DeveloperHub.StateFile = file;
        using var held = HoldFile(file);

        Assert.DoesNotThrow(() => DeveloperHub.ReadState());
        Assert.That(DeveloperHub.FolderLimitEnforced(this._now), Is.True, "i312 H1: folder limit defaults ON when state is unreadable");
        Assert.DoesNotThrow(() => FolderSeat.Evaluate(this._now));
    }

    /// <summary>Holds a file so that nobody else can open it; a reader of another thread may still have it for a moment.</summary>
    /// <param name="file">The file.</param>
    /// <returns>The held file.</returns>
    internal static FileStream HoldFile(string file)
    {
        FileStream? held = null;
        Assert.That(
            () =>
            {
                try
                {
                    held = new FileStream(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
                    return true;
                }
                catch (IOException)
                {
                    return false;
                }
            },
            Is.True.After(5000, 20),
            "the file is free");
        return held!;
    }

    /// <summary>
    /// (a) The code: the first 16 hex digits of SHA-256 of the install id alone (owner, 13 Dec 2026); the code up to 1.0.5
    /// hashed "installId|path".
    /// </summary>
    [Test]
    public void TheFolderCodeIsTheHashOfTheInstallIdOnly()
    {
        var expected = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes("0123456789abcdef")))[..16].ToLowerInvariant();
        Assert.That(FolderIdentity.CodeOf("0123456789abcdef"), Is.EqualTo(expected));
        Assert.That(expected, Does.Match("^[0-9a-f]{16}$"));
        Assert.That(FolderIdentity.CodeOf("fedcba9876543210"), Is.Not.EqualTo(expected), "another install");

        var legacy = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes("0123456789abcdef|/srv/hnmo")))[..16].ToLowerInvariant();
        Assert.That(FolderIdentity.LegacyCodeOf("0123456789abcdef", "/srv/hnmo"), Is.EqualTo(legacy));
        Assert.That(FolderIdentity.LegacyCodeOf("0123456789abcdef", "/srv/hnmo2"), Is.Not.EqualTo(legacy), "the old code depended on the path");
    }

    /// <summary>
    /// (a) The install id is made once in save/ and kept: every program of the folder gets the same code, and a folder at
    /// another path with the same install id (moved, restored with "move the server here", or copied) gets the same code
    /// too: they count as one. Its old code differs by path.
    /// </summary>
    [Test]
    public void TheInstallIdIsMadeOnceAndTheCodeDoesNotDependOnThePath()
    {
        var save = Path.Combine(this._dir.FullName, "HNMO", "save");
        var seasonSix = FolderIdentity.CodeForSaveDirectory(save);
        var seasonNine = FolderIdentity.CodeForSaveDirectory(save);
        Assert.That(seasonNine, Is.EqualTo(seasonSix), "programs of one folder");
        Assert.That(File.Exists(Path.Combine(save, FolderIdentity.InstallIdFileName)), Is.True);
        Assert.That(File.ReadAllText(Path.Combine(save, FolderIdentity.InstallIdFileName)), Does.Match("^[0-9a-f]{32}$"));

        var moved = Path.Combine(this._dir.FullName, "HNMO moved", "save");
        Directory.CreateDirectory(moved);
        File.Copy(Path.Combine(save, FolderIdentity.InstallIdFileName), Path.Combine(moved, FolderIdentity.InstallIdFileName));
        Assert.That(FolderIdentity.CodeForSaveDirectory(moved), Is.EqualTo(seasonSix), "same install id at another path");
        Assert.That(FolderIdentity.CodesForSaveDirectory(moved).LegacyCode, Is.Not.EqualTo(FolderIdentity.CodesForSaveDirectory(save).LegacyCode));

        var other = Path.Combine(this._dir.FullName, "HNMO other", "save");
        Assert.That(FolderIdentity.CodeForSaveDirectory(other), Is.Not.EqualTo(seasonSix), "a folder with its own install id");
    }

    /// <summary>(a) The weekly and the setup report carry the folder code as <c>folder</c>.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task TheReportsCarryTheFolderCodeAsync()
    {
        DeveloperHub.FolderCode = "0011223344556677";
        var handler = new RecordingHandler(HttpStatusCode.OK);
        using var client = new HttpClient(handler);
        await DeveloperHub.SendWeeklyAsync(new JsonObject(), client).ConfigureAwait(false);
        Assert.That(JsonNode.Parse(handler.Body!)!["folder"]!.GetValue<string>(), Is.EqualTo("0011223344556677"), "weekly");
        await DeveloperHub.SendSetupAsync(new JsonObject(), client).ConfigureAwait(false);
        Assert.That(handler.Path, Is.EqualTo("/api/setup"));
        Assert.That(JsonNode.Parse(handler.Body!)!["folder"]!.GetValue<string>(), Is.EqualTo("0011223344556677"), "setup");
        Assert.That(JsonNode.Parse(handler.Body!)!["legacyFolder"], Is.Null, "no old code known: none sent");
    }

    /// <summary>(a) Beside the code, the reports carry the code up to 1.0.5 as <c>legacyFolder</c>, so the hub takes the old entry over.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task TheReportsCarryTheLegacyFolderCodeAsync()
    {
        DeveloperHub.FolderCode = "0011223344556677";
        DeveloperHub.LegacyFolderCode = "8899aabbccddeeff";
        try
        {
            var handler = new RecordingHandler(HttpStatusCode.OK);
            using var client = new HttpClient(handler);
            await DeveloperHub.SendWeeklyAsync(new JsonObject(), client).ConfigureAwait(false);
            Assert.That(JsonNode.Parse(handler.Body!)!["legacyFolder"]!.GetValue<string>(), Is.EqualTo("8899aabbccddeeff"), "weekly");
            await DeveloperHub.SendSetupAsync(new JsonObject(), client).ConfigureAwait(false);
            Assert.That(JsonNode.Parse(handler.Body!)!["folder"]!.GetValue<string>(), Is.EqualTo("0011223344556677"), "setup");
            Assert.That(JsonNode.Parse(handler.Body!)!["legacyFolder"]!.GetValue<string>(), Is.EqualTo("8899aabbccddeeff"), "setup");
        }
        finally
        {
            DeveloperHub.LegacyFolderCode = string.Empty;
        }
    }

    /// <summary>
    /// (c) After the upgrade to the install-id-only code, the folder's seat under its old code (still live: written by
    /// the version before, seconds ago) is its own: it keeps that start, removes the file and holds the seat at once,
    /// instead of waiting behind itself while another folder that started later gets the seat.
    /// </summary>
    [Test]
    public void TheSeatOfTheOldCodeIsTakenOverAfterTheUpgrade()
    {
        var seatDir = Path.Combine(this._dir.FullName, "seats");
        var oldStart = this._now.AddHours(-3);
        var beforeUpgrade = this.Seats(seatDir, "1111111111111111", "/srv/A", oldStart);
        var other = this.Seats(seatDir, "bbbbbbbbbbbbbbbb", "/srv/B", this._now.AddHours(-1));
        Assert.That(beforeUpgrade.Refresh(1).HasSeat, Is.True);
        Assert.That(other.Refresh(1).HasSeat, Is.False);

        this._now = this._now.AddSeconds(20);
        var upgraded = new FolderSeats(seatDir, "machine1", "aaaaaaaaaaaaaaaa", "/srv/A", () => this._now, this._now, legacyFolderCode: "1111111111111111");
        var result = upgraded.Refresh(1);

        Assert.That(result.HasSeat, Is.True, "the folder's own old seat doesn't count against it");
        Assert.That(SinceIn(upgraded), Is.EqualTo(oldStart), "it keeps the start of its old seat");
        Assert.That(File.Exists(beforeUpgrade.OwnFile), Is.False, "the old seat file is taken over");
        Assert.That(other.Refresh(1).HasSeat, Is.False, "the other folder still waits");
    }


    /// <summary>(b) <c>folders</c>: 1 for older licences without it, the signed value within 1..50 otherwise.</summary>
    /// <param name="field">The field (JSON), or null for none.</param>
    /// <param name="expected">The folders read.</param>
    [TestCase(null, 1)]
    [TestCase("3", 3)]
    [TestCase("50", 50)]
    [TestCase("99", 50)]
    [TestCase("0", 1)]
    [TestCase("\"5\"", 1)]
    public void FoldersOfALicence(string? field, int expected)
    {
        var (key, pem) = NewKey();
        var extra = field is null ? string.Empty : $",\"folders\":{field}";
        var license = PlayerLicense.Check(Signed(key, $$"""{"licensee":"Minh","maxPlayers":50,"expires":null,"machine":null{{extra}}}"""), pem, "machine1", Today);
        Assert.That(license.IsValid, Is.True);
        Assert.That(license.Folders, Is.EqualTo(expected));
        Assert.That(license.MaximumPlayers, Is.EqualTo(50));
    }

    /// <summary>(b) <c>folders</c> is signed: a changed value breaks the licence; without a licence one folder.</summary>
    [Test]
    public void FoldersIsSigned()
    {
        var (key, pem) = NewKey();
        const string payload = """{"licensee":"Minh","maxPlayers":50,"expires":null,"machine":null,"folders":1}""";
        var tampered = Encoding.UTF8.GetString(Signed(key, payload)).Replace(
            Convert.ToBase64String(Encoding.UTF8.GetBytes(payload)),
            Convert.ToBase64String(Encoding.UTF8.GetBytes(payload.Replace("\"folders\":1", "\"folders\":9", StringComparison.Ordinal))),
            StringComparison.Ordinal);
        var license = PlayerLicense.Check(Encoding.UTF8.GetBytes(tampered), pem, "machine1", Today);
        Assert.That(license.IsValid, Is.False);
        Assert.That(license.Folders, Is.EqualTo(1));
        Assert.That(PlayerLicense.Check(null, pem, "machine1", Today).Folders, Is.EqualTo(1));
    }

    /// <summary>(b) The folders allowed come from a valid licence, and are 1 without one (the free build).</summary>
    [Test]
    public void FoldersAllowedFollowTheLicence()
    {
        Assert.That(LicensedPlayerLimit.FoldersAllowed(this._now), Is.EqualTo(1), "free build");
        LicensedPlayerLimit.ConfigureBuildIntegrity(() => IntegrityStatus.Ok, (_, _) => new PlayerLicense(true, 50, "Minh", null, "ok", null, 3));
        LicensedPlayerLimit.ApplyLicence([1], this._now);
        Assert.That(LicensedPlayerLimit.FoldersAllowed(this._now), Is.EqualTo(3));
        LicensedPlayerLimit.ConfigureBuildIntegrity(() => IntegrityStatus.Ok, (_, _) => PlayerLicense.Default("expired") with { Folders = 7 });
        Assert.That(LicensedPlayerLimit.FoldersAllowed(this._now), Is.EqualTo(1), "an invalid licence's folders don't count");
    }

    /// <summary>
    /// (c) Two programs of one folder share one seat, a second folder is refused (until the licence allows two), and a
    /// holder which stopped beating frees its seat after the expiry.
    /// </summary>
    [Test]
    public void SeatsAreSharedRefusedAndReleased()
    {
        var seatDir = Path.Combine(this._dir.FullName, "seats");
        var seasonSix = this.Seats(seatDir, "aaaaaaaaaaaaaaaa", "/srv/A");
        var seasonNine = this.Seats(seatDir, "aaaaaaaaaaaaaaaa", "/srv/A");
        var other = this.Seats(seatDir, "bbbbbbbbbbbbbbbb", "/srv/B");

        Assert.That(seasonSix.Refresh(1).HasSeat, Is.True, "first folder");
        this._now = this._now.AddSeconds(5);
        Assert.That(seasonNine.Refresh(1).HasSeat, Is.True, "same folder, another program");
        Assert.That(Directory.GetFiles(seatDir, "*.seat"), Has.Length.EqualTo(1), "one seat for the folder");

        var refused = other.Refresh(1);
        Assert.That(refused.HasSeat, Is.False, "second folder");
        Assert.That(refused.OtherHolders, Is.EqualTo(new[] { "/srv/A" }));
        Assert.That(other.Refresh(2).HasSeat, Is.True, "a licence for two folders");
        Assert.That(seasonSix.Refresh(1).HasSeat, Is.True, "the first folder keeps its seat while the second waits");

        // Folder A's programs stop (no heartbeat); after the expiry the waiting folder gets the seat.
        this._now = this._now.AddSeconds(60);
        Assert.That(other.Refresh(1).HasSeat, Is.False, "A beat a minute ago");
        this._now = this._now.AddSeconds(70);
        Assert.That(other.Refresh(1).HasSeat, Is.True, "A's seat expired");
        Assert.That(File.Exists(seasonSix.OwnFile), Is.False, "the dead seat file is removed");
        Assert.That(seasonSix.Refresh(1).HasSeat, Is.False, "A comes back and now waits behind B");
    }

    /// <summary>(c) Seats are per computer: another machine id's file in the same directory doesn't count.</summary>
    [Test]
    public void SeatsArePerComputer()
    {
        var seatDir = Path.Combine(this._dir.FullName, "seats");
        Assert.That(new FolderSeats(seatDir, "othermachine", "aaaaaaaaaaaaaaaa", "/srv/A", () => this._now).Refresh(1).HasSeat, Is.True);
        Assert.That(this.Seats(seatDir, "bbbbbbbbbbbbbbbb", "/srv/B").Refresh(1).HasSeat, Is.True);
    }

    /// <summary>
    /// (c) With the hub's switch on, a folder without a seat allows 0 players and refuses logins; once the seat is free,
    /// or the switch is off, it takes players again without a restart.
    /// </summary>
    [Test]
    public void AFolderWithoutASeatTakesNobodyUntilOneIsFree()
    {
        var seatDir = Path.Combine(this._dir.FullName, "seats");
        var holder = this.Seats(seatDir, "aaaaaaaaaaaaaaaa", "/srv/A");
        holder.Refresh(1);
        DeveloperHub.ChangeState(s => s.FolderLimits = new HubFolderLimits { Enforce = true, ReceivedUtc = this._now });
        FolderSeat.Configure(this.Seats(seatDir, "bbbbbbbbbbbbbbbb", "/srv/B"), null);

        var status = FolderSeat.Evaluate(this._now);
        Assert.That(status.IsBlocked, Is.True);
        Assert.That(status.MachineId, Is.EqualTo("machine1"));
        Assert.That(status.OtherHolders, Is.EqualTo(new[] { "/srv/A" }));
        Assert.That(LicensedPlayerLimit.Maximum, Is.EqualTo(0));
        Assert.That(LicensedPlayerLimit.ReevaluateAndEnforce(this._now), Is.EqualTo(0));
        Assert.That(LicensedPlayerLimit.TryAdmit(null, "test0"), Is.False);

        this._now = this._now.AddMinutes(3);
        Assert.That(FolderSeat.Evaluate(this._now).IsBlocked, Is.False, "the holder stopped beating");
        Assert.That(LicensedPlayerLimit.Maximum, Is.EqualTo(LicensedPlayerLimit.DefaultMaximum));
        Assert.That(LicensedPlayerLimit.TryAdmit(null, "test0"), Is.True);

        // The holder is back and first in line again only after B gave up; folder limit stays ON unless a signed Hub policy disables it.
        DeveloperHub.ChangeState(s => s.FolderLimits = new HubFolderLimits { Enforce = false, ReceivedUtc = this._now });
        Assert.That(FolderSeat.Evaluate(this._now).Enforced, Is.True, "unsigned FolderLimits=false never disables enforcement");
    }

    /// <summary>A server which has stopped frees the seat, never beats again and lets nobody in, also when a check still comes.</summary>
    [Test]
    public void AStoppedServerFreesTheSeatForGood()
    {
        var seatDir = Path.Combine(this._dir.FullName, "seats");
        DeveloperHub.ChangeState(s => s.FolderLimits = new HubFolderLimits { Enforce = true, ReceivedUtc = this._now });
        var own = this.Seats(seatDir, "aaaaaaaaaaaaaaaa", "/srv/A");
        FolderSeat.Configure(own, null);
        Assert.That(FolderSeat.Evaluate(this._now).HasSeat, Is.True);

        FolderSeat.Leave();

        Assert.That(File.Exists(own.OwnFile), Is.False);
        Assert.That(FolderSeat.Evaluate(this._now).IsBlocked, Is.True);
        Assert.That(File.Exists(own.OwnFile), Is.False, "a late check doesn't take the seat back");
        Assert.That(LicensedPlayerLimit.TryAdmit(null, "test0"), Is.False);
        Assert.That(this.Seats(seatDir, "bbbbbbbbbbbbbbbb", "/srv/B").Refresh(1).HasSeat, Is.True);
    }

    /// <summary>The same where the usual directory can't be written and the seat is in the fallback directory.</summary>
    [Test]
    public void AStoppedServerFreesTheFallbackSeatToo()
    {
        var seatDir = Path.Combine(this._dir.FullName, "blocked");
        File.WriteAllText(seatDir, "a file where the directory should be");
        var fallback = Directory.CreateDirectory(Path.Combine(this._dir.FullName, "fallback")).FullName;
        DeveloperHub.ChangeState(s => s.FolderLimits = new HubFolderLimits { Enforce = true, ReceivedUtc = this._now });
        FolderSeat.FallbackDirectoryOverrideForTests = fallback;
        try
        {
            FolderSeat.Configure(this.Seats(seatDir, "aaaaaaaaaaaaaaaa", "/srv/A"), null);
            Assert.That(FolderSeat.Evaluate(this._now).HasSeat, Is.True);
            var waiting = new FolderSeats(fallback, "machine1", "bbbbbbbbbbbbbbbb", "/srv/B");
            Assert.That(waiting.Refresh(1).HasSeat, Is.False);

            FolderSeat.Leave();

            Assert.That(waiting.Refresh(1).HasSeat, Is.True);
        }
        finally
        {
            FolderSeat.FallbackDirectoryOverrideForTests = null;
        }
    }

    /// <summary>A restart keeps the folder's place: a folder which waits must not get in between.</summary>
    [Test]
    public void AStopWhichStartsAgainKeepsThePlace()
    {
        var seatDir = Path.Combine(this._dir.FullName, "seats");
        DeveloperHub.ChangeState(s => s.FolderLimits = new HubFolderLimits { Enforce = true, ReceivedUtc = this._now });
        FolderSeat.Configure(this.Seats(seatDir, "aaaaaaaaaaaaaaaa", "/srv/A"), null);
        Assert.That(FolderSeat.Evaluate(this._now).HasSeat, Is.True);
        this._now += TimeSpan.FromSeconds(5);
        var waiting = this.Seats(seatDir, "bbbbbbbbbbbbbbbb", "/srv/B");

        FolderSeat.KeepForRestart();
        FolderSeat.Leave();

        Assert.That(LicensedPlayerLimit.TryAdmit(null, "test0"), Is.False, "the stopped program lets nobody in");
        Assert.That(waiting.Refresh(1).HasSeat, Is.False);
        this._now += TimeSpan.FromSeconds(30);
        Assert.That(this.Seats(seatDir, "aaaaaaaaaaaaaaaa", "/srv/A").Refresh(1).HasSeat, Is.True, "the new program");
    }

    /// <summary>(d) i312 H1: the folder limit defaults ON (1 folder) and unsigned FolderLimits=false does not relax it.</summary>
    [Test]
    public void WithTheSwitchOffNothingChanges()
    {
        var seatDir = Path.Combine(this._dir.FullName, "seats");
        FolderSeat.Configure(this.Seats(seatDir, "bbbbbbbbbbbbbbbb", "/srv/B"), null);
        Assert.That(FolderSeat.Evaluate(this._now).Enforced, Is.True, "i312 H1: default ON");
        DeveloperHub.ChangeState(s => s.FolderLimits = new HubFolderLimits { Enforce = false, ReceivedUtc = this._now });
        Assert.That(FolderSeat.Evaluate(this._now).IsBlocked, Is.False, "single folder holds seat");
        Assert.That(LicensedPlayerLimit.Maximum, Is.EqualTo(LicensedPlayerLimit.DefaultMaximum));
        Assert.That(LicensedPlayerLimit.TryAdmit(null, "test0"), Is.True);
    }

    /// <summary>(d, e) i312 H1: folder limit stays ON by default regardless of unsigned hub responses or outage duration.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task TheHubsAnswersSetTheSwitchAndAnOutageRelaxesItAsync()
    {
        using (var on = new HttpClient(new RecordingHandler(HttpStatusCode.OK, """{"ok":true,"limits":{"enforce":true}}""")))
        {
            await DeveloperHub.SendWeeklyAsync(new JsonObject(), on).ConfigureAwait(false);
        }

        var received = DeveloperHub.ReadState().FolderLimits!.ReceivedUtc;
        Assert.That(DeveloperHub.FolderLimitEnforced(received), Is.True, "weekly answer with enforce");
        Assert.That(DeveloperHub.FolderLimitEnforced(received.AddDays(13)), Is.True, "13 days later");
        Assert.That(DeveloperHub.FolderLimitEnforced(received.AddDays(15)), Is.True, "i312 H1: stays ON past 14 days");

        // An outage leaves folder limit enforced (1 folder default ON).
        using (var down = new HttpClient(new ThrowingHandler()))
        {
            await DeveloperHub.SendWeeklyAsync(new JsonObject(), down).ConfigureAwait(false);
        }

        var outage = DeveloperHub.ReadState().FirstHubUnreachableUtc!.Value;
        Assert.That(DeveloperHub.ReadState().FolderLimits!.Enforce, Is.True, "an outage doesn't change the last answer");
        Assert.That(DeveloperHub.FolderLimitEnforced(outage.AddDays(DeveloperHub.HubOfflineGraceDays)), Is.True, "i312 H1: outage does not disable folder limit");

        using (var off = new HttpClient(new RecordingHandler(HttpStatusCode.OK, """{"ok":true}""")))
        {
            await DeveloperHub.SendWeeklyAsync(new JsonObject(), off).ConfigureAwait(false);
        }

        Assert.That(DeveloperHub.FolderLimitEnforced(DateTime.UtcNow), Is.True, "i312 H1: unsigned missing limits stays ON");

        using (var update = new HttpClient(new RecordingHandler(HttpStatusCode.NotFound, """{"error":"no release","limits":{"enforce":true}}""")))
        {
            await DeveloperHub.CheckForUpdateAsync("HNMO-test", licenceFile: string.Empty, client: update).ConfigureAwait(false);
        }

        Assert.That(DeveloperHub.FolderLimitEnforced(DateTime.UtcNow), Is.True, "an update check's answer");

        using (var update = new HttpClient(new RecordingHandler(HttpStatusCode.OK, """{"manifestVersion":null}""")))
        {
            await DeveloperHub.CheckForUpdateAsync("HNMO-test", licenceFile: string.Empty, client: update).ConfigureAwait(false);
        }

        Assert.That(DeveloperHub.FolderLimitEnforced(DateTime.UtcNow), Is.True, "i312 H1: unsigned update answer stays ON");
    }

    /// <summary>(e) i312 H1: stale unsigned answers or outages do not disable the 1-folder limit.</summary>
    [Test]
    public void WithoutAFreshAnswerTheFolderRunsFreely()
    {
        var seatDir = Path.Combine(this._dir.FullName, "seats");
        this.Seats(seatDir, "aaaaaaaaaaaaaaaa", "/srv/A").Refresh(1);
        FolderSeat.Configure(this.Seats(seatDir, "bbbbbbbbbbbbbbbb", "/srv/B"), null);
        DeveloperHub.ChangeState(s => s.FolderLimits = new HubFolderLimits { Enforce = true, ReceivedUtc = this._now.AddDays(-15) });
        Assert.That(FolderSeat.Evaluate(this._now).IsBlocked, Is.True, "i312 H1: stays enforced even with stale unsigned answer");
        DeveloperHub.ChangeState(s =>
        {
            s.FolderLimits = new HubFolderLimits { Enforce = true, ReceivedUtc = this._now.AddDays(-1) };
            s.FirstHubUnreachableUtc = this._now.AddDays(-8);
        });
        Assert.That(FolderSeat.Evaluate(this._now).IsBlocked, Is.True, "i312 H1: stays enforced during outage");
    }

    /// <summary>The launcher's update check keeps the switch in the folder's state file without touching the rest.</summary>
    [Test]
    public void TheLauncherKeepsTheSwitchInTheSharedStateFile()
    {
        var file = Path.Combine(this._dir.FullName, HubFolderLimits.StateFileName);
        DeveloperHub.StateFile = file;
        DeveloperHub.ChangeState(s => s.HostName = "Minh");
        Assert.That(HubFolderLimits.Remember(file, enforce: true, this._now), Is.True);
        var state = DeveloperHub.ReadState();
        Assert.That(state.HostName, Is.EqualTo("Minh"));
        Assert.That(state.FolderLimits, Is.Not.Null);
        Assert.That(state.FolderLimits!.Enforce, Is.True);
        Assert.That(state.FolderLimits.ReceivedUtc, Is.EqualTo(this._now));
        Assert.That(DeveloperHub.FolderLimitEnforced(this._now), Is.True);
    }

    /// <summary>
    /// (c) The folder which has been running longest holds the seat, though a younger one asked first (the hub switched
    /// the limit on while both ran).
    /// </summary>
    [Test]
    public void TheFolderRunningLongestKeepsTheSeat()
    {
        var seatDir = Path.Combine(this._dir.FullName, "seats");
        var olderStart = this._now.AddHours(-5);
        var older = this.Seats(seatDir, "bbbbbbbbbbbbbbbb", "/srv/B", olderStart);
        var younger = this.Seats(seatDir, "aaaaaaaaaaaaaaaa", "/srv/A", this._now.AddMinutes(-10));

        Assert.That(younger.Refresh(1).HasSeat, Is.True, "alone, the younger folder holds the seat");
        this._now = this._now.AddSeconds(1);
        var first = older.Refresh(1);
        Assert.That(first.HasSeat, Is.True, "the older folder, though it asked second (and its code sorts later)");
        Assert.That(first.OtherHolders, Is.Empty);
        var waiting = younger.Refresh(1);
        Assert.That(waiting.HasSeat, Is.False, "the younger folder waits");
        Assert.That(waiting.OtherHolders, Is.EqualTo(new[] { "/srv/B" }));
        Assert.That(SinceIn(older), Is.EqualTo(olderStart), "the file holds the process start");
    }

    /// <summary>(c) Two programs of one folder share one seat, and the seat file keeps the earliest start of them.</summary>
    [Test]
    public void ProgramsOfOneFolderShareASeatFromTheirEarliestStart()
    {
        var seatDir = Path.Combine(this._dir.FullName, "seats");
        var start = this._now;
        var seasonNine = this.Seats(seatDir, "aaaaaaaaaaaaaaaa", "/srv/A", start.AddMinutes(-5));
        var seasonSix = this.Seats(seatDir, "aaaaaaaaaaaaaaaa", "/srv/A", start.AddMinutes(-30));
        var other = this.Seats(seatDir, "bbbbbbbbbbbbbbbb", "/srv/B", start.AddMinutes(-20));

        Assert.That(seasonNine.Refresh(1).HasSeat, Is.True);
        Assert.That(SinceIn(seasonNine), Is.EqualTo(start.AddMinutes(-5)));
        Assert.That(other.Refresh(1).HasSeat, Is.True, "B started before A's first program");
        Assert.That(seasonNine.Refresh(1).HasSeat, Is.False, "so A waits");

        this._now = this._now.AddSeconds(5);
        Assert.That(seasonSix.Refresh(1).HasSeat, Is.True, "A's second program started before B");
        Assert.That(SinceIn(seasonSix), Is.EqualTo(start.AddMinutes(-30)), "the earliest start");
        this._now = this._now.AddSeconds(5);
        Assert.That(seasonNine.Refresh(1).HasSeat, Is.True, "both programs of A share the seat");
        Assert.That(SinceIn(seasonNine), Is.EqualTo(start.AddMinutes(-30)), "a later program doesn't move it forward");
        Assert.That(Directory.GetFiles(seatDir, "*.seat"), Has.Length.EqualTo(2), "one file per folder");
        Assert.That(other.Refresh(1).HasSeat, Is.False);
    }

    /// <summary>(c) Folders which started at the same time line up by folder code, whichever asked first.</summary>
    [Test]
    public void EqualStartsLineUpByFolderCode()
    {
        var seatDir = Path.Combine(this._dir.FullName, "seats");
        var started = this._now.AddMinutes(-1);
        var b = this.Seats(seatDir, "bbbbbbbbbbbbbbbb", "/srv/B", started);
        var a = this.Seats(seatDir, "aaaaaaaaaaaaaaaa", "/srv/A", started);
        Assert.That(b.Refresh(1).HasSeat, Is.True, "alone");
        Assert.That(a.Refresh(1).HasSeat, Is.True, "the lower code");
        Assert.That(b.Refresh(1).HasSeat, Is.False);
        Assert.That(a.Refresh(1).HasSeat, Is.True, "stable");
    }

    /// <summary>
    /// (c) An older folder which stops beating still frees its seat after the expiry; started again it is a young folder,
    /// and a program which only hung lines up from when it came back.
    /// </summary>
    [Test]
    public void ADeadOlderFolderStillReleasesItsSeat()
    {
        var seatDir = Path.Combine(this._dir.FullName, "seats");
        var older = this.Seats(seatDir, "aaaaaaaaaaaaaaaa", "/srv/A", this._now.AddHours(-3));
        var younger = this.Seats(seatDir, "bbbbbbbbbbbbbbbb", "/srv/B", this._now.AddHours(-1));
        Assert.That(older.Refresh(1).HasSeat, Is.True);
        Assert.That(younger.Refresh(1).HasSeat, Is.False);

        this._now = this._now.AddMinutes(1);
        Assert.That(younger.Refresh(1).HasSeat, Is.False, "A beat a minute ago");
        this._now = this._now.AddSeconds(90);
        Assert.That(younger.Refresh(1).HasSeat, Is.True, "A's seat expired");
        Assert.That(File.Exists(older.OwnFile), Is.False, "the dead seat file is removed");

        Assert.That(older.Refresh(1).HasSeat, Is.False, "the same program back after hanging lines up from now");
        Assert.That(SinceIn(older), Is.EqualTo(this._now));
        var restarted = this.Seats(seatDir, "aaaaaaaaaaaaaaaa", "/srv/A", this._now.AddSeconds(-10));
        Assert.That(restarted.Refresh(1).HasSeat, Is.False, "A started again is younger than B");
        Assert.That(younger.Refresh(1).HasSeat, Is.True);
    }

    /// <summary>
    /// The launcher's write keeps a change the server makes to the same state file meanwhile: the server's write, started
    /// between the launcher's read and write, waits for the lock and lands after it, on top of the launcher's.
    /// </summary>
    [Test]
    public void TheLauncherDoesNotLoseAServerWriteMadeWhileItWrites()
    {
        var file = Path.Combine(this._dir.FullName, HubFolderLimits.StateFileName);
        DeveloperHub.StateFile = file;
        DeveloperHub.ChangeState(s => s.HostName = "Minh");
        Task<DeveloperHubState>? server = null;
        var serverWaited = false;
        HubFolderLimits.AfterReadForTests = () =>
        {
            server = Task.Run(() => DeveloperHub.ChangeState(s => s.HostContact = "zalo 0123"));
            serverWaited = !server.Wait(TimeSpan.FromMilliseconds(300));
        };
        try
        {
            Assert.That(HubFolderLimits.Remember(file, enforce: true, this._now), Is.True);
        }
        finally
        {
            HubFolderLimits.AfterReadForTests = null;
        }

        Assert.That(serverWaited, Is.True, "the server's write waited for the launcher's lock");
        Assert.That(server!.Wait(TimeSpan.FromSeconds(10)), Is.True, "and then went through");
        var state = DeveloperHub.ReadState();
        Assert.That(state.HostName, Is.EqualTo("Minh"), "kept from before");
        Assert.That(state.HostContact, Is.EqualTo("zalo 0123"), "the server's write is kept");
        Assert.That(state.FolderLimits, Is.Not.Null, "the launcher's write is kept");
        Assert.That(state.FolderLimits!.Enforce, Is.True);
        Assert.That(state.FolderLimits.ReceivedUtc, Is.EqualTo(this._now));
    }

    /// <summary>
    /// The state file's lock is exclusive, is free again once given back, and a writer which can't get it in time writes
    /// all the same rather than not at all.
    /// </summary>
    [Test]
    public void TheStateFileLockIsExclusiveAndNeverStopsAWriter()
    {
        var file = Path.Combine(this._dir.FullName, HubFolderLimits.StateFileName);
        using (var held = SharedStateFile.Lock(file))
        {
            Assert.That(held, Is.Not.Null);
            Assert.That(SharedStateFile.Lock(file, TimeSpan.Zero), Is.Null, "a second writer doesn't get it");
            Assert.That(HubFolderLimits.Remember(file, enforce: true, this._now), Is.True, "after the wait, written without it");
        }

        using (var again = SharedStateFile.Lock(file, TimeSpan.Zero))
        {
            Assert.That(again, Is.Not.Null, "free once given back");
        }

        Assert.That(Directory.GetFiles(this._dir.FullName, "*.tmp"), Is.Empty, "no temporary file left");
    }

    private static (Ed25519PrivateKeyParameters Key, byte[] Pem) NewKey()
    {
        var generator = new Ed25519KeyPairGenerator();
        generator.Init(new Ed25519KeyGenerationParameters(new SecureRandom()));
        var pair = generator.GenerateKeyPair();
        using var writer = new StringWriter();
        new PemWriter(writer).WriteObject(pair.Public);
        return ((Ed25519PrivateKeyParameters)pair.Private, Encoding.UTF8.GetBytes(writer.ToString()));
    }

    private static byte[] Signed(Ed25519PrivateKeyParameters key, string payloadJson)
    {
        var payload = Encoding.UTF8.GetBytes(payloadJson);
        var signer = new Ed25519Signer();
        signer.Init(true, key);
        signer.BlockUpdate(payload, 0, payload.Length);
        var signature = signer.GenerateSignature();
        return Encoding.UTF8.GetBytes($$"""{"payload":"{{Convert.ToBase64String(payload)}}","signature":"{{Convert.ToBase64String(signature)}}"}""");
    }

    /// <summary>
    /// The folder limit switched on the hub reaches a running server with its next question, without an account and without a
    /// new policy revision; an older hub which doesn't know the question changes nothing.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task TheFolderLimitOfTheHubArrivesWithTheNextQuestionAsync()
    {
        var (key, pem) = NewKey();
        DeveloperHub.SetTestFeaturePolicyPublicKeyPem(pem);
        using var hub = new PolicyHub();
        using var client = new HttpClient(hub);
        var now = DateTime.UtcNow;
        JsonObject Policy(bool enforced, DateTime at)
            => SignedPolicy(key, "machine1", enforced, null, new DateTimeOffset(at, TimeSpan.Zero), new DateTimeOffset(at.AddDays(13), TimeSpan.Zero), 1);

        Assert.That(DeveloperHub.IsHostPolicyCheckDue(now), Is.True, "never asked");
        hub.Policy = Policy(true, now.AddMinutes(-20));
        Assert.That(await DeveloperHub.FetchHostPolicyAsync(now, client).ConfigureAwait(false), Is.True);
        Assert.That(hub.Path, Is.EqualTo("/api/host-policy"));
        Assert.That(DeveloperHub.FolderLimitEnforced(now), Is.True);
        Assert.That(DeveloperHub.IsHostPolicyCheckDue(now.AddMinutes(9)), Is.False);
        Assert.That(DeveloperHub.IsHostPolicyCheckDue(now.AddMinutes(10)), Is.True);

        hub.Policy = Policy(false, now.AddMinutes(-1));
        Assert.That(await DeveloperHub.FetchHostPolicyAsync(now, client).ConfigureAwait(false), Is.True);
        Assert.That(DeveloperHub.FolderLimitEnforced(now), Is.False, "switched off on the hub");

        hub.Policy = null;
        Assert.That(await DeveloperHub.FetchHostPolicyAsync(now, client).ConfigureAwait(false), Is.False);
        Assert.That(DeveloperHub.FolderLimitEnforced(now), Is.False);
        Assert.That(DeveloperHub.IsHostPolicyCheckDue(now.AddHours(23)), Is.False, "an older hub is asked seldom");
    }

    /// <summary>Exempt developer machine: 3 distinct folders all return Off, write no seat file, and log the info line once.</summary>
    [Test]
    public void DeveloperMachineExemptionAllowsThreeDistinctFoldersWithoutSeatFiles()
    {
        var (key, pem) = NewKey();
        DeveloperHub.SetTestFeaturePolicyPublicKeyPem(pem);
        var nowOffset = new DateTimeOffset(this._now, TimeSpan.Zero);
        this.PersistSignedPolicy(key, "machine1", folderLimitEnforced: false, developerMachine: true, nowOffset.AddMinutes(-1), nowOffset.AddDays(13));

        var seatDir = Path.Combine(this._dir.FullName, "seats");
        var logger = new RecordingLogger();

        Assert.Multiple(() =>
        {
            Assert.That(DeveloperHub.IsDeveloperMachineExempt(this._now), Is.True);
            Assert.That(DeveloperHub.FolderLimitEnforced(this._now), Is.False);
        });

        var folders = new[]
        {
            ("aaaaaaaaaaaaaaaa", "/srv/dev-A"),
            ("bbbbbbbbbbbbbbbb", "/srv/dev-B"),
            ("cccccccccccccccc", "/srv/dev-C"),
        };
        foreach (var (code, path) in folders)
        {
            FolderSeat.Configure(this.Seats(seatDir, code, path), logger);
            var status = FolderSeat.Evaluate(this._now);
            Assert.Multiple(() =>
            {
                Assert.That(status, Is.EqualTo(FolderSeatStatus.Off));
                Assert.That(status.IsBlocked, Is.False);
            });
        }

        Assert.That(Directory.Exists(seatDir), Is.False, "exempt machine writes no seat file");
        Assert.That(
            logger.Messages.Count(m => m.Level == LogLevel.Information && m.Text == "Developer machine: no folder limit"),
            Is.EqualTo(1),
            "logs the developer-machine line exactly once");

        // Expired policy (>14d) fails closed and resumes enforcing the folder limit across folders.
        var expiredUtc = this._now.AddDays(15);
        Assert.Multiple(() =>
        {
            Assert.That(DeveloperHub.IsDeveloperMachineExempt(expiredUtc), Is.False);
            Assert.That(DeveloperHub.FolderLimitEnforced(expiredUtc), Is.True);
        });

        FolderSeat.Configure(this.Seats(seatDir, "aaaaaaaaaaaaaaaa", "/srv/dev-A"), logger);
        var expiredA = FolderSeat.Evaluate(expiredUtc);
        FolderSeat.Configure(this.Seats(seatDir, "bbbbbbbbbbbbbbbb", "/srv/dev-B"), logger);
        var expiredB = FolderSeat.Evaluate(expiredUtc);
        Assert.Multiple(() =>
        {
            Assert.That(expiredA.Enforced, Is.True);
            Assert.That(expiredA.IsBlocked, Is.False);
            Assert.That(expiredB.Enforced, Is.True);
            Assert.That(expiredB.IsBlocked, Is.True);
            Assert.That(Directory.Exists(seatDir), Is.True);
        });
    }

    /// <summary>Developer exemption fails closed across Hub-off, unreachable-past-grace, corrupt JSON, and tampered envelope states.</summary>
    [Test]
    public void DeveloperMachineExemptionFailsClosedAcrossHubOffOutageAndCorruptState()
    {
        var (key, pem) = NewKey();
        var stateFile = Path.Combine(this._dir.FullName, HubFolderLimits.StateFileName);
        DeveloperHub.StateFile = stateFile;
        DeveloperHub.SetTestFeaturePolicyPublicKeyPem(pem);
        var nowOffset = new DateTimeOffset(this._now, TimeSpan.Zero);

        void AssertFolderLimitEnforced(string scenario)
        {
            var seatDir = Path.Combine(this._dir.FullName, $"seats-{scenario}");
            Assert.Multiple(() =>
            {
                Assert.That(DeveloperHub.IsDeveloperMachineExempt(this._now), Is.False, scenario);
                Assert.That(DeveloperHub.FolderLimitEnforced(this._now), Is.True, scenario);
            });

            FolderSeat.Configure(this.Seats(seatDir, "aaaaaaaaaaaaaaaa", "/srv/A"), null);
            var first = FolderSeat.Evaluate(this._now);
            FolderSeat.Configure(this.Seats(seatDir, "bbbbbbbbbbbbbbbb", "/srv/B"), null);
            var second = FolderSeat.Evaluate(this._now);
            Assert.Multiple(() =>
            {
                Assert.That(first.Enforced, Is.True, scenario);
                Assert.That(first.IsBlocked, Is.False, scenario);
                Assert.That(second.Enforced, Is.True, scenario);
                Assert.That(second.IsBlocked, Is.True, scenario);
            });
        }

        // 1. HNMO_DEVELOPER_HUB=off.
        this.PersistSignedPolicy(key, "machine1", folderLimitEnforced: false, developerMachine: true, nowOffset.AddMinutes(-1), nowOffset.AddDays(13), revision: 1);
        Assert.That(DeveloperHub.IsDeveloperMachineExempt(this._now), Is.True);
        Environment.SetEnvironmentVariable(DeveloperHubAddress.EnvironmentVariableName, "off");
        AssertFolderLimitEnforced("hub-off");
        Environment.SetEnvironmentVariable(DeveloperHubAddress.EnvironmentVariableName, "https://hub.example");

        // 2. Unreachable past 14-day grace.
        DeveloperHub.ChangeState(s => s.FirstHubUnreachableUtc = this._now.AddDays(-DeveloperHub.HubOfflineGraceDays));
        AssertFolderLimitEnforced("unreachable-past-grace");
        DeveloperHub.ChangeState(s => s.FirstHubUnreachableUtc = null);

        // 3. Corrupt developer-hub.json.
        WriteAllTextWithRetry(stateFile, "{corrupt-json");
        AssertFolderLimitEnforced("corrupt-json");

        // 4. Tampered outer envelope / signature.
        this.PersistSignedPolicy(key, "machine1", folderLimitEnforced: false, developerMachine: true, nowOffset.AddMinutes(-1), nowOffset.AddDays(13), revision: 2);
        var tampered = JsonNode.Parse(File.ReadAllText(stateFile))!.AsObject();
        tampered["FeaturePolicy"]!["developerMachine"] = false;
        WriteAllTextWithRetry(stateFile, tampered.ToJsonString());
        AssertFolderLimitEnforced("tampered-envelope");
    }

    private static void WriteAllTextWithRetry(string path, string contents)
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                File.WriteAllText(path, contents);
                break;
            }
            catch (Exception ex) when (attempt < 11 && (ex is IOException or UnauthorizedAccessException))
            {
                Thread.Sleep(10 * (attempt + 1));
            }
        }
    }

    /// <summary>Calling <c>FolderSeat.Evaluate</c> without configured seats returns Off before querying <see cref="DeveloperHub"/> or logging.</summary>
    [Test]
    public void FolderSeatEvaluateWithNullSeatsReturnsOffWithoutQueryingOrLogging()
    {
        var (key, pem) = NewKey();
        DeveloperHub.SetTestFeaturePolicyPublicKeyPem(pem);
        var nowOffset = new DateTimeOffset(this._now, TimeSpan.Zero);
        this.PersistSignedPolicy(key, "machine1", folderLimitEnforced: false, developerMachine: true, nowOffset.AddMinutes(-1), nowOffset.AddDays(13));

        var logger = new RecordingLogger();
        FolderSeat.Configure(null, logger);
        var status = FolderSeat.Evaluate(this._now);

        Assert.Multiple(() =>
        {
            Assert.That(status, Is.EqualTo(FolderSeatStatus.Off));
            Assert.That(logger.Messages, Is.Empty);
            Assert.That(DeveloperHub.ReadState().FirstHubUnreachableUtc, Is.Null, "must return before querying DeveloperHub");
        });
    }

    /// <summary>Explicit <see cref="DateTime"/> overloads do not wipe the shared live-clock feature-policy cache.</summary>
    [Test]
    public void DateTimeOverloadDoesNotWipeLiveFeaturePolicyCache()
    {
        var (key, pem) = NewKey();
        DeveloperHub.SetTestFeaturePolicyPublicKeyPem(pem);
        var liveNow = DateTime.UtcNow;
        var liveOffset = new DateTimeOffset(liveNow, TimeSpan.Zero);
        this.PersistSignedPolicy(key, "machine1", folderLimitEnforced: false, developerMachine: true, liveOffset.AddMinutes(-1), liveOffset.AddDays(13));

        // An entry of the cache holds for 500 ms, and whoever evaluates at the same moment (a game context which another test
        // left open) puts its own entry in its place. Such a round proves nothing, so it is done again; an overload which
        // clears the cache is wrong in every round.
        for (var round = 1; ; round++)
        {
            var live1 = DeveloperHub.EvaluateFeaturePolicy();
            var live2 = DeveloperHub.EvaluateFeaturePolicy();
            var isVerified = DeveloperHub.EvaluateFeaturePolicy(liveNow.AddMinutes(5)).IsVerified;
            var isExempt = DeveloperHub.IsDeveloperMachineExempt(liveNow.AddMinutes(5));
            var isEnforced = DeveloperHub.FolderLimitEnforced(liveNow.AddMinutes(5));
            var live3 = DeveloperHub.EvaluateFeaturePolicy();
            var isExemptNow = DeveloperHub.IsDeveloperMachineExempt();
            var isEnforcedNow = DeveloperHub.FolderLimitEnforced();
            var live4 = DeveloperHub.EvaluateFeaturePolicy();
            if (round < 20 && !(ReferenceEquals(live1, live2) && ReferenceEquals(live1, live3) && ReferenceEquals(live1, live4)))
            {
                continue;
            }

            Assert.Multiple(() =>
            {
                Assert.That(live2, Is.SameAs(live1), "live calls reuse the 500 ms shared cache");
                Assert.That(isVerified, Is.True);
                Assert.That(isExempt, Is.True);
                Assert.That(isEnforced, Is.False);
                Assert.That(live3, Is.SameAs(live1), "deterministic DateTime overloads must not clear the live cache");
                Assert.That(isExemptNow, Is.True);
                Assert.That(isEnforcedNow, Is.False);
                Assert.That(live4, Is.SameAs(live1));
            });
            return;
        }
    }

    /// <summary><see cref="DeveloperHub.FeaturePolicyChanged"/> re-evaluates <see cref="FolderSeat"/> immediately and unsubscribes cleanly when unconfigured.</summary>
    [Test]
    public void FeaturePolicyChangedReevaluatesFolderSeatImmediately()
    {
        var (key, pem) = NewKey();
        DeveloperHub.SetTestFeaturePolicyPublicKeyPem(pem);
        var liveNow = DateTime.UtcNow;
        var liveOffset = new DateTimeOffset(liveNow, TimeSpan.Zero);
        var seatDir = Path.Combine(this._dir.FullName, "seats-live");
        new FolderSeats(seatDir, "machine1", "aaaaaaaaaaaaaaaa", "/srv/A", () => DateTime.UtcNow, liveNow).Refresh(1);

        var logger = new RecordingLogger();
        this.PersistSignedPolicy(key, "machine1", folderLimitEnforced: false, developerMachine: true, liveOffset.AddMinutes(-1), liveOffset.AddDays(13), revision: 1);
        FolderSeat.Configure(new FolderSeats(seatDir, "machine1", "bbbbbbbbbbbbbbbb", "/srv/B", () => DateTime.UtcNow, liveNow), logger);
        Assert.That(FolderSeat.Evaluate(), Is.EqualTo(FolderSeatStatus.Off));

        // Revoking exemption via ChangeState must immediately block folder B without waiting for the 30s timer.
        this.PersistSignedPolicy(key, "machine1", folderLimitEnforced: true, developerMachine: false, liveOffset.AddMinutes(-1), liveOffset.AddDays(13), revision: 2);
        Assert.Multiple(() =>
        {
            Assert.That(FolderSeat.Status.Enforced, Is.True);
            Assert.That(FolderSeat.Status.IsBlocked, Is.True);
        });

        // Re-granting exemption must immediately unblock folder B.
        this.PersistSignedPolicy(key, "machine1", folderLimitEnforced: false, developerMachine: true, liveOffset.AddMinutes(-1), liveOffset.AddDays(13), revision: 3);
        Assert.That(FolderSeat.Status, Is.EqualTo(FolderSeatStatus.Off));

        // Clearing configuration must unsubscribe cleanly so later policy changes do not re-enforce.
        FolderSeat.Configure(null, logger);
        this.PersistSignedPolicy(key, "machine1", folderLimitEnforced: true, developerMachine: false, liveOffset.AddMinutes(-1), liveOffset.AddDays(13), revision: 4);
        Assert.That(FolderSeat.Status, Is.EqualTo(FolderSeatStatus.Off));
    }

    /// <summary>Developer-machine exemption binds strictly to primary <see cref="DeveloperHub.MachineId"/> and rejects legacy fallback matching.</summary>
    [Test]
    public void DeveloperMachineExemptionRejectsLegacyMachineIdFallback()
    {
        var (key, pem) = NewKey();
        DeveloperHub.SetTestFeaturePolicyPublicKeyPem(pem);
        DeveloperHub.MachineId = "primary-mach-01";
        DeveloperHub.LegacyMachineId = "legacy-mach-01";
        var nowOffset = new DateTimeOffset(this._now, TimeSpan.Zero);
        this.PersistSignedPolicy(key, "legacy-mach-01", folderLimitEnforced: false, developerMachine: true, nowOffset.AddMinutes(-1), nowOffset.AddDays(13));

        Assert.Multiple(() =>
        {
            Assert.That(DeveloperHub.EvaluateFeaturePolicy(this._now).Status, Is.EqualTo(FeaturePolicyStatus.MachineMismatch));
            Assert.That(DeveloperHub.IsDeveloperMachineExempt(this._now), Is.False);
            Assert.That(DeveloperHub.FolderLimitEnforced(this._now), Is.True);
        });

        var seatDir = Path.Combine(this._dir.FullName, "seats-legacy");
        FolderSeat.Configure(new FolderSeats(seatDir, "primary-mach-01", "aaaaaaaaaaaaaaaa", "/srv/A", () => this._now, this._now), null);
        Assert.That(FolderSeat.Evaluate(this._now).IsBlocked, Is.False);

        FolderSeat.Configure(new FolderSeats(seatDir, "primary-mach-01", "bbbbbbbbbbbbbbbb", "/srv/B", () => this._now, this._now), null);
        Assert.That(FolderSeat.Evaluate(this._now).IsBlocked, Is.True);
    }

    /// <summary>Normal machine without exemption still refuses a 2nd distinct folder.</summary>
    [Test]
    public void NormalMachineRefusesSecondDistinctFolder()
    {
        var seatDir = Path.Combine(this._dir.FullName, "seats");
        Assert.Multiple(() =>
        {
            Assert.That(DeveloperHub.IsDeveloperMachineExempt(this._now), Is.False);
            Assert.That(DeveloperHub.FolderLimitEnforced(this._now), Is.True);
        });

        FolderSeat.Configure(this.Seats(seatDir, "aaaaaaaaaaaaaaaa", "/srv/A"), null);
        Assert.That(FolderSeat.Evaluate(this._now).IsBlocked, Is.False);

        FolderSeat.Configure(this.Seats(seatDir, "bbbbbbbbbbbbbbbb", "/srv/B"), null);
        Assert.That(FolderSeat.Evaluate(this._now).IsBlocked, Is.True);
    }

    /// <summary>Developer exemption signed for a different machine fails closed when copied.</summary>
    [Test]
    public void CopiedDeveloperExemptionToAnotherMachineFailsClosed()
    {
        var (key, pem) = NewKey();
        DeveloperHub.SetTestFeaturePolicyPublicKeyPem(pem);
        var nowOffset = new DateTimeOffset(this._now, TimeSpan.Zero);
        this.PersistSignedPolicy(key, "dev-machine-owner", folderLimitEnforced: false, developerMachine: true, nowOffset.AddMinutes(-1), nowOffset.AddDays(13));

        // Running on a different machine id must fail closed.
        DeveloperHub.MachineId = "machine1";
        Assert.Multiple(() =>
        {
            Assert.That(DeveloperHub.IsDeveloperMachineExempt(this._now), Is.False);
            Assert.That(DeveloperHub.FolderLimitEnforced(this._now), Is.True);
        });

        var seatDir = Path.Combine(this._dir.FullName, "seats");
        FolderSeat.Configure(this.Seats(seatDir, "aaaaaaaaaaaaaaaa", "/srv/A"), null);
        Assert.That(FolderSeat.Evaluate(this._now).IsBlocked, Is.False);

        FolderSeat.Configure(this.Seats(seatDir, "bbbbbbbbbbbbbbbb", "/srv/B"), null);
        Assert.That(FolderSeat.Evaluate(this._now).IsBlocked, Is.True);
    }

    /// <summary>Requires both <c>developerMachine: true</c> and <c>folderLimitEnforced: false</c> in the verified policy.</summary>
    [TestCase(true, true)]
    [TestCase(null, true)]
    [TestCase(false, false)]
    [TestCase(false, null)]
    public void DeveloperMachineExemptionRequiresBothSignedFlags(bool? folderLimitEnforced, bool? developerMachine)
    {
        var (key, pem) = NewKey();
        DeveloperHub.SetTestFeaturePolicyPublicKeyPem(pem);
        var nowOffset = new DateTimeOffset(this._now, TimeSpan.Zero);
        this.PersistSignedPolicy(key, "machine1", folderLimitEnforced, developerMachine, nowOffset.AddMinutes(-1), nowOffset.AddDays(13));

        Assert.That(DeveloperHub.IsDeveloperMachineExempt(this._now), Is.False);
    }

    /// <summary>Environment variables never grant developer-machine exemption or bypass FolderSeat.</summary>
    [Test]
    public void EnvironmentVariablesDoNotBypassFolderSeatOrSetDeveloperExemption()
    {
        var oldTestHost = Environment.GetEnvironmentVariable("HNMO_TEST_HOST");
        var oldSkipSeat = Environment.GetEnvironmentVariable("HNMO_DEV_SKIP_FOLDER_SEAT");
        try
        {
            Environment.SetEnvironmentVariable("HNMO_TEST_HOST", "1");
            Environment.SetEnvironmentVariable("HNMO_DEV_SKIP_FOLDER_SEAT", "1");

            Assert.Multiple(() =>
            {
                Assert.That(DeveloperHub.IsTestHost, Is.True);
                Assert.That(DeveloperHub.IsDeveloperMachineExempt(this._now), Is.False);
                Assert.That(DeveloperHub.FolderLimitEnforced(this._now), Is.True);
            });

            var seatDir = Path.Combine(this._dir.FullName, "seats");
            FolderSeat.Configure(this.Seats(seatDir, "aaaaaaaaaaaaaaaa", "/srv/A"), null);
            Assert.That(FolderSeat.Evaluate(this._now).IsBlocked, Is.False);

            FolderSeat.Configure(this.Seats(seatDir, "bbbbbbbbbbbbbbbb", "/srv/B"), null);
            Assert.That(FolderSeat.Evaluate(this._now).IsBlocked, Is.True);
        }
        finally
        {
            Environment.SetEnvironmentVariable("HNMO_TEST_HOST", oldTestHost);
            Environment.SetEnvironmentVariable("HNMO_DEV_SKIP_FOLDER_SEAT", oldSkipSeat);
        }
    }

    private void PersistSignedPolicy(
        Ed25519PrivateKeyParameters key,
        string machineId,
        bool? folderLimitEnforced,
        bool? developerMachine,
        DateTimeOffset issuedAt,
        DateTimeOffset expiresAt,
        long revision = 1)
    {
        var claims = SignedPolicy(key, machineId, folderLimitEnforced, developerMachine, issuedAt, expiresAt, revision);
        DeveloperHub.ChangeState(s =>
        {
            s.FeaturePolicy = claims;
            s.FeaturePolicyRevision = revision;
            s.FeaturePolicyIssuedAtUtc = issuedAt.ToString("O");
        });
    }

    private static JsonObject SignedPolicy(
        Ed25519PrivateKeyParameters key,
        string machineId,
        bool? folderLimitEnforced,
        bool? developerMachine,
        DateTimeOffset issuedAt,
        DateTimeOffset expiresAt,
        long revision)
    {
        var claims = new JsonObject
        {
            ["version"] = 1,
            ["machine"] = machineId,
            ["enforceFeatureGates"] = false,
            ["globalDisable"] = new JsonArray(),
            ["enabledFeatures"] = new JsonArray(),
            ["disabledFeatures"] = new JsonArray(),
            ["revision"] = revision,
            ["issuedAt"] = issuedAt.ToString("O"),
            ["expiresAt"] = expiresAt.ToString("O"),
        };
        if (folderLimitEnforced.HasValue)
        {
            claims["folderLimitEnforced"] = folderLimitEnforced.Value;
        }

        if (developerMachine.HasValue)
        {
            claims["developerMachine"] = developerMachine.Value;
        }

        var payloadBytes = Encoding.UTF8.GetBytes(claims.ToJsonString());
        byte[] signingInput = [.. FeaturePolicyVerifier.FeaturePolicyDomainPrefix, .. payloadBytes];
        var signer = new Ed25519Signer();
        signer.Init(true, key);
        signer.BlockUpdate(signingInput, 0, signingInput.Length);
        claims["payload"] = Convert.ToBase64String(payloadBytes);
        claims["signature"] = Convert.ToBase64String(signer.GenerateSignature());
        return claims;
    }

    /// <summary>
    /// Tracker i519 points 4 &amp; 6: a Hub-signed developer machine has no player limit and is never listed
    /// publicly or counted in figures; unsigned, expired, and other-machine policies stay enforced.
    /// </summary>
    [Test]
    public async Task DeveloperMachine_Points4And6_SignedExempts_UnsignedExpiredAndOtherMachineStayEnforcedAsync()
    {
        var (key, pem) = NewKey();
        DeveloperHub.SetTestFeaturePolicyPublicKeyPem(pem);
        var liveNow = DateTime.UtcNow;
        var nowOffset = new DateTimeOffset(liveNow, TimeSpan.Zero);

        // Helper to reset admitted accounts and peak count cleanly.
        void ClearAdmitted()
        {
            LicensedPlayerLimit.Reset();
            DeveloperHub.TakePeak(0);
        }

        // 1. Signed, matching machine, non-expired -> no player limit & hidden from public list / figures.
        this.PersistSignedPolicy(key, "machine1", folderLimitEnforced: false, developerMachine: true, nowOffset.AddMinutes(-1), nowOffset.AddDays(13), revision: 1);
        ClearAdmitted();
        try
        {
            var featureGate = new Moq.Mock<IHubFeatureGate>();
            featureGate.Setup(g => g.IsFeatureAllowed("directory:listing")).Returns(true);
            featureGate.Setup(g => g.IsFeatureAllowed("directory:join-links")).Returns(true);
            using var recordingClient = new HttpClient(new RecordingHandler(HttpStatusCode.OK));

            Assert.That(LicensedPlayerLimit.Maximum, Is.EqualTo(int.MaxValue));
            for (var i = 1; i <= 12; i++)
            {
                Assert.That(LicensedPlayerLimit.TryAdmit(null, $"dev_p{i}"), Is.True, $"player {i} admitted on signed dev machine");
            }

            var dirRes = await DeveloperHub.SyncDirectoryAsync(
                new DeveloperHub.DirectorySyncInput(true, "Dev Server", "https://dev.example.com", Seasons: ["s6"]),
                featureGate.Object,
                recordingClient,
                utcNow: liveNow).ConfigureAwait(false);
            Assert.That(dirRes.Listed, Is.False);
            Assert.That(dirRes.Status, Is.EqualTo("developer-machine-hidden"));

            var weeklyRes = await DeveloperHub.SendWeeklyAsync(new JsonObject { ["version"] = "1.1.0" }, recordingClient).ConfigureAwait(false);
            Assert.That(weeklyRes.Ok, Is.False);
            Assert.That(weeklyRes.Error, Is.EqualTo("developer-machine-excluded"));

            DeveloperHub.NotePlayers(42);
            Assert.That(DeveloperHub.TakePeak(0), Is.EqualTo(0));
            Assert.That(HNMO.Interfaces.ServerIncidentTelemetry.SuppressForDeveloperMachine?.Invoke(), Is.True);

            // 2. Expired policy -> fails closed.
            var expiredUtc = liveNow.AddDays(15);
            Assert.That(DeveloperHub.IsDeveloperMachineExempt(expiredUtc), Is.False);
            var expiredDir = await DeveloperHub.SyncDirectoryAsync(
                new DeveloperHub.DirectorySyncInput(true, "Dev Server", "https://dev.example.com", Seasons: ["s6"]),
                featureGate.Object,
                recordingClient,
                utcNow: expiredUtc).ConfigureAwait(false);
            Assert.That(expiredDir.Status, Is.Not.EqualTo("developer-machine-hidden"));

            // 3. Another computer -> fails closed.
            ClearAdmitted();
            this.PersistSignedPolicy(key, "other-machine", folderLimitEnforced: false, developerMachine: true, nowOffset.AddMinutes(-1), nowOffset.AddDays(13), revision: 2);
            Assert.That(DeveloperHub.IsDeveloperMachineExempt(liveNow), Is.False);
            Assert.That(LicensedPlayerLimit.Maximum, Is.EqualTo(LicensedPlayerLimit.DefaultMaximum));
            for (var i = 1; i <= 10; i++)
            {
                Assert.That(LicensedPlayerLimit.TryAdmit(null, $"dev_p{i}"), Is.True);
            }

            Assert.That(LicensedPlayerLimit.TryAdmit(null, "dev_p11"), Is.False);
            Assert.That(HNMO.Interfaces.ServerIncidentTelemetry.SuppressForDeveloperMachine?.Invoke(), Is.False);

            // 4. Unsigned / tampered policy -> fails closed.
            ClearAdmitted();
            var (wrongKey, _) = NewKey();
            this.PersistSignedPolicy(wrongKey, "machine1", folderLimitEnforced: false, developerMachine: true, nowOffset.AddMinutes(-1), nowOffset.AddDays(13), revision: 3);
            Assert.That(DeveloperHub.IsDeveloperMachineExempt(liveNow), Is.False);
            Assert.That(LicensedPlayerLimit.Maximum, Is.EqualTo(LicensedPlayerLimit.DefaultMaximum));
        }
        finally
        {
            ClearAdmitted();
        }
    }

    private sealed class PolicyHub : HttpMessageHandler
    {
        public JsonObject? Policy { get; set; }

        public string? Path { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            this.Path = request.RequestUri!.AbsolutePath;
            return Task.FromResult(this.Policy is { } policy
                ? new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new StringContent(new JsonObject { ["ok"] = true, ["featurePolicy"] = policy.DeepClone(), ["retryAfterSeconds"] = 600 }.ToJsonString()) }
                : new HttpResponseMessage(System.Net.HttpStatusCode.NotFound) { Content = new StringContent("{}") });
        }
    }

    private sealed class RecordingLogger : ILogger
    {
        public List<(LogLevel Level, string Text)> Messages { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            => this.Messages.Add((logLevel, formatter(state, exception)));
    }

    private static DateTime SinceIn(FolderSeats seats)
        => JsonNode.Parse(File.ReadAllText(seats.OwnFile))!["since"]!.GetValue<DateTime>();

    private FolderSeats Seats(string directory, string folderCode, string path, DateTime? started = null)
        => new(directory, "machine1", folderCode, path, () => this._now, started ?? this._now);

    private sealed class ThrowingHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => throw new HttpRequestException("simulated outage");
    }

    private sealed class RecordingHandler(HttpStatusCode status, string answer = "{\"ok\":true}") : HttpMessageHandler
    {
        public string? Path { get; private set; }

        public string? Body { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            this.Path = request.RequestUri?.AbsolutePath;
            this.Body = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            return new HttpResponseMessage(status) { Content = new StringContent(answer) };
        }
    }
}
