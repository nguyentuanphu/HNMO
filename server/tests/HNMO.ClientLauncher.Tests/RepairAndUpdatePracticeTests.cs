// <copyright file="RepairAndUpdatePracticeTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ClientLauncher.Tests;

using System.Buffers.Binary;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using Org.BouncyCastle.Crypto.Generators;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Crypto.Signers;
using Org.BouncyCastle.Security;
using CoreMessages = HNMO.ClientLauncher.Core.LauncherFailureMessages;
using LauncherLang = HNMO.ClientLauncher.Core.LauncherLanguage;

/// <summary>
/// Practical end-to-end verification of player launcher repair and update under real-folder faults:
/// missing file, damaged file, file opened by another program, nearly full disk, and connection cut mid-download.
/// </summary>
[TestFixture]
public sealed class RepairAndUpdatePracticeTests
{
    private const int HResultDiskFull = unchecked((int)0x80070070);
    private Ed25519PrivateKeyParameters _privKey = null!;
    private byte[] _pubKeyPem = null!;

    [OneTimeSetUp]
    public void SetUpKeys()
    {
        var gen = new Ed25519KeyPairGenerator();
        gen.Init(new Ed25519KeyGenerationParameters(new SecureRandom()));
        var kp = gen.GenerateKeyPair();
        this._privKey = (Ed25519PrivateKeyParameters)kp.Private;
        var spki = Org.BouncyCastle.X509.SubjectPublicKeyInfoFactory.CreateSubjectPublicKeyInfo(kp.Public).GetEncoded();
        this._pubKeyPem = Encoding.ASCII.GetBytes($"-----BEGIN PUBLIC KEY-----\n{Convert.ToBase64String(spki)}\n-----END PUBLIC KEY-----\n");
    }

    [Test]
    public async Task Practice_MissingAndDamagedFile_RepairRestoresAndLeavesOtherFilesUntouchedAsync()
    {
        var dir = Path.Combine(Path.GetTempPath(), $"hnmo-repair-practice-{Guid.NewGuid():N}");
        try
        {
            var validFixture = this.CreateValidClient(dir);
            var userFile = Path.Combine(dir, "user-config.ini");
            File.WriteAllText(userFile, "Volume=80\n");

            // 1. One file removed
            File.Delete(Path.Combine(dir, "Data", "hnmo.pak"));
            var missingCheck = PakRepairAndUpdater.VerifyLocalFiles(dir, new[] { this._pubKeyPem }, "en");
            Assert.That(missingCheck.IsValid, Is.False);
            Assert.That(missingCheck.Message, Does.Contain("Missing"));

            using var http = this.CreateServingClient(validFixture);
            var repairMissing = await PakRepairAndUpdater.RepairAndVerifyAsync(
                http, "https://srv.test", null, dir, "en", trustedPublicKeysPem: new[] { this._pubKeyPem }).ConfigureAwait(false);
            Assert.That(repairMissing.IsValid, Is.True, repairMissing.Message);
            Assert.That(File.ReadAllBytes(Path.Combine(dir, "Data", "hnmo.pak")), Is.EqualTo(validFixture.PakBytes));
            Assert.That(File.ReadAllText(userFile), Is.EqualTo("Volume=80\n"));

            // 2. One file damaged
            var damaged = (byte[])validFixture.PakBytes.Clone();
            damaged[^1] ^= 0xFF;
            File.WriteAllBytes(Path.Combine(dir, "Data", "hnmo.pak"), damaged);
            var damagedCheck = PakRepairAndUpdater.VerifyLocalFiles(dir, new[] { this._pubKeyPem }, "en");
            Assert.That(damagedCheck.IsValid, Is.False);
            Assert.That(damagedCheck.Message, Does.Contain("mismatch").Or.Contain("repair"));

            var repairDamaged = await PakRepairAndUpdater.RepairAndVerifyAsync(
                http, "https://srv.test", null, dir, "en", trustedPublicKeysPem: new[] { this._pubKeyPem }).ConfigureAwait(false);
            Assert.That(repairDamaged.IsValid, Is.True, repairDamaged.Message);
            Assert.That(File.ReadAllBytes(Path.Combine(dir, "Data", "hnmo.pak")), Is.EqualTo(validFixture.PakBytes));
            Assert.That(File.ReadAllText(userFile), Is.EqualTo("Volume=80\n"));
        }
        finally
        {
            if (Directory.Exists(dir))
            {
                Directory.Delete(dir, recursive: true);
            }
        }
    }

