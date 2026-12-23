// Signed updates (release signing, i172; bridge/UpdateTrust.cs and Updater.cs): an offer carrying the signed manifest is
// checked (signature, key, version, target, paths, hub list and build metadata) before Update can start; the signed bytes
// are installed unchanged; files are checked on disk, staged files again before anything is replaced; redirects, wrong
// sizes, invalid TLS and unsafe paths are refused; an interrupted installation is undone. Every key is made here.
using System.Diagnostics;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using HNMO.Interfaces;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;
using Org.BouncyCastle.Crypto.Generators;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Crypto.Signers;
using Org.BouncyCastle.OpenSsl;
using Org.BouncyCastle.Security;

namespace HNMO.Launcher.Tests;

[TestFixture]
public class SignedUpdateTests
{
    private const string Sha40 = "0123456789abcdef0123456789abcdef01234567";
    private string? _previousHub;
    private string _root = string.Empty;
    private string _save = string.Empty;

    [SetUp]
    public void SetUp()
    {
        this._previousHub = Environment.GetEnvironmentVariable("HNMO_DEVELOPER_HUB");
        Environment.SetEnvironmentVariable("HNMO_DEVELOPER_HUB", "https://hub.example");
        this._root = Path.Combine(Path.GetTempPath(), "hnmo-signed-" + Guid.NewGuid().ToString("N"));
        this._save = Path.Combine(this._root, "save");
        Directory.CreateDirectory(this._save);
        UpdateApplier.LockedFileRetryDelay = TimeSpan.FromMilliseconds(20);
    }

    [TearDown]
    public void TearDown()
    {
        Environment.SetEnvironmentVariable("HNMO_DEVELOPER_HUB", this._previousHub);
        UpdateApplier.LockedFileRetryDelay = TimeSpan.FromSeconds(1);
        try
        {
            Directory.Delete(this._root, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    // ---- testers for a new release (i366) -------------------------------------------------------------------------

    [Test]
    public async Task ALinkedHostSendsItsReceiptAndVersionAndAnUnlinkedOneSendsNoReceiptAsync()
    {
        var key = TestKey.Create();
        this.Install("1.0.2", BaseFiles(), key);
        var hub = new Hub(Release.Make("1.0.3", BaseFiles(), key));
        await this.Updater(hub, key).StatusAsync(true, CancellationToken.None);
        Assert.That(hub.CheckBody!.ContainsKey("hostLink"), Is.False);
        Assert.That((string?)hub.CheckBody["version"], Is.EqualTo("1.0.2"));

        this.Link();
        await this.Updater(hub, key).StatusAsync(true, CancellationToken.None);
        Assert.That((string?)hub.CheckBody["hostLink"]!["payload"], Is.EqualTo("cGF5bG9hZA=="));
        Assert.That((string?)hub.CheckBody["hostLink"]!["signature"], Is.EqualTo("c2lnbmF0dXJl"));
        Assert.That((string?)hub.CheckBody["hostLink"]!["keyId"], Is.EqualTo("0123456789abcdef"));
        Assert.That(hub.CheckBody.ToJsonString(), Does.Not.Contain("secret-token"), "the account's token is never sent with an update check");
    }

    [Test]
    public async Task ATestVersionIsMarkedUntilItIsReleasedToEveryoneAsync()
    {
        var key = TestKey.Create();
        this.Install("1.0.2", BaseFiles(), key);
        this.Link();
        var release = Release.Make("1.0.3", Changed(BaseFiles(), "server/app.dll", "dll v2"), key);
        var hub = new Hub(release) { Tester = true, TestVersion = true };
        var updater = this.Updater(hub, key);
        var status = await updater.StatusAsync(true, CancellationToken.None);
        Assert.That(status.Available, Is.True, status.OfferProblem);
        Assert.That(status.TestVersion, Is.True);
        Assert.That(status.CurrentIsTest, Is.False);
        Assert.That(TesterState.ClientUrlFor(this._save, "1.0.2"), Is.Null, "the players' client changes only with the server");

        // Installed: the running version is the test version, also after a restart, and the website offers its client.
        this.Install("1.0.3", BaseFiles(), key);
        status = await this.Updater(hub, key).StatusAsync(false, CancellationToken.None);
        Assert.That(status.CurrentIsTest, Is.True);
        Assert.That(TesterState.ClientUrlFor(this._save, "1.0.3"), Is.EqualTo("https://download.hnmo.au/releases/1.0.3/HNMO-client.zip"));
        status = await this.Updater(hub, key).StatusAsync(true, CancellationToken.None);
        Assert.That(status.CurrentIsTest, Is.True);
        Assert.That(status.Available, Is.False);

        // "Release to everyone": the same version, no longer a test.
        hub.TestVersion = false;
        updater = this.Updater(hub, key);
        status = await updater.StatusAsync(true, CancellationToken.None);
        Assert.That(status.CurrentIsTest, Is.False);
        Assert.That(TesterState.ClientUrlFor(this._save, "1.0.3"), Is.Null);
        Assert.That(updater.Tester?.IsTester, Is.True);

        hub.Tester = false;
        await updater.StatusAsync(true, CancellationToken.None);
        Assert.That(updater.Tester, Is.Null);
    }

    [TestCase("https://example.com/HNMO-client.zip")]
    [TestCase("http://download.hnmo.au/releases/1.0.3/HNMO-client.zip")]
    public async Task ATestClientFromAnotherAddressIsNotOfferedAsync(string url)
    {
        var key = TestKey.Create();
        this.Install("1.0.2", BaseFiles(), key);
        this.Link();
        var hub = new Hub(Release.Make("1.0.3", BaseFiles(), key)) { Tester = true, TestVersion = true, TestClientUrl = url };
        await this.Updater(hub, key).StatusAsync(true, CancellationToken.None);
        Assert.That(TesterState.ClientUrlFor(this._save, "1.0.3"), Is.Null);
    }

    [Test]
    public async Task ARefusedOfferIsNoTestVersionAsync()
    {
        var key = TestKey.Create();
        this.Install("1.0.2", BaseFiles(), key);
        this.Link();
        var hub = new Hub(Release.Make("1.0.3", BaseFiles(), TestKey.Create())) { Tester = true, TestVersion = true };
        var status = await this.Updater(hub, key).StatusAsync(true, CancellationToken.None);
        Assert.That(status.OfferProblem, Is.Not.Null);
        Assert.That(status.TestVersion, Is.False);
        Assert.That(TesterState.ClientUrlFor(this._save, "1.0.3"), Is.Null);
    }

    [Test]
    public async Task OnlyATestersFlowReadsTheTestReleaseFromTheHubAsync()
    {
        var key = TestKey.Create();
        this.Install("1.0.2", BaseFiles(), key);
        var hub = new Hub(Release.Make("1.0.3", BaseFiles(), key)) { Tester = true, TestVersion = true };
        var everyone = new LatestRelease("1.0.2", "2026-12-23", "Notes.", "Ghi chú.");
        Task<(LatestRelease? Release, string? Problem)> Read(HnmoUpdater updater) =>
            TesterState.ReadLatestAsync(updater, _ => Task.FromResult<(LatestRelease?, string?)>((everyone, null)), CancellationToken.None);

        // Not linked: the public file, and the Hub isn't even asked.
        Assert.That((await Read(this.Updater(hub, key))).Release, Is.EqualTo(everyone));
        Assert.That(hub.CheckBody, Is.Null);

        this.Link();
        var updater = this.Updater(hub, key);
        var (release, problem) = await Read(updater);
        Assert.That(problem, Is.Null);
        Assert.That(release!.Version, Is.EqualTo("1.0.3"));
        Assert.That(release.IsTest, Is.True);

        // The Hub can't be reached: a tester's plan is kept (the public file would drop it as withdrawn).
        hub.Offline = true;
        (release, problem) = await Read(updater);
        Assert.That(release, Is.Null);
        Assert.That(problem, Is.Not.Null);

        // Neither does a refusal (a hiccup at the Hub answers 404) drop the plan.
        hub.Offline = false;
        hub.Withdrawn = true;
        (release, problem) = await Read(updater);
        Assert.That(release, Is.Null);
        Assert.That(problem, Is.Not.Null);

        // Released to everyone: the plan stays, without the words, although the public file still names the older version.
        hub.Withdrawn = false;
        hub.TestVersion = false;
        (release, _) = await Read(updater);
        Assert.That(release!.Version, Is.EqualTo("1.0.3"));
        Assert.That(release.IsTest, Is.False);

        // Withdrawn: the Hub offers the public version again, and so does the public file.
        var withdrawn = this.Updater(new Hub(Release.Make("1.0.2", BaseFiles(), key)) { Tester = true }, key);
        Assert.That((await Read(withdrawn)).Release, Is.EqualTo(everyone));

        // A linked host that is no tester reads the public file, also while the Hub can't be reached.
        hub.Tester = false;
        Assert.That((await Read(updater)).Release, Is.EqualTo(everyone));
        hub.Offline = true;
        Assert.That((await Read(updater)).Release, Is.EqualTo(everyone));
    }

    [Test]
    public async Task AnUnlinkedHostIsNoTesterAnyMoreAsync()
    {
        var key = TestKey.Create();
        this.Install("1.0.2", BaseFiles(), key);
        TesterState.Write(this._save, new TesterState(true, "1.0.3", null));
        var hub = new Hub(Release.Make("1.0.3", BaseFiles(), key));
        var updater = this.Updater(hub, key);
        var everyone = new LatestRelease("1.0.2", "2026-12-23", string.Empty, string.Empty);
        await TesterState.ReadLatestAsync(updater, _ => Task.FromResult<(LatestRelease?, string?)>((everyone, null)), CancellationToken.None);
        Assert.That(updater.Tester, Is.Null);
        Assert.That(TesterState.Read(this._save), Is.Null);
    }

    private void Link() => File.WriteAllText(
        Path.Combine(this._save, "developer-hub.json"),
        """{"HostAccountLink":{"Payload":"cGF5bG9hZA==","Signature":"c2lnbmF0dXJl","KeyId":"0123456789abcdef","AccountId":"a"},"HostAccountToken":"secret-token"}""");

    // ---- offers ---------------------------------------------------------------------------------------------------

    [Test]
    public async Task ANewerSignedReleaseIsOfferedWithItsSignedBuildAsync()
    {
        var key = TestKey.Create();
        this.Install("1.0.2", BaseFiles(), key);
        var release = Release.Make("1.0.3", Changed(BaseFiles(), "server/app.dll", "dll v2"), key);
        var updater = this.Updater(new Hub(release), key);
        var status = await updater.StatusAsync(true, CancellationToken.None);
        Assert.That(status.Available, Is.True, status.OfferProblem);
        Assert.That(status.OfferSigned, Is.True);
        Assert.That(status.OfferProblem, Is.Null);
        Assert.That(status.AvailableBuild!.CommitSha, Is.EqualTo(Sha40));
        Assert.That(status.AvailableBuild.Version, Is.EqualTo("1.0.3"));
    }

    [TestCase("1.0.2", Description = "same version, another build id and commit (V01, V02)")]
    [TestCase("1.0.1", Description = "an older signed release: downgrade or replay (V04, U15)")]
    public async Task ASignedReleaseThatIsNotNewerIsNeverInstalledAndNoErrorAsync(string offered)
    {
        var key = TestKey.Create();
        this.Install("1.0.2", BaseFiles(), key);
        var release = Release.Make(offered, Changed(BaseFiles(), "server/app.dll", "other build"), key, commit: "f" + Sha40[1..]);
        var updater = this.Updater(new Hub(release), key);
        var status = await updater.StatusAsync(true, CancellationToken.None);
        Assert.That(status.Available, Is.False);
        Assert.That(status.OfferProblem, Is.Null, "the host sees \"latest version\", not an error");
        Assert.That(status.Latest, Is.Null);
        Assert.That(updater.LastCheck.Kind, Is.EqualTo("none"));
        Assert.That(updater.Start(() => Task.CompletedTask).Ok, Is.False);
    }

    [Test]
    public async Task AnUnknownOrWithdrawnKeyIsRefusedAndARotatedKeyIsAcceptedAsync()
    {
        var oldKey = TestKey.Create();
        var newKey = TestKey.Create();
        var stranger = TestKey.Create();
        this.Install("1.0.2", BaseFiles(), oldKey);
        var files = Changed(BaseFiles(), "server/app.dll", "dll v2");

        var both = new UpdateTrust([oldKey.PublicPem, newKey.PublicPem]);
        var rotated = await this.Updater(new Hub(Release.Make("1.0.3", files, newKey)), both).StatusAsync(true, CancellationToken.None);
        Assert.That(rotated.Available, Is.True, "a release signed with the next key built into the launcher (S11)");

        var unknown = await this.Updater(new Hub(Release.Make("1.0.3", files, stranger)), both).StatusAsync(true, CancellationToken.None);
        Assert.That(unknown.Available, Is.False);
        Assert.That(unknown.OfferProblem, Does.Contain("unknown key"), "S03");

        var revoked = new UpdateTrust([oldKey.PublicPem, newKey.PublicPem], [newKey.KeyId]);
        var withdrawn = await this.Updater(new Hub(Release.Make("1.0.3", files, newKey)), revoked).StatusAsync(true, CancellationToken.None);
        Assert.That(withdrawn.Available, Is.False);
        Assert.That(withdrawn.OfferProblem, Does.Contain("withdrawn key"));
    }

    [Test]
    public async Task AModifiedSignedManifestOrSignatureIsRefusedAsync()
    {
        var key = TestKey.Create();
        this.Install("1.0.2", BaseFiles(), key);
        var release = Release.Make("1.0.3", Changed(BaseFiles(), "server/app.dll", "dll v2"), key);

        var changedBytes = release with { Manifest = Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(release.Manifest).Replace("\"clean\"", "\"dirty\"", StringComparison.Ordinal)) };
        var s04 = await this.Updater(new Hub(changedBytes), key).StatusAsync(true, CancellationToken.None);
        Assert.That(s04.Available, Is.False);
        Assert.That(s04.OfferProblem, Does.Contain("signature is invalid"), "S04/S08");

        var noSignature = await this.Updater(new Hub(release) { SendSignature = false }, key).StatusAsync(true, CancellationToken.None);
        Assert.That(noSignature.Available, Is.False, "S05: a signed manifest without its signature is not taken as unsigned");
        Assert.That(noSignature.OfferProblem, Does.Contain("no signature"));
    }

    [Test]
    public async Task ASignedInstallationRefusesAnUnsignedOfferAsync()
    {
        var key = TestKey.Create();
        this.Install("1.0.2", BaseFiles(), key);
        var release = Release.Make("1.0.3", Changed(BaseFiles(), "server/app.dll", "dll v2"), key);
        var updater = this.Updater(new Hub(release) { SendSigned = false }, key);
        var status = await updater.StatusAsync(true, CancellationToken.None);
        Assert.That(updater.RequiresSignedUpdates, Is.True);
        Assert.That(status.Available, Is.False, "S05");
        Assert.That(status.OfferProblem, Does.Contain("not signed"));
    }

    [Test]
    public async Task ALegacyInstallationStillTakesUnsignedOffersAndVerifiesSignedOnesAsync()
    {
        var key = TestKey.Create();
        this.Install("1.0.2", BaseFiles(), signer: null);
        var updater = this.Updater(new Hub(Release.Make("1.0.3", Changed(BaseFiles(), "server/app.dll", "dll v2"), key)) { SendSigned = false, SendMetadata = false }, key);
        Assert.That(updater.RequiresSignedUpdates, Is.False);
        var legacy = await updater.StatusAsync(true, CancellationToken.None);
        Assert.That(legacy.Available, Is.True, "U01: an unsigned legacy folder keeps working");
        Assert.That(legacy.OfferSigned, Is.False);
        Assert.That(legacy.AvailableBuild, Is.Null, "H02: a hub without buildMetadata shows no build");

        var migrated = await this.Updater(new Hub(Release.Make("1.0.3", Changed(BaseFiles(), "server/app.dll", "dll v2"), key)), key).StatusAsync(true, CancellationToken.None);
        Assert.That(migrated.OfferSigned, Is.True, "the migration path: a signed offer to a legacy folder is verified");
        var forged = TestKey.Create();
        var refused = await this.Updater(new Hub(Release.Make("1.0.3", Changed(BaseFiles(), "server/app.dll", "dll v2"), forged)), key).StatusAsync(true, CancellationToken.None);
        Assert.That(refused.Available, Is.False, "a bad signature is never accepted, not even by a legacy folder");
    }

    [Test]
    public async Task HubDataThatDiffersFromTheSignedManifestIsRefusedAsync()
    {
        var key = TestKey.Create();
        this.Install("1.0.2", BaseFiles(), key);
        var release = Release.Make("1.0.3", Changed(BaseFiles(), "server/app.dll", "dll v2"), key);

        var otherList = await this.Updater(new Hub(release) { ChangeHubFiles = files => files[0]!["sha256"] = new string('a', 64) }, key).StatusAsync(true, CancellationToken.None);
        Assert.That(otherList.OfferProblem, Does.Contain("file list differs"));

        var otherMeta = await this.Updater(new Hub(release) { ChangeHubMetadata = meta => meta["commitSha"] = "e" + Sha40[1..] }, key).StatusAsync(true, CancellationToken.None);
        Assert.That(otherMeta.Available, Is.False, "H03");
        Assert.That(otherMeta.OfferProblem, Does.Contain("build information differs"));

        var otherVersion = await this.Updater(new Hub(release) { OfferedVersion = "1.0.4" }, key).StatusAsync(true, CancellationToken.None);
        Assert.That(otherVersion.OfferProblem, Does.Contain("signed manifest is for 1.0.3"));
    }

    [Test]
    public async Task APlatformOrTargetMismatchIsRefusedAsync()
    {
        var key = TestKey.Create();
        var hostTarget = HnmoUpdater.CurrentHostTarget();
        this.Install("1.0.6", BaseFiles(), key, target: hostTarget);
        var portableOffer = await this.Updater(new Hub(Release.Make("1.0.7", BaseFiles(), key, target: "portable")), key).StatusAsync(true, CancellationToken.None);
        Assert.That(portableOffer.Available, Is.False);
        Assert.That(portableOffer.OfferProblem, Does.Contain($"this folder is {hostTarget}"), "U19: a per-OS folder never goes back to portable");

        var otherPerOs = await this.Updater(new Hub(Release.Make("1.0.7", BaseFiles(), key, target: ForeignTarget())), key).StatusAsync(true, CancellationToken.None);
        Assert.That(otherPerOs.Available, Is.False);
        Assert.That(otherPerOs.OfferProblem, Does.Contain($"this folder is {hostTarget}"), "U19: nor to another system's package");

        // I7 (i120): a portable folder takes only the per-OS release of this computer; another system's is refused, even
        // one whose platform would pass the computer check (Linux of the other processor, for example).
        this.Install("1.0.6", BaseFiles(), key, target: "portable");
        foreach (var foreignTarget in new[] { "win-x64", "macos", "linux-x64", "linux-arm64" }.Where(t => t != hostTarget))
        {
            var foreignOffer = await this.Updater(new Hub(Release.Make("1.0.7", BaseFiles(), key, target: foreignTarget)), key).StatusAsync(true, CancellationToken.None);
            Assert.That(foreignOffer.Available, Is.False, foreignTarget);
            Assert.That(foreignOffer.OfferProblem, Does.Contain($"this folder is portable and this computer needs {hostTarget}"), foreignTarget);
        }

        var matchingPerOs = await this.Updater(new Hub(Release.Make("1.0.7", BaseFiles(), key, target: hostTarget)), key).StatusAsync(true, CancellationToken.None);
        Assert.That(matchingPerOs.OfferProblem, Is.Null);
        Assert.That(matchingPerOs.Available, Is.True);

        this.Install("1.0.2", BaseFiles(), key, target: null);
        var foreign = OperatingSystem.IsMacOS() ? "linux-x64" : "osx-arm64";
        var platform = await this.Updater(new Hub(Release.Make("1.0.3", BaseFiles(), key, target: foreign)), key).StatusAsync(true, CancellationToken.None);
        Assert.That(platform.OfferProblem, Does.Contain("not this computer"), "U19");
    }

    [Test]
    public void TheMacOsPackageFitsEveryMacAndNothingElse()
    {
        Assert.That(UpdatePaths.FitsThisComputer("macos", "multi"), Is.EqualTo(OperatingSystem.IsMacOS()));
        Assert.That(UpdatePaths.FitsThisComputer("windows", "multi"), Is.False, "multi is the macOS package's only");
        Assert.That(UpdatePaths.FitsThisComputer("portable", "multi"), Is.True);
    }

    [Test]
    public async Task APortableFolderMovesToThisComputersPackageAndCanGoBackAsync()
    {
        var key = TestKey.Create();
        var hostTarget = HnmoUpdater.CurrentHostTarget();
        this.Install("1.0.6", PortableFiles(), key, target: "portable");
        File.WriteAllText(Path.Combine(this._save, "hnmo-settings.json"), """{"host":"settings"}""");
        Directory.CreateDirectory(Path.Combine(this._save, "database"));
        File.WriteAllText(Path.Combine(this._save, "database", "PG_VERSION"), "16");
        File.WriteAllText(Path.Combine(this._root, "license.hnmo"), "host licence (not in any manifest)");

        var release = Release.Make("1.0.7", PerOsFiles(hostTarget), key, target: hostTarget);
        var hub = new Hub(release);
        var updater = this.Updater(hub, key);
        var status = await updater.StatusAsync(true, CancellationToken.None);
        Assert.That(status.Available, Is.True, status.OfferProblem);
        Assert.That(status.OfferSigned, Is.True);
        var before = this.Snapshot();

        var plan = (await updater.StageAuthorizedUpdateForTestAsync(CancellationToken.None))!;
        var otherSystems = PortableFiles().Keys.Where(p => !PerOsFiles(hostTarget).ContainsKey(p)).ToList();
        Assert.That(plan.Removes, Is.EquivalentTo(otherSystems), "every file only the other systems need is taken away");
        Assert.That(hub.Downloads, Does.Not.Contain("start-hnmo.sh"), "an unchanged file is not downloaded");

        var moved = UpdateApplier.ApplyFiles(plan, new UpdateTrust([key.PublicPem]), _ => { });
        foreach (var path in otherSystems)
        {
            Assert.That(File.Exists(Path.Combine(this._root, path)), Is.False, path);
            Assert.That(File.Exists(Path.Combine(plan.BackupFolder, path)), Is.True, $"{path} is backed up");
        }

        foreach (var (path, spec) in PerOsFiles(hostTarget))
        {
            Assert.That(File.ReadAllText(Path.Combine(this._root, path)), Is.EqualTo(spec.Text), path);
        }

        Assert.That(File.ReadAllBytes(Path.Combine(this._root, "manifest.json")), Is.EqualTo(release.Manifest));
        Assert.That(PackageBuildInfo.Read(this._root).PackageTarget, Is.EqualTo(hostTarget), "the folder is now this computer's package");
        Assert.That(PackageBuildInfo.Read(this._root).Version, Is.EqualTo("1.0.7"));
        Assert.That(File.ReadAllText(Path.Combine(this._save, "hnmo-settings.json")), Is.EqualTo("""{"host":"settings"}"""), "U14");
        Assert.That(File.ReadAllText(Path.Combine(this._save, "database", "PG_VERSION")), Is.EqualTo("16"), "U14");
        Assert.That(File.Exists(Path.Combine(this._root, "license.hnmo")), Is.True);

        // The new version didn't start: the installer puts every moved file back (the portable folder as it was).
        UpdateApplier.PutBack(moved);
        Assert.That(this.Snapshot(), Is.EqualTo(before), "rollback: the portable folder, its manifest and signature are back");
        Assert.That(PackageBuildInfo.Read(this._root).PackageTarget, Is.EqualTo("portable"));

        // Installed again and started: the folders the other systems' runtimes leave empty go too.
        var retry = this.Updater(new Hub(release), key);
        Assert.That((await retry.StatusAsync(true, CancellationToken.None)).Available, Is.True);
        var again = (await retry.StageAuthorizedUpdateForTestAsync(CancellationToken.None))!;
        UpdateApplier.ApplyFiles(again, new UpdateTrust([key.PublicPem]), _ => { });
        Assert.That(UpdateApplier.PruneEmptyFolders(this._root, again.Removes), Is.GreaterThan(0));
        foreach (var rid in new[] { "win-x64", "linux-x64", "linux-arm64", "osx-arm64", "osx-x64" })
        {
            var kept = PerOsFiles(hostTarget).Keys.Any(p => p.StartsWith($"runtime/{rid}/", StringComparison.Ordinal));
            Assert.That(Directory.Exists(Path.Combine(this._root, "runtime", rid)), Is.EqualTo(kept), rid);
        }

        Assert.That(File.ReadAllText(Path.Combine(this._save, "database", "PG_VERSION")), Is.EqualTo("16"));
    }

    [Test]
    public async Task AFolderThatIsAlreadyPerOsUpdatesAsBeforeAsync()
    {
        var key = TestKey.Create();
        var hostTarget = HnmoUpdater.CurrentHostTarget();
        this.Install("1.0.7", PerOsFiles(hostTarget), key, target: hostTarget);
        var next = Changed(PerOsFiles(hostTarget), "server/app.dll", "dll v3");
        var release = Release.Make("1.0.8", next, key, target: hostTarget);
        var hub = new Hub(release);
        var updater = this.Updater(hub, key);
        Assert.That((await updater.StatusAsync(true, CancellationToken.None)).Available, Is.True);
        var plan = (await updater.StageAuthorizedUpdateForTestAsync(CancellationToken.None))!;
        Assert.That(plan.Copies.Select(c => c.Path), Is.EquivalentTo(new[] { "server/app.dll", "version.json" }));
        Assert.That(plan.Removes, Is.Empty);
        UpdateApplier.ApplyFiles(plan, new UpdateTrust([key.PublicPem]), _ => { });
        Assert.That(File.ReadAllText(Path.Combine(this._root, "server", "app.dll")), Is.EqualTo("dll v3"));
        Assert.That(PackageBuildInfo.Read(this._root).PackageTarget, Is.EqualTo(hostTarget));
    }

    [Test]
    public void PruningKeepsFoldersWithHostFilesTheSaveFolderAndTheRoot()
    {
        Directory.CreateDirectory(Path.Combine(this._root, "runtime", "linux-x64", "shared"));
        Directory.CreateDirectory(Path.Combine(this._root, "runtime", "osx-x64"));
        File.WriteAllText(Path.Combine(this._root, "runtime", "osx-x64", "host-note.txt"), "mine");
        Directory.CreateDirectory(Path.Combine(this._save, "empty"));
        var count = UpdateApplier.PruneEmptyFolders(this._root, ["runtime/linux-x64/shared/a.dll", "runtime/osx-x64/dotnet", "save/empty/x", "../outside/x", "top.txt"]);
        Assert.That(count, Is.EqualTo(2), "runtime/linux-x64/shared and runtime/linux-x64");
        Assert.That(Directory.Exists(Path.Combine(this._root, "runtime", "linux-x64")), Is.False);
        Assert.That(File.Exists(Path.Combine(this._root, "runtime", "osx-x64", "host-note.txt")), Is.True);
        Assert.That(Directory.Exists(Path.Combine(this._save, "empty")), Is.True, "the save folder is never touched");
        Assert.That(Directory.Exists(Path.Combine(this._root, "runtime")), Is.True, "runtime still holds osx-x64");
        Assert.That(Directory.Exists(this._root), Is.True);
    }

    [Test]
    public void TheInstallerRunsOnItsOwnCopyOfARuntimeInsideTheFolder()
    {
        // I7 local end-to-end test: the move from portable to win-x64 takes runtime/win-x64 away, and the installer ran
        // on it (FileNotFoundException for System.Net.Security, no check of the new version, nothing put back).
        var runtime = Path.Combine(this._root, "runtime", "win-x64");
        Directory.CreateDirectory(Path.Combine(runtime, "host", "fxr", "10.0.15"));
        Directory.CreateDirectory(Path.Combine(runtime, "shared", "Microsoft.NETCore.App", "10.0.15"));
        File.WriteAllText(Path.Combine(runtime, "dotnet.exe"), "muxer");
        File.WriteAllText(Path.Combine(runtime, "host", "fxr", "10.0.15", "hostfxr.dll"), "fxr");
        File.WriteAllText(Path.Combine(runtime, "shared", "Microsoft.NETCore.App", "10.0.15", "System.Net.Security.dll"), "net");
        var runner = Path.Combine(this._save, "updates", "runner");

        var host = HnmoUpdater.PrepareRunnerHost(runner, this._root, Path.Combine(runtime, "dotnet.exe"));
        Assert.That(host, Is.EqualTo(Path.Combine(runner, "dotnet", "dotnet.exe")));
        Assert.That(File.ReadAllText(Path.Combine(runner, "dotnet", "shared", "Microsoft.NETCore.App", "10.0.15", "System.Net.Security.dll")), Is.EqualTo("net"));
        Assert.That(File.Exists(Path.Combine(runner, "dotnet", "host", "fxr", "10.0.15", "hostfxr.dll")), Is.True);
        Directory.Delete(runtime, true);
        Assert.That(File.Exists(host), Is.True, "the installer's runtime outlives the folder's");

        var outside = Path.Combine(Path.GetTempPath(), "dotnet-elsewhere", "dotnet.exe");
        Assert.That(HnmoUpdater.PrepareRunnerHost(Path.Combine(this._save, "updates", "runner2"), this._root, outside), Is.EqualTo(outside), "a runtime outside the folder stays");
        Assert.That(Directory.Exists(Path.Combine(this._save, "updates", "runner2")), Is.False);
        var selfContained = Path.Combine(this._root, "web", "HNMO.exe");
        Assert.That(HnmoUpdater.PrepareRunnerHost(runner, this._root, selfContained), Is.EqualTo(selfContained), "a self-contained program copies itself already");
        Assert.That(HnmoUpdater.PrepareRunnerHost(runner, this._root, null), Is.EqualTo("dotnet"));
    }

    [Test]
    public async Task AnUpdateWhoseInstallerStoppedBeforeTheNewVersionRanIsUndoneAtTheNextStartAsync()
    {
        // SF1: the installer put the new version in place, started it and was killed (or the computer restarted) while it
        // waited to see it run. The next start must put the old version back, although the installation itself was complete.
        var key = TestKey.Create();
        var hostTarget = HnmoUpdater.CurrentHostTarget();
        this.Install("1.0.6", PortableFiles(), key, target: "portable");
        var release = Release.Make("1.0.7", PerOsFiles(hostTarget), key, target: hostTarget);
        var updater = this.Updater(new Hub(release), key);
        Assert.That((await updater.StatusAsync(true, CancellationToken.None)).Available, Is.True);
        var before = this.Snapshot(); // after the check, which keeps its state in the save folder
        var plan = (await updater.StageAuthorizedUpdateForTestAsync(CancellationToken.None))!;
        var folder = Path.GetDirectoryName(plan.BackupFolder)!;

        // What RunAsync leaves when it dies in WaitForHnmoAsync: HNMO started, the complete installation, its journal and the
        // marker, and no installer (its lock went with it, as on a kill or a restart).
        var installer = UpdateApplier.HoldRunnerLock(Path.Combine(this._save, "updates", "runner"))!;
        UpdateApplier.WriteVerifyMarker(folder, UpdateApplier.VerifyMarker.For(plan, started: true));
        UpdateApplier.ApplyFiles(plan, new UpdateTrust([key.PublicPem]), _ => { }, keepJournal: true);
        Assert.That(PackageBuildInfo.Read(this._root).Version, Is.EqualTo("1.0.7"));
        Assert.That(UpdateApplier.CheckPending(this._root).Kind, Is.EqualTo(UpdateApplier.PendingKind.None), "while the installer runs, it decides");
        installer.Dispose();

        Assert.That(UpdateApplier.RecoverInterrupted(this._root), Is.False, "the in-process undo leaves an installer's update to the installer path");
        Assert.That(UpdateApplier.FindUnconfirmed(this._root), Is.EqualTo(folder), "the next start finds the unconfirmed update");
        UpdateApplier.RollBackFiles(this._root, folder);
        Assert.That(this.Snapshot(), Is.EqualTo(before), "the portable 1.0.6 folder is back");
        Assert.That(File.Exists(Path.Combine(folder, "journal.jsonl")), Is.True, "the journal and the marker go last (M1)");
        Assert.That(UpdateApplier.RollBackFiles(this._root, folder), Is.GreaterThan(0), "a second way back (stopped after the first) puts back nothing new");
        Assert.That(this.Snapshot(), Is.EqualTo(before));
    }

    [Test]
    public void AWayBackWithAnInstallerRunningEndsTheStartUntilItsFilesAreBackAndStopsAfterTwoTries()
    {
        var folder = Path.Combine(this._save, "updates", "1.0.7");
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "journal.jsonl"), string.Empty);
        var marker = new UpdateApplier.VerifyMarker(UpdateApplier.VerifyMarker.CurrentVersion, 1, "1.0.6", "1.0.7", Started: true, RollBackAttempts: 1);
        UpdateApplier.WriteVerifyMarker(folder, marker);
        using (UpdateApplier.HoldRunnerLock(Path.Combine(this._save, "updates", "runner")))
        {
            Assert.That(UpdateApplier.CheckPending(this._root).Kind, Is.EqualTo(UpdateApplier.PendingKind.RollingBack), "a start while it walks back ends");
            UpdateApplier.WriteVerifyMarker(folder, marker with { FilesBack = true });
            Assert.That(UpdateApplier.CheckPending(this._root).Kind, Is.EqualTo(UpdateApplier.PendingKind.None), "the old version it started runs");
        }

        UpdateApplier.WriteVerifyMarker(folder, marker);
        Assert.That(UpdateApplier.CheckPending(this._root).Kind, Is.EqualTo(UpdateApplier.PendingKind.RollBack), "one try failed: one more");
        UpdateApplier.WriteVerifyMarker(folder, marker with { RollBackAttempts = 2 });
        var (kind, found, foundMarker) = UpdateApplier.CheckPending(this._root);
        Assert.That(kind, Is.EqualTo(UpdateApplier.PendingKind.GaveUp), "two tries failed: no loop (M2)");
        var message = UpdateApplier.GaveUpMessage(this._root, found!, foundMarker!);
        Assert.That(message, Does.Contain("1.0.7").And.Contain(Path.Combine("save", "updates", "1.0.7", "verify.json")).And.Contain("1.0.6"));
        Assert.That(File.Exists(Path.Combine(folder, "journal.jsonl")) && File.Exists(Path.Combine(folder, UpdateApplier.VerifyFileName)), Is.True, "the state stays for recovery");
        Assert.That(UpdateApplier.RollBackStoppedExitCode, Is.EqualTo(HNMO.Tray.TrayState.UpdateRollBackStoppedExitCode));
        Assert.That(HNMO.Tray.TrayState.StoppedMessage(UpdateApplier.RollBackStoppedExitCode).LogFile, Is.EqualTo("update.log"));
        Assert.That(HNMO.Tray.TrayState.StoppedMessage(1).LogFile, Is.EqualTo("launcher.log"));
    }

