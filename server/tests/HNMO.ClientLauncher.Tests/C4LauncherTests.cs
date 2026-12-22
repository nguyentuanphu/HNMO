// <copyright file="C4LauncherTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ClientLauncher.Tests;

using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using NUnit.Framework;
using Org.BouncyCastle.Crypto.Generators;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Crypto.Signers;
using Org.BouncyCastle.OpenSsl;
using Org.BouncyCastle.Security;

/// <summary>
/// Unit tests for C4 launcher features (hnmo://join, DPAPI Remember me, LAN discovery, pak repair, problem report).
/// </summary>
[TestFixture]
[SupportedOSPlatform("windows")]
public class C4LauncherTests
{
    [Test]
    public void TryParseJoinUri_SupportsLocalhostLanAndTailscaleAndRejectsInvalid()
    {
        Assert.That(
            UriSchemeRegistrar.TryParseJoinUri(
                "hnmo://join?host=100.64.12.34&port=44506&name=HNMO%20S9&season=s9&url=https://s9.ts.net&serverId=abc123",
                out var req),
            Is.True);
        Assert.That(req, Is.Not.Null);
        Assert.That(req!.Host, Is.EqualTo("100.64.12.34"));
        Assert.That(req.Port, Is.EqualTo(44506));
        Assert.That(req.Name, Is.EqualTo("HNMO S9"));
        Assert.That(req.Season, Is.EqualTo("s9"));
        Assert.That(req.WebsiteUrl, Is.EqualTo("https://s9.ts.net"));
        Assert.That(req.ServerId, Is.EqualTo("abc123"));

        Assert.That(UriSchemeRegistrar.TryParseJoinUri("https://example.com", out _), Is.False);
        Assert.That(UriSchemeRegistrar.TryParseJoinUri("hnmo://join?port=44406", out _), Is.False);
        Assert.That(UriSchemeRegistrar.TryParseJoinUri("hnmo://join?host=localhost&port=99999", out _), Is.False);
    }

