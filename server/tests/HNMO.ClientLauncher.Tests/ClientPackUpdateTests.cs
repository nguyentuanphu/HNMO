// <copyright file="ClientPackUpdateTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ClientLauncher.Tests;

using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using Org.BouncyCastle.Crypto;
using ClientPacks = HNMO.ClientLauncher.Core.ClientPacks;

/// <summary>
/// The data of the game in several packs: no pack is used which isn't the one of the release, an update fetches only the
/// packs which changed, also out of the archive of the download site, and nothing that arrived is fetched twice.
/// </summary>
[TestFixture]
public sealed class ClientPackUpdateTests
{
    private const string HubUrl = "https://hub.test/latest.json";
    private const string ServerUrl = "https://srv.test";

    /// <summary>The last file of the archive. Its end is read with the directory, which mustn't count as a download of a pack.</summary>
    private const string Licences = "licences.txt";

    private AsymmetricCipherKeyPair _keys = null!;
    private byte[] _publicKey = null!;
    private string _dir = null!;

    /// <summary>Creates the signing key and an empty folder.</summary>
    [SetUp]
    public void SetUp()
    {
        (this._keys, this._publicKey) = ClientUpdaterHardeningTests.GenerateTestEd25519KeyPair();
        this._dir = Path.Combine(Path.GetTempPath(), $"hnmo-packs-{Guid.NewGuid():N}");
        Directory.CreateDirectory(this._dir);
    }

    /// <summary>Removes the folder.</summary>
    [TearDown]
    public void TearDown()
    {
        ClientUpdateTransactionStore.AvailableFreeSpaceProviderForTests = null;
        ClientUpdateTransactionStore.FaultInjectionForTests = null;
        Directory.Delete(this._dir, recursive: true);
    }

    /// <summary>Every pack is refused if it is missing, changed, or another one, with and without the list of all files.</summary>
    [Test]
    public void APackWhichIsNotTheOneOfTheReleaseIsRefusedAndNamed([Values] bool withList)
    {
        var release = this.BuildRelease("1.1.0");
        Install(this._dir, release);
        if (!withList)
        {
            File.Delete(this.InClient("Data/hnmo.client.integrity.json"));
            File.Delete(this.InClient("Data/hnmo.client.integrity.json.sig"));
        }

        Assert.That(this.Verify().IsValid, Is.True, this.Verify().Message);
        foreach (var name in ClientPacks.Names)
        {
            var file = "Data/" + name;
            var good = release[file];

            File.Delete(this.InClient(file));
            this.AssertRefused(file);

            // The content only: size, header and index are right.
            var changed = (byte[])good.Clone();
            changed[24] ^= 0xFF;
            File.WriteAllBytes(this.InClient(file), changed);
            this.AssertRefused(file);

            File.WriteAllBytes(this.InClient(file), release[name == "hnmo-map.pak" ? "Data/hnmo-sound.pak" : "Data/hnmo-map.pak"]);
            this.AssertRefused(file);
            File.WriteAllBytes(this.InClient(file), good);
        }

        Assert.That(this.Verify().IsValid, Is.True);
    }

    /// <summary>Two damaged packs are both named, so that the player sees what is repaired.</summary>
    [Test]
    public void EveryDamagedPackIsNamed()
    {
        Install(this._dir, this.BuildRelease("1.1.0"));
        File.WriteAllText(this.InClient("Data/hnmo.pak"), "broken");
        File.WriteAllText(this.InClient("Data/hnmo-sound.pak"), "broken");
        this.AssertRefused("Data/hnmo.pak", "Data/hnmo-sound.pak");
    }

    /// <summary>Signed files of two releases don't make a client: neither a single pack, nor all packs with their manifest.</summary>
    [Test]
    public void FilesOfTwoReleasesAreRefused()
    {
        var older = this.BuildRelease("1.1.0");
        var newer = this.BuildRelease("1.1.1", new() { ["hnmo-map.pak"] = "other maps" });
        Install(this._dir, newer);
        File.WriteAllBytes(this.InClient("Data/hnmo-map.pak"), older["Data/hnmo-map.pak"]);
        this.AssertRefused("Data/hnmo-map.pak");

        foreach (var file in new[] { "Data/hnmo.pak.manifest.json", "Data/hnmo.pak.manifest.json.sig" })
        {
            File.WriteAllBytes(this.InClient(file), older[file]);
        }

        this.AssertRefused("Data/hnmo-map.pak");
    }