    [Test]
    public async Task AWayBackThatFailsSaysSoAndLeavesItsStateAsync()
    {
        var folder = Path.Combine(this._save, "updates", "1.0.7");
        Directory.CreateDirectory(folder);
        var plan = new UpdatePlan(this._root, "1.0.6", "1.0.7", Path.Combine(folder, "files"), Path.Combine(folder, "backup"), [], [], null, 1, 2);
        File.WriteAllText(Path.Combine(folder, "plan.json"), JsonSerializer.Serialize(plan));
        File.WriteAllText(Path.Combine(folder, "journal.jsonl"), string.Empty);
        UpdateApplier.WriteVerifyMarker(folder, UpdateApplier.VerifyMarker.For(plan, started: true) with { RollBackAttempts = 1 });
        UpdateApplier.RollBackFailureForTests = new IOException("disk gone");
        try
        {
            Assert.That(await UpdateApplier.RollBackUnconfirmedAsync(folder, int.MaxValue), Is.EqualTo(1));
        }
        finally
        {
            UpdateApplier.RollBackFailureForTests = null;
        }

        Assert.That(File.ReadAllText(Path.Combine(this._save, "logs", "update.log")), Does.Contain("failed (try 1 of 2)").And.Contain("disk gone"));
        Assert.That(File.ReadAllText(Path.Combine(this._save, "updates", "last.json")), Does.Contain("\u0022failed\u0022").Or.Contain("\"failed\""));
        Assert.That(File.Exists(Path.Combine(folder, "journal.jsonl")) && File.Exists(Path.Combine(folder, UpdateApplier.VerifyFileName)), Is.True);
        Assert.That(UpdateApplier.CheckPending(this._root).Kind, Is.EqualTo(UpdateApplier.PendingKind.RollBack));
    }

    [Test]
    public void AReleaseLauncherIgnoresTheTestSwitchThatMakesTheWayBackFail()
    {
        var previous = Environment.GetEnvironmentVariable("HNMO_TEST_ROLLBACK_FAILS");
        Environment.SetEnvironmentVariable("HNMO_TEST_ROLLBACK_FAILS", "1");
        try
        {
#if DEBUG
            Assert.That(UpdateApplier.FailureFromEnvironment(), Is.Not.Null, "a Debug build honours it (end-to-end tests)");
#else
            Assert.That(UpdateApplier.FailureFromEnvironment(), Is.Null, "a shipped (Release) launcher never fails on purpose");
#endif
        }
        finally
        {
            Environment.SetEnvironmentVariable("HNMO_TEST_ROLLBACK_FAILS", previous);
        }
    }

    [Test]
    public void AnInstallersLockTellsItRunsAndTwoStartsNeverLookAtOnce()
    {
        var runner = Path.Combine(this._save, "updates", "runner");
        Assert.That(UpdateApplier.IsRunnerInUse(this._root), Is.False, "no installer yet");
        var held = UpdateApplier.HoldRunnerLock(runner);
        Assert.That(held, Is.Not.Null);
        Assert.That(UpdateApplier.IsRunnerInUse(this._root), Is.True);
        Assert.That(UpdateApplier.HoldRunnerLock(runner), Is.Null, "one installer at a time");
        held!.Dispose();
        Assert.That(UpdateApplier.IsRunnerInUse(this._root), Is.False, "its end (any end) lets go");

        using var first = UpdateApplier.HoldStartLock(this._root, TimeSpan.Zero, out var firstFailure);
        Assert.That(first, Is.Not.Null);
        Assert.That(firstFailure, Is.Null);
        Assert.That(UpdateApplier.HoldStartLock(this._root, TimeSpan.FromMilliseconds(300), out var contentionFailure), Is.Null, "a second start waits for the first (S3)");
        Assert.That(contentionFailure, Is.Not.Null);
        Assert.That(UpdateApplier.IsLockContention(contentionFailure!), Is.True);
        Assert.That(
            UpdateApplier.FormatStartLockFailureMessage(this._root, contentionFailure),
            Does.Contain("Another start of HNMO is checking an update right now"));
        first!.Dispose();

        // When the lock file itself cannot be written (e.g. permission/read-only error), HoldStartLock retries until
        // timeout (in case it is transient, e.g. Windows AV or concurrent delete) and reports the last error.
        var lockPath = Path.Combine(this._save, "updates", UpdateApplier.StartLockFileName);
        if (OperatingSystem.IsWindows())
        {
            File.SetAttributes(lockPath, FileAttributes.ReadOnly);
            try
            {
                Assert.That(UpdateApplier.HoldStartLock(this._root, TimeSpan.FromMilliseconds(450), out var unwritableFailure), Is.Null);
                Assert.That(unwritableFailure, Is.TypeOf<UnauthorizedAccessException>());
                Assert.That(UpdateApplier.IsLockContention(unwritableFailure!), Is.False);
                var unwritableMsg = UpdateApplier.FormatStartLockFailureMessage(this._root, unwritableFailure);
                Assert.That(unwritableMsg, Does.Contain("Cannot write the HNMO start lock file"));
                Assert.That(unwritableMsg, Does.Contain("Không thể ghi tệp khóa khởi động HNMO"));
                Assert.That(unwritableMsg, Does.Not.Contain("Another start of HNMO is checking an update"));

                // Transient UnauthorizedAccessException clears before timeout -> retry succeeds.
                _ = Task.Run(async () =>
                {
                    await Task.Delay(250).ConfigureAwait(false);
                    File.SetAttributes(lockPath, FileAttributes.Normal);
                });
                using var recovered = UpdateApplier.HoldStartLock(this._root, TimeSpan.FromSeconds(5), out var recoveredFailure);
                Assert.That(recovered, Is.Not.Null, "transient UnauthorizedAccessException should retry and succeed");
                Assert.That(recoveredFailure, Is.Null.Or.TypeOf<UnauthorizedAccessException>());
            }
            finally
            {
                File.SetAttributes(lockPath, FileAttributes.Normal);
            }
        }
        else
        {
            var ioMsg = UpdateApplier.FormatStartLockFailureMessage(this._root, new UnauthorizedAccessException("Access denied"));
            Assert.That(ioMsg, Does.Contain("Cannot write the HNMO start lock file"));
            Assert.That(ioMsg, Does.Not.Contain("Another start of HNMO is checking an update"));
        }

        Assert.That(UpdateApplier.TrayInstanceKey(this._root), Is.EqualTo(HNMO.Tray.TrayState.SingleInstanceKey(this._root)), "the tray the installer waits for");
    }

