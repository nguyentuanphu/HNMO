// <copyright file="ClientUpdaterHardeningTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ClientLauncher.Tests;

using System.Buffers.Binary;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Windows.Forms;
using Org.BouncyCastle.Crypto;
using Org.BouncyCastle.Crypto.Generators;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Crypto.Signers;
using Org.BouncyCastle.OpenSsl;
using Org.BouncyCastle.Security;

/// <summary>
/// Unit and integration tests for Desktop Client Launcher updater hardening:
/// 3-way version unification, Ed25519 manifest/pak/latest signature enforcement,
/// streaming SHA-256 verification, atomic staging/rollback on lock or fault,
/// out-of-process self-swapper runner, and <see cref="MainForm"/> Repair / Update wiring.
/// </summary>
[TestFixture]
[SupportedOSPlatform("windows")]
public class ClientUpdaterHardeningTests
{
    private AsymmetricCipherKeyPair _keyPair = null!;
    private byte[] _pubKeyPem = null!;

    [SetUp]
    public void SetUp()
    {
        (_keyPair, _pubKeyPem) = GenerateTestEd25519KeyPair();
    }

    internal static (AsymmetricCipherKeyPair KeyPair, byte[] PublicKeyPem) GenerateTestEd25519KeyPair()
    {
        var gen = new Ed25519KeyPairGenerator();
        gen.Init(new Ed25519KeyGenerationParameters(new SecureRandom()));
        var kp = gen.GenerateKeyPair();
        using var sw = new StringWriter();
        var pem = new PemWriter(sw);
        pem.WriteObject(kp.Public);
        pem.Writer.Flush();
        var pubBytes = Encoding.ASCII.GetBytes(sw.ToString());
        return (kp, pubBytes);
    }

    internal static byte[] SignJsonDetached(AsymmetricCipherKeyPair kp, byte[] publicKeyPem, byte[] payloadBytes, string? domainPrefix = null)
    {
        byte[] signedData;
        if (!string.IsNullOrEmpty(domainPrefix))
        {
            var prefix = Encoding.UTF8.GetBytes(domainPrefix);
            signedData = new byte[prefix.Length + payloadBytes.Length];
            Buffer.BlockCopy(prefix, 0, signedData, 0, prefix.Length);
            Buffer.BlockCopy(payloadBytes, 0, signedData, prefix.Length, payloadBytes.Length);
        }
        else
        {
            signedData = payloadBytes;
        }

        var signer = new Ed25519Signer();
        signer.Init(forSigning: true, kp.Private);
        signer.BlockUpdate(signedData, 0, signedData.Length);
        var sig = signer.GenerateSignature();
        var keyId = ClientHostUpdater.ComputeKeyId(publicKeyPem)!;
        var sigJson = JsonSerializer.Serialize(new
        {
            schemaVersion = 1,
            algorithm = "Ed25519",
            keyId,
            signature = Convert.ToBase64String(sig),
        });
        return Encoding.UTF8.GetBytes(sigJson);
    }

    internal static (byte[] PakBytes, byte[] ManifestBytes) BuildValidPak(byte[]? payloadOverride = null)
    {
        var payload = payloadOverride ?? Encoding.UTF8.GetBytes("s6-sword-payload");
        var indexBytes = Encoding.UTF8.GetBytes("INDEX-RECORD-BYTES");
        var indexOffset = 24L + payload.Length;
        var pakBytes = new byte[indexOffset + indexBytes.Length];
        Encoding.ASCII.GetBytes("HNMOPAK1").CopyTo(pakBytes, 0);
        BinaryPrimitives.WriteUInt32LittleEndian(pakBytes.AsSpan(8, 4), 1);
        BinaryPrimitives.WriteUInt32LittleEndian(pakBytes.AsSpan(12, 4), 1);
        BinaryPrimitives.WriteUInt64LittleEndian(pakBytes.AsSpan(16, 8), (ulong)indexOffset);
        payload.CopyTo(pakBytes, 24);
        indexBytes.CopyTo(pakBytes, (int)indexOffset);

        var indexSha = Convert.ToHexString(SHA256.HashData(indexBytes)).ToLowerInvariant();
        var manifestBytes = Encoding.UTF8.GetBytes(
            $"{{\"schemaVersion\":1,\"format\":\"HNMOPAK1\",\"entryCount\":1,\"indexOffset\":{indexOffset},\"indexSha256\":\"{indexSha}\",\"pakSize\":{pakBytes.Length}}}");
        return (pakBytes, manifestBytes);
    }