    /// <summary>The signed manifest of 1.0.9 names one pack; its data is not the one of this launcher.</summary>
    [Test]
    public void TheManifestOfTheSinglePackIsRefused()
    {
        var release = this.BuildRelease("1.1.0");
        Install(this._dir, release);
        var old = BuildSinglePackManifest(release["Data/hnmo.pak"]);
        File.WriteAllBytes(this.InClient("Data/hnmo.pak.manifest.json"), old);
        File.WriteAllBytes(this.InClient("Data/hnmo.pak.manifest.json.sig"), this.Sign(old, PakRepairAndUpdater.PakSignDomain));
        this.AssertRefused("Data/hnmo.pak.manifest.json");
    }

    /// <summary>1.0.9 with its one pack becomes the packs of this release, from a server and from the download site.</summary>
    [Test]
    public async Task AnInstallationWithOnePackIsUpdatedAsync([Values] bool fromHub, [Values] bool ranges)
    {
        this.InstallSinglePackClient();
        var release = this.BuildRelease("1.1.0");
        using var site = fromHub ? this.CreateHub(release, "1.1.0") : this.CreateServer(release, "1.1.0");
        site.SendsRanges = ranges;
        var result = await this.UpdateAsync(site, fromHub).ConfigureAwait(false);
        Assert.That(result.Outcome, Is.EqualTo(ClientUpdateOutcome.Updated), result.Message);
        this.AssertInstalled(release, "1.1.0");

        // Nothing of the old pack is left behind.
        Assert.That(Directory.GetFiles(this._dir, "*.pak", SearchOption.AllDirectories).Select(Path.GetFileName), Is.EquivalentTo(ClientPacks.Names));
    }

    /// <summary>With a full disk, or if the power goes off between two files, the old game is there as it was.</summary>
    [Test]
    public async Task AFailedFirstUpdateLeavesTheOldGameAsync([Values] bool fullDisk)
    {
        this.InstallSinglePackClient();
        var before = Snapshot(this._dir);
        using var site = this.CreateServer(this.BuildRelease("1.1.0"), "1.1.0");
        if (fullDisk)
        {
            ClientUpdateTransactionStore.AvailableFreeSpaceProviderForTests = _ => 1024;
        }
        else
        {
            ClientUpdateTransactionStore.FaultInjectionForTests = (checkpoint, _) =>
            {
                if (checkpoint == ClientUpdateCheckpoint.MidApplyAfterFirstMove)
                {
                    throw new IOException("stopped");
                }
            };
        }

        var result = await this.UpdateAsync(site, fromHub: false).ConfigureAwait(false);
        Assert.That(result.Outcome, Is.EqualTo(ClientUpdateOutcome.Failed));
        Assert.That(Snapshot(this._dir), Is.EqualTo(before));

        // Once there is room, the next attempt succeeds.
        ClientUpdateTransactionStore.AvailableFreeSpaceProviderForTests = null;
        ClientUpdateTransactionStore.FaultInjectionForTests = null;
        result = await this.UpdateAsync(site, fromHub: false).ConfigureAwait(false);
        Assert.That(result.Outcome, Is.EqualTo(ClientUpdateOutcome.Updated), result.Message);
        Assert.That(this.Verify().IsValid, Is.True);
    }

    /// <summary>A change of the texts downloads the pack with the texts and the manifests, not the other packs.</summary>
    [Test]
    public async Task OnlyTheChangedPackIsDownloadedAsync([Values] bool fromHub)
    {
        Install(this._dir, this.BuildRelease("1.1.0"));
        var release = this.BuildRelease("1.1.1", new() { ["hnmo.pak"] = "other texts" });
        using var site = fromHub ? this.CreateHub(release, "1.1.1") : this.CreateServer(release, "1.1.1");
        var result = await this.UpdateAsync(site, fromHub).ConfigureAwait(false);
        Assert.That(result.Outcome, Is.EqualTo(ClientUpdateOutcome.Updated), result.Message);
        this.AssertInstalled(release, "1.1.1");
        Assert.That(result.FilesUpdated, Is.EqualTo(5), "hnmo.pak, its manifest, the list of all files and two signatures");
        Assert.That(
            site.SentOf.Where(file => file.Key.EndsWith(".pak", StringComparison.Ordinal) && file.Value > 0).Select(file => file.Key),
            Is.EqualTo(new[] { "Data/hnmo.pak" }));
        Assert.That(site.SentOf["Data/hnmo.pak"], Is.EqualTo(site.SizeOf("Data/hnmo.pak")));
    }

