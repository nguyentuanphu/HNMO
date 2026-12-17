// <copyright file="UpdaterIntegrityAndSupportTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ClientLauncher.MacOs.Tests;

using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using HNMO.ClientLauncher.Core;
using Org.BouncyCastle.Crypto.Generators;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Crypto.Signers;
using Org.BouncyCastle.OpenSsl;
using Org.BouncyCastle.Security;

[TestFixture]
public sealed class UpdaterIntegrityAndSupportTests
{
    private string _tempDir = string.Empty;

    [SetUp]
    public void SetUp()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "hnmo-mac-upd-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
    }

    [TearDown]
    public void TearDown()
    {
        try
        {
            if (Directory.Exists(_tempDir))
            {
                Directory.Delete(_tempDir, recursive: true);
            }
        }
        catch (IOException)
        {
        }
    }

    [Test]
    public async Task PlanUpdateAndRepairMode_RespectsHashCacheForPlayAndBypassesInRepairAsync()
    {
        var (priv, pubPem) = CreateEphemeralEd25519Pair();
        var dataDir = Path.Combine(_tempDir, "Data");
        Directory.CreateDirectory(dataDir);

        var originalBytes = Encoding.UTF8.GetBytes("ORIGINAL-PAK-DATA");
        var originalSha = Convert.ToHexString(SHA256.HashData(originalBytes)).ToLowerInvariant();
        var pakPath = Path.Combine(dataDir, "hnmo.pak");
        await File.WriteAllBytesAsync(pakPath, originalBytes);
        var originalMtime = File.GetLastWriteTimeUtc(pakPath);

        var manifestBytes = SignJsonObject(
            PakRepairAndUpdater.ClientManifestDomain,
            new JsonObject
            {
                ["version"] = "1.0.8",
                ["generationId"] = "g8",
                ["files"] = new JsonArray
                {
                    new JsonObject
                    {
                        ["relativePath"] = "Data/hnmo.pak",
                        ["sha256"] = originalSha,
                        ["size"] = originalBytes.Length,
                        ["url"] = "https://cdn.example/hnmo.pak",
                    },
                },
            },
            priv);

        // First call computes SHA-256 and warms cache.
        var initialPlan = await PakRepairAndUpdater.PlanUpdateAsync(_tempDir, manifestBytes, requireSignature: true, publicKeyPem: pubPem, forceFullHash: false);
        Assert.That(initialPlan.FilesToUpdate, Is.Empty);

        // Corrupt bytes with exact same length and restored timestamp -> Play cache trusts metadata; Repair catches corruption.
        var corruptedBytes = Encoding.UTF8.GetBytes("CORRUPTED-PAKDATA");
        Assert.That(corruptedBytes.Length, Is.EqualTo(originalBytes.Length));
        await File.WriteAllBytesAsync(pakPath, corruptedBytes);
        File.SetLastWriteTimeUtc(pakPath, originalMtime);

        var repairPlan = await PakRepairAndUpdater.PlanUpdateAsync(_tempDir, manifestBytes, requireSignature: true, publicKeyPem: pubPem, forceFullHash: true);
        Assert.That(repairPlan.FilesToUpdate.Count, Is.EqualTo(1));
        Assert.That(repairPlan.FilesToUpdate[0].RelativePath, Is.EqualTo("Data/hnmo.pak"));

        // Verify domain separation: Client manifest signed under Pak domain must be rejected under Client domain.
        var wrongDomainManifest = SignJsonObject(
            PakRepairAndUpdater.PakManifestDomain,
            new JsonObject
            {
                ["version"] = "1.0.8",
                ["files"] = new JsonArray(),
            },
            priv);
        Assert.That(PakRepairAndUpdater.VerifySignedJson(PakRepairAndUpdater.ClientManifestDomain, wrongDomainManifest, pubPem), Is.False);
    }

    [Test]
    public async Task DownloadWithResumeAsync_ResumesPartialPayloadViaHttpRangeAndETagAsync()
    {
        var fullPayload = Encoding.UTF8.GetBytes("0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ");
        var expectedSha = Convert.ToHexString(SHA256.HashData(fullPayload)).ToLowerInvariant();
        var cacheDir = Path.Combine(_tempDir, "resume-cache");
        Directory.CreateDirectory(cacheDir);

        const string url = "https://cdn.example/client/Data/hnmo.pak";
        var keyHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{url}|{expectedSha}"))).ToLowerInvariant()[..24];
        await File.WriteAllBytesAsync(Path.Combine(cacheDir, $"{keyHash}.part"), fullPayload[..10]);
        await File.WriteAllTextAsync(Path.Combine(cacheDir, $"{keyHash}.etag"), "\"etag-v1\"");

        string? seenRange = null;
        string? seenIfRange = null;
        using var http = new HttpClient(new RangeStubHandler(req =>
        {
            seenRange = req.Headers.Range?.ToString();
            seenIfRange = req.Headers.IfRange?.ToString();
            var resp = new HttpResponseMessage(HttpStatusCode.PartialContent)
            {
                Content = new ByteArrayContent(fullPayload[10..]),
            };
            resp.Headers.ETag = new EntityTagHeaderValue("\"etag-v1\"");
            resp.Content.Headers.ContentRange = new ContentRangeHeaderValue(10, fullPayload.Length - 1, fullPayload.Length);
            return resp;
        }));

        var destPath = Path.Combine(_tempDir, "staged", "hnmo.pak");
        await PakRepairAndUpdater.DownloadWithResumeAsync(http, url, destPath, expectedSha, fullPayload.Length, cacheDir);

        Assert.That(seenRange, Is.EqualTo("bytes=10-"));
        Assert.That(seenIfRange, Is.EqualTo("\"etag-v1\""));
        Assert.That(await File.ReadAllBytesAsync(destPath), Is.EqualTo(fullPayload));
    }

    [Test]
    public void ClientUpdateTransactionStore_HandlesReusedPidAndLiveRunnerWithoutFiveSecondFreeze()
    {
        var jobRoot = Path.Combine(_tempDir, ".hnmo-update-staging", "tx-live");
        var backupDir = Path.Combine(jobRoot, "backup");
        var versionBackupDir = Path.Combine(jobRoot, "backup-versions");
        Directory.CreateDirectory(Path.Combine(_tempDir, "Data"));
        Directory.CreateDirectory(backupDir);
        Directory.CreateDirectory(versionBackupDir);

        var targetFile = Path.Combine(_tempDir, "Data", "patch.bin");
        File.WriteAllBytes(targetFile, "BROKEN"u8.ToArray());
        var backupFile = Path.Combine(backupDir, "0000.bak");
        File.WriteAllBytes(backupFile, "GOOD-OLD"u8.ToArray());

        using var self = Process.GetCurrentProcess();
        var liveJournal = new ClientUpdateJournal(
            ClientUpdateTransactionStore.JournalSchemaVersion,
            "tx-live",
            _tempDir,
            jobRoot,
            backupDir,
            versionBackupDir,
            "1.0.7",
            "1.0.8",
            "gen8",
            ClientUpdateState.RestartPending,
            new[]
            {
                new ClientUpdateJournalFile("Data/patch.bin", Path.Combine(jobRoot, "staged.bin"), targetFile, "aa", 8, backupFile, true, true, false),
            },
            Array.Empty<ClientVersionBackupEntry>(),
            null,
            "s6",
            self.Id,
            null,
            DateTimeOffset.UtcNow,
            RunnerStartTimeUtcTicks: self.StartTime.ToUniversalTime().Ticks);
        ClientUpdateTransactionStore.WriteJournalAtomic(_tempDir, liveJournal);

        var sw = Stopwatch.StartNew();
        var liveResult = ClientUpdateTransactionStore.RecoverOnStartup(_tempDir);
        sw.Stop();

        Assert.That(sw.Elapsed, Is.LessThan(TimeSpan.FromSeconds(2)));
        Assert.That(liveResult.State, Is.EqualTo(ClientUpdateState.RestartPending));
        Assert.That(liveResult.WasRolledBack, Is.False);

        // Now simulate OS PID reuse (same PID, mismatched StartTime) -> must roll back immediately!
        var reusedPidJournal = liveJournal with { RunnerStartTimeUtcTicks = self.StartTime.ToUniversalTime().AddHours(-3).Ticks };
        ClientUpdateTransactionStore.WriteJournalAtomic(_tempDir, reusedPidJournal);

        var rollbackResult = ClientUpdateTransactionStore.RecoverOnStartup(_tempDir);
        Assert.That(rollbackResult.WasRolledBack, Is.True);
        Assert.That(File.ReadAllBytes(targetFile), Is.EqualTo("GOOD-OLD"u8.ToArray()));
    }

    [Test]
    public void MacOsCredentialStore_AndProblemReporter_ProtectSecretsAndIncludeDiagnostics()
    {
        var vaultDir = Path.Combine(_tempDir, "vault");
        var store = new MacOsCredentialStore(vaultDir, _ => "00112233445566778899AABBCCDDEEFF00112233445566778899AABBCCDDEEFF", (_, _) => true);
        Assert.That(store.Save("srv-1", "hero", "SuperSecretPassword!"), Is.True);

        var rawVaultText = string.Concat(Directory.GetFiles(vaultDir).Select(f => File.ReadAllText(f, Encoding.Latin1)));
        Assert.That(rawVaultText, Does.Not.Contain("SuperSecretPassword!"));

        var loaded = store.TryLoad("srv-1");
        Assert.That(loaded, Is.EqualTo(("hero", "SuperSecretPassword!")));

        var iniPath = Path.Combine(_tempDir, "config.ini");
        File.WriteAllText(iniPath, "[LOGIN]\nEncryptedUsername=DEAD\nEncryptedPassword=BEEF\n[Window]\nWidth=1280\n");
        File.WriteAllText(Path.Combine(_tempDir, "HNMO-error.log"), "connect ticket=SECRET_TICKET host=play.mu\n");

        var zipPath = ProblemReporter.CreateReportArchive(_tempDir, _tempDir);
        using var zip = ZipFile.OpenRead(zipPath);
        Assert.That(zip.GetEntry("HNMO-error.log"), Is.Not.Null);
        Assert.That(zip.GetEntry("safe-config.json"), Is.Not.Null);
        Assert.That(zip.GetEntry("pc-info.txt"), Is.Not.Null);

        using var logReader = new StreamReader(zip.GetEntry("HNMO-error.log")!.Open());
        var logText = logReader.ReadToEnd();
        Assert.That(logText, Does.Not.Contain("SECRET_TICKET"));

        using var cfgReader = new StreamReader(zip.GetEntry("safe-config.json")!.Open());
        var cfgText = cfgReader.ReadToEnd();
        Assert.That(cfgText, Does.Not.Contain("BEEF"));
    }

    [Test]
    public void ServerLogoLoader_AndLocalization_ValidatePngAndLanguageTables()
    {
        // Minimal valid 24-byte PNG header declaring 64x64.
        var validPng = new byte[]
        {
            0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A,
            0x00, 0x00, 0x00, 0x0D, (byte)'I', (byte)'H', (byte)'D', (byte)'R',
            0x00, 0x00, 0x00, 0x40, 0x00, 0x00, 0x00, 0x40,
        };
        Assert.That(ServerLogoLoader.TryValidateImageBytes(validPng, out var w, out var h), Is.True);
        Assert.That((w, h), Is.EqualTo((64, 64)));
        Assert.That(ServerLogoLoader.TryValidateImageBytes(Encoding.UTF8.GetBytes("<svg></svg>"), out _, out _), Is.False);

        foreach (var key in LauncherLocalization.GetAllKeys())
        {
            Assert.That(LauncherLocalization.Get(key, LauncherLanguage.English), Is.Not.Empty);
            Assert.That(LauncherLocalization.Get(key, LauncherLanguage.Vietnamese), Is.Not.Empty);
        }
    }

    [Test]
    public void LauncherLocalization_PoweredByHnmoDevelopedBy_ReturnsStandardizedEnAndViStrings()
    {
        const string expectedEn = "Powered by HNMO, developed by HenryN";
        const string expectedVi = "Vận hành bởi HNMO, phát triển bởi HenryN";
        var retiredPhrase = "made " + "by HenryN";

        Assert.Multiple(() =>
        {
            Assert.That(LauncherLocalization.GetAllKeys(), Does.Contain("PoweredByHnmoDevelopedBy"));
            Assert.That(LauncherLocalization.Get("PoweredByHnmoDevelopedBy", LauncherLanguage.English), Is.EqualTo(expectedEn));
            Assert.That(LauncherLocalization.Get("PoweredByHnmoDevelopedBy", LauncherLanguage.Vietnamese), Is.EqualTo(expectedVi));
            Assert.That(LauncherLocalization.Get("PoweredByHnmoDevelopedBy", CultureInfo.GetCultureInfo("en-US")), Is.EqualTo(expectedEn));
            Assert.That(LauncherLocalization.Get("PoweredByHnmoDevelopedBy", CultureInfo.GetCultureInfo("vi-VN")), Is.EqualTo(expectedVi));
            Assert.That(LauncherLocalization.ParseLanguageTag("vi-VN"), Is.EqualTo(LauncherLanguage.Vietnamese));
            Assert.That(LauncherLocalization.ParseLanguageTag("en-US"), Is.EqualTo(LauncherLanguage.English));
            Assert.That(expectedEn, Does.Not.Contain(retiredPhrase));
            Assert.That(expectedVi, Does.Not.Contain(retiredPhrase));
        });

        var originalCulture = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en-US");
            Assert.That(LauncherLocalization.PoweredByHnmoDevelopedBy, Is.EqualTo(expectedEn));

            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("vi-VN");
            Assert.That(LauncherLocalization.PoweredByHnmoDevelopedBy, Is.EqualTo(expectedVi));
        }
        finally
        {
            CultureInfo.CurrentUICulture = originalCulture;
        }
    }

    [Test]
    public void ResolveSafeRelativePath_BlocksTraversal()
    {
        var rootedChild = Path.GetFullPath(Path.Combine(_tempDir, "nested", "file.txt"));
        Assert.That(() => PakRepairAndUpdater.ResolveSafeRelativePath(_tempDir, "../escape.txt"), Throws.InvalidOperationException);
        Assert.That(() => PakRepairAndUpdater.ResolveSafeRelativePath(_tempDir, "/etc/passwd"), Throws.InvalidOperationException);
        Assert.That(() => PakRepairAndUpdater.ResolveSafeRelativePath(_tempDir, @"\\server\share\payload.bin"), Throws.InvalidOperationException);
        Assert.That(() => PakRepairAndUpdater.ResolveSafeRelativePath(_tempDir, "volume:escape.txt"), Throws.InvalidOperationException);
        Assert.That(() => PakRepairAndUpdater.ResolveSafeRelativePath(_tempDir, rootedChild), Throws.InvalidOperationException);
        if (OperatingSystem.IsWindows() && !string.IsNullOrEmpty(Environment.SystemDirectory))
        {
            Assert.That(() => PakRepairAndUpdater.ResolveSafeRelativePath(_tempDir, Environment.SystemDirectory), Throws.InvalidOperationException);
        }
    }

    private static (Ed25519PrivateKeyParameters Private, byte[] PublicPem) CreateEphemeralEd25519Pair()
    {
        var gen = new Ed25519KeyPairGenerator();
        gen.Init(new Ed25519KeyGenerationParameters(new SecureRandom()));
        var kp = gen.GenerateKeyPair();
        using var sw = new StringWriter();
        new PemWriter(sw).WriteObject(kp.Public);
        return ((Ed25519PrivateKeyParameters)kp.Private, Encoding.UTF8.GetBytes(sw.ToString()));
    }

    private static byte[] SignJsonObject(string domain, JsonObject payload, Ed25519PrivateKeyParameters privateKey)
    {
        var rawWithoutSig = Encoding.UTF8.GetBytes(payload.ToJsonString());
        using var doc = JsonDocument.Parse(rawWithoutSig);
        var canonical = PakRepairAndUpdater.BuildCanonicalJson(doc.RootElement, excludeProperty: "signature");
        var message = Encoding.UTF8.GetBytes(domain + canonical);

        var signer = new Ed25519Signer();
        signer.Init(true, privateKey);
        signer.BlockUpdate(message, 0, message.Length);
        var sig = signer.GenerateSignature();

        payload["signature"] = Convert.ToBase64String(sig);
        return Encoding.UTF8.GetBytes(payload.ToJsonString());
    }

    private sealed class RangeStubHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(responder(request));
    }
}