    [Test]
    public async Task AConfirmedUpdateIsNeverUndoneEvenWhenItsJournalCantBeDeletedAsync()
    {
        var key = TestKey.Create();
        this.Install("1.0.2", BaseFiles(), key);
        var release = Release.Make("1.0.3", Changed(BaseFiles(), "server/app.dll", "dll v2"), key);
        var updater = this.Updater(new Hub(release), key);
        Assert.That((await updater.StatusAsync(true, CancellationToken.None)).Available, Is.True);
        var plan = (await updater.StageAuthorizedUpdateForTestAsync(CancellationToken.None))!;
        var folder = Path.GetDirectoryName(plan.BackupFolder)!;
        UpdateApplier.WriteVerifyMarker(folder, UpdateApplier.VerifyMarker.For(plan, started: true));
        UpdateApplier.ApplyFiles(plan, new UpdateTrust([key.PublicPem]), _ => { }, keepJournal: true);

        if (!OperatingSystem.IsWindows())
        {
            Assert.Ignore("An open file can be deleted on this system: the failed delete is a Windows case.");
        }

        // S2: the journal can't go (a scanner holds it) when the installer confirms the new version, then it stops.
        using (new FileStream(Path.Combine(folder, "journal.jsonl"), FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            UpdateApplier.Confirm(plan);
            Assert.That(File.Exists(Path.Combine(folder, "journal.jsonl")), Is.True);
            Assert.That(UpdateApplier.ReadVerifyMarker(folder)!.Confirmed, Is.True, "the marker stays, saying confirmed");
            Assert.That(UpdateApplier.CheckPending(this._root).Kind, Is.EqualTo(UpdateApplier.PendingKind.None));
            Assert.That(UpdateApplier.RecoverInterrupted(this._root), Is.False);
            Assert.That(File.ReadAllText(Path.Combine(this._root, "server", "app.dll")), Is.EqualTo("dll v2"));
        }

        Assert.That(UpdateApplier.CheckPending(this._root).Kind, Is.EqualTo(UpdateApplier.PendingKind.None), "the next start finishes the clean-up");
        Assert.That(File.Exists(Path.Combine(folder, "journal.jsonl")), Is.False);
        Assert.That(File.Exists(Path.Combine(folder, UpdateApplier.VerifyFileName)), Is.False);
        Assert.That(UpdateApplier.RecoverInterrupted(this._root), Is.False);
        Assert.That(File.ReadAllText(Path.Combine(this._root, "server", "app.dll")), Is.EqualTo("dll v2"));
    }

    [Test]
    public void PuttingBackWaitsForAFileStillHeld()
    {
        var target = Path.Combine(this._root, "launcher", "Start HNMO.exe");
        var backup = Path.Combine(this._save, "updates", "1.0.7", "backup", "launcher", "Start HNMO.exe");
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        Directory.CreateDirectory(Path.GetDirectoryName(backup)!);
        File.WriteAllText(target, "new tray");
        File.WriteAllText(backup, "old tray");
        var held = new FileStream(target, FileMode.Open, FileAccess.Read, FileShare.None);
        UpdateApplier.LockedFileRetryDelay = TimeSpan.FromMilliseconds(100);
        _ = Task.Run(async () =>
        {
            await Task.Delay(150).ConfigureAwait(false);
            await held.DisposeAsync().ConfigureAwait(false); // the tray ends
        });
        UpdateApplier.PutBack([(target, backup)]);
        Assert.That(File.ReadAllText(target), Is.EqualTo("old tray"));
    }

    [Test]
    public async Task TheNewVersionStartedByItsInstallerDoesNotRollItselfBackAndAConfirmedUpdateStaysAsync()
    {
        var key = TestKey.Create();
        this.Install("1.0.2", BaseFiles(), key);
        var release = Release.Make("1.0.3", Changed(BaseFiles(), "server/app.dll", "dll v2"), key);
        var updater = this.Updater(new Hub(release), key);
        Assert.That((await updater.StatusAsync(true, CancellationToken.None)).Available, Is.True);
        var plan = (await updater.StageAuthorizedUpdateForTestAsync(CancellationToken.None))!;
        var folder = Path.GetDirectoryName(plan.BackupFolder)!;

        // The installer still runs (holds its lock) and waits: the new version's own start must leave everything alone.
        using var installer = UpdateApplier.HoldRunnerLock(Path.Combine(this._save, "updates", "runner"));
        UpdateApplier.WriteVerifyMarker(folder, UpdateApplier.VerifyMarker.For(plan, started: true));
        UpdateApplier.ApplyFiles(plan, new UpdateTrust([key.PublicPem]), _ => { }, keepJournal: true);
        Assert.That(UpdateApplier.FindUnconfirmed(this._root), Is.Null, "a running installer decides, not the version it started");
        Assert.That(UpdateApplier.RecoverInterrupted(this._root), Is.False);
        Assert.That(File.ReadAllText(Path.Combine(this._root, "server", "app.dll")), Is.EqualTo("dll v2"));

        // Seen running: confirmed. Nothing rolls it back afterwards, even with no installer around.
        UpdateApplier.Confirm(plan);
        installer!.Dispose();
        Assert.That(File.Exists(Path.Combine(folder, "journal.jsonl")), Is.False);
        Assert.That(File.Exists(Path.Combine(folder, UpdateApplier.VerifyFileName)), Is.False);
        Assert.That(UpdateApplier.FindUnconfirmed(this._root), Is.Null);
        Assert.That(UpdateApplier.RecoverInterrupted(this._root), Is.False);
        Assert.That(File.ReadAllText(Path.Combine(this._root, "server", "app.dll")), Is.EqualTo("dll v2"));
        Assert.That(PackageBuildInfo.Read(this._root).Version, Is.EqualTo("1.0.3"));
    }

    [Test]
    public void AConfirmedUpdateKeepsOneRollbackSetAndTheRunnerCopyGoesWhenNoUpdateIsInFlight()
    {
        var updates = Path.Combine(this._save, "updates");
        foreach (var version in new[] { "1.0.5", "1.0.6", "1.0.7" })
        {
            Directory.CreateDirectory(Path.Combine(updates, version, "backup", "server"));
            File.WriteAllText(Path.Combine(updates, version, "backup", "server", "app.dll"), version);
        }

        var plan = new UpdatePlan(this._root, "1.0.6", "1.0.7", Path.Combine(updates, "1.0.7", "files"), Path.Combine(updates, "1.0.7", "backup"), [], [], null, 1, 2);
        var (_, oldBackups) = UpdateApplier.Confirm(plan);
        Assert.That(oldBackups, Is.EqualTo(2));
        Assert.That(Directory.Exists(Path.Combine(updates, "1.0.5", "backup")), Is.False);
        Assert.That(Directory.Exists(Path.Combine(updates, "1.0.6", "backup")), Is.False);
        Assert.That(File.Exists(Path.Combine(updates, "1.0.7", "backup", "server", "app.dll")), Is.True, "the one rollback set kept");

        var copy = Path.Combine(updates, "runner", "dotnet");
        Directory.CreateDirectory(copy);
        File.WriteAllText(Path.Combine(copy, "dotnet.exe"), "muxer");
        File.WriteAllText(Path.Combine(updates, "runner", "HNMO.dll"), "installer");
        var inFlight = new UpdatePlan(this._root, "1.0.7", "1.0.8", Path.Combine(updates, "1.0.8", "files"), Path.Combine(updates, "1.0.8", "backup"), [], [], null, 1, 2);
        UpdateApplier.WriteVerifyMarker(Path.Combine(updates, "1.0.8"), UpdateApplier.VerifyMarker.For(inFlight, started: true));
        Assert.That(UpdateApplier.CleanUpRunnerRuntime(this._root), Is.False, "the installer of an update in flight runs on it");
        Assert.That(File.Exists(Path.Combine(copy, "dotnet.exe")), Is.True);
        File.Delete(Path.Combine(updates, "1.0.8", UpdateApplier.VerifyFileName));
        using (UpdateApplier.HoldRunnerLock(Path.Combine(updates, "runner")))
        {
            // M1: a way back whose marker went already (its last step) still runs on it until it ends.
            Assert.That(UpdateApplier.CleanUpRunnerRuntime(this._root), Is.False, "an installer still runs on it");
            Assert.That(File.Exists(Path.Combine(copy, "dotnet.exe")), Is.True);
        }

        Assert.That(UpdateApplier.CleanUpRunnerRuntime(this._root), Is.True);
        Assert.That(Directory.Exists(copy), Is.False);
        Assert.That(File.Exists(Path.Combine(updates, "runner", "HNMO.dll")), Is.True, "only the runtime copy goes");
    }

    [Test]
    public async Task ANewVersionWhoseInstallerStoppedConfirmsItselfOnceItAnswersAsync()
    {
        // S-E: the installer died while it waited for the new version, which runs well. The new version confirms the update
        // itself (no installer lock, both ports answer), so no later start goes back and loses the play since the update.
        var key = TestKey.Create();
        this.Install("1.0.2", BaseFiles(), key);
        var release = Release.Make("1.0.3", Changed(BaseFiles(), "server/app.dll", "dll v2"), key);
        var updater = this.Updater(new Hub(release), key);
        Assert.That((await updater.StatusAsync(true, CancellationToken.None)).Available, Is.True);
        var plan = (await updater.StageAuthorizedUpdateForTestAsync(CancellationToken.None))!;
        var folder = Path.GetDirectoryName(plan.BackupFolder)!;
        var installer = UpdateApplier.HoldRunnerLock(Path.Combine(this._save, "updates", "runner"))!;
        UpdateApplier.WriteVerifyMarker(folder, UpdateApplier.VerifyMarker.For(plan, started: true));
        UpdateApplier.ApplyFiles(plan, new UpdateTrust([key.PublicPem]), _ => { }, keepJournal: true);
        using var web = new FakeHnmo();
        using var admin = new FakeHnmo();

        using (var soon = new CancellationTokenSource(TimeSpan.FromSeconds(1)))
        {
            Assert.That(await UpdateApplier.ConfirmWhenHealthyAsync(this._root, web.Port, FakeHnmo.FreePort(), soon.Token), Is.Null);
        }

        Assert.That(File.Exists(Path.Combine(folder, UpdateApplier.HeartbeatFileName)), Is.False, "M1: no heartbeat while it doesn't answer on both ports");
        using (var soon = new CancellationTokenSource(TimeSpan.FromSeconds(1)))
        {
            Assert.That(await UpdateApplier.ConfirmWhenHealthyAsync(this._root, web.Port, admin.Port, soon.Token), Is.Null, "while its installer runs, the installer decides");
        }

        Assert.That(File.Exists(Path.Combine(folder, UpdateApplier.HeartbeatFileName)), Is.True, "it answered: its heartbeat says so");
        Assert.That(UpdateApplier.HasHealthyHeartbeat(folder, UpdateApplier.ReadVerifyMarker(folder)!), Is.True, "nit b: it names this start");
        installer.Dispose();
        using (var soon = new CancellationTokenSource(TimeSpan.FromSeconds(1)))
        {
            Assert.That(await UpdateApplier.ConfirmWhenHealthyAsync(this._root, web.Port, FakeHnmo.FreePort(), soon.Token), Is.Null, "one port that doesn't answer: not confirmed");
        }

        Assert.That(UpdateApplier.ReadVerifyMarker(folder)!.Confirmed, Is.False, "not yet confirmed");
        Assert.That(await UpdateApplier.ConfirmWhenHealthyAsync(this._root, web.Port, admin.Port, CancellationToken.None), Is.EqualTo(folder));
        Assert.That(File.Exists(Path.Combine(folder, "journal.jsonl")) || File.Exists(Path.Combine(folder, UpdateApplier.VerifyFileName)), Is.False, "confirmed and settled");
        Assert.That(File.Exists(Path.Combine(folder, UpdateApplier.HeartbeatFileName)), Is.False, "the heartbeat goes with the marker");
        Assert.That(UpdateApplier.CheckPending(this._root).Kind, Is.EqualTo(UpdateApplier.PendingKind.None), "a later start keeps the update");
        Assert.That(File.ReadAllText(Path.Combine(this._root, "server", "app.dll")), Is.EqualTo("dll v2"));
        Assert.That(File.ReadAllText(Path.Combine(this._save, "logs", "update.log")), Does.Contain("confirmed the update itself"));
        Assert.That(File.ReadAllText(Path.Combine(this._save, "updates", "last.json")), Does.Contain("done"));
    }

    /// <summary>
    /// The installer of 1.0.7 waits for Season 6.3's admin port, which stays closed when only another season has old
    /// characters: it gets its answer there as long as it waits, and only once the season which runs answers.
    /// </summary>
    [Test]
    public async Task AnInstallerWhichWaitsForAnotherAdminPortGetsItsAnswerAsync()
    {
        var (folder, plan) = this.UnconfirmedUpdate();
        this.SetInstalledVersion("1.0.7");
        var installerPort = FakeHnmo.FreePort();
        File.WriteAllText(Path.Combine(folder, "plan.json"), JsonSerializer.Serialize(plan with { AdminPort = installerPort }));
        UpdateApplier.WriteVerifyMarker(folder, UpdateApplier.VerifyMarker.For(plan, started: true));
        Directory.CreateDirectory(Path.Combine(this._save, "updates", "runner"));
        using var installer = UpdateApplier.HoldRunnerLock(Path.Combine(this._save, "updates", "runner"))!;
        using var web = new FakeHnmo();
        using var admin = new FakeHnmo();
        using (var soon = new CancellationTokenSource(TimeSpan.FromSeconds(1)))
        {
            var down = UpdateApplier.ConfirmWhenHealthyAsync(this._root, web.Port, FakeHnmo.FreePort, soon.Token);
            Assert.That(await UpdateApplier.IsHealthyAsync(web.Port, installerPort, null, null), Is.False, "the season which runs doesn't answer yet");
            await down;
        }

        using (var soon = new CancellationTokenSource(TimeSpan.FromSeconds(2)))
        {
            var secondSeason = FakeHnmo.FreePort();
            var half = UpdateApplier.ConfirmWhenHealthyAsync(this._root, web.Port, () => admin.Port, soon.Token, () => [admin.Port, secondSeason]);
            await Task.Delay(1000);
            Assert.That(await UpdateApplier.IsHealthyAsync(web.Port, installerPort, null, null), Is.False, "another season which should run doesn't answer");
            await half;
        }

        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(40));
        var loop = UpdateApplier.ConfirmWhenHealthyAsync(this._root, web.Port, () => admin.Port, stop.Token);
        var until = DateTime.UtcNow.AddSeconds(10);
        while (!await UpdateApplier.IsHealthyAsync(web.Port, installerPort, null, null) && DateTime.UtcNow < until)
        {
            await Task.Delay(100);
        }

        Assert.That(await UpdateApplier.IsHealthyAsync(web.Port, installerPort, null, null), Is.True, "the installer's own check");
        using var http = new HttpClient();
        Assert.That((int)(await http.GetAsync($"http://127.0.0.1:{installerPort}/api/website/worlds")).StatusCode, Is.EqualTo(503), "nothing takes it for Season 6.3's admin panel");
        installer.Dispose();
        Assert.That(await loop, Is.EqualTo(folder));
        Assert.That(await UpdateApplier.IsHealthyAsync(web.Port, installerPort, null, null), Is.False, "closed again");
    }

