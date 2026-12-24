// <copyright file="SecurityCoreAndStartupGateTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.IO;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using HNMO.GameLogic;
using HNMO.Integrity;
using HNMO.Security.Core;
using HNMO.Startup;
using NUnit.Framework;
using Org.BouncyCastle.Crypto;
using Org.BouncyCastle.Crypto.Generators;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Crypto.Signers;
using Org.BouncyCastle.OpenSsl;
using Org.BouncyCastle.Security;

/// <summary>
/// Unit and integration tests for <see cref="HNMO.Security.Core"/>, <see cref="NativeSecurityBridge"/>,
/// <see cref="StartupIntegrityGate"/>, and tamper enforcement in <see cref="LicensedPlayerLimit"/>.
/// </summary>
[TestFixture]
public class SecurityCoreAndStartupGateTests
{
    private AsymmetricCipherKeyPair _keyPair = null!;
    private byte[] _publicKeyPem = null!;

    /// <summary>Sets up a fresh Ed25519 keypair and resets verification state per test.</summary>
    [SetUp]
    public void SetUp()
    {
        var generator = new Ed25519KeyPairGenerator();
        generator.Init(new Ed25519KeyGenerationParameters(new SecureRandom()));
        this._keyPair = generator.GenerateKeyPair();
        using var writer = new StringWriter();
        new PemWriter(writer).WriteObject(this._keyPair.Public);
        this._publicKeyPem = Encoding.UTF8.GetBytes(writer.ToString());
        LicensedPlayerLimit.Reset();
        LicensedPlayerLimit.ResetVerification();
        _ = IntegrityVerifier.TryUseNativeLibrary(null);
    }

    /// <summary>Restores default verification state after each test.</summary>
    [TearDown]
    public void TearDown()
    {
        LicensedPlayerLimit.Reset();
        LicensedPlayerLimit.ResetVerification();
        _ = IntegrityVerifier.TryUseNativeLibrary(null);
    }

    /// <summary>Verifies pure managed RFC 8032 Ed25519 test vector and BouncyCastle cross-signing plus malleability guards.</summary>
    [Test]
    public void Ed25519Verifier_MatchesRfc8032VectorAndRejectsMalleableOrTamperedInputs()
    {
        var seed = Convert.FromHexString("9d61b19deffd5a60ba844af492ec2cc44449c5697b326919703bac031cae7f60");
        var expectedPub = Convert.FromHexString("d75a980182b10ab7d54bfed3c964073a0ee172f3daa62325af021a68f707511a");
        var expectedSig = Convert.FromHexString("e5564300c360ac729086e2cc806e828a84877f1eb8e5d974d873e065224901555fb8821590a33bacc61e39701cf9b46bd25bf5f0595bbe24655141438e7a100b");

        var bcPriv = new Ed25519PrivateKeyParameters(seed, 0);
        Assert.That(bcPriv.GeneratePublicKey().GetEncoded(), Is.EqualTo(expectedPub));

        Assert.That(Ed25519Verifier.VerifyRaw(ReadOnlySpan<byte>.Empty, expectedSig, expectedPub), Is.True);

        var bitFlippedSig = (byte[])expectedSig.Clone();
        bitFlippedSig[10] ^= 0x01;
        Assert.That(Ed25519Verifier.VerifyRaw(ReadOnlySpan<byte>.Empty, bitFlippedSig, expectedPub), Is.False);
        Assert.That(Ed25519Verifier.VerifyRaw([0x01], expectedSig, expectedPub), Is.False);

        // Non-canonical scalar S >= L must be rejected even if high bits wrap.
        var badScalarSig = (byte[])expectedSig.Clone();
        for (var i = 32; i < 64; i++)
        {
            badScalarSig[i] = 0xFF;
        }

        Assert.That(Ed25519Verifier.VerifyRaw(ReadOnlySpan<byte>.Empty, badScalarSig, expectedPub), Is.False);

        var msg = Encoding.UTF8.GetBytes("HNMO security payload 2026");
        var bcSig = this.SignBytes(msg);
        Assert.That(Ed25519Verifier.VerifyPem(msg, bcSig, this._publicKeyPem), Is.True);
        Assert.That(IntegrityVerifier.VerifySignature(msg, bcSig, this._publicKeyPem), Is.True);
    }

