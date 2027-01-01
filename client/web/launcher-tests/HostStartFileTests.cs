// <copyright file="HostStartFileTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System.IO;
using System.Security.Cryptography;
using System.Text;
using HNMO.HostStart;
using HNMO.Interfaces;
using HNMO.Web;
using NUnit.Framework;
using Org.BouncyCastle.Crypto;
using Org.BouncyCastle.Crypto.Generators;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Crypto.Signers;
using Org.BouncyCastle.OpenSsl;
using Org.BouncyCastle.Security;

/// <summary>
/// Tests for N78 Step 2: host start executable builder, Vietnamese-safe filename sanitization,
/// strict trailer parsing, <see cref="HostBrandAssetValidator"/> reuse, and fail-closed Ed25519 verification.
/// </summary>
[TestFixture]
public sealed class HostStartFileTests
{
    private static byte[] CreateMinimalPeStub()
    {
        var realStubPath = Path.GetFullPath(Path.Combine(
            TestContext.CurrentContext.TestDirectory,
            "..", "..", "..", "..", "tools", "hnmo", "player-stub", "bin", "Release", "net48", "HNMO.HostStart.exe"));
        if (File.Exists(realStubPath))
        {
            return File.ReadAllBytes(realStubPath);
        }

        var bytes = new byte[512];
        bytes[0] = (byte)'M';
        bytes[1] = (byte)'Z';
        bytes[0x3C] = 0x80;
        bytes[0x80] = (byte)'P';
        bytes[0x81] = (byte)'E';
        return bytes;
    }

    private static (string PublicPem, Ed25519PrivateKeyParameters PrivateKey) GenerateEd25519KeyPair()
    {
        var gen = new Ed25519KeyPairGenerator();
        gen.Init(new Ed25519KeyGenerationParameters(new SecureRandom()));
        AsymmetricCipherKeyPair kp = gen.GenerateKeyPair();
        using var sw = new StringWriter();
        var writer = new PemWriter(sw);
        writer.WriteObject(kp.Public);
        return (sw.ToString(), (Ed25519PrivateKeyParameters)kp.Private);
    }

    private static byte[] Sign(byte[] data, Ed25519PrivateKeyParameters privateKey)
    {
        var signer = new Ed25519Signer();
        signer.Init(true, privateKey);
        signer.BlockUpdate(data, 0, data.Length);
        return signer.GenerateSignature();
    }

    /// <summary>Verifies round-trip building and reading with a Vietnamese accented host name.</summary>
    [Test]
    public void BuildAndReadTrailer_PreservesVietnameseName_AndValidatesFields()
    {
        var stub = CreateMinimalPeStub();
        var (exeBytes, fileName, brand) = HostStartFileBuilder.Build(
            stub,
            serverName: "MU Rồng Việt Nam",
            host: "play.rong.vn",
            port: 44406,
            season: "s9");

        Assert.Multiple(() =>
        {
            Assert.That(brand.IsValid, Is.True);
            Assert.That(fileName, Is.EqualTo("MU Rồng Việt Nam.exe"));
            Assert.That(HostStartProfile.TryReadTrailer(exeBytes, out var profile, out var err), Is.True, err);
            Assert.That(profile, Is.Not.Null);
            Assert.That(profile!.DisplayName, Is.EqualTo("MU Rồng Việt Nam"));
            Assert.That(profile.Host, Is.EqualTo("play.rong.vn"));
            Assert.That(profile.Port, Is.EqualTo(44406));
            Assert.That(profile.Season, Is.EqualTo("s9"));
            Assert.That(profile.ToServerProfileJson(), Does.Contain("\"schemaVersion\":1"));
        });
    }

    /// <summary>Verifies trailer parser rejects unexpected fields (URL, command, path) and invalid values.</summary>
    [Test]
    public void TryParseStrictJson_RejectsUnexpectedFieldsAndBadValues()
    {
        Assert.Multiple(() =>
        {
            Assert.That(HostStartProfile.TryParseStrictJson("{\"displayName\":\"A\",\"host\":\"a.vn\",\"port\":44406,\"url\":\"https://evil.test\"}", out _, out var e1), Is.False);
            Assert.That(e1, Is.EqualTo("unexpected-field"));
            Assert.That(HostStartProfile.TryParseStrictJson("{\"displayName\":\"A\",\"host\":\"a.vn\",\"port\":44406,\"cmd\":\"calc.exe\"}", out _, out var e2), Is.False);
            Assert.That(e2, Is.EqualTo("unexpected-field"));
            Assert.That(HostStartProfile.TryParseStrictJson("{\"displayName\":\"A\",\"host\":\"a.vn\",\"port\":70000}", out _, out var e3), Is.False);
            Assert.That(e3, Is.EqualTo("invalid-port"));
            Assert.That(HostStartProfile.TryParseStrictJson("{\"displayName\":\"A\",\"host\":\"a.vn\",\"port\":44406,\"season\":\"s99\"}", out _, out var e4), Is.False);
            Assert.That(e4, Is.EqualTo("invalid-season"));
            Assert.That(HostStartProfile.TryParseStrictJson("{\"displayName\":\"A\",\"host\":\"../bad\",\"port\":44406}", out _, out var e5), Is.False);
            Assert.That(e5, Is.EqualTo("invalid-host"));
        });
    }