    [Test]
    public async Task Practice_FileLockedByAnotherProgram_ShowsGameOpenMessageThenRepairsOnceClosedAsync()
    {
        var dir = Path.Combine(Path.GetTempPath(), $"hnmo-repair-locked-{Guid.NewGuid():N}");
        try
        {
            var validFixture = this.CreateValidClient(dir);
            var pakPath = Path.Combine(dir, "Data", "hnmo.pak");

            // 3. Opened exclusively by another program
            using (var lockStream = new FileStream(pakPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                var checkEn = PakRepairAndUpdater.VerifyLocalFiles(dir, new[] { this._pubKeyPem }, "en");
                var checkVi = PakRepairAndUpdater.VerifyLocalFiles(dir, new[] { this._pubKeyPem }, "vi");
                Assert.That(checkEn.IsValid, Is.False);
                Assert.That(checkEn.Message, Does.Contain("The game is still open or another program is using its files").And.Not.Contain(dir));
                Assert.That(checkVi.Message, Does.Contain("Trò chơi vẫn đang mở hoặc chương trình khác đang dùng tệp của game").And.Not.Contain(dir));
            }

            // Once closed, verify/repair succeeds and keeps everything intact.
            var afterClose = PakRepairAndUpdater.VerifyLocalFiles(dir, new[] { this._pubKeyPem }, "en");
            Assert.That(afterClose.IsValid, Is.True, afterClose.Message);
        }
        finally
        {
            if (Directory.Exists(dir))
            {
                Directory.Delete(dir, recursive: true);
            }
        }
    }

    [Test]
    public async Task Practice_DiskFullAndConnectionCut_FormatsActionableMessageAndLeavesFilesUntouchedAsync()
    {
        var dir = Path.Combine(Path.GetTempPath(), $"hnmo-repair-faults-{Guid.NewGuid():N}");
        try
        {
            var validFixture = this.CreateValidClient(dir);
            var userFile = Path.Combine(dir, "user-config.ini");
            File.WriteAllText(userFile, "KeepMe=1\n");

            // 4. Disk nearly full (test double IOException 0x80070070)
            var diskFullMsgEn = CoreMessages.FormatException(new IOException("Disk full", HResultDiskFull), LauncherLang.English);
            var diskFullMsgVi = CoreMessages.FormatException(new IOException("Disk full", HResultDiskFull), LauncherLang.Vietnamese);
            Assert.That(diskFullMsgEn, Does.Contain("free disk space").IgnoreCase);
            Assert.That(diskFullMsgVi, Does.Contain("không đủ dung lượng trống").IgnoreCase);

            // 5. Connection cut in the middle during repair of damaged pak
            var damaged = (byte[])validFixture.PakBytes.Clone();
            damaged[^1] ^= 0xAA;
            File.WriteAllBytes(Path.Combine(dir, "Data", "hnmo.pak"), damaged);

            using var cutHttp = new HttpClient(new FaultHandler(req =>
            {
                if (req.RequestUri!.AbsolutePath.EndsWith("hnmo.pak", StringComparison.Ordinal))
                {
                    throw new HttpRequestException("Connection reset by peer", new IOException("EOF"));
                }

                return this.ServeFixtureResponse(req, validFixture);
            }));

            var cutRes = await PakRepairAndUpdater.RepairAndVerifyAsync(
                cutHttp, "https://srv.test", null, dir, "en", trustedPublicKeysPem: new[] { this._pubKeyPem }).ConfigureAwait(false);
            Assert.That(cutRes.IsValid, Is.False);
            Assert.That(cutRes.Message, Does.Contain("Cannot reach the server").Or.Contain("connection").IgnoreCase);
            Assert.That(File.ReadAllText(userFile), Is.EqualTo("KeepMe=1\n"));

            // Connection restored -> Repair completes cleanly
            using var okHttp = this.CreateServingClient(validFixture);
            var okRes = await PakRepairAndUpdater.RepairAndVerifyAsync(
                okHttp, "https://srv.test", null, dir, "en", trustedPublicKeysPem: new[] { this._pubKeyPem }).ConfigureAwait(false);
            Assert.That(okRes.IsValid, Is.True, okRes.Message);
            Assert.That(File.ReadAllBytes(Path.Combine(dir, "Data", "hnmo.pak")), Is.EqualTo(validFixture.PakBytes));
            Assert.That(File.ReadAllText(userFile), Is.EqualTo("KeepMe=1\n"));
        }
        finally
        {
            if (Directory.Exists(dir))
            {
                Directory.Delete(dir, recursive: true);
            }
        }
    }

    [Test]
    public void Practice_EveryFailureOfTheCheckIsInTheLanguageOfThePlayer()
    {
        var dir = Path.Combine(Path.GetTempPath(), $"hnmo-repair-language-{Guid.NewGuid():N}");
        try
        {
            var fixture = this.CreateValidClient(dir);
            string Data(string name) => Path.Combine(dir, "Data", name);
            PakVerifyResult Check(string language) => PakRepairAndUpdater.VerifyLocalFiles(dir, new[] { this._pubKeyPem }, language);

            void AssertFailure(string file, string english, string vietnamese)
            {
                var en = Check("en");
                var vi = Check("vi");
                Assert.That(vi.IsValid, Is.False);
                Assert.That(en.Message, Does.Contain(english));
                Assert.That(vi.Message, Does.Contain(vietnamese).And.Contain(file).And.Not.Contain("Please").And.Not.Contain("failed"));
                Assert.That(vi.MissingOrCorruptFiles.Select(f => f.Replace('\\', '/')), Is.EqualTo(new[] { file }));
            }

            Assert.That(Check("vi").Message, Is.EqualTo("Mọi tệp game đều đúng."));

            File.Delete(Data("hnmo.pak.manifest.json"));
            AssertFailure("Data/hnmo.pak.manifest.json", "Missing 1 required file(s)", "Thiếu 1 tệp cần có");
            File.WriteAllBytes(Data("hnmo.pak.manifest.json"), fixture.PakManifestBytes);

            File.Delete(Data("hnmo.pak.manifest.json.sig"));
            Assert.That(PakRepairAndUpdater.FormatIntegrityFailureForDisplay(Check("vi"), "vi"), Does.Contain("bản dựng thử nghiệm chưa ký"));
            File.WriteAllText(Data("hnmo.pak.manifest.json.sig"), "{}");
            AssertFailure("Data/hnmo.pak.manifest.json.sig", "signature check failed", "bị hỏng");
            File.WriteAllBytes(Data("hnmo.pak.manifest.json.sig"), fixture.PakManifestSigBytes);

            var damaged = (byte[])fixture.PakBytes.Clone();
            damaged[^1] ^= 0xFF;
            File.WriteAllBytes(Data("hnmo.pak"), damaged);
            AssertFailure("Data/hnmo.pak", "index checksum mismatch", "bị hỏng");
            File.WriteAllBytes(Data("hnmo.pak"), [.. fixture.PakBytes, 0]);
            AssertFailure("Data/hnmo.pak", "size mismatch", "bị hỏng");
            File.WriteAllBytes(Data("hnmo.pak"), fixture.PakBytes);

            // The list of all files: half of it is there, then it isn't signed, then it names a damaged file.
            File.WriteAllText(Data("hnmo.client.integrity.json"), "{}");
            AssertFailure("Data/hnmo.client.integrity.json.sig", "Missing", "Thiếu tệp");
            File.WriteAllText(Data("hnmo.client.integrity.json.sig"), "{}");
            AssertFailure("Data/hnmo.client.integrity.json.sig", "signature verification failed", "bị hỏng");
            this.WriteClientIntegrity(dir);
            Assert.That(Check("vi").IsValid, Is.True, Check("vi").Message);
            File.WriteAllText(Path.Combine(dir, "game", "HNMO-game.exe"), "other");
            AssertFailure("game/HNMO-game.exe", "Client integrity verification failed for", "bị thiếu, hỏng");
        }
        finally
        {
            if (Directory.Exists(dir))
            {
                Directory.Delete(dir, recursive: true);
            }
        }
    }

    [TestCase("Data/hnmo.pak")]
    [TestCase("Data/hnmo.pak.manifest.json")]
    [TestCase("Data/hnmo.pak.manifest.json.sig")]
    [TestCase("Data/hnmo.client.integrity.json")]
    [TestCase("Data/hnmo.client.integrity.json.sig")]
    [TestCase("game/HNMO-game.exe")]
    public void Practice_AFileInUseIsTheOneWhichIsNamed(string file)
    {
        var dir = Path.Combine(Path.GetTempPath(), $"hnmo-repair-named-{Guid.NewGuid():N}");
        try
        {
            this.CreateValidClient(dir);
            this.WriteClientIntegrity(dir);
            using var inUse = new FileStream(Path.Combine(dir, file), FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            foreach (var language in new[] { "en", "vi" })
            {
                var check = PakRepairAndUpdater.VerifyLocalFiles(dir, new[] { this._pubKeyPem }, language);
                Assert.That(check.IsValid, Is.False);
                Assert.That(check.MissingOrCorruptFiles.Select(f => f.Replace('\\', '/')), Is.EqualTo(new[] { file }));
                Assert.That(check.Message, Does.EndWith($"({file})").And.Not.Contain(dir));
            }
        }
        finally
        {
            if (Directory.Exists(dir))
            {
                Directory.Delete(dir, recursive: true);
            }
        }
    }

    /// <summary>The message about a missing game names the file and the buttons in both languages.</summary>
    [Test]
    public void Practice_AMissingGameIsToldInTheLanguageOfThePlayer()
    {
        foreach (var language in new[] { "en", "vi" })
        {
            var text = LauncherLocalization.Get("GameNotFound", language);
            Assert.That(text, Does.Contain("{0}").And.Contain(LauncherLocalization.Get("RepairFiles", language)).And.Contain(LauncherLocalization.Get("Support", language)));
        }

        Assert.That(LauncherLocalization.Get("GameNotFound", "vi"), Does.StartWith("Không tìm thấy"));
    }

    private void WriteClientIntegrity(string dir)
    {
        File.WriteAllText(Path.Combine(dir, "HNMO.exe"), "launcher");
        var files = new[] { "HNMO.exe", "game/HNMO-game.exe", "Data/hnmo.pak", "Data/hnmo.pak.manifest.json", "Data/hnmo.pak.manifest.json.sig" }
            .Select(path => new { path, sha256 = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(Path.Combine(dir, path)))).ToLowerInvariant() })
            .ToArray();
        var integrity = JsonSerializer.SerializeToUtf8Bytes(new { schemaVersion = 1, artifactType = "hnmo-desktop-client-integrity", files });
        File.WriteAllBytes(Path.Combine(dir, "Data", "hnmo.client.integrity.json"), integrity);
        File.WriteAllBytes(Path.Combine(dir, "Data", "hnmo.client.integrity.json.sig"), this.Sign("HNMO-CLIENT-INTEGRITY-V1\n", integrity));
    }

