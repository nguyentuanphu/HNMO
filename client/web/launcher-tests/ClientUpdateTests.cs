// <copyright file="ClientUpdateTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

using System.Net;
using System.Text;
using System.Text.Json;
using HNMO.ClientLauncher;
using HNMO.Web;
using NUnit.Framework;

namespace HNMO.Launcher.Tests;

[TestFixture]
public sealed class ClientUpdateTests
{
    private string _tempDir = string.Empty;

    [SetUp]
    public void SetUp()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "hnmo-client-update-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
    }

    [TearDown]
    public void TearDown()
    {
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }

    [Test]
    public void Publish_GeneratesManifestWithSha256AndRoundTrips()
    {
        var saveDir = Path.Combine(_tempDir, "save");
        var filesDir = ClientUpdateService.FilesRoot(saveDir);
        Directory.CreateDirectory(Path.Combine(filesDir, "Data", "Local"));
        File.WriteAllText(Path.Combine(filesDir, "config.ini"), "[Connection]\nPort=44405\n");
        File.WriteAllBytes(Path.Combine(filesDir, "Data", "Local", "item.bmd"), [1, 2, 3, 4]);

        var manifest = ClientUpdateService.Publish(saveDir, "1.0.6", "1.0.4", forceUpdate: false, brandName: "MyMU");

        Assert.That(manifest.Version, Is.EqualTo("1.0.6"));
        Assert.That(manifest.MinVersion, Is.EqualTo("1.0.4"));
        Assert.That(manifest.ForceUpdate, Is.False);
        Assert.That(manifest.BrandName, Is.EqualTo("MyMU"));
        Assert.That(manifest.Files.Select(f => f.Path), Is.EquivalentTo(new[] { "config.ini", "Data/Local/item.bmd" }));

        var readBack = ClientUpdateService.ReadManifest(saveDir);
        Assert.That(readBack, Is.Not.Null);
        Assert.That(readBack!.Files.Count, Is.EqualTo(2));
        Assert.That(readBack.Files.All(f => f.Sha256.Length == 64), Is.True);
    }

    [Test]
    public void TryResolveFile_RejectsTraversalAndMissingFiles()
    {
        var saveDir = Path.Combine(_tempDir, "save");
        var filesDir = ClientUpdateService.FilesRoot(saveDir);
        Directory.CreateDirectory(filesDir);
        var secret = Path.Combine(_tempDir, "secret.txt");
        File.WriteAllText(secret, "do-not-leak");
        var good = Path.Combine(filesDir, "patch.txt");
        File.WriteAllText(good, "ok");

        Assert.That(ClientUpdateService.TryResolveFile(saveDir, "../secret.txt"), Is.Null);
        Assert.That(ClientUpdateService.TryResolveFile(saveDir, "..\\..\\secret.txt"), Is.Null);
        Assert.That(ClientUpdateService.TryResolveFile(saveDir, "/etc/passwd"), Is.Null);
        Assert.That(ClientUpdateService.TryResolveFile(saveDir, "missing.txt"), Is.Null);
        Assert.That(ClientUpdateService.TryResolveFile(saveDir, "patch.txt"), Is.EqualTo(Path.GetFullPath(good)));
    }

    [Test]
    public void PlanUpdate_RespectsSha256DiffMinVersionAndForceUpdate()
    {
        var clientDir = Path.Combine(_tempDir, "client");
        Directory.CreateDirectory(Path.Combine(clientDir, "Data"));
        var sameFile = Path.Combine(clientDir, "same.txt");
        File.WriteAllText(sameFile, "unchanged");
        var changedFile = Path.Combine(clientDir, "Data", "changed.txt");
        File.WriteAllText(changedFile, "old-content");

        var sameHash = ClientHostUpdater.ComputeFileSha256(sameFile);
        var newHash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes("new-content")));
        var manifest = new ClientUpdateManifest(
            Version: "1.0.6",
            MinVersion: "1.0.4",
            ForceUpdate: false,
            BrandName: "MyMU",
            Files: new[]
            {
                new ClientManifestFile("same.txt", sameHash, 9),
                new ClientManifestFile("Data/changed.txt", newHash, 11),
            });

        var planBelowMin = ClientHostUpdater.PlanUpdate(manifest, clientDir, localVersion: "1.0.3");
        Assert.That(planBelowMin.UpdateAvailable, Is.True);
        Assert.That(planBelowMin.ForceRequired, Is.True);
        Assert.That(planBelowMin.FilesToDownload.Select(f => f.Path), Is.EqualTo(new[] { "Data/changed.txt" }));

        var planOptional = ClientHostUpdater.PlanUpdate(manifest, clientDir, localVersion: "1.0.5");
        Assert.That(planOptional.UpdateAvailable, Is.True);
        Assert.That(planOptional.ForceRequired, Is.False);

        var forcedManifest = manifest with { ForceUpdate = true };
        var planForced = ClientHostUpdater.PlanUpdate(forcedManifest, clientDir, localVersion: "1.0.5");
        Assert.That(planForced.ForceRequired, Is.True);
    }

    [Test]
    public void PlanUpdate_RejectsUnsafeManifestPaths()
    {
        var clientDir = Path.Combine(_tempDir, "client");
        Directory.CreateDirectory(clientDir);
        var manifest = new ClientUpdateManifest(
            Version: "1.0.6",
            MinVersion: null,
            ForceUpdate: false,
            BrandName: null,
            Files: new[] { new ClientManifestFile("../evil.exe", new string('0', 64), 10) });

        Assert.Throws<InvalidDataException>(() => ClientHostUpdater.PlanUpdate(manifest, clientDir, "1.0.0"));
    }

    [Test]
    public async Task ApplyUpdateAsync_VerifiesSha256AndRejectsMismatch()
    {
        var clientDir = Path.Combine(_tempDir, "client");
        Directory.CreateDirectory(clientDir);
        var payload = Encoding.UTF8.GetBytes("verified-binary");
        var goodHash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(payload));

        var manifest = new ClientUpdateManifest(
            Version: "1.0.6",
            MinVersion: null,
            ForceUpdate: false,
            BrandName: "MyMU",
            Files: new[] { new ClientManifestFile("Data/update.bin", goodHash, payload.Length) });

        var plan = ClientHostUpdater.PlanUpdate(manifest, clientDir, "1.0.5");
        using var goodHttp = new HttpClient(new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new ByteArrayContent(payload),
        }));

        await ClientHostUpdater.ApplyUpdateAsync(goodHttp, "https://example.test", clientDir, manifest, plan);
        Assert.That(File.ReadAllBytes(Path.Combine(clientDir, "Data", "update.bin")), Is.EqualTo(payload));
        Assert.That(ClientHostUpdater.ReadLocalVersion(clientDir), Is.EqualTo("1.0.6"));

        var badManifest = manifest with
        {
            Files = new[] { new ClientManifestFile("Data/update.bin", new string('A', 64), payload.Length) },
        };
        var badPlan = ClientHostUpdater.PlanUpdate(badManifest, clientDir, "1.0.5");
        using var badHttp = new HttpClient(new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new ByteArrayContent(payload),
        }));

        Assert.ThrowsAsync<InvalidDataException>(async () =>
            await ClientHostUpdater.ApplyUpdateAsync(badHttp, "https://example.test", clientDir, badManifest, badPlan));
    }

    [Test]
    public void Publish_CapturesImmutableGenerationSnapshotAndClearsStaleSignature()
    {
        var saveDir = Path.Combine(_tempDir, "save");
        var filesDir = ClientUpdateService.FilesRoot(saveDir);
        Directory.CreateDirectory(Path.Combine(filesDir, "Data"));
        var targetFile = Path.Combine(filesDir, "Data", "patch.bin");
        File.WriteAllBytes(targetFile, "GEN1-BYTES"u8.ToArray());

        // Pre-existing stale .sig from a previous version must be invalidated on Publish.
        Directory.CreateDirectory(ClientUpdateService.UpdateRoot(saveDir));
        File.WriteAllText(ClientUpdateService.ManifestSigPath(saveDir), "stale-sig");

        var gen1 = ClientUpdateService.Publish(saveDir, "1.0.8", null, forceUpdate: false, brandName: "MyMU");
        Assert.That(ClientUpdateService.IsSafeGenerationId(gen1.GenerationId), Is.True);
        Assert.That(File.Exists(ClientUpdateService.ManifestSigPath(saveDir)), Is.True);
        var gen1SigBytes = File.ReadAllBytes(ClientUpdateService.ManifestSigPath(saveDir));
        Assert.That(Encoding.UTF8.GetString(gen1SigBytes), Does.Not.Contain("stale-sig"));
        var pubKeyPem = File.ReadAllBytes(ClientUpdateService.SigningPublicKeyPath(saveDir));
        Assert.That(new UpdateTrust([pubKeyPem]).CheckSignature(File.ReadAllBytes(ClientUpdateService.ManifestPath(saveDir)), gen1SigBytes), Is.Null);

        // Mutating and republishing files/ must not change gen1's pinned snapshot files.
        File.WriteAllBytes(targetFile, "GEN2-BYTES-MUTATED"u8.ToArray());
        var gen2 = ClientUpdateService.Publish(saveDir, "1.0.9", null, forceUpdate: false, brandName: "MyMU");
        Assert.That(gen2.GenerationId, Is.Not.EqualTo(gen1.GenerationId));

        var gen1Resolved = ClientUpdateService.TryResolveFile(saveDir, "Data/patch.bin", gen1.GenerationId);
        var gen2Resolved = ClientUpdateService.TryResolveFile(saveDir, "Data/patch.bin", gen2.GenerationId);
        var activeResolved = ClientUpdateService.TryResolveFile(saveDir, "Data/patch.bin");
        Assert.That(gen1Resolved, Is.Not.Null);
        Assert.That(gen2Resolved, Is.Not.Null);
        Assert.That(File.ReadAllBytes(gen1Resolved!), Is.EqualTo("GEN1-BYTES"u8.ToArray()));
        Assert.That(File.ReadAllBytes(gen2Resolved!), Is.EqualTo("GEN2-BYTES-MUTATED"u8.ToArray()));
        Assert.That(File.ReadAllBytes(activeResolved!), Is.EqualTo("GEN2-BYTES-MUTATED"u8.ToArray()));

        Assert.That(ClientUpdateService.TryResolveFile(saveDir, "Data/patch.bin", "../escape"), Is.Null);
    }

    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> handler) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(handler(request));
    }
}