    /// <summary>Verifies domain separation between RawManifest and HNMO-INTEGRITY-V1 manifests plus build stamp checks.</summary>
    [Test]
    public void SecurityManifestVerifier_EnforcesDomainSeparationAndBuildStampValidation()
    {
        var files = new Dictionary<string, byte[]>
        {
            ["server/HNMO.Startup.dll"] = Encoding.UTF8.GetBytes("startup-binary"),
            ["server/HNMO.GameLogic.dll"] = Encoding.UTF8.GetBytes("gamelogic-binary"),
        };
        var manifest = this.BuildManifestBytes(HnmoBuildStamp.Stamp, files);

        var rawSig = this.SignBytes(manifest);
        byte[] v1Bytes = [.. SecurityManifestVerifier.IntegrityV1DomainPrefix, .. manifest];
        var v1Sig = this.SignBytes(v1Bytes);

        // Cross-domain reuse must be rejected.
        Assert.That(
            IntegrityVerifier.Verify(manifest, rawSig, this._publicKeyPem, path => files.GetValueOrDefault(path), IntegritySignatureMode.DomainSeparatedV1).Status,
            Is.EqualTo(IntegrityStatus.SignatureInvalid));
        Assert.That(
            IntegrityVerifier.Verify(manifest, v1Sig, this._publicKeyPem, path => files.GetValueOrDefault(path), IntegritySignatureMode.RawManifest).Status,
            Is.EqualTo(IntegrityStatus.SignatureInvalid));

        // Valid HNMO-INTEGRITY-V1 succeeds cleanly.
        var okV1 = IntegrityVerifier.Verify(manifest, v1Sig, this._publicKeyPem, path => files.GetValueOrDefault(path), IntegritySignatureMode.DomainSeparatedV1);
        Assert.That(okV1.Status, Is.EqualTo(IntegrityStatus.Ok));

        // Build stamp syntax and project id checks.
        Assert.That(HnmoBuildStamp.IsValid(), Is.True);
        Assert.That(BuildStampValidator.IsValid("HNMO-1abdb72e-f72e-457c-93d5-3141ad991109-20261216"), Is.True);
        Assert.That(BuildStampValidator.IsValid("HNMO-00000000-0000-0000-0000-000000000000-20261216"), Is.False);
        Assert.That(BuildStampValidator.IsValid("HNMO-1abdb72e-f72e-457c-93d5-3141ad991109-20261399"), Is.False);
    }

    /// <summary>Verifies zero-reflection license validation constraints and tampered player-cap refusal.</summary>
    [Test]
    public void StartupIntegrityGate_And_LicensedPlayerLimit_FailClosedOnTamper()
    {
        var validFiles = new Dictionary<string, byte[]> { ["server/HNMO.Startup.dll"] = Encoding.UTF8.GetBytes("original") };
        var manifest = this.BuildManifestBytes(HnmoBuildStamp.Stamp, validFiles);
        var sig = this.SignBytes(manifest);

        var okResult = IntegrityVerifier.Verify(manifest, sig, this._publicKeyPem, path => validFiles.GetValueOrDefault(path));
        var tamperedResult = IntegrityVerifier.Verify(
            manifest,
            sig,
            this._publicKeyPem,
            path => path == "server/HNMO.Startup.dll" ? Encoding.UTF8.GetBytes("tampered") : null);
        var badSigResult = IntegrityVerifier.Verify(manifest, [.. sig.Select(b => (byte)(b ^ 0xFF))], this._publicKeyPem, path => validFiles.GetValueOrDefault(path));
        var unsignedResult = IntegrityVerifier.Verify(null, null, this._publicKeyPem, path => validFiles.GetValueOrDefault(path));

        Assert.That(StartupIntegrityGate.Evaluate(okResult, "refuse").Allowed, Is.True);
        var refuseFileMismatch = StartupIntegrityGate.Evaluate(tamperedResult, "refuse");
        Assert.That(refuseFileMismatch.Allowed, Is.True, "signed-file mismatch keeps server running with cap+warn (Main 05:10Z #1)");
        Assert.That(refuseFileMismatch.TelemetryStatus, Is.EqualTo("modified"));
        var defaultFileMismatch = StartupIntegrityGate.Evaluate(tamperedResult, null);
        Assert.That(defaultFileMismatch.Allowed, Is.True, "missing OnMismatch config keeps server running with cap+warn");
        Assert.That(defaultFileMismatch.TelemetryStatus, Is.EqualTo("modified"));
        Assert.That(StartupIntegrityGate.Evaluate(tamperedResult, "warn").Allowed, Is.True);
        Assert.That(StartupIntegrityGate.Evaluate(badSigResult, "refuse", isPackagedBuild: true).Allowed, Is.True, "a wrong signature means the free server, never a refused start (owner, 22 Dec 2026)");
        Assert.That(StartupIntegrityGate.Evaluate(badSigResult, "refuse", isPackagedBuild: true).TelemetryStatus, Is.EqualTo("modified"));
        Assert.That(StartupIntegrityGate.Evaluate(badSigResult, "warn", requireSigned: true).Allowed, Is.False, "a host who wants signed builds only");
        var badStamp = StartupIntegrityGate.Evaluate(okResult, "warn", buildStampValid: false);
        Assert.That(badStamp.Allowed, Is.True, "a wrong build stamp means the free server too");
        Assert.That(badStamp.TelemetryStatus, Is.EqualTo("modified"));
        Assert.That(StartupIntegrityGate.Evaluate(unsignedResult, "refuse", requireSigned: false).Allowed, Is.True);
        Assert.That(StartupIntegrityGate.Evaluate(unsignedResult, "refuse", requireSigned: true).Allowed, Is.False);

        // Even when OnMismatch=warn lets a mismatched build run, LicensedPlayerLimit must refuse elevated capacity.
        var licenseBytes = this.BuildLicenseBytes("""{"licensee":"ProHost","maxPlayers":250,"expires":null,"machine":null,"folders":5}""");
        var today = new DateOnly(2026, 12, 16);
        var parsedLicense = SecurityLicenseParser.Verify(licenseBytes, this._publicKeyPem, "machine-1", today);
        Assert.That(parsedLicense.IsValid, Is.True);
        Assert.That(parsedLicense.MaximumPlayers, Is.EqualTo(250));
        Assert.That(parsedLicense.Folders, Is.EqualTo(5));

        LicensedPlayerLimit.ConfigureBuildIntegrity(
            () => IntegrityStatus.FileMismatch,
            (bytes, d) => PlayerLicense.Check(bytes, this._publicKeyPem, "machine-1", d));
        var enforcedCap = LicensedPlayerLimit.ApplyLicence(licenseBytes, new DateTime(2026, 12, 16, 12, 0, 0, DateTimeKind.Utc));
        Assert.That(enforcedCap, Is.EqualTo(LicensedPlayerLimit.DefaultMaximum));
        Assert.That(LicensedPlayerLimit.Maximum, Is.EqualTo(LicensedPlayerLimit.DefaultMaximum));
        Assert.That(LicensedPlayerLimit.FoldersAllowed(new DateTime(2026, 12, 16, 12, 0, 0, DateTimeKind.Utc)), Is.EqualTo(PlayerLicense.DefaultFolders));
    }