    [Test]
    public void DpapiCredentialStore_EncryptsOnDiskAndRoundTrips()
    {
        var tmpDir = Path.Combine(Path.GetTempPath(), $"hnmo_dpapi_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tmpDir);
        try
        {
            var credsPath = Path.Combine(tmpDir, "creds.json");
            var store = new DpapiCredentialStore(credsPath);
            store.Save("srv1", "player1", "SecretPass!123");

            var rawDisk = File.ReadAllText(credsPath, Encoding.UTF8);
            Assert.That(rawDisk, Does.Not.Contain("SecretPass!123"));

            Assert.That(store.TryLoad("srv1", out var user, out var pass), Is.True);
            Assert.That(user, Is.EqualTo("player1"));
            Assert.That(pass, Is.EqualTo("SecretPass!123"));

            store.Clear("srv1");
            Assert.That(store.TryLoad("srv1", out _, out _), Is.False);
        }
        finally
        {
            Directory.Delete(tmpDir, recursive: true);
        }
    }

    [Test]
    public void LanServerDiscovery_TryParseBeacon_ParsesValidAndRejectsInvalid()
    {
        var json = "{\"serverId\":\"s1\",\"name\":\"LAN Realm\",\"connectPort\":44406,\"webPort\":8080,\"status\":\"online\",\"playersOnline\":5,\"version\":\"1.0.7\"}";
        Assert.That(LanServerDiscovery.TryParseBeacon(json, "192.168.1.42", out var entry), Is.True);
        Assert.That(entry, Is.Not.Null);
        Assert.That(entry!.Host, Is.EqualTo("192.168.1.42"));
        Assert.That(entry.WebsiteUrl, Is.EqualTo("http://192.168.1.42:8080"));
        Assert.That(entry.IsLanDiscovered, Is.True);

        Assert.That(LanServerDiscovery.TryParseBeacon("{\"foo\":1}", "192.168.1.42", out _), Is.False);
    }

    [Test]
    public void PakRepairAndUpdater_VerifiesValidAndDetectsTamperedPak()
    {
        var tmpDir = Path.Combine(Path.GetTempPath(), $"hnmo_pak_repair_{Guid.NewGuid():N}");
        Directory.CreateDirectory(Path.Combine(tmpDir, "game"));
        Directory.CreateDirectory(Path.Combine(tmpDir, "Data"));
        try
        {
            File.WriteAllText(Path.Combine(tmpDir, "game", "HNMO-game.exe"), "exe");
            var (pakBytes, manifestBytes) = ClientUpdaterHardeningTests.BuildValidPak();
            var (keyPair, pubPem) = ClientUpdaterHardeningTests.GenerateTestEd25519KeyPair();
            var sigBytes = ClientUpdaterHardeningTests.SignJsonDetached(keyPair, pubPem, manifestBytes, PakRepairAndUpdater.PakSignDomain);

            var pakPath = Path.Combine(tmpDir, "Data", "hnmo.pak");
            var manifestPath = Path.Combine(tmpDir, "Data", "hnmo.pak.manifest.json");
            var sigPath = Path.Combine(tmpDir, "Data", "hnmo.pak.manifest.json.sig");
            File.WriteAllBytes(pakPath, pakBytes);
            File.WriteAllBytes(manifestPath, manifestBytes);
            File.WriteAllBytes(sigPath, sigBytes);

            var ok = PakRepairAndUpdater.VerifyLocalFiles(tmpDir, new[] { pubPem });
            Assert.That(ok.IsValid, Is.True);

            // Deleted .sig -> MUST fail closed (matching C++ HnmoPak.cpp)
            File.Delete(sigPath);
            var missingSig = PakRepairAndUpdater.VerifyLocalFiles(tmpDir, new[] { pubPem });
            Assert.That(missingSig.IsValid, Is.False);
            Assert.That(missingSig.MissingOrCorruptFiles, Does.Contain(Path.Combine("Data", "hnmo.pak.manifest.json.sig")));

            // Forged .sig -> MUST fail closed
            var (_, wrongPubPem) = ClientUpdaterHardeningTests.GenerateTestEd25519KeyPair();
            File.WriteAllBytes(sigPath, sigBytes);
            var forgedSig = PakRepairAndUpdater.VerifyLocalFiles(tmpDir, new[] { wrongPubPem });
            Assert.That(forgedSig.IsValid, Is.False);
            Assert.That(forgedSig.MissingOrCorruptFiles, Does.Contain(Path.Combine("Data", "hnmo.pak.manifest.json.sig")));

            // Tamper with hnmo.pak index -> must fail
            var indexOffset = (int)System.Buffers.Binary.BinaryPrimitives.ReadUInt64LittleEndian(pakBytes.AsSpan(16, 8));
            var tampered = (byte[])pakBytes.Clone();
            tampered[indexOffset] ^= 0xFF;
            File.WriteAllBytes(pakPath, tampered);
            var bad = PakRepairAndUpdater.VerifyLocalFiles(tmpDir, new[] { pubPem });
            Assert.That(bad.IsValid, Is.False);
            Assert.That(bad.MissingOrCorruptFiles, Does.Contain(Path.Combine("Data", "hnmo.pak")));

            // Restore pak and tamper manifest (signed for old manifest) -> fails signature check
            File.WriteAllBytes(pakPath, pakBytes);
            File.WriteAllText(manifestPath, "{\"schemaVersion\":1,\"format\":\"HNMOPAK1\"}");
            var badManifest = PakRepairAndUpdater.VerifyLocalFiles(tmpDir, new[] { pubPem });
            Assert.That(badManifest.IsValid, Is.False);

            Assert.That(PakRepairAndUpdater.NeedsUpdateForServer("1.0.7", "1.0.8"), Is.True);
            Assert.That(PakRepairAndUpdater.FormatUpdatePrompt("1.0.8", "en"), Is.EqualTo("This server runs 1.0.8. Update and play"));
            Assert.That(PakRepairAndUpdater.FormatUpdatePrompt("1.0.8", "vi"), Does.Contain("1.0.8"));
        }
        finally
        {
            Directory.Delete(tmpDir, recursive: true);
        }
    }

    /// <summary>
    /// Failing-first test ensuring PakRepairAndUpdater enforces real Ed25519 signature verification
    /// instead of accepting arbitrary non-empty signature strings.
    /// </summary>
    [Test]
    public void PakRepairAndUpdater_RefusesInvalidPakSignature()
    {
        var tmpDir = Path.Combine(Path.GetTempPath(), $"hnmo_pak_ed25519_{Guid.NewGuid():N}");
        Directory.CreateDirectory(Path.Combine(tmpDir, "game"));
        Directory.CreateDirectory(Path.Combine(tmpDir, "Data"));
        try
        {
            File.WriteAllText(Path.Combine(tmpDir, "game", "HNMO-game.exe"), "exe");
            var pakPath = Path.Combine(tmpDir, "Data", "hnmo.pak");
            var payload = Encoding.UTF8.GetBytes("s6-payload");
            var indexBytes = Encoding.UTF8.GetBytes("INDEX-RECORD-BYTES");
            const long indexOffset = 24 + 10;
            var pakBytes = new byte[indexOffset + indexBytes.Length];
            Encoding.ASCII.GetBytes("HNMOPAK1").CopyTo(pakBytes, 0);
            System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(pakBytes.AsSpan(8, 4), 1);
            System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(pakBytes.AsSpan(12, 4), 1);
            System.Buffers.Binary.BinaryPrimitives.WriteUInt64LittleEndian(pakBytes.AsSpan(16, 8), (ulong)indexOffset);
            payload.CopyTo(pakBytes, 24);
            indexBytes.CopyTo(pakBytes, (int)indexOffset);
            File.WriteAllBytes(pakPath, pakBytes);

            var indexSha = Convert.ToHexString(SHA256.HashData(indexBytes)).ToLowerInvariant();
            File.WriteAllText(
                Path.Combine(tmpDir, "Data", "hnmo.pak.manifest.json"),
                $"{{\"schemaVersion\":1,\"format\":\"HNMOPAK1\",\"entryCount\":1,\"indexOffset\":{indexOffset},\"indexSha256\":\"{indexSha}\",\"pakSize\":{pakBytes.Length}}}");

            var fakeSig = Convert.ToBase64String(new byte[64]);
            File.WriteAllText(
                Path.Combine(tmpDir, "Data", "hnmo.pak.manifest.json.sig"),
                $"{{\"schemaVersion\":1,\"algorithm\":\"Ed25519\",\"keyId\":\"0000000000000000\",\"signature\":\"{fakeSig}\"}}");

            var invalidSigResult = PakRepairAndUpdater.VerifyLocalFiles(tmpDir);
            Assert.That(invalidSigResult.IsValid, Is.False, "Fake non-empty Ed25519 signature must be refused.");

            // Generate real Ed25519 keypair, sign pak manifest + detached Data/hnmo.client.integrity.json.
            var gen = new Ed25519KeyPairGenerator();
            gen.Init(new Ed25519KeyGenerationParameters(new SecureRandom()));
            var kp = gen.GenerateKeyPair();
            var priv = (Ed25519PrivateKeyParameters)kp.Private;
            string pubPem;
            using (var sw = new StringWriter())
            {
                new PemWriter(sw).WriteObject(kp.Public);
                pubPem = sw.ToString();
            }

            var pubBytes = Encoding.UTF8.GetBytes(pubPem);
            var keyId = Convert.ToHexString(SHA256.HashData(Org.BouncyCastle.X509.SubjectPublicKeyInfoFactory.CreateSubjectPublicKeyInfo(kp.Public).GetEncoded())).ToLowerInvariant()[..16];

            string SignJson(string domain, byte[] content)
            {
                var domainBytes = Encoding.UTF8.GetBytes(domain);
                var payload = new byte[domainBytes.Length + content.Length];
                domainBytes.CopyTo(payload, 0);
                content.CopyTo(payload, domainBytes.Length);
                var signer = new Ed25519Signer();
                signer.Init(true, priv);
                signer.BlockUpdate(payload, 0, payload.Length);
                var sigB64 = Convert.ToBase64String(signer.GenerateSignature());
                return $"{{\"schemaVersion\":1,\"algorithm\":\"Ed25519\",\"keyId\":\"{keyId}\",\"signature\":\"{sigB64}\"}}";
            }

            File.WriteAllText(Path.Combine(tmpDir, "HNMO.exe"), "launcher-exe-bytes");
            File.WriteAllText(Path.Combine(tmpDir, "README.txt"), "readme-bytes");
            var pakManifestBytes = File.ReadAllBytes(Path.Combine(tmpDir, "Data", "hnmo.pak.manifest.json"));
            File.WriteAllText(Path.Combine(tmpDir, "Data", "hnmo.pak.manifest.json.sig"), SignJson("HNMO-PAK-MANIFEST-V1\n", pakManifestBytes));

            string ShaHex(string relPath)
                => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(Path.Combine(tmpDir, relPath)))).ToLowerInvariant();

            var clientIntegrityJson =
                $"{{\"schemaVersion\":1,\"artifactType\":\"hnmo-desktop-client-integrity\",\"version\":\"1.0.8\",\"commit\":\"abc1234\",\"algorithm\":\"SHA-256\",\"files\":[" +
                $"{{\"path\":\"HNMO.exe\",\"sha256\":\"{ShaHex("HNMO.exe")}\",\"role\":\"credit\"}}," +
                $"{{\"path\":\"game/HNMO-game.exe\",\"sha256\":\"{ShaHex(Path.Combine("game", "HNMO-game.exe"))}\",\"role\":\"credit\"}}," +
                $"{{\"path\":\"Data/hnmo.pak\",\"sha256\":\"{ShaHex(Path.Combine("Data", "hnmo.pak"))}\",\"role\":\"credit\"}}," +
                $"{{\"path\":\"Data/hnmo.pak.manifest.json\",\"sha256\":\"{ShaHex(Path.Combine("Data", "hnmo.pak.manifest.json"))}\",\"role\":\"credit\"}}," +
                $"{{\"path\":\"Data/hnmo.pak.manifest.json.sig\",\"sha256\":\"{ShaHex(Path.Combine("Data", "hnmo.pak.manifest.json.sig"))}\",\"role\":\"credit\"}}," +
                $"{{\"path\":\"README.txt\",\"sha256\":\"{ShaHex("README.txt")}\"}}]}}";
            var clientIntegrityBytes = Encoding.UTF8.GetBytes(clientIntegrityJson);
            File.WriteAllBytes(Path.Combine(tmpDir, "Data", "hnmo.client.integrity.json"), clientIntegrityBytes);
            File.WriteAllText(Path.Combine(tmpDir, "Data", "hnmo.client.integrity.json.sig"), SignJson("HNMO-CLIENT-INTEGRITY-V1\n", clientIntegrityBytes));

            var signedOk = PakRepairAndUpdater.VerifyLocalFiles(tmpDir, pubBytes, requireSignatures: true);
            Assert.That(signedOk.IsValid, Is.True, signedOk.Message);

            // Tamper HNMO-game.exe -> must fail detached client integrity
            File.WriteAllText(Path.Combine(tmpDir, "game", "HNMO-game.exe"), "tampered-game");
            var tamperedGame = PakRepairAndUpdater.VerifyLocalFiles(tmpDir, pubBytes, requireSignatures: true);
            Assert.That(tamperedGame.IsValid, Is.False);
            Assert.That(tamperedGame.MissingOrCorruptFiles, Does.Contain("game/HNMO-game.exe"));

            // Restore HNMO-game.exe, delete detached client integrity -> refused when requireSignatures is true
            File.WriteAllText(Path.Combine(tmpDir, "game", "HNMO-game.exe"), "exe");
            File.Delete(Path.Combine(tmpDir, "Data", "hnmo.client.integrity.json"));
            var missingIntegrity = PakRepairAndUpdater.VerifyLocalFiles(tmpDir, pubBytes, requireSignatures: true);
            Assert.That(missingIntegrity.IsValid, Is.False);

            // Embedded key matches shipped production integrity-pub.pem
            var embedded = PakRepairAndUpdater.LoadEmbeddedPublicKeyPem();
            Assert.That(embedded, Is.Not.Null);
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "VERSION")))
            {
                dir = dir.Parent;
            }

            Assert.That(dir, Is.Not.Null);
            var shippedPub = File.ReadAllBytes(Path.Combine(dir!.FullName, "client", "web", "tools", "hnmo", "integrity-pub.pem"));
            Assert.That(embedded, Is.EqualTo(shippedPub));
        }
        finally
        {
            Directory.Delete(tmpDir, recursive: true);
        }
    }

    [Test]
    public void ProblemReporter_CreatesZipWithLogsAndPcInfo()
    {
        var tmpDir = Path.Combine(Path.GetTempPath(), $"hnmo_report_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tmpDir);
        try
        {
            File.WriteAllText(Path.Combine(tmpDir, "HNMO-error.log"), "sample log line");
            File.WriteAllText(Path.Combine(tmpDir, "version.txt"), "1.0.7");
            var zipPath = Path.Combine(tmpDir, "out.zip");

            var result = ProblemReporter.CreateReport(tmpDir, zipPath);
            Assert.That(File.Exists(zipPath), Is.True);
            Assert.That(result.ZipPath, Is.EqualTo(zipPath));
            Assert.That(result.IncludedEntries, Does.Contain("HNMO-error.log"));
            Assert.That(result.IncludedEntries, Does.Contain("safe-config.json"));
            Assert.That(result.IncludedEntries, Does.Contain("pc-info.txt"));

            using var archive = ZipFile.OpenRead(zipPath);
            Assert.That(archive.GetEntry("HNMO-error.log"), Is.Not.Null);
            Assert.That(archive.GetEntry("safe-config.json"), Is.Not.Null);
            Assert.That(archive.GetEntry("pc-info.txt"), Is.Not.Null);
            // Negative control: raw config.ini and hnmo-server.json must never be copied into the zip.
            Assert.That(archive.GetEntry("config.ini"), Is.Null);
            Assert.That(archive.GetEntry("hnmo-server.json"), Is.Null);
        }
        finally
        {
            Directory.Delete(tmpDir, recursive: true);
        }
    }

    [TestCase(true)]
    [TestCase(false)]
    public void ProblemReporter_StripsAllSecretsAndAllowlistsConfigFields(bool rememberMe)
    {
        var tmpDir = Path.Combine(Path.GetTempPath(), $"hnmo_report_privacy_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tmpDir);
        try
        {
            const string fakeUser = "FAKE-USER-SENTINEL";
            const string fakePass = "FAKE-PASS-SENTINEL";
            const string fakeToken = "FAKE-TOKEN-SENTINEL";
            const string fakeCookie = "FAKE-COOKIE-SENTINEL";
            const string fakeKey = "FAKE-KEY-SENTINEL";

            File.WriteAllText(Path.Combine(tmpDir, ClientHostUpdater.VersionFileName), "1.0.9");
            File.WriteAllText(
                Path.Combine(tmpDir, "config.ini"),
                $"[lOgIn]\r\nRememberMe={(rememberMe ? "1" : "0")}\r\nEncryptedUsername={fakeUser}\r\neNcRyPtEdPaSsWoRd={fakePass}\r\nLanguage=Eng\r\n[Ui]\r\nlOcAlE=vi\r\n[wInDoW]\r\nwInDoWeD=0\r\n");
            File.WriteAllText(
                Path.Combine(tmpDir, "hnmo-server.json"),
                $"{{\"DisplayName\":\"Test Realm\",\"Season\":\"s9\",\"secretToken\":\"{fakeToken}\"}}");
            File.WriteAllText(
                Path.Combine(tmpDir, "HNMO-error.log"),
                $"safe startup line\n" +
                $"auth login={fakeUser}\n" +
                $"bad password={fakePass}\n" +
                $"Bearer token={fakeToken}\n" +
                $"Set-Cookie cookie={fakeCookie}\n" +
                $"api_key key={fakeKey}\n" +
                $"EncryptedPayload={fakePass}\n" +
                $"safe frame rendered\n");

            var zipPath = Path.Combine(tmpDir, "report.zip");
            ProblemReporter.CreateReport(
                tmpDir,
                zipPath,
                fallbackLogDir: null,
                TimeProvider.System,
                ProblemReporter.MaxReportsPerWindow,
                Path.Combine(tmpDir, "__no-user-config.ini"),
                Path.Combine(tmpDir, "__no-servers.json"));

            using var archive = ZipFile.OpenRead(zipPath);
            // Negative control: old code copied config.ini and hnmo-server.json raw.
            Assert.That(archive.GetEntry("config.ini"), Is.Null);
            Assert.That(archive.GetEntry("hnmo-server.json"), Is.Null);

            var allContent = new StringBuilder();
            foreach (var entry in archive.Entries)
            {
                using var sr = new StreamReader(entry.Open(), Encoding.UTF8);
                var text = sr.ReadToEnd();
                allContent.AppendLine(text);
                Assert.That(text, Does.Not.Contain(fakeUser));
                Assert.That(text, Does.Not.Contain(fakePass));
                Assert.That(text, Does.Not.Contain(fakeToken));
                Assert.That(text, Does.Not.Contain(fakeCookie));
                Assert.That(text, Does.Not.Contain(fakeKey));
                Assert.That(text, Does.Not.Contain("EncryptedPassword"));
                Assert.That(text, Does.Not.Contain("EncryptedUsername"));
            }

            using var cfgStream = archive.GetEntry("safe-config.json")!.Open();
            using var cfgReader = new StreamReader(cfgStream, Encoding.UTF8);
            var cfgText = cfgReader.ReadToEnd();
            Assert.That(cfgText, Does.Contain("\"version\": \"1.0.9\""));
            Assert.That(cfgText, Does.Contain("\"season\": \"s9\""));
            Assert.That(cfgText, Does.Contain("\"language\": \"vi\""));
            Assert.That(cfgText, Does.Contain("\"windowMode\": \"fullscreen\""));
            Assert.That(cfgText, Does.Contain("\"serverName\": \"Test Realm\""));

            var combined = allContent.ToString();
            Assert.That(combined, Does.Contain("safe startup line"));
            Assert.That(combined, Does.Contain("safe frame rendered"));
        }
        finally
        {
            Directory.Delete(tmpDir, recursive: true);
        }
    }

    [Test]
    public void ProblemReporter_HandlesMalformedLockedOversizedAndPreservesExistingReport()
    {
        var tmpDir = Path.Combine(Path.GetTempPath(), $"hnmo_report_edge_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tmpDir);
        try
        {
            File.WriteAllText(Path.Combine(tmpDir, ClientHostUpdater.VersionFileName), "1.0.9");
            File.WriteAllText(Path.Combine(tmpDir, "hnmo-server.json"), "{not-valid-json");
            File.WriteAllText(Path.Combine(tmpDir, "config.ini"), "malformed_line_without_equals\n[Window]\nWindowed=notabool\n");

            // Oversized log (> 2 MiB)
            var logPath = Path.Combine(tmpDir, "HNMO-error.log");
            using (var sw = new StreamWriter(logPath, append: false, Encoding.UTF8))
            {
                var line = new string('A', 200);
                for (var i = 0; i < 14_000; i++)
                {
                    sw.WriteLine(line);
                }
            }

            var existingPath = Path.Combine(tmpDir, "existing.zip");
            File.WriteAllText(existingPath, "ORIGINAL-REPORT");
            Assert.Throws<IOException>(() => ProblemReporter.CreateReport(tmpDir, existingPath));
            Assert.That(File.ReadAllText(existingPath), Is.EqualTo("ORIGINAL-REPORT"));

            var zipPath = Path.Combine(tmpDir, "report.zip");

            // Locked config.ini must not fail report creation or leave partial temp files.
            using (new FileStream(Path.Combine(tmpDir, "config.ini"), FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                var result = ProblemReporter.CreateReport(
                    tmpDir,
                    zipPath,
                    fallbackLogDir: null,
                    TimeProvider.System,
                    ProblemReporter.MaxReportsPerWindow,
                    Path.Combine(tmpDir, "__no-user-config.ini"),
                    Path.Combine(tmpDir, "__no-servers.json"));
                Assert.That(result.TotalBytes, Is.LessThanOrEqualTo(ProblemReporter.MaxReportBytes));
            }

            using (var archive = ZipFile.OpenRead(zipPath))
            {
                var logEntry = archive.GetEntry("HNMO-error.log");
                Assert.That(logEntry, Is.Not.Null);
                Assert.That(logEntry!.Length, Is.LessThanOrEqualTo(ProblemReporter.MaxLogBytes));

                using var cfgReader = new StreamReader(archive.GetEntry("safe-config.json")!.Open(), Encoding.UTF8);
                var cfg = cfgReader.ReadToEnd();
                Assert.That(cfg, Does.Contain("\"version\": \"1.0.9\""));
                Assert.That(cfg, Does.Not.Contain("season"));
                Assert.That(cfg, Does.Not.Contain("windowMode"));
            }

            // Default path generation does not overwrite an existing report silently.
            var defaultFirst = ProblemReporter.CreateReport(tmpDir);
            var defaultSecond = ProblemReporter.CreateReport(tmpDir);
            try
            {
                Assert.That(defaultFirst.ZipPath, Is.Not.EqualTo(defaultSecond.ZipPath));
                Assert.That(File.Exists(defaultFirst.ZipPath), Is.True);
                Assert.That(File.Exists(defaultSecond.ZipPath), Is.True);
            }
            finally
            {
                if (File.Exists(defaultFirst.ZipPath)) File.Delete(defaultFirst.ZipPath);
                if (File.Exists(defaultSecond.ZipPath)) File.Delete(defaultSecond.ZipPath);
            }

            // No leftover .tmp files in tmpDir.
            Assert.That(Directory.GetFiles(tmpDir, "*.tmp"), Is.Empty);
        }
        finally
        {
            Directory.Delete(tmpDir, recursive: true);
        }
    }

    [Test]
    public void ProblemReporter_SkipsOverlongLinesCapsOversizedServerJsonAndOmitsEmptyLogEntry()
    {
        var tmpDir = Path.Combine(Path.GetTempPath(), $"hnmo_report_r2_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tmpDir);
        try
        {
            File.WriteAllText(Path.Combine(tmpDir, ClientHostUpdater.VersionFileName), "1.0.9");
            // Oversized hnmo-server.json (> 256 KiB) must be ignored cleanly.
            File.WriteAllText(
                Path.Combine(tmpDir, "hnmo-server.json"),
                "{\"DisplayName\":\"Big\",\"Season\":\"s9\",\"pad\":\"" + new string('x', ProblemReporter.MaxConfigReadBytes + 1024) + "\"}");

            // Over-long line in config.ini must be skipped, while subsequent valid lines are still read.
            File.WriteAllText(
                Path.Combine(tmpDir, "config.ini"),
                "; " + new string('Z', ProblemReporter.MaxLineLength + 500) + "\n[Ui]\nLocale=en\n");

            // Empty / sensitive-only / overlong-only log must NOT produce an empty HNMO-error.log entry in the zip.
            File.WriteAllText(
                Path.Combine(tmpDir, "HNMO-error.log"),
                new string('L', ProblemReporter.MaxLineLength + 500) + "\npassword=secret\n");

            var noLogZip = Path.Combine(tmpDir, "no-log.zip");
            var noLogResult = ProblemReporter.CreateReport(tmpDir, noLogZip);
            using (var archive = ZipFile.OpenRead(noLogZip))
            {
                Assert.That(archive.GetEntry("HNMO-error.log"), Is.Null);
                Assert.That(noLogResult.IncludedEntries, Is.EqualTo(archive.Entries.Select(e => e.FullName).ToArray()));

                using var cfgReader = new StreamReader(archive.GetEntry("safe-config.json")!.Open(), Encoding.UTF8);
                var cfg = cfgReader.ReadToEnd();
                Assert.That(cfg, Does.Contain("\"language\": \"en\""));
                Assert.That(cfg, Does.Not.Contain("Big"));
            }

            // Over-long log line followed by a valid line skips only the over-long line.
            File.WriteAllText(
                Path.Combine(tmpDir, "HNMO-error.log"),
                new string('L', ProblemReporter.MaxLineLength + 500) + "\nkept line after overlong\n");
            var withLogZip = Path.Combine(tmpDir, "with-log.zip");
            var withLogResult = ProblemReporter.CreateReport(tmpDir, withLogZip);
            using (var archive = ZipFile.OpenRead(withLogZip))
            {
                var logEntry = archive.GetEntry("HNMO-error.log");
                Assert.That(logEntry, Is.Not.Null);
                Assert.That(withLogResult.IncludedEntries, Is.EqualTo(archive.Entries.Select(e => e.FullName).ToArray()));
                using var sr = new StreamReader(logEntry!.Open(), Encoding.UTF8);
                var text = sr.ReadToEnd();
                Assert.That(text, Does.Contain("kept line after overlong"));
                Assert.That(text, Does.Not.Contain("LLLLLLLL"));
            }
        }
        finally
        {
            Directory.Delete(tmpDir, recursive: true);
        }
    }

    [Test]
    public void ProblemReporter_DropsBudgetTruncatedLinesAndKeepsCompleteOrRealEofLines()
    {
        var tmpDir = Path.Combine(Path.GetTempPath(), $"hnmo_report_r2f01_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tmpDir);
        try
        {
            File.WriteAllText(Path.Combine(tmpDir, ClientHostUpdater.VersionFileName), "1.0.9");

            // 1. Log: skip sensitive lines until right before MaxLogReadChars so bytesWritten stays small,
            //    then place a complete line ending at exact newline, and a second case crossing the budget mid-record.
            const string skipUnit = "password=0123456789abcdef0123456789abcdef\n"; // 42 chars
            var completeLine = "COMPLETE_AT_BUDGET\n";
            var prefixBudget = ProblemReporter.MaxLogReadChars - completeLine.Length;
            var repeatCount = prefixBudget / skipUnit.Length;
            var remainder = prefixBudget % skipUnit.Length;

            var sbExact = new StringBuilder(ProblemReporter.MaxLogReadChars + 64);
            for (var i = 0; i < repeatCount; i++)
            {
                sbExact.Append(skipUnit);
            }

            if (remainder > 0)
            {
                sbExact.Append("password=").Append(new string('x', Math.Max(0, remainder - 10))).Append('\n');
            }

            sbExact.Append(completeLine);
            sbExact.Append("AFTER_BUDGET_LINE\n");
            File.WriteAllText(Path.Combine(tmpDir, "HNMO-error.log"), sbExact.ToString());

            var exactZip = Path.Combine(tmpDir, "exact-newline.zip");
            ProblemReporter.CreateReport(tmpDir, exactZip);
            using (var archive = ZipFile.OpenRead(exactZip))
            using (var sr = new StreamReader(archive.GetEntry("HNMO-error.log")!.Open(), Encoding.UTF8))
            {
                var text = sr.ReadToEnd();
                Assert.That(text, Does.Contain("COMPLETE_AT_BUDGET"));
                Assert.That(text, Does.Not.Contain("AFTER_BUDGET_LINE"));
            }

            // 2. Log: sensitive synthetic record crossing the MaxLogReadChars boundary must be dropped completely.
            var crossingRecord = "BOUNDARY_PREFIX_password=SYNTHETIC_CROSS_SECRET\n";
            var crossPrefixTarget = ProblemReporter.MaxLogReadChars - 16; // cuts right at "BOUNDARY_PREFIX_"
            var crossRepeat = crossPrefixTarget / skipUnit.Length;
            var crossRem = crossPrefixTarget % skipUnit.Length;
            var sbCross = new StringBuilder(ProblemReporter.MaxLogReadChars + 64);
            for (var i = 0; i < crossRepeat; i++)
            {
                sbCross.Append(skipUnit);
            }

            if (crossRem > 0)
            {
                sbCross.Append("password=").Append(new string('y', Math.Max(0, crossRem - 10))).Append('\n');
            }

            sbCross.Append("BEFORE_CROSSING_OK\n");
            // Adjust so total before crossingRecord is crossPrefixTarget - "BEFORE_CROSSING_OK\n".Length?
            // Simpler: rebuild with exact remaining pad before crossingRecord.
            sbCross.Clear();
            var beforeCross = "BEFORE_CROSSING_OK\n";
            var padTarget = ProblemReporter.MaxLogReadChars - 16 - beforeCross.Length;
            var padRepeat = padTarget / skipUnit.Length;
            var padRem = padTarget % skipUnit.Length;
            for (var i = 0; i < padRepeat; i++)
            {
                sbCross.Append(skipUnit);
            }

            if (padRem > 0)
            {
                sbCross.Append("password=").Append(new string('y', Math.Max(0, padRem - 10))).Append('\n');
            }

            sbCross.Append(beforeCross);
            sbCross.Append(crossingRecord);
            File.WriteAllText(Path.Combine(tmpDir, "HNMO-error.log"), sbCross.ToString());

            var crossZip = Path.Combine(tmpDir, "cross-boundary.zip");
            ProblemReporter.CreateReport(tmpDir, crossZip);
            using (var archive = ZipFile.OpenRead(crossZip))
            using (var sr = new StreamReader(archive.GetEntry("HNMO-error.log")!.Open(), Encoding.UTF8))
            {
                var text = sr.ReadToEnd();
                Assert.That(text, Does.Contain("BEFORE_CROSSING_OK"));
                Assert.That(text, Does.Not.Contain("BOUNDARY_PREFIX_"));
                Assert.That(text, Does.Not.Contain("SYNTHETIC_CROSS_SECRET"));
            }

            // 3. Log: last line without newline at real EOF is kept.
            File.WriteAllText(Path.Combine(tmpDir, "HNMO-error.log"), "first-line\nlast-line-no-newline");
            var eofZip = Path.Combine(tmpDir, "real-eof.zip");
            ProblemReporter.CreateReport(tmpDir, eofZip);
            using (var archive = ZipFile.OpenRead(eofZip))
            using (var sr = new StreamReader(archive.GetEntry("HNMO-error.log")!.Open(), Encoding.UTF8))
            {
                var text = sr.ReadToEnd();
                Assert.That(text, Does.Contain("first-line"));
                Assert.That(text, Does.Contain("last-line-no-newline"));
            }

            // 4. INI: budget-truncated Locale=en_EXTRA crossing MaxConfigReadBytes is dropped;
            //    complete Locale=vi at real EOF without trailing newline is kept.
            var iniHeader = "[Ui]\n";
            var iniTruncated = "Locale=en_TRUNCATED";
            var iniPadLen = ProblemReporter.MaxConfigReadBytes - iniHeader.Length - 9; // cuts at "Locale=en"
            var sbIniTrunc = new StringBuilder();
            sbIniTrunc.Append(iniHeader);
            sbIniTrunc.Append(';').Append(new string('p', iniPadLen - 2)).Append('\n');
            sbIniTrunc.Append(iniTruncated);
            File.WriteAllText(Path.Combine(tmpDir, "config.ini"), sbIniTrunc.ToString());

            var iniTruncZip = Path.Combine(tmpDir, "ini-trunc.zip");
            ProblemReporter.CreateReport(
                tmpDir,
                iniTruncZip,
                fallbackLogDir: null,
                TimeProvider.System,
                ProblemReporter.MaxReportsPerWindow,
                Path.Combine(tmpDir, "__no-user-config.ini"),
                Path.Combine(tmpDir, "__no-servers.json"));
            using (var archive = ZipFile.OpenRead(iniTruncZip))
            using (var sr = new StreamReader(archive.GetEntry("safe-config.json")!.Open(), Encoding.UTF8))
            {
                var cfg = sr.ReadToEnd();
                Assert.That(cfg, Does.Not.Contain("\"language\""));
            }

            File.WriteAllText(Path.Combine(tmpDir, "config.ini"), "[Ui]\nLocale=vi");
            var iniEofZip = Path.Combine(tmpDir, "ini-eof.zip");
            ProblemReporter.CreateReport(
                tmpDir,
                iniEofZip,
                fallbackLogDir: null,
                TimeProvider.System,
                ProblemReporter.MaxReportsPerWindow,
                Path.Combine(tmpDir, "__no-user-config.ini"),
                Path.Combine(tmpDir, "__no-servers.json"));
            using (var archive = ZipFile.OpenRead(iniEofZip))
            using (var sr = new StreamReader(archive.GetEntry("safe-config.json")!.Open(), Encoding.UTF8))
            {
                var cfg = sr.ReadToEnd();
                Assert.That(cfg, Does.Contain("\"language\": \"vi\""));
            }
        }
        finally
        {
            Directory.Delete(tmpDir, recursive: true);
        }
    }

    [Test]
    public void ProblemReporter_HandlesLfCrLfAndCrLineEndings()
    {
        var tmpDir = Path.Combine(Path.GetTempPath(), $"hnmo_report_r2f03_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tmpDir);
        try
        {
            File.WriteAllText(Path.Combine(tmpDir, ClientHostUpdater.VersionFileName), "1.0.9");

            var endings = new (string Name, string Sep)[]
            {
                ("lf", "\n"),
                ("crlf", "\r\n"),
                ("cr", "\r"),
            };

            foreach (var (name, sep) in endings)
            {
                File.WriteAllText(
                    Path.Combine(tmpDir, "HNMO-error.log"),
                    $"{name}-first{sep}password={name}_SENSITIVE_SECOND{sep}{name}-third{sep}");
                File.WriteAllText(
                    Path.Combine(tmpDir, "config.ini"),
                    $"[Ui]{sep}; password={name}_INI_SECRET{sep}Locale=vi{sep}");

                var zipPath = Path.Combine(tmpDir, $"report-{name}.zip");
                ProblemReporter.CreateReport(
                    tmpDir,
                    zipPath,
                    fallbackLogDir: null,
                    TimeProvider.System,
                    ProblemReporter.MaxReportsPerWindow,
                    Path.Combine(tmpDir, "__no-user-config.ini"),
                    Path.Combine(tmpDir, "__no-servers.json"));
                using var archive = ZipFile.OpenRead(zipPath);

                using (var logSr = new StreamReader(archive.GetEntry("HNMO-error.log")!.Open(), Encoding.UTF8))
                {
                    var logText = logSr.ReadToEnd();
                    Assert.That(logText, Does.Contain($"{name}-first"));
                    Assert.That(logText, Does.Contain($"{name}-third"));
                    Assert.That(logText, Does.Not.Contain($"{name}_SENSITIVE_SECOND"));
                }

                using (var cfgSr = new StreamReader(archive.GetEntry("safe-config.json")!.Open(), Encoding.UTF8))
                {
                    var cfgText = cfgSr.ReadToEnd();
                    Assert.That(cfgText, Does.Contain("\"language\": \"vi\""));
                }
            }
        }
        finally
        {
            Directory.Delete(tmpDir, recursive: true);
        }
    }

    [Test]
    public void JoinUri_ParsesOneTimeTicket_AndRejectsPasswordsAndMalformedTickets()
    {
        var ok = UriSchemeRegistrar.TryParseJoinUri(
            "hnmo://join?host=play.hnmo.au&port=44406&season=s9&user=alice&ticket=FAKE-TICKET-12345",
            out var req);
        Assert.That(ok, Is.True);
        Assert.That(req, Is.Not.Null);
        Assert.That(req!.Username, Is.EqualTo("alice"));
        Assert.That(req.Ticket, Is.EqualTo("FAKE-TICKET-12345"));

        // Negative controls: passwords in URI, missing user with ticket, whitespace/oversized ticket.
        Assert.That(UriSchemeRegistrar.TryParseJoinUri("hnmo://join?host=play.hnmo.au&password=secret", out _), Is.False);
        Assert.That(UriSchemeRegistrar.TryParseJoinUri("hnmo://join?host=play.hnmo.au&pwd=secret", out _), Is.False);
        Assert.That(UriSchemeRegistrar.TryParseJoinUri("hnmo://join?host=play.hnmo.au&ticket=FAKE-ONLY", out _), Is.False);
        Assert.That(UriSchemeRegistrar.TryParseJoinUri("hnmo://join?host=play.hnmo.au&user=alice&ticket=bad%20space", out _), Is.False);
        Assert.That(UriSchemeRegistrar.TryParseJoinUri($"hnmo://join?host=play.hnmo.au&user=alice&ticket={new string('x', 300)}", out _), Is.False);
    }

    [Test]
    public void LauncherStartInfo_PassesTicketInEnvironmentNeverCommandLine()
    {
        var psi = Launcher.CreateStartInfo(
            @"C:\Games\HNMO\game\HNMO-game.exe",
            "play.hnmo.au",
            44406,
            "alice",
            "FAKE-ONETIME-TICKET");

        Assert.That(psi.UseShellExecute, Is.False);
        Assert.That(psi.Environment["HNMO_LOGIN_USER"], Is.EqualTo("alice"));
        Assert.That(psi.Environment["HNMO_LOGIN_TICKET"], Is.EqualTo("FAKE-ONETIME-TICKET"));
        Assert.That(string.Join(" ", psi.ArgumentList), Does.Not.Contain("FAKE-ONETIME-TICKET"));
    }

    [Test]
    public void ProblemReporter_DropsLinesContainingTicket()
    {
        var tmpDir = Path.Combine(Path.GetTempPath(), $"hnmo_report_ticket_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tmpDir);
        try
        {
            File.WriteAllText(Path.Combine(tmpDir, ClientHostUpdater.VersionFileName), "1.0.7");
            File.WriteAllText(
                Path.Combine(tmpDir, "HNMO-error.log"),
                "startup ok\nticket=FAKE-SENTINEL-TICKET-999\nentered lorencia\n");

            var zipPath = Path.Combine(tmpDir, "report.zip");
            ProblemReporter.CreateReport(
                tmpDir,
                zipPath,
                fallbackLogDir: null,
                TimeProvider.System,
                ProblemReporter.MaxReportsPerWindow,
                Path.Combine(tmpDir, "__no-user-config.ini"),
                Path.Combine(tmpDir, "__no-servers.json"));
            using var archive = ZipFile.OpenRead(zipPath);
            using var sr = new StreamReader(archive.GetEntry("HNMO-error.log")!.Open(), Encoding.UTF8);
            var text = sr.ReadToEnd();
            Assert.That(text, Does.Contain("startup ok"));
            Assert.That(text, Does.Contain("entered lorencia"));
            Assert.That(text, Does.Not.Contain("FAKE-SENTINEL-TICKET-999"));
        }
        finally
        {
            Directory.Delete(tmpDir, recursive: true);
        }
    }

    [Test]
    public void LauncherV2_LocalizationAndCollapsedPasswordRow_MatchSpec()
    {
        Assert.That(LauncherLocalization.Get("RememberMe", "en"), Does.Not.Contain("DPAPI"));
        Assert.That(LauncherLocalization.Get("RememberMe", "vi"), Does.Not.Contain("DPAPI"));
        Assert.That(LauncherLocalization.Get("SignInOnWebsite", "vi"), Is.Not.EqualTo("SignInOnWebsite"));
        Assert.That(LauncherLocalization.Get("UsePasswordInstead", "vi"), Is.Not.EqualTo("UsePasswordInstead"));
        Assert.That(LauncherLocalization.Get("ServerOffline", "vi"), Is.Not.EqualTo("ServerOffline"));
        Assert.That(LauncherLocalization.Get("PlayCta", "vi"), Is.Not.EqualTo("PlayCta"));
        Assert.That(LauncherLocalization.Get("UpdateAndPlayCta", "vi"), Is.Not.EqualTo("UpdateAndPlayCta"));
        Assert.That(LauncherLocalization.Get("RetryConnectionCta", "vi"), Is.Not.EqualTo("RetryConnectionCta"));
        Assert.That(LauncherLocalization.Get("SavedFromLastConnection", "vi"), Is.Not.EqualTo("SavedFromLastConnection"));
        Assert.That(LauncherLocalization.Get("Support", "vi"), Is.Not.EqualTo("Support"));

        using var form = new MainForm();
        Assert.That(form.IsPasswordRowVisible, Is.False);

        using var supportDialog = form.CreateSupportDialog();
        Assert.That(supportDialog.Text, Is.EqualTo(LauncherLocalization.Get("ClientSupportTitle", "en")));

        using var serverMenuDialog = form.CreateServerMenuDialog();
        Assert.That(serverMenuDialog.Text, Is.EqualTo(LauncherLocalization.Get("ServerListActionsTitle", "en")));
    }

    [Test]
    public void LauncherV2_PolishFixes_ContrastLayoutProgressClearAndReportSummary()
    {
        using var form = new MainForm();
        form.SetTestServers(Array.Empty<SavedServerEntry>());
        form.SetLanguage("vi");

        // 1. Offline / empty disabled CTA and RetryConnection state preserve high-contrast light text.
        Assert.That(form.IsPlayButtonEnabled, Is.False);
        Assert.That(form.PlayButtonEffectiveForeColor.R, Is.GreaterThanOrEqualTo(190));
        Assert.That(form.PlayButtonEffectiveForeColor.G, Is.GreaterThanOrEqualTo(190));
        Assert.That(form.PlayButtonEffectiveForeColor.B, Is.GreaterThanOrEqualTo(190));

        form.SetTestServers(new[] { new SavedServerEntry { Name = "Offline Test", Host = "127.0.0.1", Port = 49406, Status = "offline" } });
        Assert.That(form.IsPlayButtonEnabled, Is.True);
        Assert.That(form.PlayButtonEffectiveForeColor.R, Is.GreaterThanOrEqualTo(190));
        Assert.That(form.PlayButtonEffectiveForeColor.G, Is.GreaterThanOrEqualTo(190));
        Assert.That(form.PlayButtonEffectiveForeColor.B, Is.GreaterThanOrEqualTo(190));

        // 2 & 3. Primary Play CTA and secondary web buttons have comfortable V2 sizes for EN & VI copy.
        var (playSize, signInSize, _, _) = form.ActionButtonSizes;
        Assert.That(playSize.Width, Is.GreaterThanOrEqualTo(280));
        Assert.That(playSize.Height, Is.GreaterThanOrEqualTo(44));
        Assert.That(signInSize.Width, Is.GreaterThanOrEqualTo(140));
        Assert.That(signInSize.Height, Is.GreaterThanOrEqualTo(32));

        using var viBold = new Font("Segoe UI", 9F, FontStyle.Regular);
        var viSignInMeasured = TextRenderer.MeasureText(LauncherLocalization.Get("SignInWebShort", "vi"), viBold);
        Assert.That(viSignInMeasured.Width, Is.LessThanOrEqualTo(signInSize.Width - 6));

        // 4. Transient progress text clears on language change and explicit clear.
        form.SetTransientProgress(@"C:\Users\player\Desktop\HNMO-report-20261215-185405.zip");
        Assert.That(form.ProgressLabelText, Is.Not.Empty);
        form.SetLanguage("en");
        Assert.That(form.ProgressLabelText, Is.Empty);
        form.SetTransientProgress("All client files verified.");
        form.ClearTransientProgress();
        Assert.That(form.ProgressLabelText, Is.Empty);

        // 5. Report summary puts long folder path and zip filename on separate lines.
        var fakeResult = new ProblemReportResult(
            @"C:\Users\player\OneDrive\Desktop\HNMO-report-20261215-185405.zip",
            new[] { "safe-config.json", "pc-info.txt" },
            1024);
        var enSummary = ProblemReporter.FormatReportSummary(fakeResult, "en");
        var viSummary = ProblemReporter.FormatReportSummary(fakeResult, "vi");
        Assert.That(enSummary, Does.Contain("Folder: C:\\Users\\player\\OneDrive\\Desktop\nFile: HNMO-report-20261215-185405.zip"));
        Assert.That(viSummary, Does.Contain("Thư mục: C:\\Users\\player\\OneDrive\\Desktop\nTệp: HNMO-report-20261215-185405.zip"));
    }

    [Test]
    public void ProblemReporter_R2F02_RedactsMultilineSecretsDsnsPathsAndEnforcesRateCap()
    {
        var tmpDir = Path.Combine(Path.GetTempPath(), $"hnmo_report_r2f02_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tmpDir);
        ProblemReporter.ResetRateLimits();
        try
        {
            File.WriteAllText(Path.Combine(tmpDir, ClientHostUpdater.VersionFileName), "1.0.8");
            File.WriteAllText(
                Path.Combine(tmpDir, "HNMO-error.log"),
                "2026-12-16T01:00:00Z INFO startup ok at C:\\Users\\alice\\AppData\\Local\\HNMO\\client.exe\n" +
                "2026-12-16T01:00:01Z ERROR load fail /Users/bob/Games/HNMO/Data and /home/charlie/hnmo/log\n" +
                "-----BEGIN RSA PRIVATE KEY-----\n" +
                "MIIBOgIBAAJBALeaksInPemBlockSentinelLineOne\n" +
                "PemBlockSentinelLineTwoAAAAAAAAAAAAAAAAAAAAAA\n" +
                "-----END RSA PRIVATE KEY-----\n" +
                "\"credentials\": {\n" +
                "  \"user\": \"hidden_json_user\",\n" +
                "  \"secretKey\": \"JSON-BLOCK-SECRET-SENTINEL\"\n" +
                "}\n" +
                "\"authToken\": \"MULTILINE-QUOTE-SECRET-PART1\n" +
                "MULTILINE-QUOTE-SECRET-PART2\"\n" +
                "Authorization:\n" +
                "  Bearer HEADER-MULTILINE-BEARER-SENTINEL\n" +
                "X-HNMO-Host-Token:\n" +
                "  HEADER-CONTINUATION-TOKEN-SENTINEL\n" +
                "{\"accessToken\":\"CAMEL-ACCESS-SENTINEL\",\"clientSecret\":\"CAMEL-CLIENT-SENTINEL\"}\n" +
                "Connecting to postgres://pg_user:PG-DSN-SECRET-999@db.internal:5432/hnmo?sslmode=require\n" +
                "postgresql://pg_multi:\n" +
                "PG-MULTILINE-PASS@10.0.0.9:55432/hnmo\n" +
                "Host=127.0.0.1;Port=55432;Username=ado_user;Password=ADO-CONNSTR-SECRET;Database=hnmo\n" +
                "jwt=eyJhbGciOiJIUzI1NiIsInR5cCI6IkpXVCJ9.eyJzdWIiOiJqd3Rfc2VudGluZWwifQ.sig999\n" +
                "GET https://hnmo.example/play?ticket=QUERY-TICKET-SENTINEL&token=QUERY-TOK-SENTINEL\n" +
                "2026-12-16T01:00:02Z INFO safe tail line reached\n");

            var clock = new TestTimeProvider(new DateTimeOffset(2026, 12, 16, 1, 0, 0, TimeSpan.Zero));
            var zipPath = Path.Combine(tmpDir, "r2f02.zip");
            ProblemReporter.CreateReport(tmpDir, zipPath, clock, ProblemReporter.MaxReportsPerWindow);

            using (var archive = ZipFile.OpenRead(zipPath))
            {
                using var sr = new StreamReader(archive.GetEntry("HNMO-error.log")!.Open(), Encoding.UTF8);
                var logText = sr.ReadToEnd();

                Assert.That(logText, Does.Contain("startup ok"));
                Assert.That(logText, Does.Contain("safe tail line reached"));
                Assert.That(logText, Does.Contain(@"C:\Users\<redacted>\AppData\Local\HNMO\client.exe"));
                Assert.That(logText, Does.Contain("/Users/<redacted>/Games/HNMO/Data"));
                Assert.That(logText, Does.Contain("/home/<redacted>/hnmo/log"));

                foreach (var leakedSentinel in new[]
                {
                    "alice",
                    "bob",
                    "charlie",
                    "PemBlockSentinelLineOne",
                    "PemBlockSentinelLineTwo",
                    "hidden_json_user",
                    "JSON-BLOCK-SECRET-SENTINEL",
                    "MULTILINE-QUOTE-SECRET-PART1",
                    "MULTILINE-QUOTE-SECRET-PART2",
                    "HEADER-MULTILINE-BEARER-SENTINEL",
                    "HEADER-CONTINUATION-TOKEN-SENTINEL",
                    "CAMEL-ACCESS-SENTINEL",
                    "CAMEL-CLIENT-SENTINEL",
                    "pg_user",
                    "PG-DSN-SECRET-999",
                    "pg_multi",
                    "PG-MULTILINE-PASS",
                    "ado_user",
                    "ADO-CONNSTR-SECRET",
                    "eyJhbGciOiJIUzI1NiIsInR5cCI6IkpXVCJ9",
                    "QUERY-TICKET-SENTINEL",
                    "QUERY-TOK-SENTINEL",
                })
                {
                    Assert.That(logText, Does.Not.Contain(leakedSentinel), $"Secret/PII '{leakedSentinel}' leaked into archive.");
                }
            }

            // Fill remaining slots (4 more = 5 total within window).
            for (var i = 2; i <= ProblemReporter.MaxReportsPerWindow; i++)
            {
                ProblemReporter.CreateReport(tmpDir, Path.Combine(tmpDir, $"r_{i}.zip"), clock, ProblemReporter.MaxReportsPerWindow);
            }

            // 6th report inside window must be refused by rate limit.
            Assert.Throws<InvalidOperationException>(() =>
                ProblemReporter.CreateReport(tmpDir, Path.Combine(tmpDir, "r_blocked.zip"), clock, ProblemReporter.MaxReportsPerWindow));

            // Advancing clock past window resets quota cleanly.
            clock.Advance(ProblemReporter.RateLimitWindow + TimeSpan.FromSeconds(1));
            var afterWindow = ProblemReporter.CreateReport(tmpDir, Path.Combine(tmpDir, "r_after.zip"), clock, ProblemReporter.MaxReportsPerWindow);
            Assert.That(File.Exists(afterWindow.ZipPath), Is.True);
        }
        finally
        {
            ProblemReporter.ResetRateLimits();
            Directory.Delete(tmpDir, recursive: true);
        }
    }

    [Test]
    public async Task LauncherV2_UnifiedCta_CachedOfflineNews_ResumeAndUpdateDownloadAsync()
    {
        var serverEntry = new SavedServerEntry
        {
            ServerId = "srv-alpha",
            Name = "Alpha Realms",
            Host = "127.0.0.1",
            Port = 49406,
            WebsiteUrl = "https://alpha.example.com",
            Status = "offline",
            SelectedSeason = "s9",
            LastPlayedSeason = "s9",
            LastPlayedUtc = DateTimeOffset.UtcNow.AddHours(-2),
            ServerVersion = "1.0.8",
            Seasons = new List<ServerSeasonOption>
            {
                new() { Id = "s6", Name = "Season 6.3", Port = 49406, Online = true },
                new() { Id = "s9", Name = "Season 9", Port = 49506, Online = true },
            },
            Notices = new List<ServerNoticeItem>
            {
                new()
                {
                    Kind = "Event",
                    KindVi = "Sự kiện",
                    Title = "Weekend Castle Siege",
                    TitleVi = "Công thành chiến cuối tuần",
                    Summary = "Double rewards all weekend.",
                    SummaryVi = "Nhân đôi phần thưởng cuối tuần.",
                    PublishedAt = "2026-12-16T07:00:00Z",
                },
            },
        };

        Assert.That(PakRepairAndUpdater.ResolvePrimaryCta(serverEntry, "1.0.7", false), Is.EqualTo(PrimaryCtaAction.RetryConnection));
        Assert.That(PakRepairAndUpdater.ResolvePrimaryCta(serverEntry, "1.0.7", true), Is.EqualTo(PrimaryCtaAction.Updating));

        var prevSync = SynchronizationContext.Current;
        try
        {
            using var form = new MainForm
            {
                SuppressMessageBoxesForTests = true,
                SkipCatalogSaveForTests = true,
            };
            form.SetTestServers(new[] { serverEntry });

            // Offline server shows cached-news badge, keeps cached news visible, enables Retry CTA, and displays Resume chip.
            Assert.That(form.IsCachedNewsBadgeVisible, Is.True);
            Assert.That(form.VisibleNewsTitle, Is.EqualTo("Weekend Castle Siege"));
            Assert.That(form.CurrentPrimaryCta, Is.EqualTo(PrimaryCtaAction.RetryConnection));
            Assert.That(form.IsPlayButtonEnabled, Is.True);
            Assert.That(form.PrimaryButtonText, Is.EqualTo(LauncherLocalization.Get("RetryConnectionCta", "en")));
            Assert.That(form.IsResumeButtonVisible, Is.True);
            Assert.That(form.ResumeButtonText, Does.Contain("Season 9"));

            using (var newsModal = form.CreateNewsModal(serverEntry))
            {
                Assert.That(newsModal.Text, Does.Contain("Alpha Realms"));
            }

            // Vietnamese parity on news modal/preview and resume CTA.
            form.SetLanguage("vi");
            Assert.That(form.VisibleNewsTitle, Is.EqualTo("Công thành chiến cuối tuần"));
            Assert.That(form.PrimaryButtonText, Is.EqualTo(LauncherLocalization.Get("RetryConnectionCta", "vi")));

            // Online transition where server version > local switches CTA to Update and play.
            serverEntry.Status = "online";
            serverEntry.ServerVersion = "9.9.9";
            form.SelectServer(serverEntry);
            Assert.That(form.IsCachedNewsBadgeVisible, Is.False);
            Assert.That(form.CurrentPrimaryCta, Is.EqualTo(PrimaryCtaAction.UpdateAndPlay));
            Assert.That(form.PrimaryButtonText, Is.EqualTo(LauncherLocalization.Get("UpdateAndPlayCta", "vi")));
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(prevSync);
        }

        // ExecuteUpdateAsync downloads, verifies SHA-256, reports progress, and stamps version.txt + release-version.txt.
        var clientDir = Path.Combine(Path.GetTempPath(), "hnmo-v2-upd-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(clientDir);
        try
        {
            var payloadBytes = "HNMO-DATA-PACK"u8.ToArray();
            var sha = Convert.ToHexString(SHA256.HashData(payloadBytes)).ToLowerInvariant();
            var manifestBytes = Encoding.UTF8.GetBytes(System.Text.Json.JsonSerializer.Serialize(new
            {
                version = "1.0.8",
                minVersion = "1.0.0",
                forceUpdate = false,
                brandName = "Alpha Realms",
                files = new[]
                {
                    new { path = "Data/patch.txt", sha256 = sha, size = payloadBytes.Length },
                },
            }));
            var (keyPair, pubPem) = ClientUpdaterHardeningTests.GenerateTestEd25519KeyPair();
            var manifestSigBytes = ClientUpdaterHardeningTests.SignJsonDetached(keyPair, pubPem, manifestBytes);

            using var handler = new StubHttpMessageHandler(req =>
            {
                var path = req.RequestUri!.AbsolutePath;
                if (path == "/api/client-update/manifest.json")
                {
                    return new HttpResponseMessage(System.Net.HttpStatusCode.OK)
                    {
                        Content = new ByteArrayContent(manifestBytes) { Headers = { ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/json") } },
                    };
                }

                if (path == "/api/client-update/manifest.json.sig")
                {
                    return new HttpResponseMessage(System.Net.HttpStatusCode.OK)
                    {
                        Content = new ByteArrayContent(manifestSigBytes) { Headers = { ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/json") } },
                    };
                }

                if (path == "/api/client-update/files/Data/patch.txt")
                {
                    return new HttpResponseMessage(System.Net.HttpStatusCode.OK)
                    {
                        Content = new ByteArrayContent(payloadBytes),
                    };
                }

                return new HttpResponseMessage(System.Net.HttpStatusCode.NotFound);
            });

            using var http = new HttpClient(handler);
            var reports = new List<ClientUpdateProgress>();
            var progress = new SyncProgress<ClientUpdateProgress>(p => reports.Add(p));
            var result = await PakRepairAndUpdater.ExecuteUpdateAsync(
                http, "https://alpha.example.com", null, clientDir, "en", progress, false, null, new[] { pubPem }).ConfigureAwait(false);

            Assert.That(result.Outcome, Is.EqualTo(ClientUpdateOutcome.Updated));
            Assert.That(result.FilesUpdated, Is.EqualTo(1));
            Assert.That(reports, Has.Count.EqualTo(1));
            Assert.That(File.ReadAllBytes(Path.Combine(clientDir, "Data", "patch.txt")), Is.EqualTo(payloadBytes));
            Assert.That(ClientHostUpdater.ReadLocalVersion(clientDir), Is.EqualTo("1.0.8"));
            Assert.That(File.ReadAllText(Path.Combine(clientDir, "release-version.txt")), Is.EqualTo("1.0.8"));

            var secondRun = await PakRepairAndUpdater.ExecuteUpdateAsync(
                http, "https://alpha.example.com", null, clientDir, "en", null, false, null, new[] { pubPem }).ConfigureAwait(false);
            Assert.That(secondRun.Outcome, Is.EqualTo(ClientUpdateOutcome.UpToDate));
        }
        finally
        {
            Directory.Delete(clientDir, recursive: true);
        }
    }

    [Test]
    [Apartment(ApartmentState.STA)]
    public void MainFormAndSettingsDialog_Fit800x600_1024x768_And_1280x720DpiScalesWithoutClippingOrHandleLeak()
    {
        var viewports = new (int Width, int Height, float Scale)[]
        {
            (800, 560, 1.00F),
            (1024, 728, 1.00F),
            (1024, 728, 1.25F),
            (1280, 680, 1.00F),
            (1280, 680, 1.25F),
            (1280, 680, 1.50F),
        };

        var prevSync = SynchronizationContext.Current;
        try
        {
            foreach (var (waW, waH, scale) in viewports)
            {
                var workingArea = new Rectangle(0, 0, waW, waH);
                using var form = new MainForm
                {
                    SuppressMessageBoxesForTests = true,
                    SkipCatalogSaveForTests = true,
                };
                form.SetTestServers(new[]
                {
                    new SavedServerEntry
                    {
                        ServerId = "dpi-s1",
                        Name = "Alpha Realms",
                        Host = "127.0.0.1",
                        Port = 49406,
                        Status = "offline",
                        ServerVersion = "1.0.8",
                        LastPlayedUtc = DateTimeOffset.UtcNow.AddHours(-1),
                        LastPlayedSeason = "s6",
                        Notices = new List<ServerNoticeItem>
                        {
                            new()
                            {
                                Kind = "Event",
                                KindVi = "Sự kiện",
                                Title = "Weekend Event",
                                TitleVi = "Sự kiện cuối tuần",
                                Summary = "Bonus EXP.",
                                SummaryVi = "Tăng kinh nghiệm.",
                            },
                        },
                    },
                });
                form.CreateControl();
                Assert.That(form.AutoScaleMode, Is.EqualTo(AutoScaleMode.Dpi));

                if (scale > 1.01F)
                {
                    form.Scale(new SizeF(scale, scale));
                }

                form.ApplyResponsiveBounds(workingArea);
                form.SetLanguage("vi");
                form.PerformLayout();

                Assert.That(form.Width, Is.LessThanOrEqualTo(waW), $"MainForm exceeded width {waW} at {scale:P0} DPI");
                Assert.That(form.Height, Is.LessThanOrEqualTo(waH), $"MainForm exceeded height {waH} at {scale:P0} DPI");
                Assert.That(form.MinimumSize.Width, Is.LessThanOrEqualTo(waW));
                Assert.That(form.MinimumSize.Height, Is.LessThanOrEqualTo(waH));

                var (_, signInSize, _, _) = form.ActionButtonSizes;
                Assert.That(signInSize.Width, Is.GreaterThanOrEqualTo(140), $"Secondary Web button shrank below 140px at {waW}x{waH} ({scale:P0})");

                var tempSettingsRoot = Path.Combine(Path.GetTempPath(), $"hnmo_settings_dpi_{Guid.NewGuid():N}");
                var tempConfigPath = Path.Combine(tempSettingsRoot, "HNMO", "config.ini");
                try
                {
                    using (var settings = new ClientSettingsDialog("vi", configPath: tempConfigPath, legacyClientDir: tempSettingsRoot))
                    {
                        settings.CreateControl();
                        Assert.That(settings.AutoScaleMode, Is.EqualTo(AutoScaleMode.Dpi));
                        Assert.That(settings.AutoScroll, Is.True);
                        Assert.That(settings.HasLiveIconHandleForTests, Is.True);

                        if (scale > 1.01F)
                        {
                            settings.Scale(new SizeF(scale, scale));
                        }

                        settings.ApplyResponsiveBounds(workingArea);
                        Assert.That(settings.Width, Is.LessThanOrEqualTo(waW));
                        Assert.That(settings.Height, Is.LessThanOrEqualTo(waH));

                        settings.Dispose();
                        Assert.That(settings.HasLiveIconHandleForTests, Is.False);
                    }
                }
                finally
                {
                    if (Directory.Exists(tempSettingsRoot))
                    {
                        Directory.Delete(tempSettingsRoot, recursive: true);
                    }
                }
            }
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(prevSync);
        }
    }

    [Test]
    public void ResolveLogoUrl_ResolvesRelativeAndSafeAbsolute_AndRejectsUnsafe()
    {
        var httpsBase = new Uri("https://play.hnmo.au");
        var loopbackBase = new Uri("http://127.0.0.1:55530");
        var localhostBase = new Uri("http://localhost:8080");

        Assert.That(ServerCatalog.ResolveLogoUrl(httpsBase, "/images/logo.png"), Is.EqualTo("https://play.hnmo.au/images/logo.png"));
        Assert.That(ServerCatalog.ResolveLogoUrl(loopbackBase, "/images/logo.png"), Is.EqualTo("http://127.0.0.1:55530/images/logo.png"));
        Assert.That(ServerCatalog.ResolveLogoUrl(localhostBase, "/assets/brand.png"), Is.EqualTo("http://localhost:8080/assets/brand.png"));
        Assert.That(ServerCatalog.ResolveLogoUrl(httpsBase, "https://cdn.example.com/logo.png"), Is.EqualTo("https://cdn.example.com/logo.png"));
        Assert.That(ServerCatalog.ResolveLogoUrl(httpsBase, "http://127.0.0.1:55530/logo.png"), Is.EqualTo("http://127.0.0.1:55530/logo.png"));

        // Negative controls: protocol-relative, backslash escape, non-http(s), remote http, credentials, bare relative.
        Assert.That(ServerCatalog.ResolveLogoUrl(httpsBase, "//evil.com/logo.png"), Is.Null);
        Assert.That(ServerCatalog.ResolveLogoUrl(httpsBase, @"/\evil.com/logo.png"), Is.Null);
        Assert.That(ServerCatalog.ResolveLogoUrl(httpsBase, "javascript:alert(1)"), Is.Null);
        Assert.That(ServerCatalog.ResolveLogoUrl(httpsBase, "data:image/png;base64,AAAA"), Is.Null);
        Assert.That(ServerCatalog.ResolveLogoUrl(httpsBase, "file:///C:/secret.png"), Is.Null);
        Assert.That(ServerCatalog.ResolveLogoUrl(httpsBase, "http://evil.com/logo.png"), Is.Null);
        Assert.That(ServerCatalog.ResolveLogoUrl(httpsBase, "https://user:pass@cdn.example.com/logo.png"), Is.Null);
        Assert.That(ServerCatalog.ResolveLogoUrl(httpsBase, "logo.png"), Is.Null);
        Assert.That(ServerCatalog.ResolveLogoUrl(new Uri("http://remote.example.com"), "/images/logo.png"), Is.Null);
    }

    [Test]
    public async Task FetchLauncherInfoAsync_ResolvesRelativeLogoUrlAgainstWebsiteBaseUrlAsync()
    {
        var json = """
            {
              "serverId": "srv-1",
              "name": "HNMO Test",
              "description": "Test Realm",
              "logoUrl": "/images/host-logo.png",
              "status": "online",
              "connectPort": 44406,
              "news": ["Patch live"],
              "seasons": [
                { "id": "s6", "name": "Season 6.3", "port": 44406, "online": true },
                { "id": "s9", "name": "Season 9", "port": 44506, "online": true }
              ]
            }
            """;
        using var http = new HttpClient(new StubHttpMessageHandler(_ => new HttpResponseMessage(System.Net.HttpStatusCode.OK)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json"),
        }));

        var entry = await ServerCatalog.FetchLauncherInfoAsync(http, "http://127.0.0.1:55530");
        Assert.That(entry, Is.Not.Null);
        Assert.That(entry!.LogoUrl, Is.EqualTo("http://127.0.0.1:55530/images/host-logo.png"));
        Assert.That(entry.Seasons.Count, Is.EqualTo(2));
    }

    /// <summary>
    /// Ensures <see cref="MainForm"/> displays the EN/VI developer credit in its footer without clipping or sibling overlap.
    /// </summary>
    [Test]
    public void MainForm_DisplaysDeveloperCreditFooter_InEnglishAndVietnamese_WithoutClipping()
    {
        const string expectedEn = "Powered by HNMO, developed by HenryN";
        const string expectedVi = "Vận hành bởi HNMO, phát triển bởi HenryN";

        Assert.That(LauncherLocalization.Get("DeveloperCredit", "en"), Is.EqualTo(expectedEn));
        Assert.That(LauncherLocalization.Get("DeveloperCredit", "vi"), Is.EqualTo(expectedVi));
        Assert.That(expectedEn, Does.Not.Contain("made " + "by HenryN"));
        Assert.That(expectedVi, Does.Not.Contain("made " + "by HenryN"));

        using var form = new MainForm();
        form.ShowInTaskbar = false;
        form.StartPosition = FormStartPosition.Manual;
        form.Location = new Point(-2000, -2000);
        form.SetServersForTest(Array.Empty<SavedServerEntry>());
        form.Show();
        try
        {
            form.PerformLayout();

            var creditLabel = FindLabels(form).FirstOrDefault(l => l.Text == expectedEn);
            Assert.That(creditLabel, Is.Not.Null, "Launcher footer must display EN developer credit by default");
            Assert.That(creditLabel!.UseMnemonic, Is.False);
            Assert.That(creditLabel.Visible, Is.True);
            Assert.That(form.DeveloperCreditText, Is.EqualTo(expectedEn));

            var enMeasured = TextRenderer.MeasureText(creditLabel.Text, creditLabel.Font);
            Assert.That(creditLabel.Width, Is.GreaterThanOrEqualTo(enMeasured.Width));
            Assert.That(creditLabel.Height, Is.GreaterThanOrEqualTo(enMeasured.Height));
            Assert.That(creditLabel.Bottom, Is.LessThanOrEqualTo(creditLabel.Parent!.ClientSize.Height));

            form.SetLanguage("vi");
            form.PerformLayout();
            Assert.That(creditLabel.Text, Is.EqualTo(expectedVi));
            Assert.That(form.DeveloperCreditText, Is.EqualTo(expectedVi));

            var viMeasured = TextRenderer.MeasureText(creditLabel.Text, creditLabel.Font);
            Assert.That(creditLabel.Width, Is.GreaterThanOrEqualTo(viMeasured.Width));
            Assert.That(creditLabel.Height, Is.GreaterThanOrEqualTo(viMeasured.Height));
            Assert.That(creditLabel.Bottom, Is.LessThanOrEqualTo(creditLabel.Parent!.ClientSize.Height));

            foreach (Control sibling in creditLabel.Parent.Controls)
            {
                if (ReferenceEquals(sibling, creditLabel) || !sibling.Visible)
                {
                    continue;
                }

                Assert.That(
                    creditLabel.Bounds.IntersectsWith(sibling.Bounds),
                    Is.False,
                    $"Developer credit footer collides with '{sibling.Text}' ({sibling.Bounds} vs {creditLabel.Bounds})");
            }

            form.SetLanguage("en");
            Assert.That(creditLabel.Text, Is.EqualTo(expectedEn));
        }
        finally
        {
            form.Close();
        }
    }

    [Test]
    public void ServerCatalog_ApplyLauncherInfoAndSeasonSwitch_KeepsEntryPortSynchronized()
    {
        var existing = new SavedServerEntry
        {
            ServerId = "srv-1",
            Name = "HNMO",
            Host = "127.0.0.1",
            Port = 44406,
            SelectedSeason = "s6",
            Seasons =
            [
                new ServerSeasonOption { Id = "s6", Name = "Season 6.3", Port = 44406, Online = true },
            ],
        };

        // Server switches to S9-only: ApplyLauncherInfo must update SelectedSeason and Port to 44506.
        var s9Live = new SavedServerEntry
        {
            ServerId = "srv-1",
            Name = "HNMO S9",
            Status = "online",
            Port = 44506,
            SelectedSeason = "s9",
            Seasons =
            [
                new ServerSeasonOption { Id = "s9", Name = "Season 9", Port = 44506, Online = true },
            ],
        };
        var portChanged = ServerCatalog.ApplyLauncherInfo(existing, s9Live);
        Assert.Multiple(() =>
        {
            Assert.That(portChanged, Is.True);
            Assert.That(existing.SelectedSeason, Is.EqualTo("s9"));
            Assert.That(existing.Port, Is.EqualTo(44506));
        });

        // Dual-season refresh preserves explicit S9 selection without resetting to S6.
        var dualLive = new SavedServerEntry
        {
            ServerId = "srv-1",
            Name = "HNMO Dual",
            Status = "online",
            Port = 44406,
            SelectedSeason = "s6",
            Seasons =
            [
                new ServerSeasonOption { Id = "s6", Name = "Season 6.3", Port = 44406, Online = true },
                new ServerSeasonOption { Id = "s9", Name = "Season 9", Port = 44506, Online = true },
            ],
        };
        var changedAgain = ServerCatalog.ApplyLauncherInfo(existing, dualLive);
        Assert.Multiple(() =>
        {
            Assert.That(changedAgain, Is.False);
            Assert.That(existing.SelectedSeason, Is.EqualTo("s9"));
            Assert.That(existing.Port, Is.EqualTo(44506));
        });

        // User switches chip to S6 -> SynchronizeSelectedSeasonPort updates entry.Port to 44406.
        existing.SelectedSeason = "s6";
        var switchedToS6 = ServerCatalog.SynchronizeSelectedSeasonPort(existing);
        Assert.Multiple(() =>
        {
            Assert.That(switchedToS6, Is.True);
            Assert.That(existing.SelectedSeason, Is.EqualTo("s6"));
            Assert.That(existing.Port, Is.EqualTo(44406));
        });
    }

    [Test]
    public void ServerCatalog_ResolvePreferredSeason_SelectsOnlineSeasonNineWhenSeasonSixIsDisabled()
    {
        var entry = new SavedServerEntry
        {
            Port = 44406,
            SelectedSeason = "s6",
            Seasons =
            [
                new ServerSeasonOption { Id = "s9", Name = "Season 9", Port = 44506, Online = true },
            ],
        };

        var (seasonId, port) = ServerCatalog.ResolvePreferredSeason(entry);
        Assert.That(seasonId, Is.EqualTo("s9"));
        Assert.That(port, Is.EqualTo(44506));
    }

    private static IEnumerable<Label> FindLabels(Control root)
    {
        foreach (Control child in root.Controls)
        {
            if (child is Label lbl)
            {
                yield return lbl;
            }

            foreach (var nested in FindLabels(child))
            {
                yield return nested;
            }
        }
    }

    private sealed class TestTimeProvider(DateTimeOffset initialUtc) : TimeProvider
    {
        private DateTimeOffset _utcNow = initialUtc;

        public override DateTimeOffset GetUtcNow() => this._utcNow;

        public void Advance(TimeSpan delta) => this._utcNow += delta;
    }

    private sealed class StubHttpMessageHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(responder(request));
    }

    private sealed class SyncProgress<T>(Action<T> onReport) : IProgress<T>
    {
        public void Report(T value) => onReport(value);
    }
}