    /// <summary>A repair fetches the damaged pack only.</summary>
    [Test]
    public async Task ARepairFetchesTheDamagedPackOnlyAsync([Values] bool fromHub)
    {
        var release = this.BuildRelease("1.1.0");
        Install(this._dir, release);
        File.WriteAllText(this.InClient("Data/hnmo-monster.pak"), "broken");
        using var site = fromHub ? this.CreateHub(release, "1.1.0") : this.CreateServer(release, "1.1.0");
        using var http = new HttpClient(site, disposeHandler: false);
        var result = await PakRepairAndUpdater.RepairAndVerifyAsync(
            http, fromHub ? null : ServerUrl, fromHub ? HubUrl : null, this._dir, "en", trustedPublicKeysPem: [this._publicKey]).ConfigureAwait(false);
        Assert.That(result.IsValid, Is.True, result.Message);
        Assert.That(result.FilesRepaired, Is.EqualTo(1));
        this.AssertInstalled(release, "1.1.0");
    }

    /// <summary>Without signed proof for each single file, the whole archive is downloaded, whose hash is signed.</summary>
    [TestCase("no ranges")]
    [TestCase("no list")]
    [TestCase("list with a wrong signature")]
    [TestCase("list of another version")]
    [TestCase("a file which the list doesn't name")]
    public async Task TheWholeArchiveIsUsedIfSingleFilesCannotBeTrustedAsync(string reason)
    {
        Install(this._dir, this.BuildRelease("1.1.0"));
        var release = this.BuildRelease(reason == "list of another version" ? "1.1.2" : "1.1.1", new() { ["hnmo.pak"] = "other texts" });
        switch (reason)
        {
            case "no list":
                release.Remove("Data/hnmo.client.integrity.json");
                break;
            case "list with a wrong signature":
                release["Data/hnmo.client.integrity.json.sig"] = this.Sign(release["Data/hnmo.client.integrity.json"], PakRepairAndUpdater.PakSignDomain);
                break;
            case "a file which the list doesn't name":
                release["extra.txt"] = "extra"u8.ToArray();
                break;
        }

        using var site = this.CreateHub(release, "1.1.1");
        site.SendsRanges = reason != "no ranges";
        var result = await this.UpdateAsync(site, fromHub: true).ConfigureAwait(false);
        Assert.That(result.Outcome, Is.EqualTo(ClientUpdateOutcome.Updated), result.Message);
        Assert.That(site.SentOfArchive, Is.GreaterThanOrEqualTo(site.ArchiveSize));
        Assert.That(File.ReadAllBytes(this.InClient("Data/hnmo.pak")), Is.EqualTo(release["Data/hnmo.pak"]));
    }

    /// <summary>A file whose content in the archive isn't the signed one never reaches the game.</summary>
    [Test]
    public async Task AChangedFileInTheArchiveIsRefusedAsync()
    {
        Install(this._dir, this.BuildRelease("1.1.0"));
        var before = Snapshot(this._dir);
        var release = this.BuildRelease("1.1.1", new() { ["hnmo.pak"] = "other texts" });
        release["Data/hnmo.pak"] = TestClientPacks.BuildPack("OTHER texts"u8.ToArray());
        using var site = this.CreateHub(release, "1.1.1");
        var result = await this.UpdateAsync(site, fromHub: true).ConfigureAwait(false);
        Assert.That(result.Outcome, Is.EqualTo(ClientUpdateOutcome.Failed));
        Assert.That(Snapshot(this._dir), Is.EqualTo(before));
    }