    [Test]
    public void VersionFiles_UnifiesVersionTxtLegacyClientVersionAndReleaseVersionTxt()
    {
        var dir = Path.Combine(Path.GetTempPath(), "hnmo-ver-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(dir, "game"));
        try
        {
            // Packaged HNMO-client.zip contains version.txt only
            File.WriteAllText(Path.Combine(dir, "version.txt"), "1.0.6");
            Assert.That(ClientHostUpdater.ReadLocalVersion(dir), Is.EqualTo("1.0.6"));

            // Dual conflicting version.txt (1.0.6) and client-version.txt (1.0.7) NEVER auto-picks unverified higher marker
            File.WriteAllText(Path.Combine(dir, "client-version.txt"), "1.0.7");
            var conflictInfo = ClientHostUpdater.ReadLocalVersionInfo(dir);
            Assert.That(conflictInfo.HasConflict, Is.True);
            Assert.That(conflictInfo.NeedsVerification, Is.True);
            Assert.That(conflictInfo.Version, Is.EqualTo("1.0.6"));
            Assert.That(ClientHostUpdater.ReadLocalVersion(dir), Is.EqualTo("1.0.6"));

            // C++ release-version.txt fallback when primary files are absent
            File.Delete(Path.Combine(dir, "version.txt"));
            File.Delete(Path.Combine(dir, "client-version.txt"));
            File.WriteAllText(Path.Combine(dir, "release-version.txt"), "1.0.5");
            Assert.That(ClientHostUpdater.ReadLocalVersion(dir), Is.EqualTo("1.0.5"));

            // WriteLocalVersionFiles synchronizes version.txt, release-version.txt, game/release-version.txt, and existing client-version.txt
            File.WriteAllText(Path.Combine(dir, "client-version.txt"), "1.0.5");
            ClientHostUpdater.WriteLocalVersionFiles(dir, "1.0.8");
            Assert.That(File.ReadAllText(Path.Combine(dir, "version.txt")), Is.EqualTo("1.0.8"));
            Assert.That(File.ReadAllText(Path.Combine(dir, "release-version.txt")), Is.EqualTo("1.0.8"));
            Assert.That(File.ReadAllText(Path.Combine(dir, "game", "release-version.txt")), Is.EqualTo("1.0.8"));
            Assert.That(File.ReadAllText(Path.Combine(dir, "client-version.txt")), Is.EqualTo("1.0.8"));
            Assert.That(ClientHostUpdater.ReadLocalVersion(dir), Is.EqualTo("1.0.8"));
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Test]
    public async Task ManifestAndHubLatest_EnforceEd25519AndRejectMissingOrForgedSignaturesAsync()
    {
        var manifestBytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new
        {
            version = "1.0.8",
            minVersion = "1.0.0",
            forceUpdate = false,
            brandName = "HNMO",
            files = new[]
            {
                new { path = "Data/patch.txt", sha256 = new string('a', 64), size = 4 },
            },
        }));
        var validManifestSig = SignJsonDetached(_keyPair, _pubKeyPem, manifestBytes);

        var latestBytes = Encoding.UTF8.GetBytes(
            "{\"schemaVersion\":1,\"artifactType\":\"hnmo-latest\",\"channel\":\"official\",\"version\":\"1.0.8\",\"releaseDate\":\"2026-12-16\",\"notes\":{\"en\":\"Ready\",\"vi\":\"Sẵn sàng\"}}\n");
        var validLatestSig = SignJsonDetached(_keyPair, _pubKeyPem, latestBytes, PakRepairAndUpdater.LatestSignDomain);

        var (_, wrongPubPem) = GenerateTestEd25519KeyPair();

        // 1. Valid signed manifest + signed write-latest-file.py latest.json succeed.
        using (var okHttp = new HttpClient(new StubHandler(req => req.RequestUri!.AbsolutePath switch
        {
            "/api/client-update/manifest.json" => BytesResponse(manifestBytes, "application/json"),
            "/api/client-update/manifest.json.sig" => BytesResponse(validManifestSig, "application/json"),
            "/latest.json" => BytesResponse(latestBytes, "application/json"),
            "/latest.json.sig" => BytesResponse(validLatestSig, "application/json"),
            _ => new HttpResponseMessage(HttpStatusCode.NotFound),
        })))
        {
            var m = await ClientHostUpdater.FetchManifestAsync(okHttp, "https://srv.test", new[] { _pubKeyPem }).ConfigureAwait(false);
            Assert.That(m, Is.Not.Null);
            Assert.That(m!.Version, Is.EqualTo("1.0.8"));

            var latest = await PakRepairAndUpdater.FetchHubLatestAsync(okHttp, "https://hub.test/latest.json", new[] { _pubKeyPem }).ConfigureAwait(false);
            Assert.That(latest, Is.Not.Null);
            Assert.That(latest!.Version, Is.EqualTo("1.0.8"));
            Assert.That(latest.ClientManifestUrl, Is.EqualTo("https://hub.test/releases/1.0.8/HNMO-client.manifest.json"));
            Assert.That(latest.ClientUrl, Is.EqualTo("https://hub.test/releases/1.0.8/HNMO-client.zip"));
        }

        // 2. Negative control: missing .sig -> fails closed.
        var dir = Path.Combine(Path.GetTempPath(), "hnmo-unsigned-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            using var missingSigHttp = new HttpClient(new StubHandler(req => req.RequestUri!.AbsolutePath switch
            {
                "/api/client-update/manifest.json" => BytesResponse(manifestBytes, "application/json"),
                "/latest.json" => BytesResponse(latestBytes, "application/json"),
                _ => new HttpResponseMessage(HttpStatusCode.NotFound),
            }));

            Assert.ThrowsAsync<InvalidDataException>(async () =>
                await ClientHostUpdater.FetchManifestAsync(missingSigHttp, "https://srv.test", new[] { _pubKeyPem }).ConfigureAwait(false));
            Assert.ThrowsAsync<InvalidDataException>(async () =>
                await PakRepairAndUpdater.FetchHubLatestAsync(missingSigHttp, "https://hub.test/latest.json", new[] { _pubKeyPem }).ConfigureAwait(false));

            var execMissing = await PakRepairAndUpdater.ExecuteUpdateAsync(
                missingSigHttp, "https://srv.test", null, dir, "en", null, false, null, new[] { _pubKeyPem }).ConfigureAwait(false);
            Assert.That(execMissing.Outcome, Is.EqualTo(ClientUpdateOutcome.Failed));
            Assert.That(execMissing.Message, Does.Contain("failed verification"));
            Assert.That(execMissing.DiagnosticReason, Does.Contain("signature").Or.Contain("404").Or.Contain("missing"));

            // 3. Negative control: forged / wrong-key .sig and tampered manifest -> both rejected.
            using var badSigHttp = new HttpClient(new StubHandler(req => req.RequestUri!.AbsolutePath switch
            {
                "/api/client-update/manifest.json" => BytesResponse(manifestBytes, "application/json"),
                "/api/client-update/manifest.json.sig" => BytesResponse(validManifestSig, "application/json"),
                "/latest.json" => BytesResponse(latestBytes, "application/json"),
                "/latest.json.sig" => BytesResponse(validLatestSig, "application/json"),
                _ => new HttpResponseMessage(HttpStatusCode.NotFound),
            }));

            Assert.ThrowsAsync<InvalidDataException>(async () =>
                await ClientHostUpdater.FetchManifestAsync(badSigHttp, "https://srv.test", new[] { wrongPubPem }).ConfigureAwait(false));
            Assert.ThrowsAsync<InvalidDataException>(async () =>
                await PakRepairAndUpdater.FetchHubLatestAsync(badSigHttp, "https://hub.test/latest.json", new[] { wrongPubPem }).ConfigureAwait(false));

