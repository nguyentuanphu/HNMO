// <copyright file="ClientUpdaterHardeningTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ClientLauncher.Tests;

using System.Buffers.Binary;
using System.IO;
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

            // Legacy updater wrote higher client-version.txt alongside older version.txt
            File.WriteAllText(Path.Combine(dir, "client-version.txt"), "1.0.7");
            Assert.That(ClientHostUpdater.ReadLocalVersion(dir), Is.EqualTo("1.0.7"));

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
            Assert.That(latest.ClientManifestUrl, Is.EqualTo("https://hub.test/releases/1.0.8/manifest-windows-x64-client.json"));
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
            Assert.That(execMissing.Message, Does.Contain("signature"));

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
            Assert.That(form.LastDialogMessageForTests, Does.Contain("signature"));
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
}
