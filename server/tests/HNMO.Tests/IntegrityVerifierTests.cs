// <copyright file="IntegrityVerifierTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using HNMO.Integrity;
using NUnit.Framework;
using Org.BouncyCastle.Crypto;
using Org.BouncyCastle.Crypto.Generators;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Crypto.Signers;
using Org.BouncyCastle.OpenSsl;
using Org.BouncyCastle.Security;

/// <summary>
/// Tests the HNMO build integrity verifier: a good signed manifest verifies, a tampered file
/// is detected, and a missing signature warns and continues.
/// </summary>
[TestFixture]
public class IntegrityVerifierTests
{
    private readonly Dictionary<string, byte[]> _files = new()
    {
        ["server/HNMO.GameServer.dll"] = Encoding.UTF8.GetBytes("game server bytes"),
        ["web/wwwroot/js/main.min.js"] = Encoding.UTF8.GetBytes("console.log('hnmo')"),
    };

    private AsymmetricCipherKeyPair _keyPair = null!;
    private byte[] _publicKeyPem = null!;

    /// <summary>
    /// Generates a fresh Ed25519 keypair for each test.
    /// </summary>
    [SetUp]
    public void SetUp()
    {
        var generator = new Ed25519KeyPairGenerator();
        generator.Init(new Ed25519KeyGenerationParameters(new SecureRandom()));
        this._keyPair = generator.GenerateKeyPair();
        this._publicKeyPem = ExportPublicKeyPem(this._keyPair.Public);
    }

    /// <summary>
    /// A manifest whose signature verifies and whose files all match reports <see cref="IntegrityStatus.Ok"/>.
    /// </summary>
    [Test]
    public void GoodManifestVerifies()
    {
        var manifest = this.BuildManifest(this._files);
        var signature = this.Sign(manifest);

        var result = IntegrityVerifier.Verify(manifest, signature, this._publicKeyPem, this.ReadFile);

        Assert.That(result.Status, Is.EqualTo(IntegrityStatus.Ok));
        Assert.That(result.ShouldRefuseStartup(true), Is.False);
    }

    /// <summary>
    /// If a file no longer matches its hash in the signed manifest, verification fails with
    /// <see cref="IntegrityStatus.FileMismatch"/>, the file is reported, and a shipped build refuses to start (a host
    /// can opt out with <c>OnMismatch=warn</c>).
    /// </summary>
    [Test]
    public void TamperedFileFails()
    {
        var manifest = this.BuildManifest(this._files);
        var signature = this.Sign(manifest);
        var tampered = new Dictionary<string, byte[]>(this._files)
        {
            ["web/wwwroot/js/main.min.js"] = Encoding.UTF8.GetBytes("console.log('rebranded')"),
        };

        var result = IntegrityVerifier.Verify(manifest, signature, this._publicKeyPem, path => tampered.GetValueOrDefault(path));

        Assert.That(result.Status, Is.EqualTo(IntegrityStatus.FileMismatch));
        Assert.That(result.MismatchedFiles, Has.Count.EqualTo(1));
        Assert.That(result.ShouldRefuseStartup(allowOnMismatch: false), Is.True, "a tampered signed build refuses by default");
        Assert.That(result.ShouldRefuseStartup(allowOnMismatch: true), Is.False, "the host can opt out with OnMismatch=warn");
    }

    /// <summary>
    /// A missing signature yields <see cref="IntegrityStatus.Unsigned"/>, which warns and lets
    /// the server continue (a development build).
    /// </summary>
    [Test]
    public void MissingSignatureWarnsAndContinues()
    {
        var manifest = this.BuildManifest(this._files);

        var result = IntegrityVerifier.Verify(manifest, null, this._publicKeyPem, this.ReadFile);

        Assert.That(result.Status, Is.EqualTo(IntegrityStatus.Unsigned));
        Assert.That(result.ShouldRefuseStartup(true), Is.False);
    }

    /// <summary>
    /// A present-but-invalid signature (e.g. a doctored manifest) yields
    /// <see cref="IntegrityStatus.SignatureInvalid"/> and always refuses startup.
    /// </summary>
    [Test]
    public void InvalidSignatureRefuses()
    {
        var manifest = this.BuildManifest(this._files);
        var signature = this.Sign(manifest);
        manifest[10] ^= 0xFF;

        var result = IntegrityVerifier.Verify(manifest, signature, this._publicKeyPem, this.ReadFile);

        Assert.That(result.Status, Is.EqualTo(IntegrityStatus.SignatureInvalid));
        Assert.That(result.ShouldRefuseStartup(false), Is.True);
    }

