// <copyright file="PreReleaseStartupGateTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System;
using System.IO;
using System.Text;
using System.Text.Json;
using HNMO.Integrity;
using NUnit.Framework;
using Org.BouncyCastle.Crypto;
using Org.BouncyCastle.Crypto.Generators;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Crypto.Signers;
using Org.BouncyCastle.OpenSsl;
using Org.BouncyCastle.Security;

/// <summary>
/// Unit tests for <see cref="PreReleaseStartupGate"/> (<c>HNMO-CANARY-LEASE-V1\n</c>).
/// </summary>
[TestFixture]
public sealed class PreReleaseStartupGateTests
{
    private AsymmetricCipherKeyPair _keyPair = null!;
    private byte[] _publicKeyPem = null!;
    private string _tempDir = null!;

    /// <summary>Sets up an Ed25519 keypair and temporary test directory.</summary>
    [SetUp]
    public void SetUp()
    {
        var generator = new Ed25519KeyPairGenerator();
        generator.Init(new Ed25519KeyGenerationParameters(new SecureRandom()));
        this._keyPair = generator.GenerateKeyPair();
        using var writer = new StringWriter();
        new PemWriter(writer).WriteObject(this._keyPair.Public);
        this._publicKeyPem = Encoding.UTF8.GetBytes(writer.ToString());
        this._tempDir = Path.Combine(Path.GetTempPath(), "hnmo-canary-gate-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(this._tempDir);
    }

    /// <summary>Cleans up temporary test directory.</summary>
    [TearDown]
    public void TearDown()
    {
        if (Directory.Exists(this._tempDir))
        {
            Directory.Delete(this._tempDir, recursive: true);
        }
    }

    /// <summary>Verifies stable builds are unaffected even with no lease or keys.</summary>
    [TestCase("1.0.9")]
    [TestCase("1.1.0")]
    public void StableBuilds_AreUnaffected_EvenWithoutLease(string version)
    {
        var hwPath = Path.Combine(this._tempDir, "clock-hw.json");
        var result = PreReleaseStartupGate.Evaluate(
            version,
            ReadOnlySpan<byte>.Empty,
            hwPath,
            "machine-a",
            Array.Empty<byte[]>(),
            DateTimeOffset.UtcNow);

        Assert.That(result.Allowed, Is.True);
        Assert.That(result.ReasonCode, Is.EqualTo("stable_build"));
        Assert.That(File.Exists(hwPath), Is.False);
    }

    /// <summary>Verifies a valid signed lease allows pre-release startup and persists ClockHighWaterUtc.</summary>
    [TestCase("1.1.0-canary.1")]
    [TestCase("1.1.0-rc.2")]
    [TestCase("1.1.0-beta.1")]
    public void PreReleaseBuild_ValidSignedLease_AllowsStartup_AndPersistsHighWater(string version)
    {
        var now = new DateTimeOffset(2026, 12, 30, 12, 0, 0, TimeSpan.Zero);
        var hwPath = Path.Combine(this._tempDir, "clock-hw.json");
        var leaseBytes = this.SignLease(
            PreReleaseStartupGate.LeaseDomainPrefix.ToArray(),
            new
            {
                machineIdHash = PreReleaseStartupGate.ComputeMachineIdHash("machine-a"),
                versionTag = version,
                expiresAtUtc = now.AddHours(6).ToString("O"),
                nonce = "nonce-123",
                kid = "test-kid-1",
            });

        var result = PreReleaseStartupGate.Evaluate(
            version,
            leaseBytes,
            hwPath,
            "machine-a",
            [this._publicKeyPem],
            now);

        Assert.That(result.Allowed, Is.True);
        Assert.That(result.ReasonCode, Is.EqualTo("authorized"));
        Assert.That(File.Exists(hwPath), Is.True);
    }

    /// <summary>Verifies copying a pre-release build and lease to another machine fails closed.</summary>
    [Test]
    public void PreReleaseBuild_CopiedToAnotherMachine_FailsClosedWithEnViMessage()
    {
        var now = new DateTimeOffset(2026, 12, 30, 12, 0, 0, TimeSpan.Zero);
        var hwPath = Path.Combine(this._tempDir, "clock-hw.json");
        var leaseBytes = this.SignLease(
            PreReleaseStartupGate.LeaseDomainPrefix.ToArray(),
            new
            {
                machineIdHash = PreReleaseStartupGate.ComputeMachineIdHash("machine-a"),
                versionTag = "1.1.0-canary.1",
                expiresAtUtc = now.AddHours(6).ToString("O"),
                nonce = "nonce-123",
                kid = "test-kid-1",
            });

        var result = PreReleaseStartupGate.Evaluate(
            "1.1.0-canary.1",
            leaseBytes,
            hwPath,
            "machine-b",
            [this._publicKeyPem],
            now);

        Assert.That(result.Allowed, Is.False);
        Assert.That(result.ReasonCode, Is.EqualTo("machine_mismatch"));
        Assert.That(result.Message, Does.StartWith(PreReleaseStartupGate.RestrictedMessagePrefix));
    }

    /// <summary>Verifies clock rollback cannot bypass an expired lease thanks to persisted ClockHighWaterUtc.</summary>
    [Test]
    public void PreReleaseBuild_ClockRollbackAfterExpiry_FailsClosed()
    {
        var t0 = new DateTimeOffset(2026, 12, 30, 12, 0, 0, TimeSpan.Zero);
        var hwPath = Path.Combine(this._tempDir, "clock-hw.json");
        var leaseBytes = this.SignLease(
            PreReleaseStartupGate.LeaseDomainPrefix.ToArray(),
            new
            {
                machineIdHash = PreReleaseStartupGate.ComputeMachineIdHash("machine-a"),
                versionTag = "1.1.0-canary.1",
                expiresAtUtc = t0.AddHours(1).ToString("O"),
                nonce = "nonce-123",
                kid = "test-kid-1",
            });

        // Advance clock past expiry so ClockHighWaterUtc is persisted at t0 + 2h.
        var expiredResult = PreReleaseStartupGate.Evaluate(
            "1.1.0-canary.1",
            leaseBytes,
            hwPath,
            "machine-a",
            [this._publicKeyPem],
            t0.AddHours(2));
        Assert.That(expiredResult.Allowed, Is.False);
        Assert.That(expiredResult.ReasonCode, Is.EqualTo("expired"));

        // Roll system clock back to t0 (before expiry); persisted ClockHighWaterUtc must still fail closed.
        var rollbackResult = PreReleaseStartupGate.Evaluate(
            "1.1.0-canary.1",
            leaseBytes,
            hwPath,
            "machine-a",
            [this._publicKeyPem],
            t0);
        Assert.That(rollbackResult.Allowed, Is.False);
        Assert.That(rollbackResult.ReasonCode, Is.EqualTo("expired"));
        Assert.That(rollbackResult.Message, Does.StartWith(PreReleaseStartupGate.RestrictedMessagePrefix));
    }

    /// <summary>Verifies revoked leases, wrong domain prefixes, and missing leases fail closed.</summary>
    [Test]
    public void PreReleaseBuild_RevokedOrInvalidSignatureOrMissingLease_FailsClosed()
    {
        var now = new DateTimeOffset(2026, 12, 30, 12, 0, 0, TimeSpan.Zero);
        var hwPath = Path.Combine(this._tempDir, "clock-hw.json");

        var missingResult = PreReleaseStartupGate.Evaluate(
            "1.1.0-rc.1",
            ReadOnlySpan<byte>.Empty,
            hwPath,
            "machine-a",
            [this._publicKeyPem],
            now);
        Assert.That(missingResult.Allowed, Is.False);
        Assert.That(missingResult.ReasonCode, Is.EqualTo("missing_lease"));

        var wrongDomainLease = this.SignLease(
            Encoding.UTF8.GetBytes("HNMO-DOWNLOAD-MARK-V1\n"),
            new
            {
                machineIdHash = PreReleaseStartupGate.ComputeMachineIdHash("machine-a"),
                versionTag = "1.1.0-rc.1",
                expiresAtUtc = now.AddHours(6).ToString("O"),
                nonce = "nonce-123",
                kid = "test-kid-1",
            });
        var wrongDomainResult = PreReleaseStartupGate.Evaluate(
            "1.1.0-rc.1",
            wrongDomainLease,
            hwPath,
            "machine-a",
            [this._publicKeyPem],
            now);
        Assert.That(wrongDomainResult.Allowed, Is.False);
        Assert.That(wrongDomainResult.ReasonCode, Is.EqualTo("invalid_signature"));

        var revokedLease = this.SignLease(
            PreReleaseStartupGate.LeaseDomainPrefix.ToArray(),
            new
            {
                machineIdHash = PreReleaseStartupGate.ComputeMachineIdHash("machine-a"),
                versionTag = "1.1.0-rc.1",
                expiresAtUtc = now.AddHours(6).ToString("O"),
                nonce = "nonce-123",
                kid = "test-kid-1",
                revoked = true,
            });
        var revokedResult = PreReleaseStartupGate.Evaluate(
            "1.1.0-rc.1",
            revokedLease,
            hwPath,
            "machine-a",
            [this._publicKeyPem],
            now);
        Assert.That(revokedResult.Allowed, Is.False);
        Assert.That(revokedResult.ReasonCode, Is.EqualTo("revoked"));
        Assert.That(revokedResult.Message, Does.StartWith(PreReleaseStartupGate.RestrictedMessagePrefix));
    }

    /// <summary>
    /// Verifies cross-repo Hub envelope with unsorted JSON keys in <c>payload</c> is canonicalized before signature verification.
    /// </summary>
    [Test]
    public void PreReleaseBuild_UnsortedPayloadKeys_CanonicalizesAndVerifies()
    {
        var now = new DateTimeOffset(2026, 12, 30, 12, 0, 0, TimeSpan.Zero);
        var hwPath = Path.Combine(this._tempDir, "clock-hw.json");
        var machineHash = PreReleaseStartupGate.ComputeMachineIdHash("machine-a");
        var expiresAt = now.AddHours(6).ToString("O");

        // Unsorted keys (z-to-a order) matching what a JSON serializer without key sorting might emit.
        var unsortedPayloadJson =
            $$"""{"versionTag":"1.1.0-canary.1","nonce":"nonce-unsorted","machineIdHash":"{{machineHash}}","leaseId":"lease-42","expiresAtUtc":"{{expiresAt}}"}""";

        // Canonical sorted-key UTF-8 JSON expected by HNMO-CANARY-LEASE-V1\n + canonicalJson(payload).
        var canonicalPayloadJson =
            $$"""{"expiresAtUtc":"{{expiresAt}}","leaseId":"lease-42","machineIdHash":"{{machineHash}}","nonce":"nonce-unsorted","versionTag":"1.1.0-canary.1"}""";

        var domainPrefix = PreReleaseStartupGate.LeaseDomainPrefix.ToArray();
        var canonicalBytes = Encoding.UTF8.GetBytes(canonicalPayloadJson);
        var signer = new Ed25519Signer();
        signer.Init(true, (Ed25519PrivateKeyParameters)this._keyPair.Private);
        signer.BlockUpdate(domainPrefix, 0, domainPrefix.Length);
        signer.BlockUpdate(canonicalBytes, 0, canonicalBytes.Length);
        var signature = signer.GenerateSignature();
        var signatureBase64Url = Convert.ToBase64String(signature).TrimEnd('=').Replace('+', '-').Replace('/', '_');

        var envelopeJson =
            $$"""{"schemaVersion":1,"domain":"HNMO-CANARY-LEASE-V1","kid":"test-kid-1","signatureBase64Url":"{{signatureBase64Url}}","payload":{{unsortedPayloadJson}}}""";

        var result = PreReleaseStartupGate.Evaluate(
            "1.1.0-canary.1",
            Encoding.UTF8.GetBytes(envelopeJson),
            hwPath,
            "machine-a",
            [this._publicKeyPem],
            now);

        Assert.That(result.Allowed, Is.True);
        Assert.That(result.ReasonCode, Is.EqualTo("authorized"));
    }

    private static readonly JsonSerializerOptions CanonicalTestJsonOptions = new()
    {
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private byte[] SignLease(byte[] domainPrefix, object payloadObject)
    {
        var rawPayloadBytes = JsonSerializer.SerializeToUtf8Bytes(payloadObject, CanonicalTestJsonOptions);
        using var doc = JsonDocument.Parse(rawPayloadBytes);
        var sorted = new System.Collections.Generic.SortedDictionary<string, JsonElement>(StringComparer.Ordinal);
        foreach (var prop in doc.RootElement.EnumerateObject())
        {
            sorted[prop.Name] = prop.Value.Clone();
        }

        var canonicalPayloadBytes = JsonSerializer.SerializeToUtf8Bytes(sorted, CanonicalTestJsonOptions);
        var signer = new Ed25519Signer();
        signer.Init(true, (Ed25519PrivateKeyParameters)this._keyPair.Private);
        signer.BlockUpdate(domainPrefix, 0, domainPrefix.Length);
        signer.BlockUpdate(canonicalPayloadBytes, 0, canonicalPayloadBytes.Length);
        var signature = signer.GenerateSignature();
        var signatureBase64Url = Convert.ToBase64String(signature).TrimEnd('=').Replace('+', '-').Replace('/', '_');

        return JsonSerializer.SerializeToUtf8Bytes(new
        {
            schemaVersion = 1,
            domain = "HNMO-CANARY-LEASE-V1",
            kid = "test-kid-1",
            signatureBase64Url,
            payload = sorted,
        }, CanonicalTestJsonOptions);
    }
}