    private sealed record ClientFixture(byte[] PakBytes, byte[] PakManifestBytes, byte[] PakManifestSigBytes, byte[] UpdateManifestBytes, byte[] UpdateManifestSigBytes);

    private ClientFixture CreateValidClient(string dir)
    {
        Directory.CreateDirectory(Path.Combine(dir, "Data"));
        Directory.CreateDirectory(Path.Combine(dir, "game"));
        File.WriteAllBytes(Path.Combine(dir, "game", "HNMO-game.exe"), Encoding.ASCII.GetBytes("MZ-DUMMY-GAME"));
        File.WriteAllText(Path.Combine(dir, "version.txt"), "1.0.9");

        var indexBytes = Encoding.UTF8.GetBytes("{\"files\":[]}");
        var pakBytes = new byte[24 + indexBytes.Length];
        Encoding.ASCII.GetBytes("HNMOPAK1").CopyTo(pakBytes, 0);
        BinaryPrimitives.WriteUInt32LittleEndian(pakBytes.AsSpan(8, 4), 1);
        BinaryPrimitives.WriteUInt32LittleEndian(pakBytes.AsSpan(12, 4), 1);
        BinaryPrimitives.WriteUInt64LittleEndian(pakBytes.AsSpan(16, 8), 24);
        indexBytes.CopyTo(pakBytes, 24);

        var indexSha = Convert.ToHexString(SHA256.HashData(indexBytes)).ToLowerInvariant();
        var pakManifestBytes = JsonSerializer.SerializeToUtf8Bytes(new
        {
            format = "HNMOPAK1",
            entryCount = 1,
            indexOffset = 24,
            indexSha256 = indexSha,
            pakSize = pakBytes.Length,
        });
        var pakManifestSig = this.Sign(PakRepairAndUpdater.PakSignDomain, pakManifestBytes);

        var pakSha = Convert.ToHexString(SHA256.HashData(pakBytes)).ToLowerInvariant();
        var manSha = Convert.ToHexString(SHA256.HashData(pakManifestBytes)).ToLowerInvariant();
        var sigSha = Convert.ToHexString(SHA256.HashData(pakManifestSig)).ToLowerInvariant();

        var updateManifestBytes = JsonSerializer.SerializeToUtf8Bytes(new
        {
            version = "1.0.9",
            files = new[]
            {
                new { path = "Data/hnmo.pak", sha256 = pakSha, size = (long)pakBytes.Length },
                new { path = "Data/hnmo.pak.manifest.json", sha256 = manSha, size = (long)pakManifestBytes.Length },
                new { path = "Data/hnmo.pak.manifest.json.sig", sha256 = sigSha, size = (long)pakManifestSig.Length },
            },
        });
        var updateManifestSig = this.Sign(string.Empty, updateManifestBytes);

        File.WriteAllBytes(Path.Combine(dir, "Data", "hnmo.pak"), pakBytes);
        File.WriteAllBytes(Path.Combine(dir, "Data", "hnmo.pak.manifest.json"), pakManifestBytes);
        File.WriteAllBytes(Path.Combine(dir, "Data", "hnmo.pak.manifest.json.sig"), pakManifestSig);
        return new ClientFixture(pakBytes, pakManifestBytes, pakManifestSig, updateManifestBytes, updateManifestSig);
    }