    /// <summary>Verifies HostStartFileBuilder reuses HostBrandAssetValidator checks for bad icons.</summary>
    [Test]
    public void Build_ReusesHostBrandAssetValidator_RejectsBadIcon()
    {
        var stub = CreateMinimalPeStub();
        var (_, _, brand) = HostStartFileBuilder.Build(
            stub,
            serverName: "TestMU",
            host: "play.test.vn",
            port: 44406,
            iconRelativePath: "logo.ico",
            iconBytes: Encoding.ASCII.GetBytes("NOT_AN_ICO_FILE"));

        Assert.Multiple(() =>
        {
            Assert.That(brand.IsValid, Is.False);
            Assert.That(brand.EffectiveIconPath, Is.Null);
        });
    }

    /// <summary>Verifies filename sanitization removes invalid Windows characters while keeping Vietnamese accents.</summary>
    [Test]
    public void SanitizeExecutableFileName_StripsInvalidChars()
    {
        Assert.Multiple(() =>
        {
            Assert.That(HostStartFileBuilder.SanitizeExecutableFileName("MU:Rồng*Việt?/Nam<>|"), Is.EqualTo("MURồngViệtNam.exe"));
            Assert.That(HostStartFileBuilder.SanitizeExecutableFileName("  ...  "), Is.EqualTo("HNMO.exe"));
        });
    }

    /// <summary>Verifies fail-closed Ed25519 verification rejects tampered launcher, tampered manifest, and wrong key.</summary>
    [Test]
    public void OfficialLauncherVerifier_AcceptsValid_AndRefusesTampered()
    {
        var (pubPem, privKey) = GenerateEd25519KeyPair();
        var (otherPubPem, _) = GenerateEd25519KeyPair();

        var launcherBytes = Encoding.UTF8.GetBytes("official-hnmo-launcher-bytes");
        var shaHex = Convert.ToHexString(SHA256.HashData(launcherBytes)).ToLowerInvariant();
        var manifestBytes = Encoding.UTF8.GetBytes($"{{\"hnmoExeSha256\":\"{shaHex}\"}}");
        var sigBytes = Sign(manifestBytes, privKey);

        Assert.Multiple(() =>
        {
            Assert.That(OfficialLauncherVerifier.VerifyLauncherBytes(launcherBytes, manifestBytes, sigBytes, pubPem, out var okErr), Is.True, okErr);

            var tamperedExe = Encoding.UTF8.GetBytes("tampered-hnmo-launcher-bytes");
            Assert.That(OfficialLauncherVerifier.VerifyLauncherBytes(tamperedExe, manifestBytes, sigBytes, pubPem, out var exeErr), Is.False);
            Assert.That(exeErr, Is.EqualTo("launcher-hash-mismatch"));

            var tamperedManifest = Encoding.UTF8.GetBytes($"{{\"hnmoExeSha256\":\"{shaHex}\",\"extra\":1}}");
            Assert.That(OfficialLauncherVerifier.VerifyLauncherBytes(launcherBytes, tamperedManifest, sigBytes, pubPem, out var manErr), Is.False);
            Assert.That(manErr, Is.EqualTo("signature-mismatch"));

            Assert.That(OfficialLauncherVerifier.VerifyLauncherBytes(launcherBytes, manifestBytes, sigBytes, otherPubPem, out var keyErr), Is.False);
            Assert.That(keyErr, Is.EqualTo("signature-mismatch"));
        });
    }