    /// <summary>The host starts Season 6.3 while the installer waits: it gets its port at once and keeps it.</summary>
    [Test]
    public async Task ASeasonWhichStartsGetsTheInstallersPortAsync()
    {
        var port = FakeHnmo.FreePort();
        await using var installerPort = new InstallerAdminPort();
        try
        {
            Assert.That(await installerPort.UpdateAsync(port, 1), Is.Null);
            Assert.That(installerPort.IsOpen, Is.True);
            await InstallerAdminPort.ReleaseAsync(port);
            using var season = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, port);
            season.Start();
            Assert.That(await installerPort.UpdateAsync(port, 1), Is.Null, "never asked for again");
            Assert.That(installerPort.IsOpen, Is.False);

            InstallerAdminPort.ResetForTest();
            Assert.That(await installerPort.UpdateAsync(port, 1), Does.Contain(port.ToString(System.Globalization.CultureInfo.InvariantCulture)), "held by another program: said, not thrown");
            Assert.That(installerPort.IsOpen, Is.False);
        }
        finally
        {
            InstallerAdminPort.ResetForTest();
        }
    }

    [Test]
    public async Task TheSelfConfirmWaitsForAStartAndOutlivesAConfirmThatFailsAsync()
    {
        // N-a: never while a start looks at the update. N-b: a confirm that fails is logged and tried again.
        var (folder, plan) = this.UnconfirmedUpdate();
        this.SetInstalledVersion("1.0.7");
        UpdateApplier.WriteVerifyMarker(folder, UpdateApplier.VerifyMarker.For(plan, started: true));
        using var web = new FakeHnmo();
        using var admin = new FakeHnmo();
        using (UpdateApplier.HoldStartLock(this._root, TimeSpan.Zero))
        using (var soon = new CancellationTokenSource(TimeSpan.FromSeconds(4)))
        {
            Assert.That(await UpdateApplier.ConfirmWhenHealthyAsync(this._root, web.Port, admin.Port, soon.Token), Is.Null, "a start holds its lock");
        }

        Assert.That(UpdateApplier.ReadVerifyMarker(folder)!.Confirmed, Is.False);
        var planFile = Path.Combine(folder, "plan.json");
        File.Move(planFile, planFile + ".away");
        using (var soon = new CancellationTokenSource(TimeSpan.FromSeconds(1)))
        {
            Assert.That(await UpdateApplier.ConfirmWhenHealthyAsync(this._root, web.Port, admin.Port, soon.Token), Is.Null, "the confirm failed; the loop went on until the end");
        }

        Assert.That(File.ReadAllText(Path.Combine(this._save, "logs", "update.log")), Does.Contain("failed").And.Contain("tried again later"));
        File.Move(planFile + ".away", planFile);
        Assert.That(await UpdateApplier.ConfirmWhenHealthyAsync(this._root, web.Port, admin.Port, CancellationToken.None), Is.EqualTo(folder));
    }

    [Test]
    public async Task AStartNeverGoesBackUnderAVersionThatStillRunsAndConfirmsOneThatAnswersAsync()
    {
        // S1: the new version answers → confirmed; it listens but doesn't answer yet → the start ends, nothing goes back.
        var (folder, plan) = this.UnconfirmedUpdate();
        this.SetInstalledVersion("1.0.7");
        UpdateApplier.WriteVerifyMarker(folder, UpdateApplier.VerifyMarker.For(plan, started: true));
        Assert.That(UpdateApplier.CheckPending(this._root).Kind, Is.EqualTo(UpdateApplier.PendingKind.RollBack), "nothing runs: it goes back");

        using (new FakeHnmo(plan.WebPort))
        {
            var (kind, found, marker) = UpdateApplier.CheckPending(this._root);
            Assert.That(kind, Is.EqualTo(UpdateApplier.PendingKind.NewVersionRunning), "its web port listens, its admin panel doesn't answer: still starting");
            Assert.That(found, Is.EqualTo(folder));
            Assert.That(marker!.RollBackAttempts, Is.EqualTo(0), "no try counted");
            Assert.That(File.Exists(Path.Combine(this._save, "updates", "last.json")), Is.False, "nothing written");
        }

        using (new FakeHnmo(plan.WebPort))
        using (new FakeHnmo(plan.AdminPort))
        {
            Assert.That(UpdateApplier.CheckPending(this._root).Kind, Is.EqualTo(UpdateApplier.PendingKind.None));
        }

        Assert.That(File.Exists(Path.Combine(folder, UpdateApplier.VerifyFileName)), Is.False, "confirmed");
        Assert.That(File.ReadAllText(Path.Combine(this._save, "updates", "last.json")), Does.Contain("done"));
    }

    [Test]
    public void AStartNeverGoesBackWhileAProgramOfTheFolderStillRuns()
    {
        // S1: the process is checked, not only the ports (a version still starting may listen on nothing yet).
        var (folder, plan) = this.UnconfirmedUpdate();
        UpdateApplier.WriteVerifyMarker(folder, UpdateApplier.VerifyMarker.For(plan, started: true));
        var source = OperatingSystem.IsWindows() ? Path.Combine(Environment.SystemDirectory, "ping.exe") : "/bin/sleep";
        string[] arguments = OperatingSystem.IsWindows() ? ["-n", "60", "127.0.0.1"] : ["60"];

        Process Run(string relativeFolder)
        {
            var target = Path.Combine(this._root, relativeFolder, Path.GetFileName(source));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(source, target, true);
            if (!OperatingSystem.IsWindows())
            {
                File.SetUnixFileMode(target, UnixFileMode.UserRead | UnixFileMode.UserExecute | UnixFileMode.UserWrite);
            }

            var info = new ProcessStartInfo(target) { UseShellExecute = false, RedirectStandardOutput = true };
            foreach (var argument in arguments)
            {
                info.ArgumentList.Add(argument);
            }

            return Process.Start(info)!;
        }

        using (var database = Run("postgres"))
        {
            try
            {
                Assert.That(UpdateApplier.CheckPending(this._root).Kind, Is.EqualTo(UpdateApplier.PendingKind.RollBack), "a database left behind alone doesn't count");
            }
            finally
            {
                database.Kill();
                database.WaitForExit();
            }
        }

        using var server = Run("server");
        try
        {
            Assert.That(UpdateApplier.HnmoProcessesOf(this._root), Does.Contain(server.Id));
            Assert.That(UpdateApplier.CheckPending(this._root).Kind, Is.EqualTo(UpdateApplier.PendingKind.NewVersionRunning));
        }
        finally
        {
            server.Kill();
            server.WaitForExit();
        }

        Assert.That(UpdateApplier.CheckPending(this._root).Kind, Is.EqualTo(UpdateApplier.PendingKind.RollBack), "gone: now it goes back");
    }

    [Test]
    public void OnlyAHealthyHeartbeatKeepsAnUpdateAndDatabaseWritesNeverDo()
    {
        // M1: a version that never answered runs for hours and writes its database (migration, checkpoints): still goes back.
        var (folder, plan) = this.UnconfirmedUpdate();
        this.SetInstalledVersion("1.0.7");
        var startedAt = DateTime.UtcNow.AddHours(-3);
        UpdateApplier.WriteVerifyMarker(folder, UpdateApplier.VerifyMarker.For(plan, started: true) with { StartedUtcTicks = startedAt.Ticks });
        var table = Path.Combine(this._save, "database", "base", "1", "16384");
        Directory.CreateDirectory(Path.GetDirectoryName(table)!);
        File.WriteAllText(table, "rows");
        File.SetLastWriteTimeUtc(table, startedAt.AddMinutes(40));
        Assert.That(UpdateApplier.CheckPending(this._root).Kind, Is.EqualTo(UpdateApplier.PendingKind.RollBack), "database writes after 40 minutes don't count");

        var heartbeat = Path.Combine(folder, UpdateApplier.HeartbeatFileName);
        File.WriteAllText(heartbeat, startedAt.AddMinutes(-5).Ticks.ToString(System.Globalization.CultureInfo.InvariantCulture));
        Assert.That(UpdateApplier.CheckPending(this._root).Kind, Is.EqualTo(UpdateApplier.PendingKind.RollBack), "a heartbeat from before this start doesn't count");
        File.WriteAllText(heartbeat, "not a time");
        Assert.That(UpdateApplier.CheckPending(this._root).Kind, Is.EqualTo(UpdateApplier.PendingKind.RollBack));

        File.WriteAllText(heartbeat, startedAt.AddSeconds(20).Ticks.ToString(System.Globalization.CultureInfo.InvariantCulture));
        Assert.That(UpdateApplier.CheckPending(this._root).Kind, Is.EqualTo(UpdateApplier.PendingKind.RollBack), "nit b: a time, even a later one, isn't the start it belongs to");
        File.WriteAllText(heartbeat, startedAt.Ticks.ToString(System.Globalization.CultureInfo.InvariantCulture));
        this.SetInstalledVersion("1.0.6");
        Assert.That(UpdateApplier.CheckPending(this._root).Kind, Is.EqualTo(UpdateApplier.PendingKind.RollBack), "the files installed aren't the new version's");
        this.SetInstalledVersion("1.0.7");
        Assert.That(UpdateApplier.CheckPending(this._root).Kind, Is.EqualTo(UpdateApplier.PendingKind.None), "it answered once: confirmed, not walked back");
        Assert.That(File.Exists(Path.Combine(folder, UpdateApplier.VerifyFileName)), Is.False);
        Assert.That(File.Exists(heartbeat), Is.False, "the heartbeat goes with the marker");
        Assert.That(File.ReadAllText(Path.Combine(this._save, "logs", "update.log")), Does.Contain("its heartbeat"));
        Assert.That(File.ReadAllText(Path.Combine(this._save, "updates", "last.json")), Does.Contain("done"));
    }

    [Test]
    public async Task AWayBackAlwaysRestoresTheSaveGameFromBeforeBeforeTheOldGameServerRunsAndOnlyOnceAsync()
    {
        // M1 and N3: an unhealthy version ran for hours: its files and its database both go back; never twice.
        var (folder, plan) = this.UnconfirmedUpdate();
        UpdateApplier.WriteVerifyMarker(folder, UpdateApplier.VerifyMarker.For(plan, started: true) with { StartedUtcTicks = DateTime.UtcNow.AddHours(-3).Ticks });
        var requests = await this.RollBackWithStandInAsync(folder, plan);
        var restore = requests.FindIndex(r => r.Contains("/api/control/restore", StringComparison.Ordinal));
        Assert.That(requests.Count(r => r.Contains("/api/control/restore", StringComparison.Ordinal)), Is.EqualTo(1), "the save game from before comes back");
        Assert.That(restore, Is.LessThan(requests.FindIndex(r => r.Contains("/api/control/start", StringComparison.Ordinal))), "restored before the game server starts");
        Assert.That(File.ReadAllText(Path.Combine(this._save, "logs", "update.log")), Does.Contain("before the game server"));
        Assert.That(File.ReadAllText(Path.Combine(this._save, "updates", "last.json")), Does.Contain("rolled-back"));
        Assert.That(File.Exists(Path.Combine(folder, UpdateApplier.VerifyFileName)), Is.False, "settled");

        (folder, plan) = this.UnconfirmedUpdate();
        UpdateApplier.WriteVerifyMarker(folder, UpdateApplier.VerifyMarker.For(plan, started: true) with { FilesBack = true, SaveBack = true, RollBackAttempts = 1 });
        requests = await this.RollBackWithStandInAsync(folder, plan);
        Assert.That(requests, Has.None.Contain("/api/control/restore"), "restored once already (N3)");

        (folder, plan) = this.UnconfirmedUpdate();
        UpdateApplier.WriteVerifyMarker(folder, UpdateApplier.VerifyMarker.For(plan, started: false) with { RollBackAttempts = 1 });
        requests = await this.RollBackWithStandInAsync(folder, plan);
        Assert.That(requests, Has.None.Contain("/api/control/restore"), "the new version never started: its save game is the one from before");
    }

    [Test]
    public void TheOldGameServerWaitsWhileTheSaveGameFromBeforeIsntBack()
    {
        // M1 and S-D: files back, save not → the old version's game server is held; two failed tries end in RestoreNeeded,
        // and the host's restore on the control page settles it.
        var (folder, plan) = this.UnconfirmedUpdate();
        this.SetInstalledVersion("1.0.6");
        UpdateApplier.WriteVerifyMarker(folder, UpdateApplier.VerifyMarker.For(plan, started: true) with { RollBackAttempts = UpdateApplier.MaxRollBackAttempts, FilesBack = true });
        Assert.That(UpdateApplier.IsSaveRestorePending(this._root), Is.EqualTo("before-1.0.7.zip"));
        Assert.That(UpdateApplier.CheckPending(this._root).Kind, Is.EqualTo(UpdateApplier.PendingKind.RestoreNeeded));
        Assert.That(File.Exists(Path.Combine(folder, UpdateApplier.VerifyFileName)), Is.True, "kept until the save game is back");

        Assert.That(UpdateApplier.SaveRestored(this._root, "hnmo-backup-20990101-000000.zip", fromOtherFolder: false), Is.False, "SF2: a backup made after the update started");
        Assert.That(UpdateApplier.IsSaveRestorePending(this._root), Is.EqualTo("before-1.0.7.zip"), "the game server still waits");
        Assert.That(File.ReadAllText(Path.Combine(this._save, "logs", "update.log")), Does.Contain("isn't the save game from before the update"));
        Assert.That(UpdateApplier.SaveRestored(this._root, "before-1.0.7.zip", fromOtherFolder: false), Is.True);
        Assert.That(UpdateApplier.IsSaveRestorePending(this._root), Is.Null);
        Assert.That(UpdateApplier.CheckPending(this._root).Kind, Is.EqualTo(UpdateApplier.PendingKind.None));
        Assert.That(File.ReadAllText(Path.Combine(this._save, "updates", "last.json")), Does.Contain("rolled-back"));

        (folder, plan) = this.UnconfirmedUpdate();
        UpdateApplier.WriteVerifyMarker(folder, UpdateApplier.VerifyMarker.For(plan, started: true) with { FilesBack = true, SaveBack = true });
        Assert.That(UpdateApplier.IsSaveRestorePending(this._root), Is.Null, "restored already");
        UpdateApplier.WriteVerifyMarker(folder, UpdateApplier.VerifyMarker.For(plan, started: true) with { RollBackAttempts = UpdateApplier.MaxRollBackAttempts });
        Assert.That(UpdateApplier.IsSaveRestorePending(this._root), Is.Null, "files not back: nothing held");
        Assert.That(UpdateApplier.CheckPending(this._root).Kind, Is.EqualTo(UpdateApplier.PendingKind.GaveUp), "files not back: still stops (M2)");
    }

    [Test]
    public async Task AWayBackWhoseRestoreBringsNoDatabaseIsNoWayBackAsync()
    {
        // SF1: the restore answered 200 but without the database (a backup without its dump): the files alone are no way
        // back. The try counts, the marker stays (files back, save not), so the game server stays held and the next start
        // tries again; the game server is never started.
        foreach (var answer in new[] { """{"ok":true,"dbRestored":false}""", "{}" })
        {
            var (folder, plan) = this.UnconfirmedUpdate();
            UpdateApplier.WriteVerifyMarker(folder, UpdateApplier.VerifyMarker.For(plan, started: true));
            var requests = await this.RollBackWithStandInAsync(folder, plan, answer, exitCode: 1);
            Assert.That(requests, Has.Some.Contain("/api/control/restore"), answer);
            Assert.That(requests, Has.None.Contain("/api/control/start"), "no game server on the newer database: " + answer);
            var marker = UpdateApplier.ReadVerifyMarker(folder)!;
            Assert.That((marker.FilesBack, marker.SaveBack), Is.EqualTo((true, false)), answer);
            Assert.That(File.ReadAllText(Path.Combine(this._save, "updates", "last.json")), Does.Contain("failed"), answer);
        }
    }

    [Test]
    public async Task AnUpdateWhoseBackupHoldsNoDatabaseChangesNothingAsync()
    {
        // SF1: the backup before the update must hold the database; without it (or without a backup file) nothing installs.
        var cases = new (string Answer, string Says)[]
        {
            ("""{"backup":{"fileName":"hnmo-backup-20261213-010000.zip"},"databaseDump":false}""", "holds no copy of the database"),
            ("""{"backup":{"fileName":"hnmo-backup-20261213-010000.zip"}}""", "holds no copy of the database"),
            ("""{"backup":{},"databaseDump":true}""", "wasn't made"),
        };
        foreach (var (answer, says) in cases)
        {
            var key = TestKey.Create();
            this.Install("1.0.2", BaseFiles(), key);
            var hub = new Hub(Release.Make("1.0.3", Changed(BaseFiles(), "server/app.dll", "dll v2"), key))
            {
                Control = path => path == "/api/control/backup" ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(answer) } : null,
            };
            var updater = this.Updater(hub, key);
            Assert.That((await updater.StatusAsync(true, CancellationToken.None)).Available, Is.True);
            var before = this.Snapshot(); // after the check, which keeps its state in the save folder

            // Held: if the check ever let it through, no installer could start from a test.
            using var held = UpdateApplier.HoldRunnerLock(Path.Combine(this._save, "updates", "runner"));
            var stopped = false;
            Assert.That(updater.Start(() => { stopped = true; return Task.CompletedTask; }).Ok, Is.True);
            UpdateStatus status;
            var until = DateTime.UtcNow.AddSeconds(30);
            do
            {
                await Task.Delay(100);
                status = await updater.StatusAsync(false, CancellationToken.None);
            }
            while (status.State is "downloading" or "installing" && DateTime.UtcNow < until);

            Assert.That(status.State, Is.EqualTo("failed"), answer);
            Assert.That(status.Message, Does.Contain(says).And.Contain("Nothing was changed"), answer);
            Assert.That(stopped, Is.False, "HNMO was never stopped: " + answer);
            Assert.That(File.Exists(Path.Combine(this._save, "updates", "1.0.3", "plan.json")), Is.False, "no plan: " + answer);
            Assert.That(this.Snapshot(), Is.EqualTo(before), "the installed files: " + answer);
            Assert.That(File.ReadAllText(Path.Combine(this._save, "logs", "update.log")), Does.Contain(says), answer);
        }
    }

    [Test]
    public void OnlyTheSaveGameFromBeforeSettlesAnUpdateWaitingForIt()
    {
        // SF2: the plan's backup, or this folder's own backup made before the update started; never a newer one or another
        // folder's. Under an installer the restore only marks the save as back (nit a): the installer settles it.
        var started = DateTimeOffset.UtcNow.AddHours(-1);
        var older = ControlOperations.CreateBackupFileName(started.AddMinutes(-30));
        var newer = ControlOperations.CreateBackupFileName(started.AddMinutes(10));
        var marker = new UpdateApplier.VerifyMarker(UpdateApplier.VerifyMarker.CurrentVersion, 1, "1.0.6", "1.0.7", Started: true, FilesBack: true, StartedUtcTicks: started.UtcTicks);
        Assert.That(UpdateApplier.IsSaveFromBefore("before-1.0.7.zip", fromOtherFolder: true, "before-1.0.7.zip", marker), Is.True, "the plan's own backup, even when it looks foreign (#582)");
        Assert.That(UpdateApplier.IsSaveFromBefore(older, fromOtherFolder: false, "before-1.0.7.zip", marker), Is.True);
        Assert.That(UpdateApplier.IsSaveFromBefore(older, fromOtherFolder: true, "before-1.0.7.zip", marker), Is.False, "another folder's");
        Assert.That(UpdateApplier.IsSaveFromBefore(newer, fromOtherFolder: false, "before-1.0.7.zip", marker), Is.False, "made after the update started");
        Assert.That(UpdateApplier.IsSaveFromBefore("my-copy.zip", fromOtherFolder: false, "before-1.0.7.zip", marker), Is.False, "no time in its name");
        Assert.That(UpdateApplier.IsSaveFromBefore(older, fromOtherFolder: false, "before-1.0.7.zip", marker with { StartedUtcTicks = 0 }), Is.False, "no start time: only the plan's");

        var (folder, plan) = this.UnconfirmedUpdate();
        this.SetInstalledVersion("1.0.6");
        UpdateApplier.WriteVerifyMarker(folder, UpdateApplier.VerifyMarker.For(plan, started: true) with { FilesBack = true, StartedUtcTicks = started.UtcTicks });
        Assert.That(UpdateApplier.SaveRestored(this._root, newer, fromOtherFolder: false), Is.False);
        Assert.That(UpdateApplier.SaveRestored(this._root, older, fromOtherFolder: true), Is.False);
        Assert.That(UpdateApplier.IsSaveRestorePending(this._root), Is.EqualTo("before-1.0.7.zip"), "still held");
        using (UpdateApplier.HoldRunnerLock(Path.Combine(this._save, "updates", "runner")))
        {
            Assert.That(UpdateApplier.SaveRestored(this._root, "before-1.0.7.zip", fromOtherFolder: false), Is.True);
            Assert.That(UpdateApplier.IsSaveRestorePending(this._root), Is.Null, "nit a: the installer's Start may run the game server now");
            Assert.That(File.Exists(Path.Combine(folder, UpdateApplier.VerifyFileName)), Is.True, "the installer settles it");
            Assert.That(File.Exists(Path.Combine(this._save, "updates", "last.json")), Is.False);
        }

        (folder, plan) = this.UnconfirmedUpdate();
        UpdateApplier.WriteVerifyMarker(folder, UpdateApplier.VerifyMarker.For(plan, started: true) with { FilesBack = true, StartedUtcTicks = started.UtcTicks });
        Assert.That(UpdateApplier.SaveRestored(this._root, older, fromOtherFolder: false), Is.True, "the host's own older backup");
        Assert.That(File.Exists(Path.Combine(folder, UpdateApplier.VerifyFileName)), Is.False, "settled");
        Assert.That(File.ReadAllText(Path.Combine(this._save, "updates", "last.json")), Does.Contain("rolled-back").And.Contain(older));
    }

    [Test]
    public async Task NoStartRunsTheGameServerBeforeTheSaveGameIsBackAnInstallersEitherAsync()
    {
        // Nit a: a host Start while the installer waits for the old version's web page (files back, save not) is refused
        // too; the installer's restore marks the save as back first.
        var (folder, plan) = this.UnconfirmedUpdate();
        this.SetInstalledVersion("1.0.6");
        UpdateApplier.WriteVerifyMarker(folder, UpdateApplier.VerifyMarker.For(plan, started: true) with { FilesBack = true });
        var options = new LauncherOptions { Enabled = true, SavePath = this._save, ServerPath = Path.Combine(this._root, "server"), PostgresPath = Path.Combine(this._root, "postgres", "bin") };
        var launcher = new GameLauncher(options, Path.Combine(this._root, "web"), new NoLifetime(), NullLogger<GameLauncher>.Instance);
        using (UpdateApplier.HoldRunnerLock(Path.Combine(this._save, "updates", "runner")))
        {
            await launcher.StartGameAsync();
            Assert.That(launcher.LastError, Does.Contain("before-1.0.7.zip"), "under the installer too");
        }
    }

    private sealed class NoLifetime : Microsoft.Extensions.Hosting.IHostApplicationLifetime
    {
        public CancellationToken ApplicationStarted => CancellationToken.None;

        public CancellationToken ApplicationStopping => CancellationToken.None;

        public CancellationToken ApplicationStopped => CancellationToken.None;

        public void StopApplication()
        {
        }
    }

    [Test]
    public void AnInstallerThatMovesIsNeverStuckAndATimeFromTheFutureProvesNothing()
    {
        // SF3: the age is the time since the installer's last step or wait (it marks progress), not since it began. Nit c:
        // a progress time from the future (the clock went back) counts as stale.
        var (folder, plan) = this.UnconfirmedUpdate();
        UpdateApplier.WriteVerifyMarker(folder, UpdateApplier.VerifyMarker.For(plan, started: false));
        var runner = Path.Combine(this._save, "updates", "runner");
        var since = Path.Combine(runner, UpdateApplier.RunnerLockSinceFileName);
        string Ticks(DateTime time) => time.Ticks.ToString(System.Globalization.CultureInfo.InvariantCulture);
        using (UpdateApplier.HoldRunnerLock(runner))
        {
            File.WriteAllText(since, Ticks(DateTime.UtcNow.AddMinutes(-49)));
            Assert.That(UpdateApplier.CheckPending(this._root).Kind, Is.EqualTo(UpdateApplier.PendingKind.GaveUp), "49 minutes without a step");
            UpdateApplier.MarkProgress();
            Assert.That(UpdateApplier.RunnerLockAge(this._root), Is.LessThan(TimeSpan.FromMinutes(1)));
            Assert.That(UpdateApplier.CheckPending(this._root).Kind, Is.EqualTo(UpdateApplier.PendingKind.Installing), "it moved: a long run isn't stuck");

            File.WriteAllText(since, Ticks(DateTime.UtcNow.AddMinutes(1)));
            Assert.That(UpdateApplier.CheckPending(this._root).Kind, Is.EqualTo(UpdateApplier.PendingKind.Installing), "a minute ahead: clocks differ a little");
            File.WriteAllText(since, Ticks(DateTime.UtcNow.AddHours(5)));
            Assert.That(UpdateApplier.RunnerLockAge(this._root), Is.EqualTo(TimeSpan.MaxValue));
            Assert.That(UpdateApplier.CheckPending(this._root).Kind, Is.EqualTo(UpdateApplier.PendingKind.GaveUp), "five hours ahead: stale");
        }
    }

    [Test]
    public void ALetGoOfTheInstallerLockEndsItsProgressMarksAndAnEmptyStartTimeIsNoHeartbeat()
    {
        // Review: a mark after the lock is gone must not write; a marker with no start time (0) never matches a heartbeat of 0.
        var (folder, plan) = this.UnconfirmedUpdate();
        var runner = Path.Combine(this._save, "updates", "runner");
        var since = Path.Combine(runner, UpdateApplier.RunnerLockSinceFileName);
        using (UpdateApplier.HoldRunnerLock(runner))
        {
        }

        File.Delete(since);
        UpdateApplier.MarkProgress();
        Assert.That(File.Exists(since), Is.False, "no installer, no mark");

        var marker = UpdateApplier.VerifyMarker.For(plan, started: true) with { StartedUtcTicks = 0 };
        File.WriteAllText(Path.Combine(folder, UpdateApplier.HeartbeatFileName), "0");
        Assert.That(UpdateApplier.HasHealthyHeartbeat(folder, marker), Is.False, "0 == 0 proves nothing");
        File.WriteAllText(Path.Combine(folder, UpdateApplier.HeartbeatFileName), "5");
        Assert.That(UpdateApplier.HasHealthyHeartbeat(folder, marker with { StartedUtcTicks = 5 }), Is.True);
    }

    [Test]
    public void AStartThatEndsUnderARunningVersionSaysWhatRunsInTheLogToo()
    {
        // Nit d: the message goes to update.log too (a start from the tray has no console); another program on HNMO's web
        // port is named as not HNMO's; a second start while the old version waits for its save game says that.
        var (folder, plan) = this.UnconfirmedUpdate();
        UpdateApplier.WriteVerifyMarker(folder, UpdateApplier.VerifyMarker.For(plan, started: true));
        using (new FakeHnmo(plan.WebPort))
        {
            Assert.That(UpdateApplier.CheckPending(this._root).Kind, Is.EqualTo(UpdateApplier.PendingKind.NewVersionRunning));
            var message = UpdateApplier.ReportStillRunning(this._root, folder, UpdateApplier.ReadVerifyMarker(folder));
            Assert.That(message, Does.Contain($"Port {plan.WebPort}").And.Contain("not by this HNMO").And.Contain("goes back to 1.0.6"));
            Assert.That(File.ReadAllText(Path.Combine(this._save, "logs", "update.log")), Does.Contain(message));

            UpdateApplier.WriteVerifyMarker(folder, UpdateApplier.VerifyMarker.For(plan, started: true) with { FilesBack = true, RollBackAttempts = 2 });
            var waiting = UpdateApplier.ReportStillRunning(this._root, folder, UpdateApplier.ReadVerifyMarker(folder));
            Assert.That(waiting, Does.Contain("not by this HNMO").And.Not.Contain("goes back"), "files back: nothing goes back any more");
        }
    }

    [Test]
    public void TheGameServerOfAVersionWaitingForItsSaveGameIsNamedWithTheBackup()
    {
        // Nit d: a second start while HNMO 1.0.6 runs with its game server held names the backup to restore.
        var marker = new UpdateApplier.VerifyMarker(UpdateApplier.VerifyMarker.CurrentVersion, 1, "1.0.6", "1.0.7", Started: true, FilesBack: true, RollBackAttempts: 2);
        var (folder, _) = this.UnconfirmedUpdate();
        var source = OperatingSystem.IsWindows() ? Path.Combine(Environment.SystemDirectory, "ping.exe") : "/bin/sleep";
        var target = Path.Combine(this._root, "web", Path.GetFileName(source));
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        File.Copy(source, target, true);
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(target, UnixFileMode.UserRead | UnixFileMode.UserExecute | UnixFileMode.UserWrite);
        }

        var info = new ProcessStartInfo(target) { UseShellExecute = false, RedirectStandardOutput = true };
        foreach (var argument in OperatingSystem.IsWindows() ? new[] { "-n", "60", "127.0.0.1" } : ["60"])
        {
            info.ArgumentList.Add(argument);
        }

        using var running = Process.Start(info)!;
        try
        {
            var message = UpdateApplier.ReportStillRunning(this._root, folder, marker);
            Assert.That(message, Does.Contain("HNMO 1.0.6 is already running").And.Contain("before-1.0.7.zip").And.Not.Contain("goes back"));
        }
        finally
        {
            running.Kill();
            running.WaitForExit();
        }
    }

    [Test]
    public void IsHnmoRunningAndReportStillRunningResolveRealListeningPidAndOwnership()
    {
        var (folder, plan) = this.UnconfirmedUpdate();
        UpdateApplier.WriteVerifyMarker(folder, UpdateApplier.VerifyMarker.For(plan, started: true));
        Assert.That(UpdateApplier.IsHnmoRunning(this._root, folder, out _), Is.False);

        using var external = new FakeHnmo(plan.WebPort);
        Assert.That(UpdateApplier.IsHnmoRunning(this._root, folder, out _), Is.True);
        if (OperatingSystem.IsWindows() || OperatingSystem.IsLinux())
        {
            Assert.That(PortOwner.ListeningPid(plan.WebPort), Is.EqualTo(Environment.ProcessId));
            Assert.That(PortOwner.IsPidOwnedByFolder(Environment.ProcessId, this._root), Is.False);
        }

        var message = UpdateApplier.ReportStillRunning(this._root, folder, UpdateApplier.ReadVerifyMarker(folder));
        Assert.That(message, Does.Contain($"Port {plan.WebPort}").And.Contain("not by this HNMO"));
    }

    [Test]
    public void AStartEndsUnderAWorkingInstallerUntilItsLockIsOlderThanAnyInstallersWork()
    {
        // N6 and S2: while an installer swaps the files, every start ends and writes nothing; a lock held for longer than any
        // installer works counts as stuck.
        var (folder, plan) = this.UnconfirmedUpdate();
        UpdateApplier.WriteVerifyMarker(folder, UpdateApplier.VerifyMarker.For(plan, started: false));
        var runner = Path.Combine(this._save, "updates", "runner");
        using (UpdateApplier.HoldRunnerLock(runner))
        {
            Assert.That(UpdateApplier.RunnerLockAge(this._root), Is.LessThan(TimeSpan.FromMinutes(1)));
            for (var start = 1; start <= 20; start++)
            {
                Assert.That(UpdateApplier.CheckPending(this._root).Kind, Is.EqualTo(UpdateApplier.PendingKind.Installing), $"start {start}");
            }

            Assert.That(File.Exists(Path.Combine(this._save, "updates", "last.json")), Is.False, "nothing written under a working installer");
            File.WriteAllText(Path.Combine(runner, UpdateApplier.RunnerLockSinceFileName), DateTime.UtcNow.AddHours(-2).Ticks.ToString(System.Globalization.CultureInfo.InvariantCulture));
            var (kind, found, marker) = UpdateApplier.CheckPending(this._root);
            Assert.That(kind, Is.EqualTo(UpdateApplier.PendingKind.GaveUp), "held two hours: it looks stuck");
            Assert.That(UpdateApplier.GaveUpMessage(this._root, found!, marker), Does.Contain("can't be checked").And.Contain("Restart the computer"));
        }

        UpdateApplier.WriteVerifyMarker(folder, UpdateApplier.VerifyMarker.For(plan, started: true) with { RollBackAttempts = 1 });
        using (UpdateApplier.HoldRunnerLock(runner))
        {
            Assert.That(UpdateApplier.CheckPending(this._root).Kind, Is.EqualTo(UpdateApplier.PendingKind.RollingBack), "a new lock is young again");
        }
    }

    private void SetInstalledVersion(string version) => File.WriteAllText(Path.Combine(this._root, "version.json"), JsonSerializer.Serialize(new { version }));

    [Test]
    public void AMarkerThatCantBeReadNeverLetsAStartGoOnSilently()
    {
        // S-A and N5: a journal with a damaged marker goes back (a new marker from the plan, the try counted); without a
        // plan, or with a marker of a newer format, the start stops with advice that works.
        var (folder, _) = this.UnconfirmedUpdate();
        File.WriteAllText(Path.Combine(folder, UpdateApplier.VerifyFileName), "{ damaged");
        var (kind, found, marker) = UpdateApplier.CheckPending(this._root);
        Assert.That(kind, Is.EqualTo(UpdateApplier.PendingKind.RollBack));
        Assert.That(found, Is.EqualTo(folder));
        Assert.That(marker, Is.Not.Null);
        Assert.That(marker!.Started && marker.RollBackAttempts == 0, Is.True, "started (the save game step is weighed), no try counted yet");
        Assert.That(UpdateApplier.ReadVerifyMarker(folder), Is.EqualTo(marker), "the new marker is on the disk");

        File.WriteAllText(Path.Combine(folder, UpdateApplier.VerifyFileName), "{ damaged");
        File.Delete(Path.Combine(folder, "plan.json"));
        (kind, found, marker) = UpdateApplier.CheckPending(this._root);
        Assert.That(kind, Is.EqualTo(UpdateApplier.PendingKind.GaveUp));
        Assert.That(marker, Is.Null);
        Assert.That(UpdateApplier.GaveUpMessage(this._root, found!, marker), Does.Contain("without " + Path.Combine("save", "updates")));

        UpdateApplier.WriteVerifyMarker(folder, new UpdateApplier.VerifyMarker(UpdateApplier.VerifyMarker.CurrentVersion + 1, 1, "1.0.6", "1.0.7", Started: true));
        Assert.That(UpdateApplier.ReadVerifyMarkerState(folder).State, Is.EqualTo(UpdateApplier.MarkerState.Newer));
        Assert.That(UpdateApplier.CheckPending(this._root).Kind, Is.EqualTo(UpdateApplier.PendingKind.GaveUp), "a newer format is never rewritten nor undone");
        Assert.That(File.ReadAllText(Path.Combine(folder, UpdateApplier.VerifyFileName)), Does.Contain("\"Version\":2"));
        Assert.That(Directory.GetFiles(folder, "*.tmp"), Is.Empty, "the marker is written whole");

        File.Delete(Path.Combine(folder, "journal.jsonl"));
        File.WriteAllText(Path.Combine(folder, UpdateApplier.VerifyFileName), "{ damaged");
        Assert.That(UpdateApplier.CheckPending(this._root).Kind, Is.EqualTo(UpdateApplier.PendingKind.None), "no journal: nothing to undo");
        Assert.That(File.Exists(Path.Combine(folder, UpdateApplier.VerifyFileName)), Is.False);
    }

    [Test]
    public void TheGaveUpAdviceKeepsTheUpdateStateOutOfAFreshFolder()
    {
        var folder = Path.Combine(this._save, "updates", "1.0.7");
        var marker = new UpdateApplier.VerifyMarker(UpdateApplier.VerifyMarker.CurrentVersion, 1, "1.0.6", "1.0.7", Started: true, RollBackAttempts: 2);
        var message = UpdateApplier.GaveUpMessage(this._root, folder, marker);
        Assert.That(message, Does.Contain("RollBackAttempts to 0").And.Contain("fresh HNMO 1.0.6").And.Contain("without " + Path.Combine("save", "updates")));
    }

    [Test]
    public void TheInstallersLockCheckNeverCollidesWithAnotherCheckOrTheInstaller()
    {
        // S-C: the check opens the lock file shared; the installer tries again for a few seconds.
        var runner = Path.Combine(this._save, "updates", "runner");
        Directory.CreateDirectory(runner);
        var lockFile = Path.Combine(runner, UpdateApplier.RunnerLockFileName);
        File.WriteAllText(lockFile, string.Empty);
        var check = new FileStream(lockFile, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        Assert.That(UpdateApplier.IsRunnerInUse(this._root), Is.False, "two checks at once: both see no installer");
        _ = Task.Run(async () =>
        {
            await Task.Delay(500).ConfigureAwait(false);
            check.Dispose();
        });
        using var held = UpdateApplier.HoldRunnerLock(runner);
        Assert.That(held, Is.Not.Null, "the installer met a check and took its lock once the check ended");
        Assert.That(UpdateApplier.IsRunnerInUse(this._root), Is.True);
    }

    [Test]
    public async Task AnInstallerWithoutItsLockInstallsNothingAndStartsHnmoAgainAsync()
    {
        var (folder, plan) = this.UnconfirmedUpdate();
        File.Delete(Path.Combine(folder, "journal.jsonl"));
        var started = 0;
        UpdateApplier.StartHnmoForTests = _ => started++;
        try
        {
            Assert.That(await UpdateApplier.AbandonUpdateAsync(Path.Combine(folder, "plan.json"), int.MaxValue), Is.EqualTo(1));
        }
        finally
        {
            UpdateApplier.StartHnmoForTests = null;
        }

        Assert.That(started, Is.EqualTo(1), "the HNMO that stopped for the update runs again");
        Assert.That(File.Exists(Path.Combine(folder, "journal.jsonl")), Is.False, "nothing was installed");
        Assert.That(File.ReadAllText(Path.Combine(this._save, "logs", "update.log")), Does.Contain("nothing was installed"));
        Assert.That(File.ReadAllText(Path.Combine(this._save, "updates", "last.json")), Does.Contain("failed"));
    }

    /// <summary>An update installed and never confirmed, with an empty journal (nothing to put back) and a backup zip.</summary>
    private (string Folder, UpdatePlan Plan) UnconfirmedUpdate()
    {
        var folder = Path.Combine(this._save, "updates", "1.0.7");
        if (Directory.Exists(folder))
        {
            Directory.Delete(folder, true);
        }

        Directory.CreateDirectory(folder);
        var plan = new UpdatePlan(this._root, "1.0.6", "1.0.7", Path.Combine(folder, "files"), Path.Combine(folder, "backup"), [], [], "before-1.0.7.zip", FakeHnmo.FreePort(), FakeHnmo.FreePort());
        File.WriteAllText(Path.Combine(folder, "plan.json"), JsonSerializer.Serialize(plan));
        File.WriteAllText(Path.Combine(folder, "journal.jsonl"), string.Empty);
        return (folder, plan);
    }

    /// <summary>Runs the way back with a stand-in HNMO on the plan's ports; returns the requests it got.</summary>
    private async Task<List<string>> RollBackWithStandInAsync(string folder, UpdatePlan plan, string? restoreAnswer = null, int exitCode = 0)
    {
        FakeHnmo? web = null, admin = null;
        UpdateApplier.StartHnmoForTests = _ =>
        {
            web = new FakeHnmo(plan.WebPort);
            if (restoreAnswer is not null)
            {
                web.RestoreAnswer = restoreAnswer;
            }

            admin = new FakeHnmo(plan.AdminPort);
        };
        try
        {
            Assert.That(await UpdateApplier.RollBackUnconfirmedAsync(folder, int.MaxValue), Is.EqualTo(exitCode));
            return web?.Requests.ToList() ?? [];
        }
        finally
        {
            UpdateApplier.StartHnmoForTests = null;
            web?.Dispose();
            admin?.Dispose();
        }
    }

    /// <summary>A stand-in for a running HNMO: answers every request with 200 and keeps its request lines.</summary>
    private sealed class FakeHnmo : IDisposable
    {
        private readonly TcpListener _listener;
        private readonly CancellationTokenSource _stop = new();

        public FakeHnmo(int port = 0)
        {
            this._listener = new TcpListener(IPAddress.Loopback, port);
            this._listener.Start();
            this.Port = ((IPEndPoint)this._listener.LocalEndpoint).Port;
            _ = Task.Run(this.ServeAsync);
        }

        public int Port { get; }

        public System.Collections.Concurrent.ConcurrentQueue<string> Requests { get; } = new();

        /// <summary>Gets or sets the answer to /api/control/restore (a real HNMO says whether the database came back).</summary>
        public string RestoreAnswer { get; set; } = """{"ok":true,"dbRestored":true}""";

        public static int FreePort()
        {
            var probe = new TcpListener(IPAddress.Loopback, 0);
            probe.Start();
            var port = ((IPEndPoint)probe.LocalEndpoint).Port;
            probe.Stop();
            return port;
        }

        public void Dispose()
        {
            this._stop.Cancel();
            this._listener.Stop();
        }

        private async Task ServeAsync()
        {
            while (!this._stop.IsCancellationRequested)
            {
                TcpClient client;
                try
                {
                    client = await this._listener.AcceptTcpClientAsync(this._stop.Token).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException or SocketException)
                {
                    return;
                }

                _ = Task.Run(async () =>
                {
                    using (client)
                    {
                        try
                        {
                            var stream = client.GetStream();
                            var reader = new StreamReader(stream, Encoding.ASCII);
                            var line = await reader.ReadLineAsync().ConfigureAwait(false) ?? string.Empty;
                            this.Requests.Enqueue(line);
                            var length = 0;
                            string? header;
                            while (!string.IsNullOrEmpty(header = await reader.ReadLineAsync().ConfigureAwait(false)))
                            {
                                if (header.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase))
                                {
                                    length = int.Parse(header["Content-Length:".Length..].Trim(), System.Globalization.CultureInfo.InvariantCulture);
                                }
                            }

                            if (length > 0)
                            {
                                await reader.ReadAsync(new char[length], 0, length).ConfigureAwait(false);
                            }

                            var body = line.Contains("/api/control/restore", StringComparison.Ordinal) ? this.RestoreAnswer : "{}";
                            var answer = Encoding.ASCII.GetBytes($"HTTP/1.1 200 OK\r\nContent-Type: application/json\r\nContent-Length: {body.Length}\r\nConnection: close\r\n\r\n{body}");
                            await stream.WriteAsync(answer).ConfigureAwait(false);
                        }
                        catch (Exception ex) when (ex is IOException or SocketException or ObjectDisposedException)
                        {
                            // the client went
                        }
                    }
                });
            }
        }
    }

    [Test]
    public void TheWindowsX64PackageFitsWindowsOnArm64()
    {
        Assert.That(UpdatePaths.Fits("windows", "x64", "windows", System.Runtime.InteropServices.Architecture.Arm64), Is.True, "x64 emulation");
        Assert.That(UpdatePaths.Fits("windows", "x64", "windows", System.Runtime.InteropServices.Architecture.X64), Is.True);
        Assert.That(UpdatePaths.Fits("linux", "x64", "linux", System.Runtime.InteropServices.Architecture.Arm64), Is.False, "no emulation assumed on Linux");
        Assert.That(UpdatePaths.Fits("windows", "x64", "linux", System.Runtime.InteropServices.Architecture.X64), Is.False);
        Assert.That(UpdatePaths.Fits("windows", "arm64", "windows", System.Runtime.InteropServices.Architecture.X64), Is.False);
        Assert.That(UpdatePaths.Fits("macos", "multi", "macos", System.Runtime.InteropServices.Architecture.Arm64), Is.True);
        Assert.That(UpdatePaths.Fits("macos", "multi", "windows", System.Runtime.InteropServices.Architecture.Arm64), Is.False);
        Assert.That(UpdatePaths.Fits("portable", "multi", "linux", System.Runtime.InteropServices.Architecture.Arm64), Is.True);
    }

    [Test]
    public void TheInstallerDropsEveryRuntimeOverride()
    {
        var environment = new Dictionary<string, string?>
        {
            ["DOTNET_ROOT"] = "a", ["DOTNET_ROOT_X64"] = "b", ["DOTNET_ROOT_ARM64"] = "c", ["PATH"] = "keep",
        };
        HnmoUpdater.RemoveRuntimeOverrides(environment);
        Assert.That(environment.Keys, Is.EquivalentTo(new[] { "PATH" }));
    }

    [Test]
    public async Task AWithdrawnOfferClearsTheAvailableBuildAsync()
    {
        var key = TestKey.Create();
        this.Install("1.0.2", BaseFiles(), key);
        var hub = new Hub(Release.Make("1.0.3", Changed(BaseFiles(), "server/app.dll", "dll v2"), key));
        var updater = this.Updater(hub, key);
        Assert.That((await updater.StatusAsync(true, CancellationToken.None)).AvailableBuild, Is.Not.Null);
        hub.Withdrawn = true;
        var after = await updater.StatusAsync(true, CancellationToken.None);
        Assert.That(after.Latest, Is.Null, "H04");
        Assert.That(after.AvailableBuild, Is.Null);
        Assert.That(after.Available, Is.False);
    }

    [Test]
    public async Task AnHttpDownloadAddressIsRefusedAsync()
    {
        var key = TestKey.Create();
        this.Install("1.0.2", BaseFiles(), key);
        var hub = new Hub(Release.Make("1.0.3", Changed(BaseFiles(), "server/app.dll", "dll v2"), key)) { DownloadBase = "http://updates.example/api/update-file" };
        var status = await this.Updater(hub, key).StatusAsync(true, CancellationToken.None);
        Assert.That(status.OfferProblem, Does.Contain("not HTTPS"));
        Assert.That(HnmoUpdater.IsAllowedDownloadBase("https://hub.example/api/update-file"), Is.True);
        Assert.That(HnmoUpdater.IsAllowedDownloadBase("http://127.0.0.1:9/x"), Is.True, "a local test hub");
        Assert.That(HnmoUpdater.IsAllowedDownloadBase("https://user:pw@hub.example/"), Is.False);
    }

    // ---- paths ----------------------------------------------------------------------------------------------------

    [TestCase("../outside.txt")]
    [TestCase("server/../../outside.txt")]
    [TestCase("/etc/passwd")]
    [TestCase("C:/Windows/win.ini")]
    [TestCase("//server/share/x")]
    [TestCase("server\\app.dll")]
    [TestCase("server/app.dll:stream")]
    [TestCase("save/hnmo-settings.json")]
    [TestCase("Save/hnmo-settings.json")]
    [TestCase("web/CON")]
    [TestCase("web/aux.txt")]
    [TestCase("web/name.")]
    [TestCase("web/name ")]
    [TestCase("web//x")]
    [TestCase("./x")]
    [TestCase("manifest.json")]
    [TestCase("manifest.json.sig")]
    [TestCase("web/a\u0001b")]
    public void UnsafePathsAreRefused(string path)
    {
        Assert.That(UpdatePaths.Problem(path), Is.Not.Null);
        Assert.That(HnmoUpdater.SafePath(this._root, path), Is.Null);
    }

    [Test]
    public void DuplicatesCaseCollisionsBadHashesAndNegativeSizesAreRefused()
    {
        var sha = new string('a', 64);
        Assert.That(UpdatePaths.CheckFiles([new("web/a.js", 1, sha), new("web/b.js", 1, sha)]), Is.Null);
        Assert.That(UpdatePaths.CheckFiles([new("web/a.js", 1, sha), new("web/a.js", 1, sha)]), Does.Contain("twice"));
        Assert.That(UpdatePaths.CheckFiles([new("web/A.js", 1, sha), new("web/a.js", 1, sha)]), Does.Contain("twice"));
        Assert.That(UpdatePaths.CheckFiles([new("web/a.js", -1, sha)]), Does.Contain("negative"));
        Assert.That(UpdatePaths.CheckFiles([new("web/a.js", 1, "xyz")]), Does.Contain("SHA-256"));
    }

    [Test]
    public void APathThroughALinkIsDetected()
    {
        var outside = Path.Combine(this._root, "..", "hnmo-outside-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(outside);
        var link = Path.Combine(this._root, "web");
        try
        {
            Directory.CreateSymbolicLink(link, outside);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Directory.Delete(outside);
            Assert.Ignore("This computer doesn't allow symbolic links for this user: " + ex.Message);
        }

        try
        {
            Assert.That(UpdatePaths.GoesThroughLink(this._root, Path.Combine(link, "HNMO.dll")), Is.True, "U08");
            Assert.That(UpdatePaths.GoesThroughLink(this._root, Path.Combine(this._root, "server", "x.dll")), Is.False);
        }
        finally
        {
            Directory.Delete(link);
            Directory.Delete(outside);
        }
    }

    // ---- staging and installing -----------------------------------------------------------------------------------

    [Test]
    public async Task ASignedUpdateIsInstalledWithItsExactManifestAndKeepsHostDataAsync()
    {
        var key = TestKey.Create();
        var installedFiles = BaseFiles();
        this.Install("1.0.2", installedFiles, key);
        var runningAtStart = PackageBuildInfo.Running; // captured once per process (the first test that asks)
        File.WriteAllText(Path.Combine(this._root, "server", "appsettings.json"), """{"host":"edited"}""");
        File.WriteAllText(Path.Combine(this._save, "hnmo-settings.json"), """{"host":"settings"}""");
        Directory.CreateDirectory(Path.Combine(this._save, "database"));
        File.WriteAllText(Path.Combine(this._save, "database", "PG_VERSION"), "16");

        var next = Changed(installedFiles, "server/app.dll", "dll v2");
        next["start-hnmo.sh"] = next["start-hnmo.sh"] with { Exec = !installedFiles["start-hnmo.sh"].Exec }; // U06: flag only
        next.Remove("web/old.js");
        var release = Release.Make("1.0.3", next, key);
        var hub = new Hub(release);
        var updater = this.Updater(hub, key);
        Assert.That((await updater.StatusAsync(true, CancellationToken.None)).Available, Is.True);

        var plan = (await updater.StageAuthorizedUpdateForTestAsync(CancellationToken.None))!;
        Assert.That(hub.Downloads, Is.EquivalentTo(new[] { "server/app.dll", "version.json" }), "U04: only new content is downloaded; a flag-only change is copied locally");
        Assert.That(plan.Copies.Select(c => c.Path), Is.EquivalentTo(new[] { "server/app.dll", "version.json", "start-hnmo.sh" }));
        Assert.That(plan.Removes, Is.EqualTo(new[] { "web/old.js" }));
        Assert.That(File.ReadAllBytes(plan.NewManifest!), Is.EqualTo(release.Manifest), "U03: the signed bytes are kept");
        Assert.That(File.ReadAllBytes(plan.NewManifestSignature!), Is.EqualTo(release.Signature));

        UpdateApplier.ApplyFiles(plan, new UpdateTrust([key.PublicPem]), _ => { });
        Assert.That(File.ReadAllBytes(Path.Combine(this._root, "manifest.json")), Is.EqualTo(release.Manifest), "U03: installed byte for byte");
        Assert.That(File.ReadAllBytes(Path.Combine(this._root, HnmoUpdater.SignatureFileName)), Is.EqualTo(release.Signature));
        Assert.That(File.ReadAllText(Path.Combine(this._root, "server", "app.dll")), Is.EqualTo("dll v2"));
        Assert.That(File.Exists(Path.Combine(this._root, "web", "old.js")), Is.False);
        Assert.That(File.ReadAllText(Path.Combine(this._root, "server", "appsettings.json")), Is.EqualTo("""{"host":"edited"}"""), "U13: host settings stay");
        Assert.That(File.ReadAllText(Path.Combine(this._save, "hnmo-settings.json")), Is.EqualTo("""{"host":"settings"}"""), "U14");
        Assert.That(File.ReadAllText(Path.Combine(this._save, "database", "PG_VERSION")), Is.EqualTo("16"), "U14");
        if (!OperatingSystem.IsWindows())
        {
            var mode = File.GetUnixFileMode(Path.Combine(this._root, "start-hnmo.sh"));
            Assert.That(mode.HasFlag(UnixFileMode.UserExecute), Is.EqualTo(next["start-hnmo.sh"].Exec), "U06");
        }

        var status = await updater.StatusAsync(false, CancellationToken.None);
        Assert.That(status.Installed!.Version, Is.EqualTo("1.0.3"), "H05: installed is the new version");
        Assert.That(status.Running, Is.SameAs(runningAtStart), "H05: running stays what this process started with until the restart");
        Assert.That(status.Running!.Version, Is.Not.EqualTo("1.0.3"));
        Assert.That(PackageBuildInfo.Read(this._root).Version, Is.EqualTo("1.0.3"), "H06: what the restarted launcher captures");
        Assert.That(Directory.EnumerateFiles(this._save, "journal.jsonl", SearchOption.AllDirectories), Is.Empty);
    }

    [Test]
    public async Task ACorruptedUnchangedFileIsRepairedAsync()
    {
        var key = TestKey.Create();
        var files = BaseFiles();
        this.Install("1.0.2", files, key);
        File.WriteAllText(Path.Combine(this._root, "web", "HNMO.dll"), "corrupted");
        File.Delete(Path.Combine(this._root, "web", "old.js"));
        var release = Release.Make("1.0.3", Changed(files, "server/app.dll", "dll v2"), key);
        var hub = new Hub(release);
        var updater = this.Updater(hub, key);
        await updater.StatusAsync(true, CancellationToken.None);
        var plan = (await updater.StageAuthorizedUpdateForTestAsync(CancellationToken.None))!;
        Assert.That(plan.Copies.Select(c => c.Path), Does.Contain("web/HNMO.dll").And.Contain("web/old.js"), "U05: a changed or missing file the manifest still lists");
        UpdateApplier.ApplyFiles(plan, new UpdateTrust([key.PublicPem]), _ => { });
        Assert.That(File.ReadAllText(Path.Combine(this._root, "web", "HNMO.dll")), Is.EqualTo("bytes of web/HNMO.dll"));
        Assert.That(File.Exists(Path.Combine(this._root, "web", "old.js")), Is.True);
    }

    [Test]
    public async Task AStagedFileChangedBeforeInstallingStopsTheUpdateAsync()
    {
        var key = TestKey.Create();
        this.Install("1.0.2", BaseFiles(), key);
        var hub = new Hub(Release.Make("1.0.3", Changed(BaseFiles(), "server/app.dll", "dll v2"), key));
        var updater = this.Updater(hub, key);
        await updater.StatusAsync(true, CancellationToken.None);
        var plan = (await updater.StageAuthorizedUpdateForTestAsync(CancellationToken.None))!;
        var staged = Path.Combine(plan.StagingFolder, plan.Copies.First(c => c.Path == "server/app.dll").Sha256);
        File.WriteAllText(staged, "tampered");
        var before = this.Snapshot();
        Assert.Throws<UpdateRefusedException>(() => UpdateApplier.ApplyFiles(plan, new UpdateTrust([key.PublicPem]), _ => { }), "U07");
        Assert.That(this.Snapshot(), Is.EqualTo(before), "nothing was replaced");

        File.WriteAllText(Path.Combine(plan.StagingFolder, Sha("tampered")), "tampered");
        var forged = plan with { Copies = [.. plan.Copies.Select(c => c.Path == "server/app.dll" ? c with { Sha256 = Sha("tampered"), Size = 8 } : c)] };
        Assert.Throws<UpdateRefusedException>(() => UpdateApplier.ApplyFiles(forged, new UpdateTrust([key.PublicPem]), _ => { }), "a plan changed on disk is not in the signed manifest");
        Assert.That(this.Snapshot(), Is.EqualTo(before));
    }

    [Test]
    public async Task AFailedDownloadLeavesTheInstalledBuildAsItWasAsync()
    {
        var key = TestKey.Create();
        this.Install("1.0.2", BaseFiles(), key);
        var hub = new Hub(Release.Make("1.0.3", Changed(BaseFiles(), "server/app.dll", "dll v2"), key)) { FailDownloads = true };
        var updater = this.Updater(hub, key);
        await updater.StatusAsync(true, CancellationToken.None);
        var before = this.Snapshot();
        Assert.ThrowsAsync<HttpRequestException>(() => updater.StageAuthorizedUpdateForTestAsync(CancellationToken.None), "U09");
        Assert.That(this.Snapshot(), Is.EqualTo(before));
        Assert.That(HnmoUpdater.ReadVersion(this._root), Is.EqualTo("1.0.2"));
    }

    [Test]
    public async Task ARedirectedDownloadIsRefusedAndTheTokenStaysHomeAsync()
    {
        var key = TestKey.Create();
        this.Install("1.0.2", BaseFiles(), key);
        var hub = new Hub(Release.Make("1.0.3", Changed(BaseFiles(), "server/app.dll", "dll v2"), key)) { Redirect = "https://evil.example/steal" };
        var updater = this.Updater(hub, key);
        await updater.StatusAsync(true, CancellationToken.None);
        var ex = Assert.ThrowsAsync<UpdateRefusedException>(() => updater.StageAuthorizedUpdateForTestAsync(CancellationToken.None));
        Assert.That(ex!.Message, Does.Contain("redirect"), "U16");
        Assert.That(hub.Hosts, Does.Not.Contain("evil.example"));
        Assert.That(hub.Requests, Is.EqualTo(2), "one check, one download attempt: a refused redirect is not retried");
    }

    [Test]
    public async Task AWrongSizeIsRefusedAsync()
    {
        var key = TestKey.Create();
        this.Install("1.0.2", BaseFiles(), key);
        var files = Changed(BaseFiles(), "server/app.dll", "dll v2");
        files["server/app.dll"] = files["server/app.dll"] with { SizeOverride = 999 };
        var hub = new Hub(Release.Make("1.0.3", files, key));
        var updater = this.Updater(hub, key);
        Assert.That((await updater.StatusAsync(true, CancellationToken.None)).Available, Is.True);
        var ex = Assert.ThrowsAsync<InvalidDataException>(() => updater.StageAuthorizedUpdateForTestAsync(CancellationToken.None));
        Assert.That(ex!.Message, Does.Contain("wrong size"), "U18");
    }

    [Test]
    public async Task AnInvalidTlsCertificateIsRefusedAsync()
    {
        using var server = new SelfSignedHttps();
        var key = TestKey.Create();
        this.Install("1.0.2", BaseFiles(), key);
        var hub = new Hub(Release.Make("1.0.3", Changed(BaseFiles(), "server/app.dll", "dll v2"), key)) { DownloadBase = $"https://127.0.0.1:{server.Port}/api/update-file" };
        var factory = new RealDownloadsFactory(hub);
        var updater = new HnmoUpdater(this._root, this._save, FreePort(), FreePort(), factory, NullLogger.Instance, () => "m1", () => "m2", new UpdateTrust([key.PublicPem]));
        Assert.That((await updater.StatusAsync(true, CancellationToken.None)).Available, Is.True);
        var ex = Assert.ThrowsAsync<HttpRequestException>(() => updater.StageAuthorizedUpdateForTestAsync(CancellationToken.None));
        Assert.That(ex!.InnerException, Is.InstanceOf<System.Security.Authentication.AuthenticationException>(), "U17: the normal certificate check refuses it");
        Assert.That(server.Handshakes, Is.GreaterThan(0), "the download really reached the TLS server");
        Assert.That(HnmoUpdater.ReadVersion(this._root), Is.EqualTo("1.0.2"));
    }

    [Test]
    public async Task ALockedFileStopsTheInstallationAndPutsEverythingBackAsync()
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Ignore("Only Windows keeps a file in use from being moved.");
        }

        var key = TestKey.Create();
        this.Install("1.0.2", BaseFiles(), key);
        var hub = new Hub(Release.Make("1.0.3", Changed(Changed(BaseFiles(), "server/app.dll", "dll v2"), "web/HNMO.dll", "web v2"), key));
        var updater = this.Updater(hub, key);
        await updater.StatusAsync(true, CancellationToken.None);
        var plan = (await updater.StageAuthorizedUpdateForTestAsync(CancellationToken.None))!;
        var before = this.Snapshot();
        using (new FileStream(Path.Combine(this._root, "web", "HNMO.dll"), FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Assert.Catch<IOException>(() => UpdateApplier.ApplyFiles(plan, new UpdateTrust([key.PublicPem]), _ => { }), "U11");
        }

        Assert.That(this.Snapshot(), Is.EqualTo(before), "every file that was replaced is back");
        Assert.That(Directory.EnumerateFiles(this._save, "journal.jsonl", SearchOption.AllDirectories), Is.Empty);
    }

    [Test]
    public void AnInterruptedInstallationIsUndoneAtTheNextStart()
    {
        var key = TestKey.Create();
        this.Install("1.0.2", BaseFiles(), key);
        var before = this.Snapshot();
        // What the installer leaves when it is killed half-way: one file replaced (old copy in backup), one added, the
        // journal written before each step, and a last step that never happened.
        var folder = Path.Combine(this._save, "updates", "1.0.3");
        var backup = Path.Combine(folder, "backup", "server", "app.dll");
        Directory.CreateDirectory(Path.GetDirectoryName(backup)!);
        var app = Path.Combine(this._root, "server", "app.dll");
        File.Move(app, backup);
        File.WriteAllText(app, "half-installed v2");
        var added = Path.Combine(this._root, "web", "new.js");
        File.WriteAllText(added, "new");
        var neverMoved = Path.Combine(folder, "backup", "web", "HNMO.dll");
        File.WriteAllLines(Path.Combine(folder, "journal.jsonl"), [
            JsonSerializer.Serialize(new { Target = app, Backup = backup }),
            JsonSerializer.Serialize(new { Target = added, Backup = (string?)null }),
            JsonSerializer.Serialize(new { Target = Path.Combine(this._root, "web", "HNMO.dll"), Backup = neverMoved }),
            """{"Target":"cut off""",
        ]);

        Assert.That(UpdateApplier.RecoverInterrupted(this._root), Is.True, "U10");
        Assert.That(this.Snapshot(), Is.EqualTo(before));
        Assert.That(File.Exists(Path.Combine(folder, "journal.jsonl")), Is.False);
        Assert.That(File.ReadAllText(Path.Combine(this._save, "updates", "last.json")), Does.Contain("rolled-back"));
        Assert.That(UpdateApplier.RecoverInterrupted(this._root), Is.False, "nothing left to undo");
    }

    [Test]
    public void AJournalNeverMovesFilesOutsideTheFolder()
    {
        var outside = Path.Combine(Path.GetTempPath(), "hnmo-outside-" + Guid.NewGuid().ToString("N") + ".txt");
        File.WriteAllText(outside, "keep");
        try
        {
            var folder = Path.Combine(this._save, "updates", "1.0.3");
            Directory.CreateDirectory(folder);
            File.WriteAllLines(Path.Combine(folder, "journal.jsonl"), [JsonSerializer.Serialize(new { Target = outside, Backup = (string?)null })]);
            UpdateApplier.RecoverInterrupted(this._root);
            Assert.That(File.Exists(outside), Is.True);
        }
        finally
        {
            File.Delete(outside);
        }
    }

    [Test]
    public void TheEmbeddedTrustHasTheShippedKeyAndNoTestKey()
    {
        var shipped = File.ReadAllBytes(Path.Combine(TestContext.CurrentContext.TestDirectory, "..", "..", "..", "..", "tools", "hnmo", "integrity-pub.pem"));
        Assert.That(UpdateTrust.Embedded.Keys.Keys, Is.EquivalentTo(new[] { UpdateTrust.KeyIdOf(shipped) }));
        Assert.That(UpdateTrust.Embedded.Revoked, Is.Empty);
    }

    // ---- helpers --------------------------------------------------------------------------------------------------

    private static Dictionary<string, FileSpec> BaseFiles() => new(StringComparer.Ordinal)
    {
        ["server/app.dll"] = new("dll v1"),
        ["web/HNMO.dll"] = new("bytes of web/HNMO.dll"),
        ["web/old.js"] = new("old"),
        ["start-hnmo.sh"] = new("#!/bin/sh", Exec: true),
        ["server/appsettings.json"] = new("""{"package":"default"}"""),
    };

    /// <summary>A portable folder: every system's .NET runtime and PostgreSQL (package-hnmo.sh portable).</summary>
    private static Dictionary<string, FileSpec> PortableFiles() => new(StringComparer.Ordinal)
    {
        ["server/app.dll"] = new("dll v1"),
        ["web/HNMO.dll"] = new("portable web"),
        ["runtime/win-x64/dotnet.exe"] = new("win-rt"),
        ["runtime/win-x64/shared/Microsoft.NETCore.App/10.0.0/coreclr.dll"] = new("win-coreclr"),
        ["runtime/linux-x64/dotnet"] = new("linux-x64-rt", Exec: true),
        ["runtime/linux-arm64/dotnet"] = new("linux-arm64-rt", Exec: true),
        ["runtime/osx-arm64/dotnet"] = new("osx-arm64-rt", Exec: true),
        ["runtime/osx-x64/dotnet"] = new("osx-x64-rt", Exec: true),
        ["postgres/bin/pg_ctl.exe"] = new("windows postgres"),
        ["postgres/linux-x64/bin/pg_ctl"] = new("linux-x64 postgres", Exec: true),
        ["postgres/linux-arm64/bin/pg_ctl"] = new("linux-arm64 postgres", Exec: true),
        ["postgres/osx-arm64/bin/pg_ctl"] = new("osx-arm64 postgres", Exec: true),
        ["postgres/osx-x64/bin/pg_ctl"] = new("osx-x64 postgres", Exec: true),
        ["start-hnmo.sh"] = new("#!/bin/sh", Exec: true),
    };

    /// <summary>The next version as one system's package (package-hnmo.sh win-x64 | macos | linux-x64 | linux-arm64).</summary>
    private static Dictionary<string, FileSpec> PerOsFiles(string target)
    {
        var files = new Dictionary<string, FileSpec>(StringComparer.Ordinal)
        {
            ["server/app.dll"] = new("dll v2"),
            ["start-hnmo.sh"] = new("#!/bin/sh", Exec: true),
        };
        switch (target)
        {
            case "win-x64":
                files["web/HNMO.exe"] = new("self-contained web");
                files["server/HNMO.Startup.exe"] = new("self-contained server");
                files["postgres/bin/pg_ctl.exe"] = new("windows postgres");
                break;
            case "macos":
                files["web/HNMO.dll"] = new("portable web");
                files["runtime/osx-arm64/dotnet"] = new("osx-arm64-rt", Exec: true);
                files["runtime/osx-x64/dotnet"] = new("osx-x64-rt", Exec: true);
                files["postgres/osx-arm64/bin/pg_ctl"] = new("osx-arm64 postgres", Exec: true);
                files["postgres/osx-x64/bin/pg_ctl"] = new("osx-x64 postgres", Exec: true);
                break;
            default:
                files["web/HNMO"] = new("self-contained web", Exec: true);
                files["server/HNMO.Startup"] = new("self-contained server", Exec: true);
                files[$"postgres/{target}/bin/pg_ctl"] = new($"{target} postgres", Exec: true);
                break;
        }

        return files;
    }

    /// <summary>A per-OS target that is not this computer's.</summary>
    private static string ForeignTarget() => HnmoUpdater.CurrentHostTarget() == "win-x64" ? "linux-x64" : "win-x64";

    private static Dictionary<string, FileSpec> Changed(Dictionary<string, FileSpec> files, string path, string text)
    {
        var copy = new Dictionary<string, FileSpec>(files, StringComparer.Ordinal) { [path] = new(text, files.TryGetValue(path, out var old) && old.Exec) };
        return copy;
    }

    private static string Sha(string text) => Sha(Encoding.UTF8.GetBytes(text));

    private static string Sha(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();

    private void Install(string version, Dictionary<string, FileSpec> files, TestKey? signer, string? target = "portable")
    {
        foreach (var entry in Directory.EnumerateFileSystemEntries(this._root).Where(e => Path.GetFileName(e) != "save"))
        {
            if (Directory.Exists(entry))
            {
                Directory.Delete(entry, true);
            }
            else
            {
                File.Delete(entry);
            }
        }

        var release = Release.Make(version, files, signer ?? TestKey.Create(), target: target ?? "portable", withMetadata: target is not null, channel: signer is null ? null : "official");
        foreach (var (path, bytes) in release.Contents)
        {
            var full = Path.Combine(this._root, path);
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            File.WriteAllBytes(full, bytes);
        }

        File.WriteAllBytes(Path.Combine(this._root, "manifest.json"), release.Manifest);
        if (signer is not null)
        {
            File.WriteAllBytes(Path.Combine(this._root, HnmoUpdater.SignatureFileName), release.Signature);
        }
    }

    private SortedDictionary<string, string> Snapshot()
    {
        var map = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var file in Directory.EnumerateFiles(this._root, "*", SearchOption.AllDirectories))
        {
            var rel = Path.GetRelativePath(this._root, file).Replace('\\', '/');
            if (!rel.StartsWith("save/updates/", StringComparison.Ordinal) && !rel.StartsWith("save/logs/", StringComparison.Ordinal))
            {
                map[rel] = Sha(File.ReadAllBytes(file));
            }
        }

        return map;
    }

    private static int FreePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    private HnmoUpdater Updater(Hub hub, TestKey key) => this.Updater(hub, new UpdateTrust([key.PublicPem]));

    private HnmoUpdater Updater(Hub hub, UpdateTrust trust) =>
        new(this._root, this._save, FreePort(), FreePort(), new StubFactory(hub), NullLogger.Instance, () => "aaaa1111bbbb2222", () => "cccc3333dddd4444", trust);

    private sealed record FileSpec(string Text, bool Exec = false, long? SizeOverride = null);

    private sealed class TestKey
    {
        private Ed25519PrivateKeyParameters _private = null!;

        public byte[] PublicPem { get; private set; } = [];

        public string KeyId => UpdateTrust.KeyIdOf(this.PublicPem)!;

        public static TestKey Create()
        {
            var generator = new Ed25519KeyPairGenerator();
            generator.Init(new Ed25519KeyGenerationParameters(new SecureRandom()));
            var pair = generator.GenerateKeyPair();
            using var text = new StringWriter();
            var writer = new PemWriter(text);
            writer.WriteObject(pair.Public);
            writer.Writer.Flush();
            return new TestKey { _private = (Ed25519PrivateKeyParameters)pair.Private, PublicPem = Encoding.ASCII.GetBytes(text.ToString()) };
        }

        public byte[] SignatureFile(byte[] data)
        {
            var signer = new Ed25519Signer();
            signer.Init(true, this._private);
            signer.BlockUpdate(data, 0, data.Length);
            var signature = Convert.ToBase64String(signer.GenerateSignature());
            return Encoding.UTF8.GetBytes($$"""{"schemaVersion":1,"algorithm":"Ed25519","keyId":"{{this.KeyId}}","signature":"{{signature}}"}""" + "\n");
        }
    }

    private sealed record Release(string Version, Dictionary<string, byte[]> Contents, List<JsonObject> Files, JsonObject? Metadata, byte[] Manifest, byte[] Signature)
    {
        public static Release Make(string version, Dictionary<string, FileSpec> specs, TestKey key, string target = "portable", string commit = Sha40, bool withMetadata = true, string? channel = "official")
        {
            var (platform, arch) = target switch
            {
                "portable" => ("portable", "multi"),
                "macos" => ("macos", "multi"),
                _ => (target.Split('-')[0] switch { "win" => "windows", "osx" => "macos", var s => s }, target.Split('-')[1]),
            };
            var metadata = withMetadata ? new JsonObject
            {
                ["schemaVersion"] = 1, ["buildId"] = $"20261205T010203Z-{commit[..12]}-1a2b3c4d", ["commitSha"] = commit, ["shortSha"] = commit[..12],
                ["builtAtUtc"] = "2026-12-05T01:02:03Z", ["dirty"] = false, ["revisionState"] = "clean", ["source"] = "ci",
                ["packageTarget"] = target, ["platform"] = platform, ["architecture"] = arch, ["ciRunId"] = "1", ["ciRunAttempt"] = "1",
            } : null;
            var versionJson = new JsonObject { ["version"] = version, ["build"] = "HNMO-x-20261205" };
            if (metadata is not null)
            {
                versionJson["buildMetadata"] = metadata.DeepClone();
            }

            var contents = specs.ToDictionary(s => s.Key, s => Encoding.UTF8.GetBytes(s.Value.Text), StringComparer.Ordinal);
            contents["version.json"] = Encoding.UTF8.GetBytes(versionJson.ToJsonString());
            var files = contents.OrderBy(c => c.Key, StringComparer.Ordinal).Select(c => new JsonObject
            {
                ["path"] = c.Key,
                ["size"] = specs.TryGetValue(c.Key, out var spec) && spec.SizeOverride is { } size ? size : c.Value.Length,
                ["sha256"] = Sha(c.Value),
                ["exec"] = specs.TryGetValue(c.Key, out var s) && s.Exec,
            }).ToList();
            var manifest = new JsonObject { ["version"] = version, ["build"] = "HNMO-x-20261205", ["files"] = new JsonArray([.. files.Select(f => f.DeepClone())]) };
            if (metadata is not null)
            {
                manifest["buildMetadata"] = metadata.DeepClone();
            }

            if (channel is not null)
            {
                manifest["channel"] = channel;
            }

            var bytes = Encoding.UTF8.GetBytes(manifest.ToJsonString());
            return new Release(version, contents, files, metadata, bytes, key.SignatureFile(bytes));
        }
    }

    /// <summary>A stub of the hub's /api/update-check and /api/update-file.</summary>
    private sealed class Hub(Release release)
    {
        public List<string> Downloads { get; } = [];

        public List<string> Hosts { get; } = [];

        public int Requests { get; private set; }

        public bool SendSigned { get; init; } = true;

        public bool SendSignature { get; init; } = true;

        public bool SendMetadata { get; init; } = true;

        public bool Withdrawn { get; set; }

        public bool AutoUpdatesPaused { get; set; }

        /// <summary>Gets or sets a value indicating whether this computer tests new releases (the Hub's "tester").</summary>
        public bool Tester { get; set; }

        /// <summary>Gets or sets a value indicating whether the offer is a release that waits for "Release to everyone".</summary>
        public bool TestVersion { get; set; }

        public string TestClientUrl { get; set; } = "https://download.hnmo.au/releases/1.0.3/HNMO-client.zip";

        /// <summary>Gets or sets a value indicating whether the Hub can't be reached.</summary>
        public bool Offline { get; set; }

        /// <summary>Gets the body of the last update check.</summary>
        public JsonObject? CheckBody { get; private set; }

        public bool FailDownloads { get; init; }

        public string? Redirect { get; init; }

        public string? OfferedVersion { get; init; }

        public string DownloadBase { get; init; } = "https://hub.example/api/update-file";

        public Action<JsonArray>? ChangeHubFiles { get; init; }

        public Action<JsonObject>? ChangeHubMetadata { get; init; }

        /// <summary>Gets the answer to the launcher's own /api/control/* calls the updater makes (the backup), if any.</summary>
        public Func<string, HttpResponseMessage?>? Control { get; init; }

        public HttpResponseMessage Answer(HttpRequestMessage request)
        {
            if (request.RequestUri!.AbsolutePath.StartsWith("/api/control/", StringComparison.Ordinal) && this.Control?.Invoke(request.RequestUri.AbsolutePath) is { } control)
            {
                return control;
            }

            this.Requests++;
            this.Hosts.Add(request.RequestUri!.Host);
            if (request.RequestUri.AbsolutePath == "/api/update-check")
            {
                if (this.Offline)
                {
                    throw new HttpRequestException("offline");
                }

                this.CheckBody = JsonNode.Parse(request.Content!.ReadAsStringAsync().GetAwaiter().GetResult()) as JsonObject;
                if (this.AutoUpdatesPaused)
                {
                    var paused = new JsonObject
                    {
                        ["available"] = false,
                        ["limits"] = new JsonObject { ["enforce"] = false },
                        ["featurePolicy"] = null,
                    };
                    return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(paused.ToJsonString()) };
                }

                if (this.Withdrawn)
                {
                    return new HttpResponseMessage(HttpStatusCode.NotFound) { Content = new StringContent("""{"error":"none"}""") };
                }

                var files = new JsonArray([.. release.Files.Select(f => f.DeepClone())]);
                this.ChangeHubFiles?.Invoke(files);
                var answer = new JsonObject
                {
                    ["manifestVersion"] = this.OfferedVersion ?? release.Version,
                    ["downloadBase"] = this.DownloadBase,
                    ["token"] = "short-lived-token",
                    ["files"] = files,
                };
                if (this.Tester)
                {
                    answer["tester"] = true;
                }

                if (this.TestVersion)
                {
                    answer["testVersion"] = true;
                    answer["testClient"] = new JsonObject { ["url"] = this.TestClientUrl };
                }

                if (this.SendMetadata && release.Metadata is not null)
                {
                    var meta = (JsonObject)release.Metadata.DeepClone();
                    this.ChangeHubMetadata?.Invoke(meta);
                    answer["buildMetadata"] = meta;
                }

                if (this.SendSigned)
                {
                    answer["signedManifest"] = Convert.ToBase64String(release.Manifest);
                    if (this.SendSignature)
                    {
                        answer["manifestSignature"] = Convert.ToBase64String(release.Signature);
                    }
                }

                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(answer.ToJsonString()) };
            }

            if (this.Redirect is not null)
            {
                var redirect = new HttpResponseMessage(HttpStatusCode.Found);
                redirect.Headers.Location = new Uri(this.Redirect);
                return redirect;
            }

            if (this.FailDownloads)
            {
                return new HttpResponseMessage(HttpStatusCode.InternalServerError);
            }

            var path = Uri.UnescapeDataString(request.RequestUri.Query.Replace("?path=", string.Empty, StringComparison.Ordinal));
            Assert.That(request.Headers.Authorization?.ToString(), Is.EqualTo("Bearer short-lived-token"));
            this.Downloads.Add(path);
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(release.Contents[path]) };
        }
    }

    [Test]
    public async Task CrossOriginStorageDownloadDoesNotSendHubTokenOrMachineHeaderAsync()
    {
        // R4 audit: when downloadBase points to external R2/CDN storage, never forward the hub's Bearer token or machine ID.
        var key = TestKey.Create();
        var baseFiles = BaseFiles();
        this.Install("1.0.5", baseFiles, key, target: "portable");
        var nextFiles = new Dictionary<string, FileSpec>(baseFiles)
        {
            ["HNMO.dll"] = new FileSpec("new-dll"),
        };
        var release = Release.Make("1.0.6", nextFiles, key, target: "portable");
        var storageRequests = new List<HttpRequestMessage>();
        var updater = new HnmoUpdater(
            this._root,
            this._save,
            FreePort(),
            FreePort(),
            new CrossOriginStorageFactory(new Hub(release), storageRequests, release),
            NullLogger.Instance,
            () => "aaaa1111bbbb2222",
            () => "cccc3333dddd4444",
            new UpdateTrust([key.PublicPem]));

        var status = await updater.StatusAsync(true, CancellationToken.None);
        Assert.That(status.Available, Is.True);
        var plan = await updater.StageAuthorizedUpdateForTestAsync();
        Assert.That(plan, Is.Not.Null);
        Assert.That(storageRequests, Has.Count.GreaterThanOrEqualTo(1));
        foreach (var req in storageRequests)
        {
            Assert.That(req.Headers.Authorization, Is.Null, "Bearer token must not leave the hub origin");
            Assert.That(req.Headers.Contains("X-HNMO-Machine"), Is.False, "machine ID must not leave the hub origin");
        }

        Assert.That(HnmoUpdater.IsHubOrigin("https://hub.example/api/update-file?path=x"), Is.True);
        Assert.That(HnmoUpdater.IsHubOrigin("https://download.hnmo.au/files/abc"), Is.False);
    }

    [Test]
    public async Task AutoUpdatesPausedReturnsAvailableFalseClearsStaleOfferAndResumesWhenToggledBackOnAsync()
    {
        var key = TestKey.Create();
        var baseFiles = BaseFiles();
        this.Install("1.0.2", baseFiles, key);
        var nextRelease = Release.Make("1.0.3", Changed(baseFiles, "server/app.dll", "dll v2"), key);
        var hub = new Hub(nextRelease);
        var updater = this.Updater(hub, key);

        // 1) Initial check offers 1.0.3.
        var initial = await updater.StatusAsync(true, CancellationToken.None);
        Assert.That(initial.Available, Is.True);
        Assert.That(initial.Latest, Is.EqualTo("1.0.3"));
        Assert.That(updater.HasOffer, Is.True);
        Assert.That(updater.LastCheck.Kind, Is.EqualTo("offered"));

        // 2) Hub turns autoUpdates OFF: HTTP 200 { available: false, limits, featurePolicy }.
        hub.AutoUpdatesPaused = true;
        var paused = await updater.StatusAsync(true, CancellationToken.None);
        Assert.That(paused.Available, Is.False);
        Assert.That(paused.CheckFailed, Is.True, "nobody knows whether this is the latest version");
        Assert.That(paused.Latest, Is.Null);
        Assert.That(paused.Notes, Is.Null);
        Assert.That(paused.OfferProblem, Is.Null);
        Assert.That(paused.OfferSigned, Is.False);
        Assert.That(paused.AvailableBuild, Is.Null);
        Assert.That(paused.State, Is.EqualTo("idle"));
        Assert.That(updater.HasOffer, Is.False);
        Assert.That(updater.IsBusy, Is.False);
        Assert.That(updater.LastCheck.Kind, Is.EqualTo("paused"));
        Assert.That(updater.Start(() => Task.CompletedTask).Ok, Is.False);

        // 3) Stale offer problem (e.g. refused offer) is also cleared cleanly when hub pauses auto-updates.
        var forgedKey = TestKey.Create();
        var badHub = new Hub(Release.Make("1.0.3", Changed(baseFiles, "server/app.dll", "forged"), forgedKey));
        var badUpdater = this.Updater(badHub, key);
        var refused = await badUpdater.StatusAsync(true, CancellationToken.None);
        Assert.That(refused.OfferProblem, Is.Not.Null);
        badHub.AutoUpdatesPaused = true;
        var cleared = await badUpdater.StatusAsync(true, CancellationToken.None);
        Assert.That(cleared.Available, Is.False);
        Assert.That(cleared.OfferProblem, Is.Null);
        Assert.That(badUpdater.LastCheck.Kind, Is.EqualTo("paused"));

        // 4) Hub toggles autoUpdates back ON (available omitted with manifestVersion + files): resumes cleanly.
        hub.AutoUpdatesPaused = false;
        var resumed = await updater.StatusAsync(true, CancellationToken.None);
        Assert.That(resumed.Available, Is.True, resumed.OfferProblem);
        Assert.That(resumed.Latest, Is.EqualTo("1.0.3"));
        Assert.That(resumed.OfferSigned, Is.True);
        Assert.That(resumed.OfferProblem, Is.Null);
        Assert.That(updater.HasOffer, Is.True);
        Assert.That(updater.LastCheck.Kind, Is.EqualTo("offered"));
    }

    [Test]
    public async Task UpdaterStart_RefusedWhileBackupRestoreIsActive_Async()
    {
        var key = TestKey.Create();
        var baseFiles = BaseFiles();
        this.Install("1.0.2", baseFiles, key);
        var release = Release.Make("1.0.3", Changed(baseFiles, "server/app.dll", "dll v2"), key);
        var hub = new Hub(release)
        {
            Control = path => path == "/api/control/backup"
                ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("""{"backup":{"fileName":"before-update.zip"},"databaseDump":true}""") }
                : null,
        };
        var updater = this.Updater(hub, key);
        Assert.That((await updater.StatusAsync(true, CancellationToken.None)).Available, Is.True);

        // Compile a tiny pg_ctl/psql/pg_dump stub so GameLauncher.ExecuteBackupRestoreAsync deterministically pauses inside DatabaseRestoreLock + _restoreInProgressCount.
        var pgBin = Path.Combine(this._root, "postgres", "bin");
        var dbDir = Path.Combine(this._save, "database");
        var serverDir = Path.Combine(this._root, "server");
        Directory.CreateDirectory(pgBin);
        Directory.CreateDirectory(dbDir);
        Directory.CreateDirectory(serverDir);
        File.WriteAllText(Path.Combine(dbDir, "PG_VERSION"), "16\n");
        var insideRestoreFlag = Path.Combine(this._root, "inside-restore.flag");
        var releaseRestoreFlag = Path.Combine(this._root, "release-restore.flag");

        var csc = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.Windows),
            "Microsoft.NET",
            "Framework64",
            "v4.0.30319",
            "csc.exe");
        if (!OperatingSystem.IsWindows() || !File.Exists(csc))
        {
            Assert.Ignore("Windows csc.exe is required for stub compilation.");
        }
        void Compile(string exe, string src)
        {
            var srcFile = Path.Combine(pgBin, exe + ".cs");
            File.WriteAllText(srcFile, src);
            var psi = new ProcessStartInfo(csc) { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true };
            psi.ArgumentList.Add("/nologo");
            psi.ArgumentList.Add($"/out:{Path.Combine(pgBin, exe)}");
            psi.ArgumentList.Add(srcFile);
            using var p = Process.Start(psi)!;
            var so = p.StandardOutput.ReadToEnd();
            var se = p.StandardError.ReadToEnd();
            p.WaitForExit(30_000);
            Assert.That(p.ExitCode, Is.Zero, $"csc failed: {so}\n{se}");
        }

        Compile("pg_ctl.exe", "class P { static int Main(string[] a) { return 0; } }");
        Compile("pg_dump.exe", "using System; class P { static int Main(string[] a) { Console.WriteLine(\"-- snap\"); return 0; } }");
        Compile(
            "psql.exe",
            $$"""
            using System;
            using System.IO;
            using System.Threading;
            class P {
                static int Main(string[] args) {
                    if (!Array.Exists(args, a => a == "-c") && Array.Exists(args, a => a == "ON_ERROR_STOP=1")) {
                        File.WriteAllText(@"{{insideRestoreFlag}}", "HOLDING");
                        var deadline = DateTime.UtcNow.AddSeconds(15);
                        while (!File.Exists(@"{{releaseRestoreFlag}}") && DateTime.UtcNow < deadline) {
                            Thread.Sleep(25);
                        }
                        Console.In.ReadToEnd();
                        return 0;
                    }
                    string cmd = "";
                    for (int i = 0; i < args.Length - 1; i++) if (args[i] == "-c") cmd = args[i + 1];
                    if (cmd.IndexOf("datname", StringComparison.OrdinalIgnoreCase) >= 0) Console.WriteLine("hnmo");
                    else if (cmd.IndexOf("SELECT 1 FROM pg_database", StringComparison.OrdinalIgnoreCase) >= 0) Console.WriteLine("1");
                    return 0;
                }
            }
            """);

        var sqlPath = Path.Combine(this._save, "restore.sql");
        File.WriteAllText(sqlPath, "-- HNMO_DB_BEGIN hnmo\nSELECT 1;\n-- HNMO_DB_END hnmo\n");
        var backup = ControlOperations.CreateBackupZip(this._save, sqlPath);
        File.Delete(sqlPath);

        var dbPort = FreePort();
        using var pgListener = new TcpListener(IPAddress.Loopback, dbPort);
        pgListener.Start();
        var options = new LauncherOptions
        {
            Enabled = true,
            PostgresPath = pgBin,
            ServerPath = serverDir,
            SavePath = this._save,
            DatabasePort = dbPort,
            DatabasePassword = "test",
        };
        var launcher = new GameLauncher(options, Path.Combine(this._root, "web"), new NoopLifetime(), NullLogger<GameLauncher>.Instance);
        Directory.CreateDirectory(Path.Combine(this._root, "web"));

        var restoreTask = launcher.ExecuteBackupRestoreAsync(this._save, backup.FileName, InstallIdChoice.KeepThisFolder, allowDatabaseRestore: true);
        var waitStart = DateTime.UtcNow.AddSeconds(10);
        while (!File.Exists(insideRestoreFlag) && DateTime.UtcNow < waitStart)
        {
            await Task.Delay(25);
        }

        Assert.That(File.Exists(insideRestoreFlag), Is.True, "Restore did not enter paused psql stage in time");

        var stopped = false;
        try
        {
            var (ok, message) = updater.Start(() =>
            {
                stopped = true;
                return Task.CompletedTask;
            });

            Assert.That(ok, Is.False, $"Updater.Start must be refused while a backup restore is active (message: {message})");
            Assert.That(message, Does.Contain("restore").IgnoreCase);
            Assert.That(stopped, Is.False);
        }
        finally
        {
            File.WriteAllText(releaseRestoreFlag, "GO");
            await restoreTask;
        }

        // Once the restore completes and releases the gate, Updater.Start must no longer be refused by the restore gate.
        using var heldRunner = UpdateApplier.HoldRunnerLock(Path.Combine(this._save, "updates", "runner"));
        var (afterOk, afterMessage) = updater.Start(() => Task.CompletedTask);
        Assert.That(afterOk, Is.True, $"Updater.Start should be permitted once restore finishes ({afterMessage})");
        var waitDone = DateTime.UtcNow.AddSeconds(15);
        while ((await updater.StatusAsync(false, CancellationToken.None)).State is "downloading" or "installing" && DateTime.UtcNow < waitDone)
        {
            await Task.Delay(50);
        }
    }

    [Test]
    public async Task RestoreEndpoint_AndExecuteBackupRestore_RefusedWith409WhileUpdateIsInProgress_Async()
    {
        var key = TestKey.Create();
        var baseFiles = BaseFiles();
        this.Install("1.0.5", baseFiles, signer: null, target: "portable");
        var release = Release.Make("1.0.6", Changed(baseFiles, "HNMO.dll", "v2"), key, target: "portable", channel: null);

        var markerFile = Path.Combine(this._save, "hnmo-settings.json");
        File.WriteAllText(markerFile, "{\"WebPort\":8080}\n");
        var sqlPath = Path.Combine(this._save, "restore.sql");
        File.WriteAllText(sqlPath, "-- HNMO_DB_BEGIN hnmo\nSELECT 1;\n-- HNMO_DB_END hnmo\n");
        var backup = ControlOperations.CreateBackupZip(this._save, sqlPath);
        File.Delete(sqlPath);
        File.WriteAllText(markerFile, "{\"WebPort\":9090}\n");

        var hub = new Hub(release)
        {
            SendSigned = false,
            SendSignature = false,
            Control = path => path.EndsWith("/backup", StringComparison.Ordinal)
                ? new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(JsonSerializer.Serialize(new { fileName = backup.FileName }), Encoding.UTF8, "application/json"),
                }
                : null,
        };

        var downloadEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseDownload = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var factory = new BlockingDownloadFactory(hub, downloadEntered, releaseDownload.Task);

        var webDir = Path.Combine(this._root, "web");
        Directory.CreateDirectory(webDir);
        const string hostToken = "restore-update-gate-token";
        var options = new LauncherOptions
        {
            Enabled = false,
            SavePath = this._save,
            WebPort = FreePort(),
            AdminUrl = $"http://127.0.0.1:{FreePort()}",
            HostSetupToken = hostToken,
        };

        var builder = Microsoft.AspNetCore.Builder.WebApplication.CreateBuilder();
        Microsoft.Extensions.DependencyInjection.ServiceCollectionServiceExtensions.AddSingleton<IHttpClientFactory>(builder.Services, factory);
        Microsoft.AspNetCore.Hosting.HostingAbstractionsWebHostBuilderExtensions.UseUrls(builder.WebHost, "http://127.0.0.1:0");
        await using var app = builder.Build();
        var launcher = new GameLauncher(options, webDir, app.Lifetime, NullLogger<GameLauncher>.Instance);
        ControlEndpoints.Map(app, launcher, null, options, webDir, webDir, new HttpClient(), NullLogger.Instance);
        await app.StartAsync();

        try
        {
            var baseUrl = app.Urls.Single();
            using var client = new HttpClient { BaseAddress = new Uri(baseUrl) };
            client.DefaultRequestHeaders.Add(HostSetupSecret.HeaderName, hostToken);

            // 1. Check offer and start update, then pause inside /api/update-file while updater.IsBusy is true.
            using var checkResp = await client.GetAsync("/api/control/update?check");
            Assert.That((int)checkResp.StatusCode, Is.EqualTo(200), await checkResp.Content.ReadAsStringAsync());

            using var startResp = await client.PostAsync("/api/control/update", null);
            Assert.That((int)startResp.StatusCode, Is.EqualTo(200), await startResp.Content.ReadAsStringAsync());
            await downloadEntered.Task.WaitAsync(TimeSpan.FromSeconds(10));

            try
            {
                using var restoreReq = System.Net.Http.Json.HttpClientJsonExtensions.PostAsJsonAsync(
                    client,
                    "/api/control/restore",
                    new { FileName = backup.FileName, InstallId = "keepThisFolder" });
                using var restoreResp = await restoreReq;
                var restoreBody = await restoreResp.Content.ReadAsStringAsync();
                Assert.That((int)restoreResp.StatusCode, Is.EqualTo(409), $"POST /api/control/restore must return 409 while update is downloading/installing. Body: {restoreBody}");
                Assert.That(restoreBody, Does.Contain("restoreBlockedByUpdate"));

                var directOutcome = await launcher.ExecuteBackupRestoreAsync(
                    this._save,
                    backup.FileName,
                    InstallIdChoice.KeepThisFolder,
                    allowDatabaseRestore: false);
                Assert.That(directOutcome.Ok, Is.False, "ExecuteBackupRestoreAsync must refuse while update is active");
                Assert.That(directOutcome.StatusCode, Is.EqualTo(409));
                Assert.That(directOutcome.ErrorKey, Is.EqualTo("restoreBlockedByUpdate"));
                Assert.That(File.ReadAllText(markerFile), Does.Contain("9090"), "Live save files must remain untouched when restore is blocked by active update");
            }
            finally
            {
                releaseDownload.TrySetResult();
            }

            // Wait for updater download attempt to exit Busy state before testing runner lock alone.
            var deadline = DateTime.UtcNow.AddSeconds(15);
            while (DateTime.UtcNow < deadline)
            {
                using var statusResp = await client.GetAsync("/api/control/update");
                var statusJson = await statusResp.Content.ReadAsStringAsync();
                if (!statusJson.Contains("\"downloading\"", StringComparison.Ordinal) && !statusJson.Contains("\"installing\"", StringComparison.Ordinal))
                {
                    break;
                }

                await Task.Delay(50);
            }

            // 2. External installer runner lock active without pending save rollback -> restore MUST return 409 restoreBlockedByUpdate.
            var runnerDir = Path.Combine(this._save, "updates", "runner");
            Directory.CreateDirectory(runnerDir);
            using (var runnerLock = UpdateApplier.HoldRunnerLock(runnerDir))
            {
                Assert.That(runnerLock, Is.Not.Null);
                using var blockedResp = await System.Net.Http.Json.HttpClientJsonExtensions.PostAsJsonAsync(
                    client,
                    "/api/control/restore",
                    new { FileName = backup.FileName, InstallId = "keepThisFolder" });
                var blockedBody = await blockedResp.Content.ReadAsStringAsync();
                Assert.That((int)blockedResp.StatusCode, Is.EqualTo(409), $"POST /api/control/restore must return 409 while runner lock is held for forward update. Body: {blockedBody}");
                Assert.That(blockedBody, Does.Contain("restoreBlockedByUpdate"));

                // 3. Pending post-rollback save restore for that exact backup zip must stay allowed so rollback completes cleanly.
                var updateFolder = Path.Combine(this._save, "updates", "u-rollback");
                Directory.CreateDirectory(updateFolder);
                var plan = new UpdatePlan(
                    this._root,
                    "1.0.5",
                    "1.0.6",
                    Path.Combine(updateFolder, "staged"),
                    Path.Combine(updateFolder, "previous"),
                    [],
                    [],
                    backup.FileName,
                    options.WebPort,
                    0);
                File.WriteAllText(Path.Combine(updateFolder, "plan.json"), JsonSerializer.Serialize(plan));
                UpdateApplier.WriteVerifyMarker(updateFolder, UpdateApplier.VerifyMarker.For(plan, started: true) with { FilesBack = true, SaveBack = false });

                using var rollbackRestoreResp = await System.Net.Http.Json.HttpClientJsonExtensions.PostAsJsonAsync(
                    client,
                    "/api/control/restore",
                    new { FileName = backup.FileName, InstallId = "takeBackup" });
                var rollbackBody = await rollbackRestoreResp.Content.ReadAsStringAsync();
                Assert.That((int)rollbackRestoreResp.StatusCode, Is.EqualTo(200), $"Post-rollback save restore must stay allowed. Body: {rollbackBody}");
                Assert.That(File.ReadAllText(markerFile), Does.Contain("8080"));
            }
        }
        finally
        {
            await app.StopAsync();
        }
    }

    [Test]
    public async Task RollbackPendingSnapshotEndpoint_RefusedWith409WhileUpdateIsInProgress_Async()
    {
        var key = TestKey.Create();
        var baseFiles = BaseFiles();
        this.Install("1.0.5", baseFiles, signer: null, target: "portable");
        var release = Release.Make("1.0.6", Changed(baseFiles, "HNMO.dll", "v2"), key, target: "portable", channel: null);

        var runDir = ControlOperations.CreateRestoreSnapshotRunDirectory(this._save, out var snapshotId);
        ControlOperations.WriteRestoreSnapshotManifest(runDir, new RestoreSnapshotManifest
        {
            RunId = snapshotId,
            State = "failed-rollback",
            CreatedUtc = DateTimeOffset.UtcNow,
            HasSaveFiles = false,
            Databases = ["hnmo"],
            PreExistingDatabases = ["hnmo"],
            TargetDatabases = ["hnmo"],
        });

        var sqlPath = Path.Combine(this._save, "restore.sql");
        File.WriteAllText(sqlPath, "-- HNMO_DB_BEGIN hnmo\nSELECT 1;\n-- HNMO_DB_END hnmo\n");
        var backup = ControlOperations.CreateBackupZip(this._save, sqlPath);
        File.Delete(sqlPath);

        var hub = new Hub(release)
        {
            SendSigned = false,
            SendSignature = false,
            Control = path => path.EndsWith("/backup", StringComparison.Ordinal)
                ? new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(JsonSerializer.Serialize(new { fileName = backup.FileName }), Encoding.UTF8, "application/json"),
                }
                : null,
        };

        var downloadEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseDownload = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var factory = new BlockingDownloadFactory(hub, downloadEntered, releaseDownload.Task);

        var webDir = Path.Combine(this._root, "web");
        Directory.CreateDirectory(webDir);
        const string hostToken = "snapshot-update-gate-token";
        var options = new LauncherOptions
        {
            Enabled = false,
            SavePath = this._save,
            WebPort = FreePort(),
            AdminUrl = $"http://127.0.0.1:{FreePort()}",
            HostSetupToken = hostToken,
        };

        var builder = Microsoft.AspNetCore.Builder.WebApplication.CreateBuilder();
        Microsoft.Extensions.DependencyInjection.ServiceCollectionServiceExtensions.AddSingleton<IHttpClientFactory>(builder.Services, factory);
        Microsoft.AspNetCore.Hosting.HostingAbstractionsWebHostBuilderExtensions.UseUrls(builder.WebHost, "http://127.0.0.1:0");
        await using var app = builder.Build();
        var launcher = new GameLauncher(options, webDir, app.Lifetime, NullLogger<GameLauncher>.Instance);
        ControlEndpoints.Map(app, launcher, null, options, webDir, webDir, new HttpClient(), NullLogger.Instance);
        await app.StartAsync();

        try
        {
            var baseUrl = app.Urls.Single();
            using var client = new HttpClient { BaseAddress = new Uri(baseUrl) };
            client.DefaultRequestHeaders.Add(HostSetupSecret.HeaderName, hostToken);

            // 1. Snapshot rollback refused with 409 restoreBlockedByUpdate while updater.IsBusy is true.
            using var checkResp = await client.GetAsync("/api/control/update?check");
            Assert.That((int)checkResp.StatusCode, Is.EqualTo(200));
            using var startResp = await client.PostAsync("/api/control/update", null);
            Assert.That((int)startResp.StatusCode, Is.EqualTo(200));
            await downloadEntered.Task.WaitAsync(TimeSpan.FromSeconds(10));

            try
            {
                using var busyResp = await System.Net.Http.Json.HttpClientJsonExtensions.PostAsJsonAsync(
                    client,
                    "/api/control/restore-snapshots/rollback",
                    new { SnapshotId = snapshotId });
                var busyBody = await busyResp.Content.ReadAsStringAsync();
                Assert.That((int)busyResp.StatusCode, Is.EqualTo(409), $"POST /api/control/restore-snapshots/rollback must return 409 while update is downloading/installing. Body: {busyBody}");
                Assert.That(busyBody, Does.Contain("restoreBlockedByUpdate"));

                var directOutcome = await launcher.RollbackPendingSnapshotAsync(this._save, snapshotId, allowDatabaseRestore: false);
                Assert.That(directOutcome.Ok, Is.False);
                Assert.That(directOutcome.StatusCode, Is.EqualTo(409));
                Assert.That(directOutcome.ErrorKey, Is.EqualTo("restoreBlockedByUpdate"));
                Assert.That(Directory.Exists(runDir), Is.True, "Blocked snapshot rollback must preserve snapshot on disk");
            }
            finally
            {
                releaseDownload.TrySetResult();
            }

            var deadline = DateTime.UtcNow.AddSeconds(15);
            while (DateTime.UtcNow < deadline)
            {
                using var statusResp = await client.GetAsync("/api/control/update");
                var statusJson = await statusResp.Content.ReadAsStringAsync();
                if (!statusJson.Contains("\"downloading\"", StringComparison.Ordinal) && !statusJson.Contains("\"installing\"", StringComparison.Ordinal))
                {
                    break;
                }

                await Task.Delay(50);
            }

            // 2. Snapshot rollback STILL refused with 409 restoreBlockedByUpdate while IsForwardUpdateActive is true (even if a post-rollback save zip is pending for /restore).
            var runnerDir = Path.Combine(this._save, "updates", "runner");
            Directory.CreateDirectory(runnerDir);
            using var runnerLock = UpdateApplier.HoldRunnerLock(runnerDir);
            Assert.That(runnerLock, Is.Not.Null);
            Assert.That(UpdateApplier.IsForwardUpdateActive(this._root, null), Is.True);

            using var forwardLockedResp = await System.Net.Http.Json.HttpClientJsonExtensions.PostAsJsonAsync(
                client,
                "/api/control/restore-snapshots/rollback",
                new { SnapshotId = snapshotId });
            var forwardBody = await forwardLockedResp.Content.ReadAsStringAsync();
            Assert.That((int)forwardLockedResp.StatusCode, Is.EqualTo(409), $"POST /api/control/restore-snapshots/rollback must return 409 while forward runner lock is active. Body: {forwardBody}");
            Assert.That(forwardBody, Does.Contain("restoreBlockedByUpdate"));
        }
        finally
        {
            await app.StopAsync();
        }
    }

    [Test]
    public void IsForwardUpdateActive_HandlesPendingBackupExceptionsAndCorruptStateCleanly()
    {
        this.Install("1.0.5", BaseFiles(), signer: null, target: "portable");
        var runnerDir = Path.Combine(this._save, "updates", "runner");
        Directory.CreateDirectory(runnerDir);

        // Corrupt sibling update folders must NOT throw or hide a genuine pending post-rollback backup zip.
        var corruptDir = Path.Combine(this._save, "updates", "000-corrupt");
        Directory.CreateDirectory(corruptDir);
        File.WriteAllText(Path.Combine(corruptDir, UpdateApplier.VerifyFileName), "{not-valid-json");
        File.WriteAllText(Path.Combine(corruptDir, "plan.json"), "{also-corrupt");

        var uRollback = Path.Combine(this._save, "updates", "u-rollback");
        Directory.CreateDirectory(uRollback);
        var pendingZip = "before-1.0.6.zip";
        var plan = new UpdatePlan(
            this._root,
            "1.0.5",
            "1.0.6",
            Path.Combine(uRollback, "staged"),
            Path.Combine(uRollback, "previous"),
            [],
            [],
            pendingZip,
            8080,
            0);
        File.WriteAllText(Path.Combine(uRollback, "plan.json"), JsonSerializer.Serialize(plan));
        UpdateApplier.WriteVerifyMarker(uRollback, UpdateApplier.VerifyMarker.For(plan, started: true) with { FilesBack = true, SaveBack = false });

        using var runnerLock = UpdateApplier.HoldRunnerLock(runnerDir);
        Assert.That(runnerLock, Is.Not.Null);
        Assert.That(UpdateApplier.IsSaveRestorePending(this._root), Is.EqualTo(pendingZip));

        // Exception ONLY applies to the matching pending backup zip: null, unrelated zip, and invalid path chars stay blocked without throwing.
        Assert.That(UpdateApplier.IsForwardUpdateActive(this._root, null), Is.True);
        Assert.That(UpdateApplier.IsForwardUpdateActive(this._root, "different-backup.zip"), Is.True);
        Assert.That(UpdateApplier.IsForwardUpdateActive(this._root, "bad\0zip.zip"), Is.True);
        Assert.That(UpdateApplier.IsForwardUpdateActive(this._root, pendingZip), Is.False, "Matching pending rollback zip must be exempted cleanly");
        Assert.That(UpdateApplier.IsForwardUpdateActive(this._root, $"save/backups/{pendingZip}"), Is.False, "Qualified pending backup path resolving to matching zip name must be exempted cleanly");
    }

    private sealed class BlockingDownloadFactory(Hub hub, TaskCompletionSource entered, Task release) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(new BlockingDownloadHandler(hub, entered, release), disposeHandler: true);
    }

    private sealed class BlockingDownloadHandler(Hub hub, TaskCompletionSource entered, Task release) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var path = request.RequestUri?.AbsolutePath ?? string.Empty;
            if (!path.StartsWith("/api/update", StringComparison.Ordinal) && !path.StartsWith("/api/control/", StringComparison.Ordinal))
            {
                return new HttpResponseMessage(HttpStatusCode.NotFound) { RequestMessage = request };
            }

            if (path.StartsWith("/api/update-file", StringComparison.Ordinal))
            {
                entered.TrySetResult();
                await release.WaitAsync(cancellationToken).ConfigureAwait(false);
            }

            var response = hub.Answer(request);
            response.RequestMessage = request;
            return response;
        }
    }

    private sealed class NoopLifetime : Microsoft.Extensions.Hosting.IHostApplicationLifetime
    {
        public CancellationToken ApplicationStarted => CancellationToken.None;
        public CancellationToken ApplicationStopping => CancellationToken.None;
        public CancellationToken ApplicationStopped => CancellationToken.None;
        public void StopApplication() { }
    }

    private sealed class CrossOriginStorageFactory(Hub hub, List<HttpRequestMessage> storageRequests, Release release) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(new CrossOriginHandler(hub, storageRequests, release), disposeHandler: true);
    }

    private sealed class CrossOriginHandler(Hub hub, List<HttpRequestMessage> storageRequests, Release release) : HttpMessageHandler
    {
        private readonly Dictionary<string, byte[]> _byHash = release.Contents.ToDictionary(
            kvp => Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(kvp.Value)),
            kvp => kvp.Value,
            StringComparer.OrdinalIgnoreCase);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.RequestUri?.Host == "download.hnmo.au")
            {
                storageRequests.Add(request);
                var sha = request.RequestUri.AbsolutePath.Split('/').Last();
                var bytes = this._byHash[sha];
                var resp = new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(bytes) };
                resp.RequestMessage = request;
                return resp;
            }

            if (request.RequestUri?.AbsolutePath == "/api/update-check")
            {
                var orig = hub.Answer(request);
                var json = System.Text.Json.Nodes.JsonNode.Parse(await orig.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false))!.AsObject();
                json["downloadBase"] = "https://download.hnmo.au/files";
                var replaced = new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json.ToJsonString()) };
                replaced.RequestMessage = request;
                return replaced;
            }

            var response = hub.Answer(request);
            response.RequestMessage = request;
            return response;
        }
    }

    private sealed class StubFactory(Hub hub) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(new Handler(hub), disposeHandler: true);
    }

    /// <summary>The hub check from the stub; downloads through a real HTTP client with the normal certificate check.</summary>
    private sealed class RealDownloadsFactory(Hub hub) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => name == HnmoUpdater.DownloadClientName
            ? new HttpClient(new SocketsHttpHandler { AllowAutoRedirect = false })
            : new HttpClient(new Handler(hub), disposeHandler: true);
    }

    private sealed class Handler(Hub hub) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var response = hub.Answer(request);
            response.RequestMessage = request;
            return Task.FromResult(response);
        }
    }

    /// <summary>A TLS server on this computer with a self-signed certificate no client trusts.</summary>
    private sealed class SelfSignedHttps : IDisposable
    {
        private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
        private readonly X509Certificate2 _certificate;
        private readonly CancellationTokenSource _stop = new();
        private int _handshakes;

        public SelfSignedHttps()
        {
            using var keyPair = ECDsa.Create(ECCurve.NamedCurves.nistP256);
            var request = new CertificateRequest("CN=127.0.0.1", keyPair, HashAlgorithmName.SHA256);
            using var ephemeral = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1));
            this._certificate = X509CertificateLoader.LoadPkcs12(ephemeral.Export(X509ContentType.Pfx), null);
            this._listener.Start();
            _ = Task.Run(this.AcceptAsync);
        }

        public int Port => ((IPEndPoint)this._listener.LocalEndpoint).Port;

        public int Handshakes => Volatile.Read(ref this._handshakes);

        public void Dispose()
        {
            this._stop.Cancel();
            this._listener.Stop();
            this._certificate.Dispose();
        }

        private async Task AcceptAsync()
        {
            while (!this._stop.IsCancellationRequested)
            {
                try
                {
                    using var client = await this._listener.AcceptTcpClientAsync(this._stop.Token);
                    Interlocked.Increment(ref this._handshakes);
                    using var ssl = new SslStream(client.GetStream());
                    await ssl.AuthenticateAsServerAsync(this._certificate);
                }
                catch (Exception)
                {
                    // the client refuses the certificate: expected
                }
            }
        }
    }
}