    /// <summary>
    /// version.json (the package's version and build metadata) in the signed list: this verifier reads it as one more
    /// file, so a package that signs it verifies, and a version.json changed after signing is reported like any file.
    /// </summary>
    [Test]
    public void SignedVersionJsonVerifiesAndAChangedOneIsAMismatch()
    {
        var files = new Dictionary<string, byte[]>(this._files)
        {
            ["version.json"] = Encoding.UTF8.GetBytes("{\"version\": \"1.0.2\", \"build\": \"HNMO-test-20261205\", \"buildMetadata\": {\"schemaVersion\": 1}}"),
        };
        var manifest = this.BuildManifest(files);
        var signature = this.Sign(manifest);

        Assert.That(IntegrityVerifier.Verify(manifest, signature, this._publicKeyPem, path => files.GetValueOrDefault(path)).Status, Is.EqualTo(IntegrityStatus.Ok));

        var changed = new Dictionary<string, byte[]>(files) { ["version.json"] = Encoding.UTF8.GetBytes("{\"version\": \"9.9.9\"}") };
        var result = IntegrityVerifier.Verify(manifest, signature, this._publicKeyPem, path => changed.GetValueOrDefault(path));
        Assert.That(result.Status, Is.EqualTo(IntegrityStatus.FileMismatch));
        Assert.That(result.MismatchedFiles, Is.EqualTo(new[] { "version.json (changed)" }));
    }

    /// <summary>
    /// A signed JSON that lists no files is never a valid integrity list: no "files" (the shape of the host update
    /// flow's latest.json), an empty list, or entries without a path or hash. Otherwise any signed file-less release
    /// file saved as HNMO.integrity.json would verify any folder.
    /// </summary>
    /// <param name="json">The signed document.</param>
    [TestCase("{\"schemaVersion\":1,\"artifactType\":\"hnmo-latest\",\"channel\":\"official\",\"version\":\"1.0.6\",\"releaseDate\":\"2026-12-14\"}")]
    [TestCase("{\"buildStamp\":\"x\",\"files\":[]}")]
    [TestCase("{\"files\":{}}")]
    [TestCase("{\"files\":[{\"path\":\"server/HNMO.GameServer.dll\"}]}")]
    [TestCase("{\"files\":[1]}")]
    [TestCase("[]")]
    public void SignedManifestWithoutFilesIsInvalid(string json)
    {
        var manifest = Encoding.UTF8.GetBytes(json);
        var result = IntegrityVerifier.Verify(manifest, this.Sign(manifest), this._publicKeyPem, this.ReadFile);

        Assert.That(result.Status, Is.EqualTo(IntegrityStatus.ManifestInvalid), json);
        Assert.That(result.ShouldRefuseStartup(false), Is.True);
    }

    /// <summary>
    /// The host update flow signs latest.json over "HNMO-LATEST-V1\n" + its bytes: that signature does not verify the
    /// stored bytes as an integrity list, and (negative control) a list with one real file still verifies.
    /// </summary>
    [Test]
    public void LatestFileSignatureIsNotAnIntegritySignature()
    {
        var latest = Encoding.UTF8.GetBytes("{\"schemaVersion\":1,\"artifactType\":\"hnmo-latest\",\"channel\":\"official\",\"version\":\"1.0.6\",\"releaseDate\":\"2026-12-14\"}\n");
        var prefixed = new byte[15 + latest.Length];
        Encoding.UTF8.GetBytes("HNMO-LATEST-V1\n").CopyTo(prefixed, 0);
        latest.CopyTo(prefixed, 15);
        var signature = this.Sign(prefixed);

        Assert.That(IntegrityVerifier.Verify(latest, signature, this._publicKeyPem, this.ReadFile).Status, Is.EqualTo(IntegrityStatus.SignatureInvalid));

        // The signed bytes themselves saved as the list: the signature holds, but they are not a list.
        Assert.That(IntegrityVerifier.Verify(prefixed, signature, this._publicKeyPem, this.ReadFile).Status, Is.EqualTo(IntegrityStatus.ManifestInvalid));
        var one = new Dictionary<string, byte[]> { ["server/HNMO.GameServer.dll"] = this._files["server/HNMO.GameServer.dll"] };
        var good = this.BuildManifest(one);
        Assert.That(IntegrityVerifier.Verify(good, this.Sign(good), this._publicKeyPem, this.ReadFile).Status, Is.EqualTo(IntegrityStatus.Ok));
    }