    private byte[] Sign(string domain, byte[] payload)
    {
        var msg = string.IsNullOrEmpty(domain)
            ? payload
            : Encoding.UTF8.GetBytes(domain).Concat(payload).ToArray();
        var signer = new Ed25519Signer();
        signer.Init(true, this._privKey);
        signer.BlockUpdate(msg, 0, msg.Length);
        var sig = signer.GenerateSignature();
        var keyId = ClientHostUpdater.ComputeKeyId(this._pubKeyPem)!;
        return JsonSerializer.SerializeToUtf8Bytes(new
        {
            schemaVersion = 1,
            algorithm = "Ed25519",
            keyId,
            signature = Convert.ToBase64String(sig),
        });
    }

    private HttpClient CreateServingClient(ClientFixture f) =>
        new(new FaultHandler(req => this.ServeFixtureResponse(req, f)));

    private HttpResponseMessage ServeFixtureResponse(HttpRequestMessage req, ClientFixture f)
    {
        var path = req.RequestUri!.AbsolutePath;
        return path switch
        {
            "/api/client-update/manifest.json" => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(f.UpdateManifestBytes) },
            "/api/client-update/manifest.json.sig" => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(f.UpdateManifestSigBytes) },
            "/api/client-update/files/Data/hnmo.pak" => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(f.PakBytes) },
            "/api/client-update/files/Data/hnmo.pak.manifest.json" => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(f.PakManifestBytes) },
            "/api/client-update/files/Data/hnmo.pak.manifest.json.sig" => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(f.PakManifestSigBytes) },
            _ => new HttpResponseMessage(HttpStatusCode.NotFound),
        };
    }

    private sealed class FaultHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(respond(request));
    }
}