            // Tamper 1 byte in manifest while re-using signature from embedded/trusted key
            var tamperedManifest = (byte[])manifestBytes.Clone();
            tamperedManifest[14] = (byte)'9';
            using var tamperedHttp = new HttpClient(new StubHandler(req => req.RequestUri!.AbsolutePath switch
            {
                "/api/client-update/manifest.json" => BytesResponse(tamperedManifest, "application/json"),
                "/api/client-update/manifest.json.sig" => BytesResponse(validManifestSig, "application/json"),
                _ => new HttpResponseMessage(HttpStatusCode.NotFound),
            }));
            Assert.ThrowsAsync<InvalidDataException>(async () =>
                await ClientHostUpdater.FetchManifestAsync(tamperedHttp, "https://srv.test", new[] { _pubKeyPem }).ConfigureAwait(false));
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Test]
    public async Task ApplyUpdate_RollsBackCleanlyOnHashMismatchMidCommitFaultOrLockedTargetAsync()
    {
        var clientDir = Path.Combine(Path.GetTempPath(), "hnmo-rollback-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(clientDir, "Data"));
        Directory.CreateDirectory(Path.Combine(clientDir, "game"));
        File.WriteAllText(Path.Combine(clientDir, "version.txt"), "1.0.6");
        var file1 = Path.Combine(clientDir, "Data", "first.bin");
        var file2 = Path.Combine(clientDir, "game", "HNMO-game.exe");
        var orig1 = "orig-first"u8.ToArray();
        var orig2 = "orig-game-exe"u8.ToArray();
        File.WriteAllBytes(file1, orig1);
        File.WriteAllBytes(file2, orig2);

        var next1 = "next-first-v2"u8.ToArray();
        var next2 = "next-game-exe-v2"u8.ToArray();
        var sha1 = Convert.ToHexString(SHA256.HashData(next1));
        var sha2 = Convert.ToHexString(SHA256.HashData(next2));

        var manifest = new ClientUpdateManifest(
            Version: "1.0.8",
            MinVersion: null,
            ForceUpdate: false,
            BrandName: "HNMO",
            Files: new[]
            {
                new ClientManifestFile("Data/first.bin", sha1, next1.Length),
                new ClientManifestFile("game/HNMO-game.exe", sha2, next2.Length),
            });
        var plan = ClientHostUpdater.PlanUpdate(manifest, clientDir, "1.0.6");

        try
        {
            // 1. Corrupt second file download -> staging aborts, first.bin never touched.
            using (var corruptHttp = new HttpClient(new StubHandler(req =>
            {
                var p = req.RequestUri!.AbsolutePath;
                if (p.EndsWith("first.bin", StringComparison.Ordinal))
                {
                    return BytesResponse(next1, "application/octet-stream");
                }

                return BytesResponse("CORRUPTED"u8.ToArray(), "application/octet-stream");
            })))
            {
                Assert.ThrowsAsync<InvalidDataException>(async () =>
                    await ClientHostUpdater.ApplyUpdateAsync(corruptHttp, "https://srv.test", clientDir, manifest, plan).ConfigureAwait(false));
                Assert.That(File.ReadAllBytes(file1), Is.EqualTo(orig1));
                Assert.That(File.ReadAllBytes(file2), Is.EqualTo(orig2));
                Assert.That(ClientHostUpdater.ReadLocalVersion(clientDir), Is.EqualTo("1.0.6"));
            }

            // 2. Simulated fault mid-commit after moving files -> backup restores both files cleanly.
            using (var goodHttp = new HttpClient(new StubHandler(req =>
            {
                var p = req.RequestUri!.AbsolutePath;
                return BytesResponse(p.EndsWith("first.bin", StringComparison.Ordinal) ? next1 : next2, "application/octet-stream");
            })))
            {
                ClientHostUpdater.BeforeVersionStampForTests = _ => throw new IOException("Simulated disk error");
                try
                {
                    Assert.ThrowsAsync<IOException>(async () =>
                        await ClientHostUpdater.ApplyUpdateAsync(goodHttp, "https://srv.test", clientDir, manifest, plan).ConfigureAwait(false));
                }
                finally
                {
                    ClientHostUpdater.BeforeVersionStampForTests = null;
                }

                Assert.That(File.ReadAllBytes(file1), Is.EqualTo(orig1));
                Assert.That(File.ReadAllBytes(file2), Is.EqualTo(orig2));
                Assert.That(ClientHostUpdater.ReadLocalVersion(clientDir), Is.EqualTo("1.0.6"));

                // 3. Locked HNMO-game.exe without runner handoff -> fails BEFORE mutating first.bin.
                using (var lockStream = new FileStream(file2, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                {
                    Assert.ThrowsAsync<IOException>(async () =>
                        await ClientHostUpdater.ApplyUpdateAsync(goodHttp, "https://srv.test", clientDir, manifest, plan).ConfigureAwait(false));
                }

                Assert.That(File.ReadAllBytes(file1), Is.EqualTo(orig1));
                Assert.That(File.ReadAllBytes(file2), Is.EqualTo(orig2));
                Assert.That(ClientHostUpdater.ReadLocalVersion(clientDir), Is.EqualTo("1.0.6"));
            }
        }
        finally
        {
            ClientHostUpdater.BeforeVersionStampForTests = null;
            Directory.Delete(clientDir, true);
        }
    }

    [Test]
    public async Task RunApplyStagedPlanAsync_SwapsAfterParentExitAndRollsBackOnPermanentLockAsync()
    {
        var clientDir = Path.Combine(Path.GetTempPath(), "hnmo-runner-" + Guid.NewGuid().ToString("N"));
        var stagingRoot = Path.Combine(clientDir, ".hnmo-update-staging", "job1");
        var stagedDir = Path.Combine(stagingRoot, "files");
        var backupDir = Path.Combine(stagingRoot, "backup");
        Directory.CreateDirectory(Path.Combine(clientDir, "Data"));
        Directory.CreateDirectory(Path.Combine(clientDir, "game"));
        Directory.CreateDirectory(Path.Combine(stagedDir, "Data"));
        Directory.CreateDirectory(Path.Combine(stagedDir, "game"));
        File.WriteAllText(Path.Combine(clientDir, "version.txt"), "1.0.6");

        var file1 = Path.Combine(clientDir, "Data", "a.txt");
        var file2 = Path.Combine(clientDir, "game", "HNMO-game.exe");
        var orig1 = "old-a"u8.ToArray();
        var orig2 = "old-exe"u8.ToArray();
        File.WriteAllBytes(file1, orig1);
        File.WriteAllBytes(file2, orig2);

        var next1 = "new-a"u8.ToArray();
        var next2 = "new-exe"u8.ToArray();
        var staged1 = Path.Combine(stagedDir, "Data", "a.txt");
        var staged2 = Path.Combine(stagedDir, "game", "HNMO-game.exe");
        File.WriteAllBytes(staged1, next1);
        File.WriteAllBytes(staged2, next2);

        var planPath = Path.Combine(stagingRoot, "client-update-plan.json");
        var plan = new ClientApplyPlan(
            clientDir,
            stagingRoot,
            backupDir,
            "1.0.8",
            new[]
            {
                new ClientApplyPlanFile(staged1, "Data/a.txt", file1, Convert.ToHexString(SHA256.HashData(next1))),
                new ClientApplyPlanFile(staged2, "game/HNMO-game.exe", file2, Convert.ToHexString(SHA256.HashData(next2))),
            },
            null,
            null);
        File.WriteAllText(planPath, JsonSerializer.Serialize(plan));

        try
        {
            // Negative control: file2 stays permanently locked -> exit code 1 & file1 rolled back to orig1.
            using (var permLock = new FileStream(file2, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                var failCode = await ClientHostUpdater.RunApplyStagedPlanAsync(
                    planPath,
                    waitPid: 0,
                    relaunchAfter: false,
                    maxLockWait: TimeSpan.FromMilliseconds(250)).ConfigureAwait(false);
                Assert.That(failCode, Is.EqualTo(1));
                Assert.That(File.ReadAllBytes(file1), Is.EqualTo(orig1));
                Assert.That(ClientHostUpdater.ReadLocalVersion(clientDir), Is.EqualTo("1.0.6"));
            }

            Assert.That(File.ReadAllBytes(file2), Is.EqualTo(orig2));

            // Re-seed staged files after rollback; verify runner waits for a real child PID to exit, swaps locked files, and syncs version files.
            Directory.CreateDirectory(Path.Combine(stagedDir, "Data"));
            Directory.CreateDirectory(Path.Combine(stagedDir, "game"));
            File.WriteAllBytes(staged1, next1);
            File.WriteAllBytes(staged2, next2);
            File.WriteAllText(planPath, JsonSerializer.Serialize(plan));

            using var waitTarget = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(
                "powershell.exe",
                "-InputFormat None -NoProfile -NonInteractive -Command \"Start-Sleep -Milliseconds 250\"")
            {
                CreateNoWindow = true,
                UseShellExecute = false,
                RedirectStandardInput = true,
            });
            Assert.That(waitTarget, Is.Not.Null);
            waitTarget!.StandardInput.Close();

            try
            {
                var okCode = await ClientHostUpdater.RunApplyStagedPlanAsync(
                    planPath,
                    waitPid: waitTarget.Id,
                    relaunchAfter: false,
                    maxLockWait: TimeSpan.FromSeconds(2)).ConfigureAwait(false);
                Assert.That(waitTarget.HasExited, Is.True);
                Assert.That(okCode, Is.EqualTo(0));
            }
            finally
            {
                if (!waitTarget.HasExited)
                {
                    waitTarget.Kill(entireProcessTree: true);
                }
            }
            Assert.That(File.ReadAllBytes(file1), Is.EqualTo(next1));
            Assert.That(File.ReadAllBytes(file2), Is.EqualTo(next2));
            Assert.That(ClientHostUpdater.ReadLocalVersion(clientDir), Is.EqualTo("1.0.8"));
            Assert.That(File.ReadAllText(Path.Combine(clientDir, "release-version.txt")), Is.EqualTo("1.0.8"));
            Assert.That(File.ReadAllText(Path.Combine(clientDir, "game", "release-version.txt")), Is.EqualTo("1.0.8"));
        }
        finally
        {
            Directory.Delete(clientDir, true);
        }
    }

    [Test]
    [Apartment(ApartmentState.STA)]
    public void MainForm_RepairAndUpdateWiring_DownloadsVerifiedPakAndSigAndRefusesTamperedManifest()
    {
        var clientDir = Path.Combine(Path.GetTempPath(), "hnmo-mainform-repair-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(clientDir, "game"));
        Directory.CreateDirectory(Path.Combine(clientDir, "Data"));
        File.WriteAllText(Path.Combine(clientDir, "version.txt"), "1.0.6");
        var gameExeBytes = "MZ-HNMO-GAME-BINARY"u8.ToArray();
        File.WriteAllBytes(Path.Combine(clientDir, "game", "HNMO-game.exe"), gameExeBytes);

        var (goodPakBytes, goodPakManifestBytes) = BuildValidPak();
        var goodPakSigBytes = SignJsonDetached(_keyPair, _pubKeyPem, goodPakManifestBytes, PakRepairAndUpdater.PakSignDomain);

        // Damage Data/hnmo.pak and delete Data/hnmo.pak.manifest.json.sig
        File.WriteAllBytes(Path.Combine(clientDir, "Data", "hnmo.pak"), "corrupt-pak"u8.ToArray());
        File.WriteAllBytes(Path.Combine(clientDir, "Data", "hnmo.pak.manifest.json"), goodPakManifestBytes);

        var manifestV8Bytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new
        {
            version = "1.0.8",
            minVersion = "1.0.0",
            forceUpdate = false,
            brandName = "HNMO",
            files = new[]
            {
                new { path = "game/HNMO-game.exe", sha256 = Convert.ToHexString(SHA256.HashData(gameExeBytes)), size = gameExeBytes.Length },
                new { path = "Data/hnmo.pak", sha256 = Convert.ToHexString(SHA256.HashData(goodPakBytes)), size = goodPakBytes.Length },
                new { path = "Data/hnmo.pak.manifest.json", sha256 = Convert.ToHexString(SHA256.HashData(goodPakManifestBytes)), size = goodPakManifestBytes.Length },
                new { path = "Data/hnmo.pak.manifest.json.sig", sha256 = Convert.ToHexString(SHA256.HashData(goodPakSigBytes)), size = goodPakSigBytes.Length },
            },
        }));
        var manifestV8Sig = SignJsonDetached(_keyPair, _pubKeyPem, manifestV8Bytes);

        var updatedDataBytes = "UPDATED-V109-ASSET"u8.ToArray();
        var manifestV9Bytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new
        {
            version = "1.0.9",
            minVersion = "1.0.0",
            forceUpdate = false,
            brandName = "HNMO",
            files = new[]
            {
                new { path = "Data/patch9.bin", sha256 = Convert.ToHexString(SHA256.HashData(updatedDataBytes)), size = updatedDataBytes.Length },
            },
        }));
        var manifestV9Sig = SignJsonDetached(_keyPair, _pubKeyPem, manifestV9Bytes);
        var serveV9 = false;
        var serveTamperedSig = false;

        try
        {
            var brokenCheck = PakRepairAndUpdater.VerifyLocalFiles(clientDir, new[] { _pubKeyPem });
            Assert.That(brokenCheck.IsValid, Is.False);

            using var http = new HttpClient(new StubHandler(req => req.RequestUri!.AbsolutePath switch
            {
                "/api/client-update/manifest.json" => BytesResponse(serveV9 ? manifestV9Bytes : manifestV8Bytes, "application/json"),
                "/api/client-update/manifest.json.sig" => BytesResponse(
                    serveTamperedSig ? Encoding.UTF8.GetBytes("{\"schemaVersion\":1,\"algorithm\":\"Ed25519\",\"keyId\":\"0000000000000000\",\"signature\":\"" + Convert.ToBase64String(new byte[64]) + "\"}") :
                    (serveV9 ? manifestV9Sig : manifestV8Sig),
                    "application/json"),
                "/api/client-update/files/Data/hnmo.pak" => BytesResponse(goodPakBytes, "application/octet-stream"),
                "/api/client-update/files/Data/hnmo.pak.manifest.json" => BytesResponse(goodPakManifestBytes, "application/json"),
                "/api/client-update/files/Data/hnmo.pak.manifest.json.sig" => BytesResponse(goodPakSigBytes, "application/json"),
                "/api/client-update/files/Data/patch9.bin" => BytesResponse(updatedDataBytes, "application/octet-stream"),
                _ => new HttpResponseMessage(HttpStatusCode.NotFound),
            }));

            using var form = new MainForm(null, http, clientDir)
            {
                HubLatestUrl = null,
                TrustedPublicKeysPem = new[] { _pubKeyPem },
                SuppressMessageBoxesForTests = true,
            };
            form.CreateControl();

            var srv = new SavedServerEntry
            {
                ServerId = "srv-repair",
                Name = "Repair Realm",
                Host = "127.0.0.1",
                Port = 49406,
                WebsiteUrl = "https://repair.test",
                Status = "online",
                ServerVersion = "1.0.8",
            };
            form.SetTestServers(new[] { srv });

            // 1. MainForm Repair downloads missing .sig + repaired hnmo.pak and verifies cleanly
            RunWithWinFormsPump(() => form.RepairForTestsAsync(), TimeSpan.FromSeconds(15));
            Assert.That(form.LastDialogMessageForTests, Does.Contain("All client files verified."));
            Assert.That(PakRepairAndUpdater.VerifyLocalFiles(clientDir, new[] { _pubKeyPem }).IsValid, Is.True);
            Assert.That(ClientHostUpdater.ReadLocalVersion(clientDir), Is.EqualTo("1.0.8"));

            // 2. MainForm "Update and play" with forged manifest .sig refuses update & leaves version 1.0.8
            serveV9 = true;
            serveTamperedSig = true;
            srv.ServerVersion = "1.0.9";
            form.SelectServer(srv);
            Assert.That(form.CurrentPrimaryCta, Is.EqualTo(PrimaryCtaAction.UpdateAndPlay));
            var badUpdateOk = RunWithWinFormsPump(() => form.RunClientUpdateForTestsAsync(srv), TimeSpan.FromSeconds(15));
            Assert.That(badUpdateOk, Is.False);
            Assert.That(form.LastDialogMessageForTests, Does.Contain("failed verification"));
            Assert.That(ClientHostUpdater.ReadLocalVersion(clientDir), Is.EqualTo("1.0.8"));
            Assert.That(File.Exists(Path.Combine(clientDir, "Data", "patch9.bin")), Is.False);

            // 3. Valid signed 1.0.9 update via MainForm downloads, verifies SHA-256, and stamps version.txt + release-version.txt
            serveTamperedSig = false;
            var goodUpdateOk = RunWithWinFormsPump(() => form.RunClientUpdateForTestsAsync(srv), TimeSpan.FromSeconds(15));
            Assert.That(goodUpdateOk, Is.True);
            Assert.That(File.ReadAllBytes(Path.Combine(clientDir, "Data", "patch9.bin")), Is.EqualTo(updatedDataBytes));
            Assert.That(ClientHostUpdater.ReadLocalVersion(clientDir), Is.EqualTo("1.0.9"));
            Assert.That(File.ReadAllText(Path.Combine(clientDir, "release-version.txt")), Is.EqualTo("1.0.9"));
        }
        finally
        {
            Directory.Delete(clientDir, true);
        }
    }

    [Test]
    public async Task HubFallback_RealBucketZipAndContentAddressedAndTransportErrors_WorkEndToEndAsync()
    {
        var clientDir = Path.Combine(Path.GetTempPath(), "hnmo-hub-fallback-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(clientDir, "game"));
        Directory.CreateDirectory(Path.Combine(clientDir, "Data"));
        File.WriteAllText(Path.Combine(clientDir, "version.txt"), "1.0.6");

        var launcherBytes = "MZ-LAUNCHER-V8"u8.ToArray();
        var gameBytes = "MZ-GAME-V8"u8.ToArray();
        var (pak8, pakManifest8) = BuildValidPak("pak-v8"u8.ToArray());
        var pakSig8 = SignJsonDetached(_keyPair, _pubKeyPem, pakManifest8, PakRepairAndUpdater.PakSignDomain);

        var (pak9, pakManifest9) = BuildValidPak("pak-v9"u8.ToArray());
        var pakSig9 = SignJsonDetached(_keyPair, _pubKeyPem, pakManifest9, PakRepairAndUpdater.PakSignDomain);
        var patch9Bytes = "PATCH-V9-BLOB"u8.ToArray();

        static byte[] BuildZip(params (string EntryPath, byte[] Data)[] files)
        {
            using var ms = new MemoryStream();
            using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
            {
                foreach (var (path, data) in files)
                {
                    var entry = zip.CreateEntry(path, CompressionLevel.NoCompression);
                    using var stream = entry.Open();
                    stream.Write(data, 0, data.Length);
                }
            }

            return ms.ToArray();
        }

        byte[] BuildArchiveManifestBytes(string version, byte[] zipBytes) =>
            Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new
            {
                schemaVersion = 1,
                artifactType = "hnmo-desktop-client",
                file = "HNMO-client.zip",
                platform = "windows",
                arch = "x64",
                version,
                commit = "abc1234",
                size = zipBytes.LongLength,
                sha256 = Convert.ToHexString(SHA256.HashData(zipBytes)).ToLowerInvariant(),
                keyId = ClientHostUpdater.ComputeKeyId(_pubKeyPem),
            }));

        // Matches hnmo-package.yml (7z nested HNMO-client/... folder inside HNMO-client.zip)
        var zip8 = BuildZip(
            ("HNMO-client/HNMO.exe", launcherBytes),
            ("HNMO-client/game/HNMO-game.exe", gameBytes),
            ("HNMO-client/Data/hnmo.pak", pak8),
            ("HNMO-client/Data/hnmo.pak.manifest.json", pakManifest8),
            ("HNMO-client/Data/hnmo.pak.manifest.json.sig", pakSig8),
            ("HNMO-client/version.txt", "1.0.8"u8.ToArray()));
        var manifest8Bytes = BuildArchiveManifestBytes("1.0.8", zip8);
        var manifest8Sig = SignJsonDetached(_keyPair, _pubKeyPem, manifest8Bytes, ClientHostUpdater.ClientManifestSignDomain);
        var latest8Bytes = Encoding.UTF8.GetBytes("{\"schemaVersion\":1,\"artifactType\":\"hnmo-latest\",\"channel\":\"official\",\"version\":\"1.0.8\"}");
        var latest8Sig = SignJsonDetached(_keyPair, _pubKeyPem, latest8Bytes, PakRepairAndUpdater.LatestSignDomain);

        var zip9 = BuildZip(
            ("HNMO-client/HNMO.exe", launcherBytes),
            ("HNMO-client/game/HNMO-game.exe", gameBytes),
            ("HNMO-client/Data/hnmo.pak", pak9),
            ("HNMO-client/Data/hnmo.pak.manifest.json", pakManifest9),
            ("HNMO-client/Data/hnmo.pak.manifest.json.sig", pakSig9),
            ("HNMO-client/Data/patch9.bin", patch9Bytes),
            ("HNMO-client/version.txt", "1.0.9"u8.ToArray()));
        var manifest9Bytes = BuildArchiveManifestBytes("1.0.9", zip9);
        var manifest9Sig = SignJsonDetached(_keyPair, _pubKeyPem, manifest9Bytes, ClientHostUpdater.ClientManifestSignDomain);
        var latest9Bytes = Encoding.UTF8.GetBytes("{\"schemaVersion\":1,\"artifactType\":\"hnmo-latest\",\"channel\":\"official\",\"version\":\"1.0.9\"}");
        var latest9Sig = SignJsonDetached(_keyPair, _pubKeyPem, latest9Bytes, PakRepairAndUpdater.LatestSignDomain);

        var activeHubVersion = "1.0.8";
        var serverMode = "none";
        var tamperHubArchiveSig = false;
        var serveMissingDomainPrefix = false;
        var serveCorruptZipByte = false;
        var serveZipSlip = false;

        using var http = new HttpClient(new AsyncStubHandler(req =>
        {
            if (req.RequestUri!.Host == "down-srv.test")
            {
                return serverMode switch
                {
                    "500" => new HttpResponseMessage(HttpStatusCode.InternalServerError),
                    "404-sig" when req.RequestUri.AbsolutePath.EndsWith(".sig", StringComparison.Ordinal) => new HttpResponseMessage(HttpStatusCode.NotFound),
                    "404-sig" => BytesResponse(Encoding.UTF8.GetBytes("{\"version\":\"1.0.8\",\"files\":[]}"), "application/json"),
                    "403-sig" when req.RequestUri.AbsolutePath.EndsWith(".sig", StringComparison.Ordinal) => new HttpResponseMessage(HttpStatusCode.Forbidden),
                    "403-sig" => BytesResponse(Encoding.UTF8.GetBytes("{\"version\":\"1.0.8\",\"files\":[]}"), "application/json"),
                    "503-sig" when req.RequestUri.AbsolutePath.EndsWith(".sig", StringComparison.Ordinal) => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable),
                    "503-sig" => BytesResponse(Encoding.UTF8.GetBytes("{\"version\":\"1.0.8\",\"files\":[]}"), "application/json"),
                    "http-ex" => throw new HttpRequestException("Connection refused"),
                    "timeout" => throw new TaskCanceledException("Simulated request timeout"),
                    "forged-sig" when req.RequestUri.AbsolutePath.EndsWith(".sig", StringComparison.Ordinal) =>
                        BytesResponse(Encoding.UTF8.GetBytes("{\"schemaVersion\":1,\"algorithm\":\"Ed25519\",\"keyId\":\"0000000000000000\",\"signature\":\"" + Convert.ToBase64String(new byte[64]) + "\"}"), "application/json"),
                    "forged-sig" => BytesResponse(Encoding.UTF8.GetBytes("{\"version\":\"1.0.8\",\"files\":[]}"), "application/json"),
                    _ => new HttpResponseMessage(HttpStatusCode.NotFound),
                };
            }

            if (serveZipSlip)
            {
                var slipZip = BuildZip(("HNMO-client/../../evil.txt", "pwn"u8.ToArray()));
                var slipMan = BuildArchiveManifestBytes("1.0.9", slipZip);
                var slipSig = SignJsonDetached(_keyPair, _pubKeyPem, slipMan, ClientHostUpdater.ClientManifestSignDomain);
                return req.RequestUri.AbsolutePath switch
                {
                    "/latest.json" => BytesResponse(latest9Bytes, "application/json"),
                    "/latest.json.sig" => BytesResponse(latest9Sig, "application/json"),
                    "/releases/1.0.9/HNMO-client.manifest.json" => BytesResponse(slipMan, "application/json"),
                    "/releases/1.0.9/HNMO-client.manifest.json.sig" => BytesResponse(slipSig, "application/json"),
                    "/releases/1.0.9/HNMO-client.zip" => BytesResponse(slipZip, "application/zip"),
                    _ => new HttpResponseMessage(HttpStatusCode.NotFound),
                };
            }

            if (activeHubVersion == "perfile-ca")
            {
                var blob = "CA-BLOB-108"u8.ToArray();
                var shaLower = Convert.ToHexString(SHA256.HashData(blob)).ToLowerInvariant();
                var caLatest = Encoding.UTF8.GetBytes("{\"schemaVersion\":1,\"artifactType\":\"hnmo-latest\",\"channel\":\"official\",\"version\":\"1.0.8\",\"clientManifestUrl\":\"https://hub.test/releases/1.0.8/client-perfile.json\"}");
                var caLatestSig = SignJsonDetached(_keyPair, _pubKeyPem, caLatest, PakRepairAndUpdater.LatestSignDomain);
                var perFileMan = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new
                {
                    version = "1.0.8",
                    minVersion = "1.0.0",
                    forceUpdate = false,
                    brandName = "HNMO",
                    files = new[]
                    {
                        new { path = "Data/ca.bin", sha256 = shaLower, size = blob.Length },
                    },
                }));
                var perFileSig = SignJsonDetached(_keyPair, _pubKeyPem, perFileMan);
                return req.RequestUri.AbsolutePath switch
                {
                    "/latest.json" => BytesResponse(caLatest, "application/json"),
                    "/latest.json.sig" => BytesResponse(caLatestSig, "application/json"),
                    "/releases/1.0.8/client-perfile.json" => BytesResponse(perFileMan, "application/json"),
                    "/releases/1.0.8/client-perfile.json.sig" => BytesResponse(perFileSig, "application/json"),
                    _ when req.RequestUri.AbsolutePath == $"/files/{shaLower}" => BytesResponse(blob, "application/octet-stream"),
                    _ => new HttpResponseMessage(HttpStatusCode.NotFound),
                };
            }

            var isV9 = activeHubVersion == "1.0.9";
            var latestB = isV9 ? latest9Bytes : latest8Bytes;
            var latestS = isV9 ? latest9Sig : latest8Sig;
            var manB = isV9 ? manifest9Bytes : manifest8Bytes;
            var manS = serveMissingDomainPrefix
                ? SignJsonDetached(_keyPair, _pubKeyPem, manB, domainPrefix: null)
                : tamperHubArchiveSig
                    ? Encoding.UTF8.GetBytes("{\"schemaVersion\":1,\"algorithm\":\"Ed25519\",\"keyId\":\"0000000000000000\",\"signature\":\"" + Convert.ToBase64String(new byte[64]) + "\"}")
                    : (isV9 ? manifest9Sig : manifest8Sig);
            var zipB = isV9 ? zip9 : zip8;
            if (serveCorruptZipByte)
            {
                zipB = (byte[])zipB.Clone();
                zipB[^1] ^= 0xFF;
            }

            return req.RequestUri.AbsolutePath switch
            {
                "/latest.json" => BytesResponse(latestB, "application/json"),
                "/latest.json.sig" => BytesResponse(latestS, "application/json"),
                "/releases/1.0.8/HNMO-client.manifest.json" when !isV9 => BytesResponse(manB, "application/json"),
                "/releases/1.0.8/HNMO-client.manifest.json.sig" when !isV9 => BytesResponse(manS, "application/json"),
                "/releases/1.0.8/HNMO-client.zip" when !isV9 => BytesResponse(zipB, "application/zip"),
                "/releases/1.0.9/HNMO-client.manifest.json" when isV9 => BytesResponse(manB, "application/json"),
                "/releases/1.0.9/HNMO-client.manifest.json.sig" when isV9 => BytesResponse(manS, "application/json"),
                "/releases/1.0.9/HNMO-client.zip" when isV9 => BytesResponse(zipB, "application/zip"),
                _ => new HttpResponseMessage(HttpStatusCode.NotFound),
            };
        }));

        try
        {
            // 1. Corrupt local pak & delete .sig -> Repair against real R2 hub layout with NO game server up (websiteUrl = null).
            File.WriteAllBytes(Path.Combine(clientDir, "Data", "hnmo.pak"), "broken"u8.ToArray());
            var repairRes = await PakRepairAndUpdater.RepairAndVerifyAsync(
                http,
                websiteUrl: null,
                hubLatestJsonUrl: "https://hub.test/latest.json",
                clientDir: clientDir,
                language: "en",
                trustedPublicKeysPem: new[] { _pubKeyPem }).ConfigureAwait(false);
            Assert.That(repairRes.IsValid, Is.True, repairRes.Message);
            Assert.That(PakRepairAndUpdater.VerifyLocalFiles(clientDir, new[] { _pubKeyPem }).IsValid, Is.True);
            Assert.That(ClientHostUpdater.ReadLocalVersion(clientDir), Is.EqualTo("1.0.8"));

            // 2. Game server down or unsigned host transition (500, 404 .sig, 503 .sig, HttpRequestException, TaskCanceledException) -> all fall back cleanly to signed hub 1.0.9 zip!
            activeHubVersion = "1.0.9";

            // Loose data of an installation from before the pak, and files of the player beside it. The update deletes
            // none of them: the game reads the pak only (IsHiddenByPak in SeasonDataRoot.cpp) and the player's own files.
            var besidePak = new[] { "Data/Item/old.bmd", "Data_S9/World96/old.map", "Data/Macro.txt", "Data/TexturePacks/mine/a.OZJ" };
            foreach (var rel in besidePak)
            {
                var path = Path.Combine(clientDir, rel);
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllText(path, rel);
            }

            foreach (var failureMode in new[] { "500", "404-sig", "503-sig", "http-ex", "timeout" })
            {
                File.WriteAllText(Path.Combine(clientDir, "version.txt"), "1.0.8");
                serverMode = failureMode;
                var execRes = await PakRepairAndUpdater.ExecuteUpdateAsync(
                    http,
                    websiteUrl: "https://down-srv.test",
                    hubLatestJsonUrl: "https://hub.test/latest.json",
                    clientDir: clientDir,
                    language: "en",
                    allowRunnerHandoff: false,
                    trustedPublicKeysPem: new[] { _pubKeyPem }).ConfigureAwait(false);
                Assert.That(execRes.Outcome, Is.EqualTo(ClientUpdateOutcome.Updated), $"Mode {failureMode}: {execRes.Message}");
                Assert.That(File.ReadAllBytes(Path.Combine(clientDir, "Data", "patch9.bin")), Is.EqualTo(patch9Bytes));
                Assert.That(ClientHostUpdater.ReadLocalVersion(clientDir), Is.EqualTo("1.0.9"));
                Assert.That(File.ReadAllText(Path.Combine(clientDir, "release-version.txt")), Is.EqualTo("1.0.9"));
            }

            Assert.That(File.ReadAllBytes(Path.Combine(clientDir, "Data", "hnmo.pak")), Is.EqualTo(pak9));
            foreach (var rel in besidePak)
            {
                Assert.That(File.ReadAllText(Path.Combine(clientDir, rel)), Is.EqualTo(rel));
            }

            // 2b. RepairAndVerifyAsync with host manifest.json (200) + missing .sig (404) ALSO falls back cleanly to signed hub!
            serverMode = "404-sig";
            File.WriteAllBytes(Path.Combine(clientDir, "Data", "hnmo.pak"), "broken-404sig"u8.ToArray());
            var repair404SigRes = await PakRepairAndUpdater.RepairAndVerifyAsync(
                http,
                websiteUrl: "https://down-srv.test",
                hubLatestJsonUrl: "https://hub.test/latest.json",
                clientDir: clientDir,
                language: "en",
                trustedPublicKeysPem: new[] { _pubKeyPem }).ConfigureAwait(false);
            Assert.That(repair404SigRes.IsValid, Is.True, repair404SigRes.Message);
            Assert.That(PakRepairAndUpdater.VerifyLocalFiles(clientDir, new[] { _pubKeyPem }).IsValid, Is.True);

            // 2c. Without Hub configured, server 404 .sig MUST still fail closed (signature check required).
            File.WriteAllText(Path.Combine(clientDir, "version.txt"), "1.0.8");
            var noHubMissingSigRes = await PakRepairAndUpdater.ExecuteUpdateAsync(
                http,
                websiteUrl: "https://down-srv.test",
                hubLatestJsonUrl: null,
                clientDir: clientDir,
                language: "en",
                trustedPublicKeysPem: new[] { _pubKeyPem }).ConfigureAwait(false);
            Assert.That(noHubMissingSigRes.Outcome, Is.EqualTo(ClientUpdateOutcome.Failed));
            Assert.That(noHubMissingSigRes.Message, Does.Contain("failed verification"));
            Assert.That(noHubMissingSigRes.DiagnosticReason, Does.Contain("signature").Or.Contain("404"));

            // UpToDate short-circuit when already on 1.0.9
            File.WriteAllText(Path.Combine(clientDir, "version.txt"), "1.0.9");
            var upToDateRes = await PakRepairAndUpdater.ExecuteUpdateAsync(
                http, "https://down-srv.test", "https://hub.test/latest.json", clientDir, "en", trustedPublicKeysPem: new[] { _pubKeyPem }).ConfigureAwait(false);
            Assert.That(upToDateRes.Outcome, Is.EqualTo(ClientUpdateOutcome.UpToDate));

            // 3. Forged or 403 server signature MUST still fail closed even with hub configured (never silently ignore non-404 signature errors).
            foreach (var badSigMode in new[] { "forged-sig", "403-sig" })
            {
                File.WriteAllText(Path.Combine(clientDir, "version.txt"), "1.0.8");
                serverMode = badSigMode;
                var forgedServerRes = await PakRepairAndUpdater.ExecuteUpdateAsync(
                    http, "https://down-srv.test", "https://hub.test/latest.json", clientDir, "en", trustedPublicKeysPem: new[] { _pubKeyPem }).ConfigureAwait(false);
                Assert.That(forgedServerRes.Outcome, Is.EqualTo(ClientUpdateOutcome.Failed), $"Mode {badSigMode}");
                Assert.That(forgedServerRes.Message, Does.Contain("failed verification"));
                Assert.That(forgedServerRes.DiagnosticReason, Is.Not.Null.And.Not.Empty);
            }

            // 4. Negative hub controls: missing domain prefix, forged archive .sig, corrupt zip hash, ZipSlip
            serverMode = "404";
            serveMissingDomainPrefix = true;
            var badDomainRes = await PakRepairAndUpdater.ExecuteUpdateAsync(
                http, null, "https://hub.test/latest.json", clientDir, "en", trustedPublicKeysPem: new[] { _pubKeyPem }).ConfigureAwait(false);
            Assert.That(badDomainRes.Outcome, Is.EqualTo(ClientUpdateOutcome.Failed));

            serveMissingDomainPrefix = false;
            tamperHubArchiveSig = true;
            var badSigRes = await PakRepairAndUpdater.ExecuteUpdateAsync(
                http, null, "https://hub.test/latest.json", clientDir, "en", trustedPublicKeysPem: new[] { _pubKeyPem }).ConfigureAwait(false);
            Assert.That(badSigRes.Outcome, Is.EqualTo(ClientUpdateOutcome.Failed));

            tamperHubArchiveSig = false;
            serveCorruptZipByte = true;
            var badHashRes = await PakRepairAndUpdater.ExecuteUpdateAsync(
                http, null, "https://hub.test/latest.json", clientDir, "en", trustedPublicKeysPem: new[] { _pubKeyPem }).ConfigureAwait(false);
            Assert.That(badHashRes.Outcome, Is.EqualTo(ClientUpdateOutcome.Failed));
            Assert.That(badHashRes.Message, Does.Contain("failed verification"));
            Assert.That(badHashRes.DiagnosticReason, Does.Contain("hash").Or.Contain("SHA-256").Or.Contain("match"));

            serveCorruptZipByte = false;
            serveZipSlip = true;
            var slipRes = await PakRepairAndUpdater.ExecuteUpdateAsync(
                http, null, "https://hub.test/latest.json", clientDir, "en", trustedPublicKeysPem: new[] { _pubKeyPem }).ConfigureAwait(false);
            Assert.That(slipRes.Outcome, Is.EqualTo(ClientUpdateOutcome.Failed));
            Assert.That(slipRes.Message, Does.Contain("failed verification"));
            Assert.That(slipRes.DiagnosticReason, Does.Contain("escapes").Or.Contain("Zip").Or.Contain("path").Or.Contain("Unsafe"));

            // 5. Content-addressed per-file hub fallback downloads from <hubRoot>/files/<sha256> cleanly.
            serveZipSlip = false;
            File.WriteAllText(Path.Combine(clientDir, "version.txt"), "1.0.7");
            activeHubVersion = "perfile-ca";
            var caRes = await PakRepairAndUpdater.ExecuteUpdateAsync(
                http, null, "https://hub.test/latest.json", clientDir, "en", trustedPublicKeysPem: new[] { _pubKeyPem }).ConfigureAwait(false);
            Assert.That(caRes.Outcome, Is.EqualTo(ClientUpdateOutcome.Updated), caRes.Message);
            Assert.That(File.ReadAllBytes(Path.Combine(clientDir, "Data", "ca.bin")), Is.EqualTo("CA-BLOB-108"u8.ToArray()));
        }
        finally
        {
            Directory.Delete(clientDir, true);
        }
    }

    [Test]
    [Apartment(ApartmentState.STA)]
    public void MainForm_LoadServerLogoAsync_CancelsOnCloseAndDisposesLateBitmap()
    {
        var tcs = new TaskCompletionSource<HttpResponseMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        var observedTokens = new System.Collections.Concurrent.ConcurrentBag<CancellationToken>();

        using var http = new HttpClient(new AsyncTaskStubHandler((_, ct) =>
        {
            observedTokens.Add(ct);
            return tcs.Task;
        }));

        // 1. Closing MainForm cancels in-flight HTTP request immediately.
        using (var form = new MainForm(null, http))
        {
            var entry = new SavedServerEntry
            {
                ServerId = "logo-cancel",
                Name = "Cancel Realm",
                Host = "127.0.0.1",
                Port = 49406,
            };
            form.SetTestServers(new[] { entry });
            form.ShowInTaskbar = false;
            form.Location = new System.Drawing.Point(-2000, -2000);
            form.Show();

            entry.LogoUrl = "https://logo.test/icon.png";
            var loadTask = form.LoadServerLogoForTestsAsync(entry);
            Assert.That(observedTokens, Is.Not.Empty);
            Assert.That(observedTokens.All(t => t.CanBeCanceled && !t.IsCancellationRequested), Is.True);

            form.Close();
            Assert.That(observedTokens.All(t => t.IsCancellationRequested), Is.True);

            tcs.TrySetCanceled();
            RunWithWinFormsPump(() => loadTask, TimeSpan.FromSeconds(5));
            Assert.That(form.LogoCacheCountForTests, Is.EqualTo(0));
        }

        // 2. Late response completing after Close() discards decoded Bitmap safely with zero exceptions or cache leak.
        using var pngBmp = new System.Drawing.Bitmap(1, 1);
        using var pngMs = new MemoryStream();
        pngBmp.Save(pngMs, System.Drawing.Imaging.ImageFormat.Png);
        var pngBytes = pngMs.ToArray();

        var lateTcs = new TaskCompletionSource<HttpResponseMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var lateHttp = new HttpClient(new AsyncTaskStubHandler((_, _) => lateTcs.Task));
        using var lateForm = new MainForm(null, lateHttp);
        var lateEntry = new SavedServerEntry
        {
            ServerId = "logo-late",
            Name = "Late Realm",
            Host = "127.0.0.1",
            Port = 49406,
        };
        lateForm.SetTestServers(new[] { lateEntry });
        lateForm.ShowInTaskbar = false;
        lateForm.Location = new System.Drawing.Point(-2000, -2000);
        lateForm.Show();

        lateEntry.LogoUrl = "https://logo.test/late.png";
        var lateTask = lateForm.LoadServerLogoForTestsAsync(lateEntry);
        lateForm.Close();

        // Fulfill with a real PNG after Close() already cancelled lifetime CTS and tore down UI controls.
        lateTcs.SetResult(BytesResponse(pngBytes, "image/png"));
        RunWithWinFormsPump(() => lateTask, TimeSpan.FromSeconds(5));
        Assert.That(lateForm.LogoCacheCountForTests, Is.EqualTo(0));
    }

    private static void RunWithWinFormsPump(Func<Task> work, TimeSpan timeout)
    {
        var task = work();
        var deadline = DateTime.UtcNow + timeout;
        while (!task.IsCompleted && DateTime.UtcNow < deadline)
        {
            Application.DoEvents();
            Thread.Sleep(10);
        }

        Assert.That(task.IsCompleted, Is.True, "Timed out waiting for async WinForms operation.");
        task.GetAwaiter().GetResult();
    }

    private static T RunWithWinFormsPump<T>(Func<Task<T>> work, TimeSpan timeout)
    {
        var task = work();
        var deadline = DateTime.UtcNow + timeout;
        while (!task.IsCompleted && DateTime.UtcNow < deadline)
        {
            Application.DoEvents();
            Thread.Sleep(10);
        }

        Assert.That(task.IsCompleted, Is.True, "Timed out waiting for async WinForms operation.");
        return task.GetAwaiter().GetResult();
    }

    private static HttpResponseMessage BytesResponse(byte[] bytes, string mediaType) =>
        new(HttpStatusCode.OK)
        {
            Content = new ByteArrayContent(bytes) { Headers = { ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue(mediaType) } },
        };

    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(responder(request));
    }

    private sealed class AsyncStubHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            try
            {
                return Task.FromResult(responder(request));
            }
            catch (Exception ex)
            {
                return Task.FromException<HttpResponseMessage>(ex);
            }
        }
    }

    private sealed class AsyncTaskStubHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            responder(request, cancellationToken);
    }
}