    /// <summary>Verifies NativeSecurityBridge fallback mode and C-ABI roundtrip when the native library is present.</summary>
    [Test]
    public void NativeSecurityBridge_SupportsManagedFallbackAndOptionalNativeLibrary()
    {
        var nonExistent = Path.Combine(Path.GetTempPath(), $"missing_{Guid.NewGuid():N}.dll");
        using var fallback = NativeSecurityBridge.Create(nonExistent);
        Assert.That(fallback.IsNativeLoaded, Is.False);
        Assert.That(fallback.GetAbiVersion(), Is.EqualTo(1));
        Assert.That(fallback.ValidateBuildStamp(HnmoBuildStamp.Stamp), Is.True);

        var msg = Encoding.UTF8.GetBytes("native-bridge-check");
        var sig = this.SignBytes(msg);
        Assert.That(fallback.VerifyEd25519Pem(msg, sig, this._publicKeyPem), Is.True);

        var nativePublishPath = FindNativeSecurityDll();
        if (nativePublishPath is not null)
        {
            Assert.That(IntegrityVerifier.TryUseNativeLibrary(nativePublishPath), Is.True);
            Assert.That(IntegrityVerifier.IsNativeSecurityLoaded, Is.True);
            Assert.That(IntegrityVerifier.VerifySignature(msg, sig, this._publicKeyPem), Is.True);

            var licenseBytes = this.BuildLicenseBytes("""{"licensee":"NativeHost","maxPlayers":150,"expires":"2027-12-31","machine":"m-native","folders":3}""");
            var lic = PlayerLicense.Check(licenseBytes, this._publicKeyPem, "m-native", new DateOnly(2026, 12, 16));
            Assert.That(lic.IsValid, Is.True);
            Assert.That(lic.MaximumPlayers, Is.EqualTo(150));
            Assert.That(lic.Folders, Is.EqualTo(3));

            var expiredLic = PlayerLicense.Check(licenseBytes, this._publicKeyPem, "m-native", new DateOnly(2028, 1, 1));
            Assert.That(expiredLic.IsValid, Is.False);
            Assert.That(expiredLic.MaximumPlayers, Is.EqualTo(PlayerLicense.DefaultMaximumPlayers));
        }
        else if (System.Runtime.InteropServices.RuntimeInformation.IsOSPlatform(System.Runtime.InteropServices.OSPlatform.Windows)
            && System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture == System.Runtime.InteropServices.Architecture.X64)
        {
            Assert.Inconclusive("HNMO.Security.Native.dll has not been published yet under server/bin/Release/Native/win-x64/publish.");
        }
    }

    /// <summary>Verifies optional normalized <c>features</c> arrays on license JSON and legacy <c>null</c> behavior.</summary>
    [Test]
    public void SecurityLicenseParser_And_PlayerLicense_SupportOptionalNormalizedFeatures()
    {
        var today = new DateOnly(2026, 12, 16);
        var legacyBytes = this.BuildLicenseBytes("""{"licensee":"LegacyHost","maxPlayers":50,"expires":null,"machine":"m-1"}""");
        var legacyParsed = SecurityLicenseParser.Verify(legacyBytes, this._publicKeyPem, "m-1", today);
        var legacyPlayerLic = PlayerLicense.Check(legacyBytes, this._publicKeyPem, "m-1", today);
        Assert.That(legacyParsed.IsValid, Is.True);
        Assert.That(legacyParsed.Features, Is.Null);
        Assert.That(legacyPlayerLic.Features, Is.Null);

        var featuredBytes = this.BuildLicenseBytes("""{"licensee":"ModernHost","maxPlayers":200,"folders":4,"revision":7,"features":[" PAYMENTS-VIP ","ultimate-autoplay","payments-vip","Bad Feature!","directory"],"expires":"2027-12-31","machine":"m-1"}""");
        var featuredParsed = SecurityLicenseParser.Verify(featuredBytes, this._publicKeyPem, "m-1", today);
        var featuredPlayerLic = PlayerLicense.Check(featuredBytes, this._publicKeyPem, "m-1", today);
        Assert.That(featuredParsed.IsValid, Is.True);
        Assert.That(featuredParsed.Features, Is.EqualTo(new[] { "payments-vip", "ultimate-autoplay", "directory" }));
        Assert.That(featuredPlayerLic.IsValid, Is.True);
        Assert.That(featuredPlayerLic.Features, Is.EqualTo(new[] { "payments-vip", "ultimate-autoplay", "directory" }));
    }