    /// <summary>Verifies multi-size ICO encoding preserves 16, 32, 48, and 256 px frame dimensions.</summary>
    [Test]
    public void BuildMultiSizeIco_Encodes16_32_48_256()
    {
        var frames = new Dictionary<int, byte[]>
        {
            [16] = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1],
            [32] = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 2],
            [48] = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 3],
            [256] = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 4],
        };

        var ico = HostStartFileBuilder.BuildMultiSizeIco(frames);
        var dims = HostStartFileBuilder.ReadIcoFrameDimensions(ico);

        Assert.That(dims, Is.EqualTo(new[] { (16, 16), (32, 32), (48, 48), (256, 256) }));
    }

    /// <summary>Verifies cache returns the same ETag for identical inputs and rebuilds when name or logo changes.</summary>
    [Test]
    public void GetOrBuildCached_RebuildsWhenNameOrLogoChanges()
    {
        var stub = CreateMinimalPeStub();
        byte[] icoA = [0x00, 0x00, 0x01, 0x00, 0x01, 0x00, 16, 16, 0, 0, 1, 0, 32, 0, 1, 0, 0, 0, 22, 0, 0, 0, 0xAA];
        byte[] icoB = [0x00, 0x00, 0x01, 0x00, 0x01, 0x00, 32, 32, 0, 0, 1, 0, 32, 0, 1, 0, 0, 0, 22, 0, 0, 0, 0xBB];

        var (bytes1, _, etag1) = HostStartFileBuilder.GetOrBuildCached(stub, "Alpha", "play.alpha.vn", 44406, "s6", "logo.ico", icoA);
        var (bytes2, _, etag2) = HostStartFileBuilder.GetOrBuildCached(stub, "Alpha", "play.alpha.vn", 44406, "s6", "logo.ico", icoA);
        var (_, _, etag3) = HostStartFileBuilder.GetOrBuildCached(stub, "Beta", "play.alpha.vn", 44406, "s6", "logo.ico", icoA);
        var (_, _, etag4) = HostStartFileBuilder.GetOrBuildCached(stub, "Alpha", "play.alpha.vn", 44406, "s6", "logo.ico", icoB);

        Assert.Multiple(() =>
        {
            Assert.That(ReferenceEquals(bytes1, bytes2), Is.True);
            Assert.That(etag2, Is.EqualTo(etag1));
            Assert.That(etag3, Is.Not.EqualTo(etag1));
            Assert.That(etag4, Is.Not.EqualTo(etag1));
        });
    }

    /// <summary>Verifies download page hides the host start button when stub is unavailable and shows it when available.</summary>
    [Test]
    public void ClientDownloadPage_HidesHostStartWhenUnavailable()
    {
        var hidden = ClientDownloadPage.RenderHtml("TestMU", "play.test.vn", 44406, "https://hnmo.au/download/client", null, [], null, null, null, "https://play.test.vn", hostStartAvailable: false);
        var shown = ClientDownloadPage.RenderHtml("TestMU", "play.test.vn", 44406, "https://hnmo.au/download/client", null, [], null, null, null, "https://play.test.vn", hostStartAvailable: true);

        Assert.Multiple(() =>
        {
            Assert.That(hidden, Does.Not.Contain("hostStartDownloadLink"));
            Assert.That(shown, Does.Contain("hostStartDownloadLink"));
        });
    }

    /// <summary>Verifies shared stub resolver finds ../web/player-stub/HNMO.HostStart.exe from server/ directory.</summary>
    [Test]
    public void ResolveBaseStubPath_FindsSiblingWebPlayerStubFromServerDir()
    {
        var root = Path.Combine(Path.GetTempPath(), "hnmo-n78-layout-" + Guid.NewGuid().ToString("N"));
        try
        {
            var serverDir = Path.Combine(root, "server");
            var stubDir = Path.Combine(root, "web", "player-stub");
            Directory.CreateDirectory(serverDir);
            Directory.CreateDirectory(stubDir);
            var stubPath = Path.Combine(stubDir, "HNMO.HostStart.exe");
            File.WriteAllBytes(stubPath, [0x4D, 0x5A]);

            var resolved = PeIconResourceWriter.ResolveBaseStubPath(serverDir);
            Assert.That(resolved, Is.EqualTo(Path.GetFullPath(stubPath)));
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }

    /// <summary>Verifies PeIconResourceWriter replaces RT_ICON resources in the real built HNMO.HostStart.exe and reads them back byte-for-byte.</summary>
    [Test]
    public void ReplaceIconResource_RoundTripsRealStubExeIcons()
    {
        var realStubPath = Path.GetFullPath(Path.Combine(
            TestContext.CurrentContext.TestDirectory,
            "..", "..", "..", "..", "tools", "hnmo", "player-stub", "bin", "Release", "net48", "HNMO.HostStart.exe"));
        if (!File.Exists(realStubPath))
        {
            Assert.Ignore($"Built stub not found at {realStubPath}.");
            return;
        }

        var stubBytes = File.ReadAllBytes(realStubPath);
        byte[] frame16 = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x10, 0x11, 0x12, 0x13];
        byte[] frame32 = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x20, 0x21, 0x22, 0x23];
        byte[] frame48 = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x30, 0x31, 0x32, 0x33];
        byte[] frame256 = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x40, 0x41, 0x42, 0x43];
        var ico = HostStartFileBuilder.BuildMultiSizeIco(new Dictionary<int, byte[]>
        {
            [16] = frame16,
            [32] = frame32,
            [48] = frame48,
            [256] = frame256,
        });

        var patched = PeIconResourceWriter.ReplaceIconResource(stubBytes, ico);
        var readBack = PeIconResourceWriter.ReadIconsFromPe(patched);

        Assert.Multiple(() =>
        {
            Assert.That(readBack, Has.Count.EqualTo(4));
            Assert.That(readBack[0], Is.EqualTo(frame16));
            Assert.That(readBack[1], Is.EqualTo(frame32));
            Assert.That(readBack[2], Is.EqualTo(frame48));
            Assert.That(readBack[3], Is.EqualTo(frame256));
        });
    }

    /// <summary>Verifies damaged ICO falls back cleanly without throwing 500 and unknown season is rejected.</summary>
    [Test]
    public void Build_DamagedIconFallsBackCleanly_AndInvalidSeasonDetected()
    {
        var stub = CreateMinimalPeStub();
        byte[] damagedIco = [0x00, 0x00, 0x01, 0x00, 0x05, 0x00, 0x01, 0x02]; // valid magic, truncated body

        Assert.DoesNotThrow(() =>
        {
            var (exeBytes, _, _) = HostStartFileBuilder.Build(stub, "SafeHost", "play.safe.vn", 44406, "s6", "logo.ico", damagedIco);
            Assert.That(HostStartProfile.TryReadTrailer(exeBytes, out var p, out _), Is.True);
            Assert.That(p?.DisplayName, Is.EqualTo("SafeHost"));
        });

        Assert.Multiple(() =>
        {
            Assert.That(HostStartFileBuilder.IsValidOptionalSeason(null), Is.True);
            Assert.That(HostStartFileBuilder.IsValidOptionalSeason("s9"), Is.True);
            Assert.That(HostStartFileBuilder.IsValidOptionalSeason("xyz"), Is.False);
        });
    }

    /// <summary>Verifies strict server-side validation of browser-generated 16/32/48/256 PNG-in-ICO payloads.</summary>
    [Test]
    public void ValidateMultiSizeIcoFrames_ChecksCountDimensionsAndPngIhdr()
    {
        static byte[] MakePngHeader(uint w, uint h)
        {
            var buf = new byte[24];
            buf[0] = 0x89; buf[1] = 0x50; buf[2] = 0x4E; buf[3] = 0x47;
            buf[4] = 0x0D; buf[5] = 0x0A; buf[6] = 0x1A; buf[7] = 0x0A;
            buf[12] = (byte)'I'; buf[13] = (byte)'H'; buf[14] = (byte)'D'; buf[15] = (byte)'R';
            System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(buf.AsSpan(16, 4), w);
            System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(buf.AsSpan(20, 4), h);
            return buf;
        }

        var validIco = HostStartFileBuilder.BuildMultiSizeIco(new Dictionary<int, byte[]>
        {
            [16] = MakePngHeader(16, 16),
            [32] = MakePngHeader(32, 32),
            [48] = MakePngHeader(48, 48),
            [256] = MakePngHeader(256, 256),
        });

        var wrongCount = HostStartFileBuilder.BuildMultiSizeIco(new Dictionary<int, byte[]>
        {
            [16] = MakePngHeader(16, 16),
            [32] = MakePngHeader(32, 32),
        });

        var wrongIhdr = HostStartFileBuilder.BuildMultiSizeIco(new Dictionary<int, byte[]>
        {
            [16] = MakePngHeader(16, 16),
            [32] = MakePngHeader(32, 32),
            [48] = MakePngHeader(48, 48),
            [256] = MakePngHeader(128, 128),
        });

        Assert.Multiple(() =>
        {
            Assert.That(PeIconResourceWriter.ValidateMultiSizeIcoFrames(validIco, out var okErr), Is.True, okErr);
            Assert.That(PeIconResourceWriter.ValidateMultiSizeIcoFrames(wrongCount, out var cntErr), Is.False);
            Assert.That(cntErr, Is.EqualTo("invalid-frame-count"));
            Assert.That(PeIconResourceWriter.ValidateMultiSizeIcoFrames(wrongIhdr, out var dimErr), Is.False);
            Assert.That(dimErr, Is.EqualTo("ihdr-dimension-mismatch"));
            Assert.That(() => PeIconResourceWriter.ReadIconsFromPe([0x4D, 0x5A, 0x00, 0x00]), Throws.TypeOf<InvalidDataException>());
        });
    }
}