    /// <summary>
    /// A present <c>.sig</c> file containing malformed Base64 or empty content with a manifest
    /// must fail as <see cref="IntegrityStatus.SignatureInvalid"/> rather than silently degrading to <see cref="IntegrityStatus.Unsigned"/>.
    /// </summary>
    [Test]
    public void VerifyFolderWithMalformedOrEmptySignatureFileReturnsSignatureInvalid()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), $"hnmo-sig-test-{Guid.NewGuid():N}");
        var manifestDir = Path.Combine(tempRoot, "server");
        Directory.CreateDirectory(manifestDir);
        try
        {
            File.WriteAllBytes(Path.Combine(manifestDir, "HNMO.GameServer.dll"), this._files["server/HNMO.GameServer.dll"]);
            var manifest = this.BuildManifest(new Dictionary<string, byte[]>
            {
                ["server/HNMO.GameServer.dll"] = this._files["server/HNMO.GameServer.dll"],
            });
            File.WriteAllBytes(Path.Combine(manifestDir, IntegrityVerifier.ManifestFileName), manifest);

            File.WriteAllText(Path.Combine(manifestDir, IntegrityVerifier.SignatureFileName), "not!valid!base64!!!");
            var malformedResult = IntegrityVerifier.VerifyFolder(manifestDir, tempRoot, this._publicKeyPem);
            Assert.That(malformedResult.Status, Is.EqualTo(IntegrityStatus.SignatureInvalid));

            File.WriteAllText(Path.Combine(manifestDir, IntegrityVerifier.SignatureFileName), "   ");
            var emptyResult = IntegrityVerifier.VerifyFolder(manifestDir, tempRoot, this._publicKeyPem);
            Assert.That(emptyResult.Status, Is.EqualTo(IntegrityStatus.SignatureInvalid));
        }
        finally
        {
            if (Directory.Exists(tempRoot))
            {
                Directory.Delete(tempRoot, recursive: true);
            }
        }
    }

    /// <summary>
    /// Verifies that the dedicated live <c>hub-link-pub.pem</c> and <c>admin-auth-pub.pem</c> keys are
    /// unconditionally embedded, match their exact expected key IDs, and do not collide with any other embedded key.
    /// </summary>
    [Test]
    public void EmbeddedHubLinkAndAdminAuthPublicKeysLoadWithExpectedKeyIdsAndNoCollisions()
    {
        var hubLinkPem = IntegrityVerifier.LoadEmbeddedHubLinkKeyPem();
        var adminAuthPem = IntegrityVerifier.LoadEmbeddedAdminAuthKeyPem();

        Assert.Multiple(() =>
        {
            Assert.That(hubLinkPem, Is.Not.Null.And.Not.Empty);
            Assert.That(adminAuthPem, Is.Not.Null.And.Not.Empty);
            Assert.That(
                HNMO.Security.Core.Ed25519Verifier.ComputeKeyId(hubLinkPem),
                Is.EqualTo("90fba1e71eb87593"));
            Assert.That(
                HNMO.Security.Core.Ed25519Verifier.ComputeKeyId(adminAuthPem),
                Is.EqualTo("1d249edb53d051a6"));
            Assert.That(IntegrityVerifier.IsHubLinkKeyColliding(hubLinkPem), Is.False);
            Assert.That(IntegrityVerifier.IsAdminAuthKeyColliding(adminAuthPem), Is.False);
        });
    }

    private static byte[] ExportPublicKeyPem(AsymmetricKeyParameter publicKey)
    {
        using var writer = new StringWriter();
        new PemWriter(writer).WriteObject(publicKey);
        return Encoding.UTF8.GetBytes(writer.ToString());
    }

    private byte[] BuildManifest(IReadOnlyDictionary<string, byte[]> files)
    {
        var builder = new StringBuilder();
        builder.Append("{\"projectId\":\"test\",\"buildStamp\":\"HNMO-test-20261114\",\"files\":[");
        var first = true;
        foreach (var (path, bytes) in files)
        {
            if (!first)
            {
                builder.Append(',');
            }

            first = false;
            var hash = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
            builder.Append("{\"path\":\"").Append(path).Append("\",\"sha256\":\"").Append(hash).Append("\"}");
        }

        builder.Append("]}");
        return Encoding.UTF8.GetBytes(builder.ToString());
    }

    private byte[] Sign(byte[] message)
    {
        var signer = new Ed25519Signer();
        signer.Init(true, this._keyPair.Private);
        signer.BlockUpdate(message, 0, message.Length);
        return signer.GenerateSignature();
    }

    private byte[]? ReadFile(string path) => this._files.GetValueOrDefault(path);
}