    /// <summary>Verifies Ed25519 domain separation, machine binding, TTL, monotonic revision, and kill-switch semantics for signed feature policies.</summary>
    [Test]
    public void FeaturePolicyVerifier_EnforcesSignatureDomainMachineTtlRevisionAndKillSwitch()
    {
        var now = new DateTimeOffset(2026, 12, 16, 12, 0, 0, TimeSpan.Zero);
        var validKillSwitchJson = this.BuildFeaturePolicyJson(
            machine: "0011223344556677",
            enforceFeatureGates: false,
            globalDisable: new[] { "payments-vip" },
            enabledFeatures: new[] { "ultimate-autoplay", "studio-content" },
            disabledFeatures: new[] { "payments-vip" },
            revision: 5,
            issuedAt: now,
            expiresAt: now.AddDays(14));

        var ok = FeaturePolicyVerifier.Verify(validKillSwitchJson, this._publicKeyPem, "0011223344556677", now, persistedRevision: 4);
        Assert.That(ok.IsValid, Is.True);
        Assert.That(ok.Status, Is.EqualTo(FeaturePolicyStatus.Valid));
        Assert.That(ok.Claims!.IsFeatureAllowed("payments-vip"), Is.False, "kill-switch must disable even while enforceFeatureGates is false");
        Assert.That(ok.Claims.IsFeatureAllowed("ultimate-autoplay"), Is.True);
        Assert.That(ok.Claims.IsFeatureAllowed("directory"), Is.True);

        // Enforce gates true: unlisted feature denied.
        var gatedJson = this.BuildFeaturePolicyJson(
            machine: "0011223344556677",
            enforceFeatureGates: true,
            globalDisable: Array.Empty<string>(),
            enabledFeatures: new[] { "payments-vip" },
            disabledFeatures: Array.Empty<string>(),
            revision: 6,
            issuedAt: now,
            expiresAt: now.AddDays(7));
        var gatedOk = FeaturePolicyVerifier.Verify(gatedJson, this._publicKeyPem, "0011223344556677", now, persistedRevision: 5);
        Assert.That(gatedOk.IsValid, Is.True);
        Assert.That(gatedOk.Claims!.IsFeatureAllowed("payments-vip"), Is.True);
        Assert.That(gatedOk.Claims.IsFeatureAllowed("scale-bots"), Is.False);

        // Legacy machine id fallback works when current id differs.
        var legacyMatch = FeaturePolicyVerifier.Verify(gatedJson, this._publicKeyPem, "different-id", now, persistedRevision: 1, legacyMachineId: "0011223344556677");
        Assert.That(legacyMatch.IsValid, Is.True);

        // Bad domain prefix (signed raw payload without HNMO-FEATURE-POLICY-V1\n).
        var wrongDomainJson = this.BuildFeaturePolicyJson(
            machine: "0011223344556677",
            enforceFeatureGates: false,
            globalDisable: Array.Empty<string>(),
            enabledFeatures: Array.Empty<string>(),
            disabledFeatures: Array.Empty<string>(),
            revision: 1,
            issuedAt: now,
            expiresAt: now.AddDays(1),
            useDomainPrefix: false);
        Assert.That(
            FeaturePolicyVerifier.Verify(wrongDomainJson, this._publicKeyPem, "0011223344556677", now).Status,
            Is.EqualTo(FeaturePolicyStatus.InvalidSignature));

        // Bad key / wrong signature via embedded key check.
        Assert.That(
            SignedFeaturePolicy.VerifyWithEmbeddedLicenceKey(gatedJson, now, machineId: "0011223344556677").Status,
            Is.EqualTo(FeaturePolicyStatus.InvalidSignature));

        // Wrong machine binding.
        Assert.That(
            FeaturePolicyVerifier.Verify(gatedJson, this._publicKeyPem, "9999999999999999", now).Status,
            Is.EqualTo(FeaturePolicyStatus.MachineMismatch));

        // Expired policy.
        Assert.That(
            FeaturePolicyVerifier.Verify(gatedJson, this._publicKeyPem, "0011223344556677", now.AddDays(8)).Status,
            Is.EqualTo(FeaturePolicyStatus.Expired));

        // Excessive > 14 day TTL.
        var overTtlJson = this.BuildFeaturePolicyJson(
            machine: "0011223344556677",
            enforceFeatureGates: false,
            globalDisable: Array.Empty<string>(),
            enabledFeatures: Array.Empty<string>(),
            disabledFeatures: Array.Empty<string>(),
            revision: 7,
            issuedAt: now,
            expiresAt: now.AddDays(15));
        Assert.That(
            FeaturePolicyVerifier.Verify(overTtlJson, this._publicKeyPem, "0011223344556677", now).Status,
            Is.EqualTo(FeaturePolicyStatus.Expired));

        // Monotonic revision rollback rejected.
        Assert.That(
            FeaturePolicyVerifier.Verify(gatedJson, this._publicKeyPem, "0011223344556677", now, persistedRevision: 10).Status,
            Is.EqualTo(FeaturePolicyStatus.StaleRevision));

        // Top-level field tampering rejected even if payload signature stays intact.
        var tamperedOuter = Encoding.UTF8.GetBytes(
            Encoding.UTF8.GetString(validKillSwitchJson).Replace("""["payments-vip"]""", """[]""", StringComparison.Ordinal));
        Assert.That(
            FeaturePolicyVerifier.Verify(tamperedOuter, this._publicKeyPem, "0011223344556677", now).Status,
            Is.EqualTo(FeaturePolicyStatus.EnvelopeMismatch));

        // Unsupported version rejected.
        var badVersionJson = this.BuildFeaturePolicyJson(
            machine: "0011223344556677",
            enforceFeatureGates: false,
            globalDisable: Array.Empty<string>(),
            enabledFeatures: Array.Empty<string>(),
            disabledFeatures: Array.Empty<string>(),
            revision: 1,
            issuedAt: now,
            expiresAt: now.AddDays(1),
            version: 2);
        Assert.That(
            FeaturePolicyVerifier.Verify(badVersionJson, this._publicKeyPem, "0011223344556677", now).Status,
            Is.EqualTo(FeaturePolicyStatus.UnsupportedVersion));
    }

