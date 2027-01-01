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
}