    /// <summary>After a broken connection, what has arrived stays, and the next attempt fetches only the rest.</summary>
    [Test]
    public async Task ABrokenDownloadGoesOnWhereItStoppedAsync([Values] bool fromHub)
    {
        this.InstallSinglePackClient();
        var release = this.BuildRelease("1.1.0");
        using var site = fromHub ? this.CreateHub(release, "1.1.0") : this.CreateServer(release, "1.1.0");

        // The connection ends in the middle of the sound, which is neither the first nor the last pack.
        site.BreakIn = "Data/hnmo-sound.pak";
        var result = await this.UpdateAsync(site, fromHub).ConfigureAwait(false);
        Assert.That(result.Outcome, Is.EqualTo(ClientUpdateOutcome.Failed));
        Assert.That(File.ReadAllText(this.InClient("version.txt")), Is.EqualTo("1.0.9"));
        var sentBefore = site.SentOf.ToDictionary();

        site.BreakIn = null;
        result = await this.UpdateAsync(site, fromHub).ConfigureAwait(false);
        Assert.That(result.Outcome, Is.EqualTo(ClientUpdateOutcome.Updated), result.Message);
        this.AssertInstalled(release, "1.1.0");
        foreach (var name in new[] { "hnmo.pak", "hnmo-monster.pak", "hnmo-character.pak", "hnmo-map.pak" }.Where(name => sentBefore.ContainsKey("Data/" + name)))
        {
            Assert.That(site.SentOf["Data/" + name], Is.EqualTo(sentBefore["Data/" + name]), name + " was downloaded twice");
        }

        Assert.That(site.SentOf["Data/hnmo-sound.pak"], Is.EqualTo(site.SizeOf("Data/hnmo-sound.pak")), "only the rest of the sound");
    }

    /// <summary>The same if the computer went off: the next start cleans up, but keeps the finished packs.</summary>
    [Test]
    public async Task FinishedPacksSurviveAPowerCutAsync([Values] bool fromHub)
    {
        this.InstallSinglePackClient();
        var release = this.BuildRelease("1.1.0");
        using var site = fromHub ? this.CreateHub(release, "1.1.0") : this.CreateServer(release, "1.1.0");

        // The state on the disk in the moment after the last download: copied away, and put back afterwards.
        var copy = this._dir + "-copy";
        try
        {
            ClientUpdateTransactionStore.FaultInjectionForTests = (checkpoint, _) =>
            {
                if (checkpoint == ClientUpdateCheckpoint.AfterDownload)
                {
                    CopyFolder(this._dir, copy);
                    throw new IOException("stopped");
                }
            };
            _ = await this.UpdateAsync(site, fromHub).ConfigureAwait(false);
            ClientUpdateTransactionStore.FaultInjectionForTests = null;
            Directory.Delete(this._dir, recursive: true);
            CopyFolder(copy, this._dir);
            var journal = ClientUpdateTransactionStore.TryReadJournal(this._dir);
            Assert.That(journal?.State, Is.EqualTo(ClientUpdateState.Downloading));
        }
        finally
        {
            Directory.Delete(copy, recursive: true);
        }

        var recovery = ClientUpdateTransactionStore.RecoverOnStartup(this._dir);
        Assert.That(recovery.RecoveryRequired, Is.False);
        var sentBefore = site.SentOf.ToDictionary();
        var result = await this.UpdateAsync(site, fromHub).ConfigureAwait(false);
        Assert.That(result.Outcome, Is.EqualTo(ClientUpdateOutcome.Updated), result.Message);
        this.AssertInstalled(release, "1.1.0");
        foreach (var name in ClientPacks.Names)
        {
            Assert.That(site.SentOf["Data/" + name], Is.EqualTo(sentBefore["Data/" + name]), name + " was downloaded twice");
        }

        Assert.That(Directory.GetFiles(this._dir, "*.resume", SearchOption.AllDirectories), Is.Empty);
    }

    private static byte[] BuildSinglePackManifest(byte[] pack)
    {
        using var manifest = JsonDocument.Parse(TestClientPacks.BuildManifest(pack));
        return JsonSerializer.SerializeToUtf8Bytes(manifest.RootElement.EnumerateObject().Where(field => field.Name != "packs").ToDictionary(field => field.Name, field => field.Value));
    }