    /// <summary>Verifies <c>:</c> sub-feature parent-prefix kill-switch and entitlement evaluation semantics.</summary>
    [Test]
    public void FeaturePolicyClaims_ParentPrefixKillSwitchAndEntitlementSemantics()
    {
        var now = new DateTimeOffset(2026, 12, 16, 12, 0, 0, TimeSpan.Zero);

        var globalKilledJson = this.BuildFeaturePolicyJson(
            machine: "0011223344556677",
            enforceFeatureGates: false,
            globalDisable: new[] { "ultimate-autoplay" },
            enabledFeatures: new[] { "ultimate-autoplay:boss-alerts", "studio-content" },
            disabledFeatures: new[] { "ultimate-autoplay" },
            revision: 1,
            issuedAt: now,
            expiresAt: now.AddDays(1));
        var globalKilled = FeaturePolicyVerifier.Verify(globalKilledJson, this._publicKeyPem, "0011223344556677", now).Claims!;
        Assert.That(globalKilled.IsFeatureAllowed("ultimate-autoplay"), Is.False);
        Assert.That(globalKilled.IsFeatureAllowed("ultimate-autoplay:boss-alerts"), Is.False, "parent kill-switch in GlobalDisable must block child sub-features");
        Assert.That(globalKilled.IsFeatureAllowed("studio-content:maps"), Is.True);

        var hostDisabledJson = this.BuildFeaturePolicyJson(
            machine: "0011223344556677",
            enforceFeatureGates: false,
            globalDisable: Array.Empty<string>(),
            enabledFeatures: new[] { "payments-vip" },
            disabledFeatures: new[] { "payments-vip" },
            revision: 2,
            issuedAt: now,
            expiresAt: now.AddDays(1));
        var hostDisabled = FeaturePolicyVerifier.Verify(hostDisabledJson, this._publicKeyPem, "0011223344556677", now).Claims!;
        Assert.That(hostDisabled.IsFeatureAllowed("payments-vip"), Is.False);
        Assert.That(hostDisabled.IsFeatureAllowed("payments-vip:stripe"), Is.False, "parent kill-switch in DisabledFeatures must block child sub-features even when EnforceFeatureGates is false");

        var gatedParentEnabledJson = this.BuildFeaturePolicyJson(
            machine: "0011223344556677",
            enforceFeatureGates: true,
            globalDisable: Array.Empty<string>(),
            enabledFeatures: new[] { "ultimate-autoplay" },
            disabledFeatures: new[] { "ultimate-autoplay:pvp-helper" },
            revision: 3,
            issuedAt: now,
            expiresAt: now.AddDays(1));
        var gatedParent = FeaturePolicyVerifier.Verify(gatedParentEnabledJson, this._publicKeyPem, "0011223344556677", now).Claims!;
        Assert.That(gatedParent.IsFeatureAllowed("ultimate-autoplay:boss-alerts"), Is.True, "child sub-feature inherits entitled parent when not disabled");
        Assert.That(gatedParent.IsFeatureAllowed("ultimate-autoplay:pvp-helper"), Is.False, "explicit child disable wins over entitled parent");
        Assert.That(gatedParent.IsFeatureAllowed("scale-bots:ai"), Is.False);
    }