    private static void Install(string dir, IReadOnlyDictionary<string, byte[]> files)
    {
        foreach (var (path, content) in files)
        {
            var target = Path.Combine(dir, path);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.WriteAllBytes(target, content);
        }
    }

    private static Dictionary<string, string> Snapshot(string dir) =>
        Directory.GetFiles(dir, "*", SearchOption.AllDirectories)
            .Select(path => (Name: Path.GetRelativePath(dir, path), Path: path))
            .Where(file => !file.Name.StartsWith(".hnmo-update", StringComparison.Ordinal))
            .ToDictionary(file => file.Name, file => Hash(File.ReadAllBytes(file.Path)));

    private static void CopyFolder(string from, string to)
    {
        foreach (var file in Directory.GetFiles(from, "*", SearchOption.AllDirectories))
        {
            if (Path.GetFileName(file).EndsWith(".lock", StringComparison.Ordinal))
            {
                continue;
            }

            var target = Path.Combine(to, Path.GetRelativePath(from, file));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target);
        }
    }

    private static string Hash(byte[] content) => Convert.ToHexString(SHA256.HashData(content)).ToLowerInvariant();

    private string InClient(string path) => Path.Combine(this._dir, path);

    private byte[] Sign(byte[] content, string? domain) => ClientUpdaterHardeningTests.SignJsonDetached(this._keys, this._publicKey, content, domain);

    private PakVerifyResult Verify() => PakRepairAndUpdater.VerifyLocalFiles(this._dir, new[] { this._publicKey }, "en");

    private void AssertRefused(params string[] files)
    {
        var check = this.Verify();
        Assert.That(check.IsValid, Is.False, string.Join(", ", files));
        Assert.That(check.MissingOrCorruptFiles.Select(file => file.Replace('\\', '/')), Is.EqualTo(files));
    }

    private void AssertInstalled(IReadOnlyDictionary<string, byte[]> release, string version)
    {
        var check = this.Verify();
        Assert.That(check.IsValid, Is.True, check.Message);
        foreach (var (path, content) in release)
        {
            Assert.That(File.ReadAllBytes(this.InClient(path)), Is.EqualTo(content), path);
        }

        Assert.That(ClientHostUpdater.ReadLocalVersion(this._dir), Is.EqualTo(version));
    }

    /// <summary>Builds the files of a release; packs without an own content are the same in every release.</summary>
    private Dictionary<string, byte[]> BuildRelease(string version, Dictionary<string, string>? contents = null)
    {
        var packs = ClientPacks.Names.ToDictionary(
            name => name,
            name =>
            {
                // Like the real packs, nothing that an archive could make smaller.
                var payload = new byte[20_000];
                new Random(StringComparer.Ordinal.GetHashCode(name)).NextBytes(payload);
                Encoding.UTF8.GetBytes(contents?.GetValueOrDefault(name) ?? name).CopyTo(payload, 0);
                return TestClientPacks.BuildPack(payload);
            });
        var manifest = TestClientPacks.BuildManifest(packs);
        var files = new Dictionary<string, byte[]>
        {
            ["HNMO.exe"] = "launcher"u8.ToArray(),
            ["game/HNMO-game.exe"] = "game"u8.ToArray(),
            ["version.txt"] = Encoding.UTF8.GetBytes(version),
            [Licences] = [.. Enumerable.Range(0, 80_000).Select(i => (byte)((i * 7919) >> 4))],
        };
        foreach (var (name, content) in packs)
        {
            files["Data/" + name] = content;
        }

        files["Data/hnmo.pak.manifest.json"] = manifest;
        files["Data/hnmo.pak.manifest.json.sig"] = this.Sign(manifest, PakRepairAndUpdater.PakSignDomain);
        var list = JsonSerializer.SerializeToUtf8Bytes(new
        {
            schemaVersion = 1,
            artifactType = "hnmo-desktop-client-integrity",
            version,
            files = files.Select(file => new { path = file.Key, sha256 = Hash(file.Value) }).ToArray(),
        });
        files["Data/hnmo.client.integrity.json"] = list;
        files["Data/hnmo.client.integrity.json.sig"] = this.Sign(list, "HNMO-CLIENT-INTEGRITY-V1\n");
        return files;
    }

    private void InstallSinglePackClient()
    {
        var pack = TestClientPacks.BuildPack(Encoding.UTF8.GetBytes(new string('o', 50_000)));
        var manifest = BuildSinglePackManifest(pack);
        Install(this._dir, new Dictionary<string, byte[]>
        {
            ["HNMO.exe"] = "old launcher"u8.ToArray(),
            ["game/HNMO-game.exe"] = "old game"u8.ToArray(),
            ["version.txt"] = "1.0.9"u8.ToArray(),
            ["Data/hnmo.pak"] = pack,
            ["Data/hnmo.pak.manifest.json"] = manifest,
            ["Data/hnmo.pak.manifest.json.sig"] = this.Sign(manifest, PakRepairAndUpdater.PakSignDomain),
        });
    }

    private async Task<ClientUpdateExecutionResult> UpdateAsync(Site site, bool fromHub)
    {
        using var http = new HttpClient(site, disposeHandler: false);
        return await PakRepairAndUpdater.ExecuteUpdateAsync(
            http, fromHub ? null : ServerUrl, fromHub ? HubUrl : null, this._dir, "en", progress: null, allowRunnerHandoff: false, relaunchArgs: null, relaunchServerKey: null, relaunchSeason: null, trustedPublicKeysPem: [this._publicKey]).ConfigureAwait(false);
    }

    private Site CreateServer(IReadOnlyDictionary<string, byte[]> release, string version)
    {
        var manifest = JsonSerializer.SerializeToUtf8Bytes(new
        {
            version,
            files = release.Where(file => file.Key != "version.txt").Select(file => new { path = file.Key, sha256 = Hash(file.Value), size = file.Value.LongLength }).ToArray(),
        });
        var site = new Site();
        site.Files["/api/client-update/manifest.json"] = manifest;
        site.Files["/api/client-update/manifest.json.sig"] = this.Sign(manifest, null);
        foreach (var (path, content) in release)
        {
            site.Files["/api/client-update/files/" + path] = content;
        }

        return site;
    }

    private Site CreateHub(IReadOnlyDictionary<string, byte[]> release, string version)
    {
        using var buffer = new MemoryStream();
        using (var zip = new ZipArchive(buffer, ZipArchiveMode.Create, leaveOpen: true))
        {
            zip.CreateEntry("HNMO-client/");
            foreach (var (path, content) in release.OrderBy(file => file.Key == Licences))
            {
                using var entry = zip.CreateEntry("HNMO-client/" + path, path is "version.txt" or Licences ? CompressionLevel.NoCompression : CompressionLevel.Optimal).Open();
                entry.Write(content);
            }
        }

        var archive = buffer.ToArray();
        var manifest = JsonSerializer.SerializeToUtf8Bytes(new
        {
            schemaVersion = 1,
            artifactType = "hnmo-desktop-client",
            file = "HNMO-client.zip",
            platform = "windows",
            arch = "x64",
            version,
            commit = "abc1234",
            size = archive.LongLength,
            sha256 = Hash(archive),
            keyId = ClientHostUpdater.ComputeKeyId(this._publicKey),
        });
        var latest = Encoding.UTF8.GetBytes($"{{\"schemaVersion\":1,\"artifactType\":\"hnmo-latest\",\"channel\":\"official\",\"version\":\"{version}\"}}");
        var site = new Site { Archive = archive };
        site.Files["/latest.json"] = latest;
        site.Files["/latest.json.sig"] = this.Sign(latest, PakRepairAndUpdater.LatestSignDomain);
        site.Files[$"/releases/{version}/HNMO-client.manifest.json"] = manifest;
        site.Files[$"/releases/{version}/HNMO-client.manifest.json.sig"] = this.Sign(manifest, ClientHostUpdater.ClientManifestSignDomain);
        site.Files[$"/releases/{version}/HNMO-client.zip"] = archive;
        return site;
    }

    /// <summary>A server or download site which counts what it sends and can break a connection.</summary>
    private sealed class Site : HttpMessageHandler
    {
        private readonly List<(string Path, long Start, long End)> _archiveFiles = [];
        private byte[] _archive = [];

        public Dictionary<string, byte[]> Files { get; } = [];

        public List<string> Requests { get; } = [];

        /// <summary>Gets how many bytes of each file of the client were sent.</summary>
        public Dictionary<string, long> SentOf { get; } = [];

        public long SentOfArchive { get; private set; }

        public long ArchiveSize => this._archive.Length;

        public bool SendsRanges { get; set; } = true;

        /// <summary>Gets or sets the file in whose middle every connection ends.</summary>
        public string? BreakIn { get; set; }

        public byte[] Archive
        {
            set
            {
                this._archive = value;
                using var zip = new ZipArchive(new MemoryStream(value));
                long position = 0;
                foreach (var entry in zip.Entries)
                {
                    // Local header and name come first; this archive has nothing else between its files.
                    var start = Find(value, entry.FullName, position);
                    position = start + entry.CompressedLength;
                    this._archiveFiles.Add((entry.FullName.Replace("HNMO-client/", string.Empty, StringComparison.Ordinal), start, position));
                }
            }
        }

        public long SizeOf(string path) =>
            this._archive.Length > 0
                ? this._archiveFiles.Where(file => file.Path == path).Select(file => file.End - file.Start).Single()
                : this.Files["/api/client-update/files/" + path].LongLength;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var path = Uri.UnescapeDataString(request.RequestUri!.AbsolutePath);
            this.Requests.Add(path);
            if (!this.Files.TryGetValue(path, out var content))
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
            }

            var range = this.SendsRanges ? request.Headers.Range?.Ranges.Single() : null;
            var from = range?.From ?? 0;
            var to = Math.Min(range?.To ?? long.MaxValue, content.Length - 1);
            var length = to - from + 1;
            var isArchive = path.EndsWith(".zip", StringComparison.Ordinal);
            var sent = length;
            if (this.BreakIn is { } broken)
            {
                var middle = isArchive
                    ? this._archiveFiles.Where(file => file.Path == broken).Select(file => (file.Start + file.End) / 2).Single()
                    : path.EndsWith("/" + broken, StringComparison.Ordinal) ? content.Length / 2 : long.MaxValue;
                if (from <= middle && middle <= to)
                {
                    sent = middle - from;
                }
            }

            this.Count(path, isArchive, from, from + sent);
            var bytes = content.AsSpan((int)from, (int)sent).ToArray();
            var response = new HttpResponseMessage(range is null ? HttpStatusCode.OK : HttpStatusCode.PartialContent)
            {
                Content = sent == length ? new ByteArrayContent(bytes) : new StreamContent(new BrokenStream(bytes)),
            };
            response.Content.Headers.ContentLength = length;
            response.Headers.ETag = new EntityTagHeaderValue("\"one\"");
            if (range is not null)
            {
                response.Content.Headers.ContentRange = new ContentRangeHeaderValue(from, to, content.Length);
            }

            return Task.FromResult(response);
        }

        private static long Find(byte[] archive, string name, long from)
        {
            var position = archive.AsSpan((int)from).IndexOf(Encoding.UTF8.GetBytes(name));
            return from + position + name.Length;
        }

        private void Count(string path, bool isArchive, long from, long end)
        {
            if (!isArchive)
            {
                const string files = "/files/";
                var at = path.IndexOf(files, StringComparison.Ordinal);
                if (at >= 0)
                {
                    this.Add(path[(at + files.Length)..], end - from);
                }

                return;
            }

            this.SentOfArchive += end - from;
            foreach (var file in this._archiveFiles)
            {
                this.Add(file.Path, Math.Max(0, Math.Min(end, file.End) - Math.Max(from, file.Start)));
            }
        }

        private void Add(string path, long bytes) => this.SentOf[path] = this.SentOf.GetValueOrDefault(path) + bytes;
    }

    /// <summary>A connection which ends with an error after some bytes.</summary>
    private sealed class BrokenStream(byte[] bytes) : MemoryStream(bytes)
    {
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
            this.Position < this.Length
                ? base.ReadAsync(buffer, cancellationToken)
                : throw new HttpIOException(HttpRequestError.ResponseEnded, "The connection was closed.");
    }
}