    /// <summary>Verifies <c>developerMachine</c> and <c>folderLimitEnforced</c> parsing, outer-envelope tamper rejection, wrong-machine failure, and expiry handling.</summary>
    [Test]
    public void FeaturePolicyVerifier_ValidatesDeveloperMachineAndOuterEnvelopeFlags()
    {
        var now = new DateTimeOffset(2026, 12, 21, 12, 0, 0, TimeSpan.Zero);
        var exemptJson = this.BuildFeaturePolicyJson(
            machine: "0011223344556677",
            enforceFeatureGates: false,
            globalDisable: Array.Empty<string>(),
            enabledFeatures: Array.Empty<string>(),
            disabledFeatures: Array.Empty<string>(),
            revision: 10,
            issuedAt: now,
            expiresAt: now.AddDays(14),
            folderLimitEnforced: false,
            developerMachine: true);

        var ok = FeaturePolicyVerifier.Verify(exemptJson, this._publicKeyPem, "0011223344556677", now);
        Assert.Multiple(() =>
        {
            Assert.That(ok.IsValid, Is.True);
            Assert.That(ok.Status, Is.EqualTo(FeaturePolicyStatus.Valid));
            Assert.That(ok.Claims!.FolderLimitEnforced, Is.False);
            Assert.That(ok.Claims.DeveloperMachine, Is.True);
        });

        var effectiveOk = SignedFeaturePolicyEvaluator.ToEffectiveState(ok);
        Assert.Multiple(() =>
        {
            Assert.That(effectiveOk.IsVerified, Is.True);
            Assert.That(effectiveOk.FolderLimitEnforced, Is.False);
            Assert.That(effectiveOk.DeveloperMachine, Is.True);
        });

        // Tampered outer folderLimitEnforced fails EnvelopeMismatch.
        var tamperedFolderLimit = JsonNode.Parse(exemptJson)!.AsObject();
        tamperedFolderLimit["folderLimitEnforced"] = true;
        Assert.That(
            FeaturePolicyVerifier.Verify(Encoding.UTF8.GetBytes(tamperedFolderLimit.ToJsonString()), this._publicKeyPem, "0011223344556677", now).Status,
            Is.EqualTo(FeaturePolicyStatus.EnvelopeMismatch));

        // Tampered outer developerMachine fails EnvelopeMismatch.
        var tamperedDevMachine = JsonNode.Parse(exemptJson)!.AsObject();
        tamperedDevMachine["developerMachine"] = false;
        Assert.That(
            FeaturePolicyVerifier.Verify(Encoding.UTF8.GetBytes(tamperedDevMachine.ToJsonString()), this._publicKeyPem, "0011223344556677", now).Status,
            Is.EqualTo(FeaturePolicyStatus.EnvelopeMismatch));

        // Omitting outer developerMachine when signed payload sets it also fails EnvelopeMismatch.
        var omittedDevMachine = JsonNode.Parse(exemptJson)!.AsObject();
        omittedDevMachine.Remove("developerMachine");
        Assert.That(
            FeaturePolicyVerifier.Verify(Encoding.UTF8.GetBytes(omittedDevMachine.ToJsonString()), this._publicKeyPem, "0011223344556677", now).Status,
            Is.EqualTo(FeaturePolicyStatus.EnvelopeMismatch));

        // Omitting signed folderLimitEnforced while adding outer folderLimitEnforced=false fails EnvelopeMismatch.
        var noFolderFlagJson = this.BuildFeaturePolicyJson(
            machine: "0011223344556677",
            enforceFeatureGates: false,
            globalDisable: Array.Empty<string>(),
            enabledFeatures: Array.Empty<string>(),
            disabledFeatures: Array.Empty<string>(),
            revision: 11,
            issuedAt: now,
            expiresAt: now.AddDays(14));
        var injectedOuterFolderFlag = JsonNode.Parse(noFolderFlagJson)!.AsObject();
        injectedOuterFolderFlag["folderLimitEnforced"] = false;
        Assert.That(
            FeaturePolicyVerifier.Verify(Encoding.UTF8.GetBytes(injectedOuterFolderFlag.ToJsonString()), this._publicKeyPem, "0011223344556677", now).Status,
            Is.EqualTo(FeaturePolicyStatus.EnvelopeMismatch));

        // Non-boolean "developerMachine": "true" fails Malformed.
        var badDevMachineClaims = new JsonObject
        {
            ["version"] = 1,
            ["machine"] = "0011223344556677",
            ["enforceFeatureGates"] = false,
            ["globalDisable"] = new JsonArray(),
            ["enabledFeatures"] = new JsonArray(),
            ["disabledFeatures"] = new JsonArray(),
            ["revision"] = 12,
            ["issuedAt"] = now.ToString("O"),
            ["expiresAt"] = now.AddDays(7).ToString("O"),
            ["folderLimitEnforced"] = false,
            ["developerMachine"] = "true",
        };
        var badPayloadBytes = Encoding.UTF8.GetBytes(badDevMachineClaims.ToJsonString());
        var badSig = this.SignBytes([.. FeaturePolicyVerifier.FeaturePolicyDomainPrefix, .. badPayloadBytes]);
        badDevMachineClaims["payload"] = Convert.ToBase64String(badPayloadBytes);
        badDevMachineClaims["signature"] = Convert.ToBase64String(badSig);
        Assert.That(
            FeaturePolicyVerifier.Verify(Encoding.UTF8.GetBytes(badDevMachineClaims.ToJsonString()), this._publicKeyPem, "0011223344556677", now).Status,
            Is.EqualTo(FeaturePolicyStatus.Malformed));

        // Wrong machine id fails MachineMismatch and never carries DeveloperMachine/FolderLimitEnforced.
        var wrongMachine = FeaturePolicyVerifier.Verify(exemptJson, this._publicKeyPem, "9999999999999999", now);
        var effectiveWrongMachine = SignedFeaturePolicyEvaluator.ToEffectiveState(wrongMachine);
        Assert.Multiple(() =>
        {
            Assert.That(wrongMachine.Status, Is.EqualTo(FeaturePolicyStatus.MachineMismatch));
            Assert.That(effectiveWrongMachine.IsVerified, Is.False);
            Assert.That(effectiveWrongMachine.DeveloperMachine, Is.Null);
            Assert.That(effectiveWrongMachine.FolderLimitEnforced, Is.Null);
        });

        // Expired policy fails Expired and never carries DeveloperMachine/FolderLimitEnforced.
        var expired = FeaturePolicyVerifier.Verify(exemptJson, this._publicKeyPem, "0011223344556677", now.AddDays(15));
        var effectiveExpired = SignedFeaturePolicyEvaluator.ToEffectiveState(expired);
        Assert.Multiple(() =>
        {
            Assert.That(expired.Status, Is.EqualTo(FeaturePolicyStatus.Expired));
            Assert.That(effectiveExpired.IsVerified, Is.False);
            Assert.That(effectiveExpired.DeveloperMachine, Is.Null);
            Assert.That(effectiveExpired.FolderLimitEnforced, Is.Null);
        });

        // developerMachine: true must bind strictly to primary machineId (never legacyMachineId fallback).
        var legacyDevResult = FeaturePolicyVerifier.Verify(
            exemptJson,
            this._publicKeyPem,
            machineId: "primary-other-id",
            now,
            persistedRevision: 0,
            legacyMachineId: "0011223344556677");
        var effectiveLegacyDev = SignedFeaturePolicyEvaluator.ToEffectiveState(legacyDevResult);
        Assert.Multiple(() =>
        {
            Assert.That(legacyDevResult.IsValid, Is.False);
            Assert.That(legacyDevResult.Status, Is.EqualTo(FeaturePolicyStatus.MachineMismatch));
            Assert.That(effectiveLegacyDev.IsVerified, Is.False);
            Assert.That(effectiveLegacyDev.DeveloperMachine, Is.Null);
            Assert.That(effectiveLegacyDev.FolderLimitEnforced, Is.Null);
        });

        // Non-developerMachine policy retains legacy fallback compatibility.
        var legacyNonDevJson = this.BuildFeaturePolicyJson(
            machine: "0011223344556677",
            enforceFeatureGates: false,
            globalDisable: Array.Empty<string>(),
            enabledFeatures: Array.Empty<string>(),
            disabledFeatures: Array.Empty<string>(),
            revision: 13,
            issuedAt: now,
            expiresAt: now.AddDays(14),
            folderLimitEnforced: true,
            developerMachine: false);
        Assert.That(
            FeaturePolicyVerifier.Verify(
                legacyNonDevJson,
                this._publicKeyPem,
                machineId: "primary-other-id",
                now,
                persistedRevision: 0,
                legacyMachineId: "0011223344556677").Status,
            Is.EqualTo(FeaturePolicyStatus.Valid));

        // BridgeRuntimeFeaturePolicy never leaks cached DeveloperMachine/FolderLimitEnforced when the state file disappears or is locked.
        var tempDir = Directory.CreateTempSubdirectory("hnmo-bridge-dev-");
        try
        {
            BridgeRuntimeFeaturePolicy.ClearCachedPoliciesForTests();
            var hubPath = Path.Combine(tempDir.FullName, "developer-hub.json");
            var stateJson = new JsonObject
            {
                ["FeaturePolicy"] = JsonNode.Parse(exemptJson),
                ["FeaturePolicyRevision"] = 10,
                ["FeaturePolicyIssuedAtUtc"] = now.ToString("O"),
            }.ToJsonString();
            File.WriteAllText(hubPath, stateJson);

            var live = BridgeRuntimeFeaturePolicy.EvaluatePersistedPolicy(hubPath, now, "0011223344556677", string.Empty, this._publicKeyPem);
            Assert.Multiple(() =>
            {
                Assert.That(live.IsVerified, Is.True);
                Assert.That(live.DeveloperMachine, Is.True);
                Assert.That(live.FolderLimitEnforced, Is.False);
            });

            using (new FileStream(hubPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                var locked = BridgeRuntimeFeaturePolicy.EvaluatePersistedPolicy(hubPath, now, "0011223344556677", string.Empty, this._publicKeyPem);
                Assert.Multiple(() =>
                {
                    Assert.That(locked.Revision, Is.EqualTo(10));
                    Assert.That(locked.DeveloperMachine, Is.Null);
                    Assert.That(locked.FolderLimitEnforced, Is.Null);
                });
            }

            File.Delete(hubPath);
            var missing = BridgeRuntimeFeaturePolicy.EvaluatePersistedPolicy(hubPath, now, "0011223344556677", string.Empty, this._publicKeyPem);
            Assert.Multiple(() =>
            {
                Assert.That(missing.Revision, Is.EqualTo(10));
                Assert.That(missing.DeveloperMachine, Is.Null);
                Assert.That(missing.FolderLimitEnforced, Is.Null);
            });
        }
        finally
        {
            BridgeRuntimeFeaturePolicy.ClearCachedPoliciesForTests();
            tempDir.Delete(recursive: true);
        }
    }

    private byte[] BuildFeaturePolicyJson(
        string machine,
        bool enforceFeatureGates,
        IReadOnlyList<string> globalDisable,
        IReadOnlyList<string> enabledFeatures,
        IReadOnlyList<string> disabledFeatures,
        long revision,
        DateTimeOffset issuedAt,
        DateTimeOffset expiresAt,
        bool useDomainPrefix = true,
        int version = 1,
        bool? folderLimitEnforced = null,
        bool? developerMachine = null)
    {
        static JsonArray ToArray(IReadOnlyList<string> items)
        {
            var arr = new JsonArray();
            foreach (var item in items)
            {
                arr.Add(item);
            }

            return arr;
        }

        var claims = new JsonObject
        {
            ["version"] = version,
            ["machine"] = machine,
            ["enforceFeatureGates"] = enforceFeatureGates,
            ["globalDisable"] = ToArray(globalDisable),
            ["enabledFeatures"] = ToArray(enabledFeatures),
            ["disabledFeatures"] = ToArray(disabledFeatures),
            ["revision"] = revision,
            ["issuedAt"] = issuedAt.ToString("O"),
            ["expiresAt"] = expiresAt.ToString("O"),
        };

        if (folderLimitEnforced.HasValue)
        {
            claims["folderLimitEnforced"] = folderLimitEnforced.Value;
        }

        if (developerMachine.HasValue)
        {
            claims["developerMachine"] = developerMachine.Value;
        }

        var payloadBytes = Encoding.UTF8.GetBytes(claims.ToJsonString());
        byte[] message = useDomainPrefix
            ? [.. FeaturePolicyVerifier.FeaturePolicyDomainPrefix, .. payloadBytes]
            : payloadBytes;
        var sig = this.SignBytes(message);

        claims["payload"] = Convert.ToBase64String(payloadBytes);
        claims["signature"] = Convert.ToBase64String(sig);
        return Encoding.UTF8.GetBytes(claims.ToJsonString());
    }

    private static string? FindNativeSecurityDll()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        for (int i = 0; i < 8 && dir is not null; i++, dir = dir.Parent)
        {
            var candidate1 = Path.Combine(dir.FullName, "bin", "Release", "Native", "win-x64", "publish", "HNMO.Security.Native.dll");
            if (File.Exists(candidate1))
            {
                return candidate1;
            }

            var candidate2 = Path.Combine(dir.FullName, "server", "bin", "Release", "Native", "win-x64", "publish", "HNMO.Security.Native.dll");
            if (File.Exists(candidate2))
            {
                return candidate2;
            }
        }

        return null;
    }

    private byte[] SignBytes(byte[] message)
    {
        var signer = new Ed25519Signer();
        signer.Init(true, (Ed25519PrivateKeyParameters)this._keyPair.Private);
        signer.BlockUpdate(message, 0, message.Length);
        return signer.GenerateSignature();
    }

    private byte[] BuildManifestBytes(string buildStamp, IDictionary<string, byte[]> files)
    {
        var arr = new JsonArray();
        foreach (var (path, data) in files)
        {
            arr.Add(new JsonObject
            {
                ["path"] = path,
                ["sha256"] = Convert.ToHexString(SHA256.HashData(data)).ToLowerInvariant(),
            });
        }

        var root = new JsonObject
        {
            ["buildStamp"] = buildStamp,
            ["files"] = arr,
        };
        return Encoding.UTF8.GetBytes(root.ToJsonString());
    }

    private byte[] BuildLicenseBytes(string payloadJson)
    {
        var payload = Encoding.UTF8.GetBytes(payloadJson);
        var envelope = new JsonObject
        {
            ["payload"] = Convert.ToBase64String(payload),
            ["signature"] = Convert.ToBase64String(this.SignBytes(payload)),
        };
        return Encoding.UTF8.GetBytes(envelope.ToJsonString());
    }
}
