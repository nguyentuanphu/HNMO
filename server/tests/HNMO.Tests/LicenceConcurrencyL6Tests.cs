// <copyright file="LicenceConcurrencyL6Tests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using HNMO.GameLogic;
using HNMO.Integrity;
using HNMO.Interfaces;
using HNMO.Security.Core;
using HNMO.Startup;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using NUnit.Framework;
using Org.BouncyCastle.Crypto.Generators;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Crypto.Signers;
using Org.BouncyCastle.OpenSsl;
using Org.BouncyCastle.Security;
using Org.BouncyCastle.X509;

/// <summary>
/// Comprehensive 1.0.9 Task L (L1–L6) tests covering paid-only heartbeat wire alignment,
/// free offline 30-day hard rule, flag-only concurrency, extras withdrawal, L4 legacy migration,
/// L3 monotonic high-water store, L5 Unix v3 grandfather seal &amp; machine-wide fallback seat.
/// </summary>
[TestFixture]
[NonParallelizable]
public partial class LicenceConcurrencyL6Tests
{
    private const string RealMachine = "0123456789abcdef";
    private const string LegacyMachine = "fedcba9876543210";
    private static readonly DateOnly Today = new(2026, 12, 20);

    private DirectoryInfo _tempDir = null!;
    private string? _previousHub;
    private string? _previousStateFile;
    private string? _previousLicence;
    private string _previousMachine = string.Empty;
    private string _previousLegacy = string.Empty;
    private Ed25519PrivateKeyParameters _hubPriv = null!;
    private byte[] _hubPubPem = null!;

    [SetUp]
    public void SetUp()
    {
        this._tempDir = Directory.CreateTempSubdirectory("hnmo-l6-");
        this._previousHub = Environment.GetEnvironmentVariable(DeveloperHubAddress.EnvironmentVariableName);
        this._previousStateFile = DeveloperHub.StateFile;
        this._previousLicence = DeveloperHub.LicenceFile;
        this._previousMachine = DeveloperHub.MachineId;
        this._previousLegacy = DeveloperHub.LegacyMachineId;

        Environment.SetEnvironmentVariable(DeveloperHubAddress.EnvironmentVariableName, "https://hub.example");
        DeveloperHub.StateFile = Path.Combine(this._tempDir.FullName, "developer-hub.json");
        DeveloperHub.LicenceFile = null;
        DeveloperHub.MachineId = RealMachine;
        DeveloperHub.LegacyMachineId = LegacyMachine;
        DeveloperHub.ResetMemoryState();

        LicenceBeatKeyStore.StoreDirectoryOverrideForTests = Path.Combine(this._tempDir.FullName, "beat-keys");
        LicenceHighWaterStore.StoreDirectoryOverrideForTests = Path.Combine(this._tempDir.FullName, "hw-store");
        LicenceHighWaterStore.ForceUnixFormatForTests = false;
        LicenceHighWaterStore.UnixSecretOverrideForTests = null;
        GrandfatherSealStore.StoreDirectoryOverrideForTests = Path.Combine(this._tempDir.FullName, "seal-store");
        GrandfatherSealStore.ForceUnixFormatForTests = false;
        GrandfatherSealStore.UnixSecretOverrideForTests = null;
        GrandfatherSealStore.MachineEntropyOverrideForTests = RealMachine;
        GrandfatherSealStore.Pre108RealmsProbeOverrideForTests = null;
        FolderSeat.Reset();
        FolderSeat.FallbackDirectoryOverrideForTests = null;
        LicensedPlayerLimit.Reset();
        LicensedPlayerLimit.ResetVerification();

        var gen = new Ed25519KeyPairGenerator();
        gen.Init(new Ed25519KeyGenerationParameters(new SecureRandom()));
        var pair = gen.GenerateKeyPair();
        this._hubPriv = (Ed25519PrivateKeyParameters)pair.Private;
        using var sw = new StringWriter();
        new PemWriter(sw).WriteObject(pair.Public);
        this._hubPubPem = Encoding.UTF8.GetBytes(sw.ToString());
        DeveloperHub.SetTestLicenceHeartbeatPublicKeyPem(this._hubPubPem);

        // Every case goes through the security library's rules too: the two ways must never differ for a paying host.
        EntitlementAuthority.AnswerForTests = query => EntitlementRules.Evaluate(query, [this._hubPubPem], [this._hubPubPem]);
    }

    [TearDown]
    public void TearDown()
    {
        EntitlementAuthority.Reset();
        FolderSeat.Reset();
        FolderSeat.FallbackDirectoryOverrideForTests = null;
        LicensedPlayerLimit.Reset();
        LicensedPlayerLimit.ResetVerification();
        LicenceBeatKeyStore.StoreDirectoryOverrideForTests = null;
        LicenceHighWaterStore.StoreDirectoryOverrideForTests = null;
        LicenceHighWaterStore.CandidateDirectoriesOverrideForTests = null;
        LicenceHighWaterStore.ForceUnixFormatForTests = false;
        LicenceHighWaterStore.UnixSecretOverrideForTests = null;
        GrandfatherSealStore.StoreDirectoryOverrideForTests = null;
        GrandfatherSealStore.ForceUnixFormatForTests = false;
        GrandfatherSealStore.UnixSecretOverrideForTests = null;
        GrandfatherSealStore.MachineEntropyOverrideForTests = null;
        GrandfatherSealStore.Pre108RealmsProbeOverrideForTests = null;
        DeveloperHub.ResetMemoryState();
        DeveloperHub.StateFile = this._previousStateFile;
        DeveloperHub.LicenceFile = this._previousLicence;
        DeveloperHub.MachineId = this._previousMachine;
        DeveloperHub.LegacyMachineId = this._previousLegacy;
        Environment.SetEnvironmentVariable(DeveloperHubAddress.EnvironmentVariableName, this._previousHub);

        try
        {
            this._tempDir.Delete(recursive: true);
        }
        catch (IOException)
        {
        }
    }

    /// <summary>Hard rule: free host offline 30+ days sends zero heartbeats, never touches grace/high-water, allows 10 players + all features.</summary>
    [Test]
    public async Task FreeHost_Offline_30Days_StillHasAllFeaturesAnd10Players()
    {
        Environment.SetEnvironmentVariable(DeveloperHubAddress.EnvironmentVariableName, "off");
        DeveloperHub.LicenceFile = null;
        LicensedPlayerLimit.ConfigureBuildIntegrity(() => IntegrityStatus.Ok);

        var t0 = new DateTime(2026, 12, 20, 0, 0, 0, DateTimeKind.Utc);
        var day31 = t0.AddDays(31);
        var handler = new RecordingHandler(HttpStatusCode.OK, "{}");
        using var client = new HttpClient(handler);

        var hb = await DeveloperHub.SendLicenceHeartbeatAsync(client).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(hb.Sent, Is.False);
            Assert.That(handler.CallCount, Is.EqualTo(0));
            Assert.That(DeveloperHub.IsHeartbeatDue(day31), Is.False);
            Assert.That(DeveloperHub.ReadState().FirstHubUnreachableUtc, Is.Null);
            Assert.That(Directory.Exists(LicenceHighWaterStore.StoreDirectoryOverrideForTests!), Is.False);
        });

        Assert.That(LicensedPlayerLimit.ReevaluateAndEnforce(day31), Is.EqualTo(10));
        for (var i = 0; i < 10; i++)
        {
            Assert.That(LicensedPlayerLimit.TryAdmit(null, $"free-player-{i}"), Is.True);
        }

        Assert.That(LicensedPlayerLimit.TryAdmit(null, "free-player-10"), Is.False);
        Assert.That(DeveloperHub.ReadState().FirstHubUnreachableUtc, Is.Null, "free host never triggers grace timestamp");

        var policy = SignedFeaturePolicyEvaluator.EvaluateEffective(null, RealMachine, new DateTimeOffset(day31));
        Assert.Multiple(() =>
        {
            Assert.That(policy.EnforceFeatureGates, Is.False);
            Assert.That(policy.IsFeatureAllowed("payments-vip:vip"), Is.True);
            Assert.That(policy.IsFeatureAllowed("studio-content:world-editor"), Is.True);
            Assert.That(policy.IsFeatureAllowed("enterprise-security:anti-cheat"), Is.True);
        });
    }

    /// <summary>BouncyCastle Ed25519Signer and LicenceBeatKeyStore cross-verify cleanly with Ed25519Verifier and RFC 8410 SPKI DER.</summary>
    [Test]
    public void Ed25519Signer_CrossVerifiesWithBouncyCastleAndVerifier()
    {
        var seed = new byte[Ed25519PrivateKeyParameters.KeySize];
        RandomNumberGenerator.Fill(seed);
        var bcPriv = new Ed25519PrivateKeyParameters(seed, 0);
        var bcPub = bcPriv.GeneratePublicKey();
        var pub32 = bcPub.GetEncoded();
        var expectedSpkiDer = SubjectPublicKeyInfoFactory.CreateSubjectPublicKeyInfo(bcPub).GetDerEncoded();

        var msg = LicenceHeartbeatVerifier.BuildProofMessage("lic-1", RealMachine, LegacyMachine, "11111111-1111-4111-8111-111111111111", "2026-12-20T11:00:00.000Z", true);
        var bcSigner = new Ed25519Signer();
        bcSigner.Init(true, bcPriv);
        bcSigner.BlockUpdate(msg, 0, msg.Length);
        var sig64 = bcSigner.GenerateSignature();

        Assert.That(Encoding.UTF8.GetString(msg), Is.EqualTo($"HNMO-LICENCE-HEARTBEAT-PROOF-V1\nlic-1\n{RealMachine}\n{LegacyMachine}\n11111111-1111-4111-8111-111111111111\n2026-12-20T11:00:00.000Z\n1"));
        Assert.That(Ed25519Verifier.VerifyRaw(msg, sig64, pub32), Is.True);

        var roundTripPub = new byte[32];
        Assert.That(Ed25519Verifier.TryDecodeSpkiDer(expectedSpkiDer, roundTripPub), Is.True);
        Assert.That(roundTripPub, Is.EqualTo(pub32));

        var proof = LicenceBeatKeyStore.SignProof(RealMachine, msg);
        Assert.That(proof, Is.Not.Null);
        var storeSpkiDer = Convert.FromBase64String(proof!.Value.PubKeySpkiBase64);
        var storeSig = Convert.FromBase64String(proof.Value.SignatureBase64);
        Assert.That(storeSpkiDer, Has.Length.EqualTo(44));
        Assert.That(Ed25519Verifier.TryDecodeSpkiDer(storeSpkiDer, roundTripPub), Is.True);
        Assert.That(Ed25519Verifier.VerifyRaw(msg, storeSig, roundTripPub), Is.True);
        Assert.That(LicenceBeatKeyStore.GetOrCreatePublicKeySpkiBase64(RealMachine), Is.EqualTo(proof.Value.PubKeySpkiBase64));
    }

    /// <summary>Official RFC 8032 section 7.1 Ed25519 test vectors (Tests 1, 2, and 3) match BouncyCastle signing and Ed25519Verifier.</summary>
    /// <param name="secretHex">Hex-encoded 32-byte seed.</param>
    /// <param name="expectedPublicHex">Expected hex-encoded 32-byte public key.</param>
    /// <param name="messageHex">Hex-encoded message bytes.</param>
    /// <param name="expectedSignatureHex">Expected hex-encoded 64-byte signature.</param>
    [TestCase(
        "9d61b19deffd5a60ba844af492ec2cc44449c5697b326919703bac031cae7f60",
        "d75a980182b10ab7d54bfed3c964073a0ee172f3daa62325af021a68f707511a",
        "",
        "e5564300c360ac729086e2cc806e828a84877f1eb8e5d974d873e065224901555fb8821590a33bacc61e39701cf9b46bd25bf5f0595bbe24655141438e7a100b")]
    [TestCase(
        "4ccd089b28ff96da9db6c346ec114e0f5b8a319f35aba624da8cf6ed4fb8a6fb",
        "3d4017c3e843895a92b70aa74d1b7ebc9c982ccf2ec4968cc0cd55f12af4660c",
        "72",
        "92a009a9f0d4cab8720e820b5f642540a2b27b5416503f8fb3762223ebdb69da085ac1e43e15996e458f3613d0f11d8c387b2eaeb4302aeeb00d291612bb0c00")]
    [TestCase(
        "c5aa8df43f9f837bedb7442f31dcb7b166d38535076f094b85ce3a2e0b4458f7",
        "fc51cd8e6218a1a38da47ed00230f0580816ed13ba3303ac5deb911548908025",
        "af82",
        "6291d657deec24024827e69c3abe01a30ce548a284743a445e3680d7db5ac3ac18ff9b538d16f290ae67f760984dc6594a7c15e9716ed28dc027beceea1ec40a")]
    public void Rfc8032_Section71_TestVectors_SignAndVerify(
        string secretHex,
        string expectedPublicHex,
        string messageHex,
        string expectedSignatureHex)
    {
        var seed = Convert.FromHexString(secretHex);
        var message = messageHex.Length == 0 ? [] : Convert.FromHexString(messageHex);
        var expectedPub = Convert.FromHexString(expectedPublicHex);
        var expectedSig = Convert.FromHexString(expectedSignatureHex);

        var priv = new Ed25519PrivateKeyParameters(seed, 0);
        var pub = priv.GeneratePublicKey().GetEncoded();
        Assert.That(pub, Is.EqualTo(expectedPub));

        var signer = new Ed25519Signer();
        signer.Init(true, priv);
        signer.BlockUpdate(message, 0, message.Length);
        var actualSig = signer.GenerateSignature();

        Assert.That(actualSig, Is.EqualTo(expectedSig));
        Assert.That(Ed25519Verifier.VerifyRaw(message, actualSig, pub), Is.True);
    }

    /// <summary>Paid heartbeat matches exact hub wire contract (proof.pubKeySpki/signature, newline-separated proof domain) and updates state + high-water.</summary>
    [Test]
    public async Task PaidHeartbeat_MatchesWireContractAndVerifiesSignedLeaseAsync()
    {
        var licence = this.SignLicenceJson($$"""{"id":"lic-100","licensee":"Host","maxPlayers":50,"expires":"2027-12-31","machine":"{{RealMachine}}","revision":2}""");
        DeveloperHub.LicenceFile = Encoding.UTF8.GetString(licence);
        var bootId = "22222222-2222-4222-8222-222222222222";
        DeveloperHub.BootIdOverrideForTests = bootId;
        var hubUtc = new DateTimeOffset(2026, 12, 20, 11, 5, 0, TimeSpan.Zero);

        var handler = new RecordingHandler(HttpStatusCode.OK, _ => this.SignLeaseJson(
            licenceId: "lic-100",
            machine: RealMachine,
            bootId: bootId,
            hubUtc: hubUtc,
            status: "active",
            withdrawnExtras: false,
            allowedBoots: 1,
            observedBoots: 1,
            concurrentFlag: false,
            legacyMoved: false,
            legacyRetired: false,
            noticeEn: string.Empty,
            noticeVi: string.Empty,
            revision: 2));

        using var client = new HttpClient(handler);
        var result = await DeveloperHub.SendLicenceHeartbeatAsync(client, hasRealMachineIdOverride: true).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(result.Sent, Is.True);
            Assert.That(result.Verified, Is.True);
            Assert.That(result.Status, Is.EqualTo("active"));
            Assert.That(handler.Path, Is.EqualTo("/api/licence-heartbeat"));
        });

        var req = JsonNode.Parse(handler.LastBody!)!.AsObject();
        var proof = req["proof"]!.AsObject();
        var proofMsg = LicenceHeartbeatVerifier.BuildProofMessage(
            req["licenceId"]!.GetValue<string>(),
            req["machine"]!.GetValue<string>(),
            req["legacyMachine"]?.GetValue<string>(),
            req["bootId"]!.GetValue<string>(),
            req["sentAtUtc"]!.GetValue<string>(),
            req["hasRealMachineId"]!.GetValue<bool>());
        var spkiDer = Convert.FromBase64String(proof["pubKeySpki"]!.GetValue<string>());
        var sig = Convert.FromBase64String(proof["signature"]!.GetValue<string>());
        var rawPub = new byte[32];
        Assert.That(Ed25519Verifier.TryDecodeSpkiDer(spkiDer, rawPub), Is.True);
        Assert.That(Ed25519Verifier.VerifyRaw(proofMsg, sig, rawPub), Is.True);
        Assert.That(proof.ContainsKey("pubKeySpkiB64"), Is.False);
        Assert.That(proof.ContainsKey("sigB64"), Is.False);

        var hw = LicenceHighWaterStore.Read("lic-100", RealMachine);
        Assert.That(hw.IsValid, Is.True);
        Assert.That(hw.Record!.LastHubUtc, Is.EqualTo(hubUtc));

        // Second call uses the same persisted per-install key.
        await DeveloperHub.SendLicenceHeartbeatAsync(client, hasRealMachineIdOverride: true).ConfigureAwait(false);
        var proof2 = JsonNode.Parse(handler.LastBody!)!["proof"]!.AsObject();
        Assert.That(proof2["pubKeySpki"]!.GetValue<string>(), Is.EqualTo(proof["pubKeySpki"]!.GetValue<string>()));
    }

    /// <summary>Tampered outer lease field or bad signature is rejected and never advances high-water.</summary>
    [Test]
    public async Task PaidHeartbeat_RejectsTamperedOuterFieldAndBadSignatureAsync()
    {
        var licence = this.SignLicenceJson($$"""{"id":"lic-tamper","licensee":"Host","maxPlayers":50,"expires":"2027-12-31","machine":"{{RealMachine}}"}""");
        DeveloperHub.LicenceFile = Encoding.UTF8.GetString(licence);
        var bootId = "33333333-3333-4333-8333-333333333333";
        DeveloperHub.BootIdOverrideForTests = bootId;
        var hubUtc = new DateTimeOffset(2026, 12, 20, 11, 5, 0, TimeSpan.Zero);

        var validLease = JsonNode.Parse(this.SignLeaseJson("lic-tamper", RealMachine, bootId, hubUtc, "active", false, 1, 1, false, false, false, "", "", 1))!.AsObject();
        validLease["observedConcurrentBoots"] = 99;
        using (var client = new HttpClient(new RecordingHandler(HttpStatusCode.OK, validLease.ToJsonString())))
        {
            var res = await DeveloperHub.SendLicenceHeartbeatAsync(client, hasRealMachineIdOverride: true).ConfigureAwait(false);
            Assert.That(res.Verified, Is.False);
            Assert.That(res.Error, Is.EqualTo(nameof(LicenceHeartbeatStatus.EnvelopeMismatch)));
        }

        Assert.That(LicenceHighWaterStore.Read("lic-tamper", RealMachine).Exists, Is.False);

        var badSigLease = JsonNode.Parse(this.SignLeaseJson("lic-tamper", RealMachine, bootId, hubUtc, "active", false, 1, 1, false, false, false, "", "", 1))!.AsObject();
        badSigLease["signature"] = Convert.ToBase64String(new byte[64]);
        using (var client = new HttpClient(new RecordingHandler(HttpStatusCode.OK, badSigLease.ToJsonString())))
        {
            var res = await DeveloperHub.SendLicenceHeartbeatAsync(client, hasRealMachineIdOverride: true).ConfigureAwait(false);
            Assert.That(res.Verified, Is.False);
            Assert.That(res.Error, Is.EqualTo(nameof(LicenceHeartbeatStatus.InvalidSignature)));
        }

        Assert.That(LicenceHighWaterStore.Read("lic-tamper", RealMachine).Exists, Is.False);
    }

    /// <summary>Concurrent-flagged lease stores EN/VI notices while keeping paid cap active (never auto-bans).</summary>
    [Test]
    public async Task PaidHeartbeat_ConcurrentFlagged_FlagsWithoutBlockingAsync()
    {
        var licence = this.SignLicenceJson($$"""{"id":"lic-conc","licensee":"Host","maxPlayers":50,"expires":"2027-12-31","machine":"{{RealMachine}}"}""");
        DeveloperHub.LicenceFile = Encoding.UTF8.GetString(licence);
        LicensedPlayerLimit.ConfigureBuildIntegrity(() => IntegrityStatus.Ok, (b, d) => PlayerLicense.Check(b, this._hubPubPem, RealMachine, d));
        LicensedPlayerLimit.ApplyLicence(licence, new DateTime(2026, 12, 20, 11, 5, 0, DateTimeKind.Utc));
        var bootId = "44444444-4444-4444-8444-444444444444";
        DeveloperHub.BootIdOverrideForTests = bootId;
        var hubUtc = new DateTimeOffset(2026, 12, 20, 11, 5, 0, TimeSpan.Zero);

        using var client = new HttpClient(new RecordingHandler(HttpStatusCode.OK, this.SignLeaseJson(
            "lic-conc", RealMachine, bootId, hubUtc, "concurrent-flagged", false, 1, 2, true, false, false,
            "Running in more than one place.", "Đang chạy ở nhiều nơi.", 1)));
        var res = await DeveloperHub.SendLicenceHeartbeatAsync(client, hasRealMachineIdOverride: true).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(res.Verified, Is.True);
            Assert.That(res.ConcurrentFlag, Is.True);
            Assert.That(DeveloperHub.ReadState().HeartbeatStatus, Is.EqualTo("concurrent-flagged"));
            Assert.That(DeveloperHub.ReadState().HeartbeatNoticeVi, Does.Contain("nhiều nơi"));
            Assert.That(LicensedPlayerLimit.ReevaluateAndEnforce(hubUtc.UtcDateTime), Is.EqualTo(50));
        });
    }

    /// <summary>Withdrawn-extras falls back to Free 10, survives deleting developer-hub.json, ignores stale/backdated clears, and clears on higher-rev signed lease (M2).</summary>
    [Test]
    public async Task PaidHeartbeat_WithdrawnExtras_FallsBackToFree10AndSurvivesStateDeleteAsync()
    {
        var licence = this.SignLicenceJson($$"""{"id":"lic-wd","licensee":"Host","maxPlayers":100,"expires":"2027-12-31","machine":"{{RealMachine}}"}""");
        DeveloperHub.LicenceFile = Encoding.UTF8.GetString(licence);
        LicensedPlayerLimit.ConfigureBuildIntegrity(() => IntegrityStatus.Ok, (b, d) => PlayerLicense.Check(b, this._hubPubPem, RealMachine, d));
        LicensedPlayerLimit.ApplyLicence(licence, new DateTime(2026, 12, 20, 11, 5, 0, DateTimeKind.Utc));
        var bootId = "55555555-5555-4555-8555-555555555555";
        DeveloperHub.BootIdOverrideForTests = bootId;
        var hubUtc = new DateTimeOffset(2026, 12, 20, 11, 5, 0, TimeSpan.Zero);

        using (var client = new HttpClient(new RecordingHandler(HttpStatusCode.OK, this.SignLeaseJson(
            "lic-wd", RealMachine, bootId, hubUtc, "withdrawn-extras", true, 1, 1, false, false, false,
            "Paid extras withdrawn.", "Đã thu hồi gói trả phí.", 2))))
        {
            var res = await DeveloperHub.SendLicenceHeartbeatAsync(client, hasRealMachineIdOverride: true).ConfigureAwait(false);
            Assert.That(res.WithdrawnExtras, Is.True);
        }

        File.Delete(DeveloperHub.StateFile!);
        Assert.That(LicensedPlayerLimit.ReevaluateAndEnforce(hubUtc.AddMinutes(10).UtcDateTime), Is.EqualTo(10));
        Assert.That(SignedFeaturePolicyEvaluator.EvaluateEffective(null, RealMachine, hubUtc.AddMinutes(10)).IsFeatureAllowed("payments-vip:vip"), Is.True);

        // Same revision with withdrawnExtras=false cannot clear the latch.
        using (var client = new HttpClient(new RecordingHandler(HttpStatusCode.OK, this.SignLeaseJson(
            "lic-wd", RealMachine, bootId, hubUtc.AddMinutes(5), "active", false, 1, 1, false, false, false,
            string.Empty, string.Empty, 2))))
        {
            var res = await DeveloperHub.SendLicenceHeartbeatAsync(client, hasRealMachineIdOverride: true).ConfigureAwait(false);
            Assert.That(res.WithdrawnExtras, Is.True);
        }

        Assert.That(LicensedPlayerLimit.ReevaluateAndEnforce(hubUtc.AddMinutes(10).UtcDateTime), Is.EqualTo(10));

        // Higher revision with hubUtc behind persisted high-water beyond skew is rejected as ClockRollback.
        using (var client = new HttpClient(new RecordingHandler(HttpStatusCode.OK, this.SignLeaseJson(
            "lic-wd", RealMachine, bootId, hubUtc.AddMinutes(-1), "active", false, 1, 1, false, false, false,
            string.Empty, string.Empty, 3))))
        {
            var res = await DeveloperHub.SendLicenceHeartbeatAsync(client, hasRealMachineIdOverride: true).ConfigureAwait(false);
            Assert.Multiple(() =>
            {
                Assert.That(res.Verified, Is.False);
                Assert.That(res.Error, Is.EqualTo(nameof(LicenceHeartbeatStatus.ClockRollback)));
            });
        }

        Assert.That(LicensedPlayerLimit.ReevaluateAndEnforce(hubUtc.AddMinutes(10).UtcDateTime), Is.EqualTo(10));

        // Higher revision with hubUtc within 5m skew of high-water (t0+5m) yet strictly < high-water cannot clear the latch.
        using (var client = new HttpClient(new RecordingHandler(HttpStatusCode.OK, this.SignLeaseJson(
            "lic-wd", RealMachine, bootId, hubUtc.AddMinutes(2), "active", false, 1, 1, false, false, false,
            string.Empty, string.Empty, 3))))
        {
            var res = await DeveloperHub.SendLicenceHeartbeatAsync(client, hasRealMachineIdOverride: true).ConfigureAwait(false);
            Assert.Multiple(() =>
            {
                Assert.That(res.Verified, Is.True);
                Assert.That(res.WithdrawnExtras, Is.True);
            });
        }

        Assert.That(LicensedPlayerLimit.ReevaluateAndEnforce(hubUtc.AddMinutes(10).UtcDateTime), Is.EqualTo(10));

        // Strictly higher revision with hubUtc >= high-water restores paid capacity and clears state latch.
        using (var client = new HttpClient(new RecordingHandler(HttpStatusCode.OK, this.SignLeaseJson(
            "lic-wd", RealMachine, bootId, hubUtc.AddMinutes(10), "active", false, 1, 1, false, false, false,
            string.Empty, string.Empty, 4))))
        {
            var res = await DeveloperHub.SendLicenceHeartbeatAsync(client, hasRealMachineIdOverride: true).ConfigureAwait(false);
            Assert.Multiple(() =>
            {
                Assert.That(res.Verified, Is.True);
                Assert.That(res.WithdrawnExtras, Is.False);
                Assert.That(res.Status, Is.EqualTo("active"));
            });
        }

        Assert.Multiple(() =>
        {
            Assert.That(DeveloperHub.ReadState().WithdrawnLicences, Does.Not.Contain("lic-wd"));
            Assert.That(DeveloperHub.ReadState().HeartbeatWithdrawnExtras, Is.False);
            Assert.That(LicenceHighWaterStore.Read("lic-wd", RealMachine).Record!.WithdrawnExtras, Is.False);
            Assert.That(LicensedPlayerLimit.ApplyLicence(licence, hubUtc.AddMinutes(11).UtcDateTime), Is.EqualTo(100));
        });
    }

    /// <summary>Unverified 200/403/429/503 responses never clear FirstHubUnreachableUtc, never advance LastHubReachUtc, and ignore spoofed machine-mismatch (M1 + 503 backoff).</summary>
    [Test]
    public async Task PaidHeartbeat_UnverifiedResponses_NeverResetGraceOrOverwriteMismatchAsync()
    {
        var licence = this.SignLicenceJson($$"""{"id":"lic-m1","licensee":"Host","maxPlayers":50,"expires":"2027-12-31","machine":"{{RealMachine}}"}""");
        DeveloperHub.LicenceFile = Encoding.UTF8.GetString(licence);
        var bootId = "77777777-7777-4777-8777-777777777777";
        DeveloperHub.BootIdOverrideForTests = bootId;
        var graceStart = DateTime.UtcNow.AddDays(-3);
        var lastReach = graceStart.AddHours(-1);
        DeveloperHub.ChangeState(s =>
        {
            s.FirstHubUnreachableUtc = graceStart;
            s.LastHubFailedUtc = graceStart.AddDays(2);
            s.LastHubReachUtc = lastReach;
            s.HeartbeatStatus = "active";
        });

        // 1. Captive-portal HTTP 200.
        using (var client = new HttpClient(new RecordingHandler(HttpStatusCode.OK, "<html>portal</html>")))
        {
            var res = await DeveloperHub.SendLicenceHeartbeatAsync(client, hasRealMachineIdOverride: true).ConfigureAwait(false);
            Assert.That(res.Verified, Is.False);
        }

        // 2. Spoofed unsigned 403 machine-mismatch while local licence matches this machine.
        using (var client = new HttpClient(new RecordingHandler(HttpStatusCode.Forbidden, """{"error":"machine-mismatch"}""")))
        {
            var res = await DeveloperHub.SendLicenceHeartbeatAsync(client, hasRealMachineIdOverride: true).ConfigureAwait(false);
            Assert.That(res.Verified, Is.False);
            Assert.That(res.Status, Is.Null);
        }

        // 3. 403 stale-timestamp and replay-detected.
        using (var client = new HttpClient(new RecordingHandler(HttpStatusCode.Forbidden, """{"error":"stale-timestamp"}""")))
        {
            var res = await DeveloperHub.SendLicenceHeartbeatAsync(client, hasRealMachineIdOverride: true).ConfigureAwait(false);
            Assert.That(res.Error, Is.EqualTo("stale-timestamp"));
        }

        // 4. 503 busy with retryAfterSeconds: 30.
        using (var client = new HttpClient(new RecordingHandler(HttpStatusCode.ServiceUnavailable, """{"error":"busy","retryAfterSeconds":30}""")))
        {
            var res = await DeveloperHub.SendLicenceHeartbeatAsync(client, hasRealMachineIdOverride: true).ConfigureAwait(false);
            Assert.That(res.Error, Is.EqualTo("http-503"));
        }

        var afterUnverified = DeveloperHub.ReadState();
        Assert.Multiple(() =>
        {
            Assert.That(afterUnverified.FirstHubUnreachableUtc, Is.EqualTo(graceStart));
            Assert.That(afterUnverified.LastHubReachUtc, Is.EqualTo(lastReach));
            Assert.That(afterUnverified.HeartbeatStatus, Is.EqualTo("active"));
            Assert.That(afterUnverified.HeartbeatNextUtc, Is.Not.Null);
            Assert.That(DeveloperHub.IsHeartbeatDue(DateTime.UtcNow), Is.False);
        });

        // 5. Verified 200 lease clears grace and advances last-reach.
        var hubUtc = DateTimeOffset.UtcNow;
        using (var client = new HttpClient(new RecordingHandler(HttpStatusCode.OK, this.SignLeaseJson(
            "lic-m1", RealMachine, bootId, hubUtc, "active", false, 1, 1, false, false, false, string.Empty, string.Empty, 1))))
        {
            var res = await DeveloperHub.SendLicenceHeartbeatAsync(client, hasRealMachineIdOverride: true).ConfigureAwait(false);
            Assert.That(res.Verified, Is.True);
        }

        var afterVerified = DeveloperHub.ReadState();
        Assert.Multiple(() =>
        {
            Assert.That(afterVerified.FirstHubUnreachableUtc, Is.Null);
            Assert.That(afterVerified.LastHubReachUtc, Is.GreaterThan(lastReach));
            Assert.That(afterVerified.HeartbeatNextUtc, Is.Null);
        });

        // 6. When local licence genuinely belongs to another machine, 403 machine-mismatch updates status without resetting grace.
        var otherMachineLicence = this.SignLicenceJson($$"""{"id":"lic-other","licensee":"Host","maxPlayers":50,"expires":"2027-12-31","machine":"aaaaaaaaaaaaaaaa","legacyAllowed":false}""");
        DeveloperHub.LicenceFile = Encoding.UTF8.GetString(otherMachineLicence);
        var graceStart2 = new DateTime(2026, 12, 19, 12, 0, 0, DateTimeKind.Utc);
        var lastReach2 = graceStart2.AddHours(-1);
        DeveloperHub.ChangeState(s =>
        {
            s.FirstHubUnreachableUtc = graceStart2;
            s.LastHubReachUtc = lastReach2;
            s.HeartbeatStatus = "active";
        });
        using (var client = new HttpClient(new RecordingHandler(HttpStatusCode.Forbidden, """{"error":"machine-mismatch"}""")))
        {
            var res = await DeveloperHub.SendLicenceHeartbeatAsync(client, hasRealMachineIdOverride: true).ConfigureAwait(false);
            Assert.Multiple(() =>
            {
                Assert.That(res.Verified, Is.False);
                Assert.That(res.Status, Is.EqualTo("machine-mismatch"));
            });
        }

        var afterLocalMismatch = DeveloperHub.ReadState();
        Assert.Multiple(() =>
        {
            Assert.That(afterLocalMismatch.HeartbeatStatus, Is.EqualTo("machine-mismatch"));
            Assert.That(afterLocalMismatch.FirstHubUnreachableUtc, Is.EqualTo(graceStart2));
            Assert.That(afterLocalMismatch.LastHubReachUtc, Is.EqualTo(lastReach2));
        });
    }

    /// <summary>Verifier rejects trailing JSON tokens, non-Z UTC timestamps, and whitespace-only migratedLicence, and trims licenceId in proofs (L7).</summary>
    [Test]
    public void LicenceHeartbeatVerifier_StrictJsonAndUtcRules()
    {
        var bootId = "88888888-8888-4888-8888-888888888888";
        var hubUtc = new DateTimeOffset(2026, 12, 20, 11, 5, 0, TimeSpan.Zero);
        var valid = this.SignLeaseJson("lic-l7", RealMachine, bootId, hubUtc, "active", false, 1, 1, false, false, false, "", "", 1);
        Assert.That(LicenceHeartbeatVerifier.Verify(Encoding.UTF8.GetBytes(valid + " {}"), this._hubPubPem, "lic-l7", RealMachine, bootId).Status, Is.EqualTo(LicenceHeartbeatStatus.Malformed));

        var obj = JsonNode.Parse(valid)!.AsObject();
        obj["hubUtc"] = "2026-12-20T11:05:00+00:00";
        Assert.That(LicenceHeartbeatVerifier.Verify(Encoding.UTF8.GetBytes(obj.ToJsonString()), this._hubPubPem, "lic-l7", RealMachine, bootId).Status, Is.EqualTo(LicenceHeartbeatStatus.Malformed));

        var wsMigrated = this.SignLeaseJson("lic-l7", RealMachine, bootId, hubUtc, "active", false, 1, 1, false, false, false, "", "", 1, migratedLicence: "   ");
        Assert.That(LicenceHeartbeatVerifier.Verify(Encoding.UTF8.GetBytes(wsMigrated), this._hubPubPem, "lic-l7", RealMachine, bootId).Status, Is.EqualTo(LicenceHeartbeatStatus.Malformed));

        var msgTrimmed = LicenceHeartbeatVerifier.BuildProofMessage("  lic-l7  ", RealMachine, null, bootId, "2026-12-20T11:05:00.000Z", true);
        Assert.That(Encoding.UTF8.GetString(msgTrimmed), Is.EqualTo($"HNMO-LICENCE-HEARTBEAT-PROOF-V1\nlic-l7\n{RealMachine}\n\n{bootId}\n2026-12-20T11:05:00.000Z\n1"));
    }

    /// <summary>XDG_STATE_HOME rejects relative or /tmp or /var/tmp paths (M8) and Unix secrets reject values shorter than 16 chars/bytes (L1).</summary>
    [Test]
    public void UnixStatePathGuard_RejectsUnsafeXdgAndShortSecrets()
    {
        Assert.Multiple(() =>
        {
            Assert.That(UnixStatePathGuard.IsSafeXdgStateHome(null), Is.False);
            Assert.That(UnixStatePathGuard.IsSafeXdgStateHome("relative/state"), Is.False);
            Assert.That(UnixStatePathGuard.IsSafeXdgStateHome("/tmp"), Is.False);
            Assert.That(UnixStatePathGuard.IsSafeXdgStateHome("/tmp/hnmo-state"), Is.False);
            Assert.That(UnixStatePathGuard.IsSafeXdgStateHome("/var/tmp"), Is.False);
            Assert.That(UnixStatePathGuard.IsSafeXdgStateHome("/var/tmp/hnmo-state"), Is.False);

            // A fresh computer has no ~/.local/state yet: it's safe, and the program creates it.
            var absent = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "hnmo-absent-" + Guid.NewGuid().ToString("N"), "state");
            Assert.That(UnixStatePathGuard.IsSafeXdgStateHome(absent), Is.True);
        });

        const string envName = "HNMO_TEST_SECRET_L1";
        var prevEnv = Environment.GetEnvironmentVariable(envName);
        var prevCredDir = Environment.GetEnvironmentVariable("CREDENTIALS_DIRECTORY");
        try
        {
            Environment.SetEnvironmentVariable(envName, "short-15-chars!");
            Assert.That(GrandfatherSealStore.TryLoadOrCreateUnixSecret(this._tempDir.FullName, envName, "missing-cred", ".missing.key", allowCreate: false), Is.Null);

            Environment.SetEnvironmentVariable(envName, "valid-16-chars!!");
            var secret = GrandfatherSealStore.TryLoadOrCreateUnixSecret(this._tempDir.FullName, envName, "missing-cred", ".missing.key", allowCreate: false);
            Assert.That(secret, Is.Not.Null.And.Length.EqualTo(32));

            Environment.SetEnvironmentVariable(envName, null);
            var credDir = Path.Combine(this._tempDir.FullName, "creds");
            Directory.CreateDirectory(credDir);
            File.WriteAllText(Path.Combine(credDir, "hnmo-l1-cred"), "tiny\n");
            Environment.SetEnvironmentVariable("CREDENTIALS_DIRECTORY", credDir);
            Assert.That(GrandfatherSealStore.TryLoadOrCreateUnixSecret(this._tempDir.FullName, envName, "hnmo-l1-cred", ".missing.key", allowCreate: false), Is.Null);

            File.WriteAllText(Path.Combine(credDir, "hnmo-l1-cred"), "long-enough-credential-secret\n");
            if (!OperatingSystem.IsWindows())
            {
                // As systemd hands it to a service of another user.
                File.SetUnixFileMode(Path.Combine(credDir, "hnmo-l1-cred"), UnixFileMode.UserRead | UnixFileMode.GroupRead);
            }

            var credSecret = GrandfatherSealStore.TryLoadOrCreateUnixSecret(this._tempDir.FullName, envName, "hnmo-l1-cred", ".missing.key", allowCreate: false);
            Assert.That(credSecret, Is.Not.Null.And.Length.EqualTo(32));
        }
        finally
        {
            Environment.SetEnvironmentVariable(envName, prevEnv);
            Environment.SetEnvironmentVariable("CREDENTIALS_DIRECTORY", prevCredDir);
        }
    }

    /// <summary>Fallback slot lock re-checks slot index when allowed shrinks from 2 to 1 (L8).</summary>
    [Test]
    public void FolderSeat_FallbackSlotReacquiresWhenAllowedShrinks()
    {
        var fallbackDir = Path.Combine(this._tempDir.FullName, "fb-shrink");
        Directory.CreateDirectory(fallbackDir);
        var blocker = Path.Combine(this._tempDir.FullName, "primary-blocker");
        File.WriteAllText(blocker, "x");

        var licence2Folders = this.SignLicenceJson($$"""{"id":"lic-f2","licensee":"Host","maxPlayers":50,"folders":2,"expires":"2027-12-31","machine":"{{RealMachine}}"}""");
        var licence1Folder = this.SignLicenceJson($$"""{"id":"lic-f1","licensee":"Host","maxPlayers":50,"folders":1,"expires":"2027-12-31","machine":"{{RealMachine}}"}""");
        LicensedPlayerLimit.ConfigureBuildIntegrity(() => IntegrityStatus.Ok, (b, d) => PlayerLicense.Check(b, this._hubPubPem, RealMachine, d));
        LicensedPlayerLimit.ApplyLicence(licence2Folders, new DateTime(2026, 12, 20, 12, 0, 0, DateTimeKind.Utc));
        FolderSeat.FallbackDirectoryOverrideForTests = fallbackDir;
        FolderSeat.Configure(new FolderSeats(blocker, RealMachine, "folder-b", this._tempDir.FullName), null);

        var other = new FolderSeats(fallbackDir, RealMachine, "folder-a", this._tempDir.FullName, null, DateTime.UtcNow.AddHours(-1));
        Assert.That(other.Refresh(1).HasSeat, Is.True);

        // With allowed=2 and one seat held by another folder, there is a second one.
        var statusTwo = FolderSeat.Evaluate(DateTime.UtcNow);
        Assert.That(statusTwo.HasSeat, Is.True);

        // Shrink allowed to 1 while the other folder runs: must fail closed.
        LicensedPlayerLimit.ApplyLicence(licence1Folder, new DateTime(2026, 12, 20, 12, 0, 0, DateTimeKind.Utc));
        var statusOneBlocked = FolderSeat.Evaluate(DateTime.UtcNow);
        Assert.That(statusOneBlocked.HasSeat, Is.False);
        Assert.That(statusOneBlocked.IsBlocked, Is.True);

        // Once the other folder is gone, this one gets the seat cleanly.
        other.Release();
        var statusOneFree = FolderSeat.Evaluate(DateTime.UtcNow);
        Assert.That(statusOneFree.HasSeat, Is.True);
    }

    /// <summary>L4 one-time move installs migratedLicence inside signed claims and retires legacy binding.</summary>
    [Test]
    public async Task PaidHeartbeat_LegacyMove_InstallsMigratedLicenceAndRetiresLegacyAsync()
    {
        var oldLegacy = this.SignLicenceJson($$"""{"id":"lic-l4","licensee":"Host","maxPlayers":50,"expires":"2027-12-31","machine":"{{LegacyMachine}}","revision":1}""");
        var migrated = Encoding.UTF8.GetString(this.SignLicenceJson($$"""{"id":"lic-l4","licensee":"Host","maxPlayers":50,"expires":"2027-12-31","machine":"{{RealMachine}}","legacyAllowed":false,"revision":2}"""));
        DeveloperHub.LicenceFile = Encoding.UTF8.GetString(oldLegacy);
        var bootId = "66666666-6666-4666-8666-666666666666";
        DeveloperHub.BootIdOverrideForTests = bootId;
        var hubUtc = new DateTimeOffset(2026, 12, 20, 11, 5, 0, TimeSpan.Zero);

        var installedPath = Path.Combine(this._tempDir.FullName, "license.hnmo");
        var licencesMock = new Mock<IHostLicenseProvider>();
        licencesMock.Setup(l => l.Check(It.IsAny<byte[]>())).Returns(new LicenseStatusInfo(50, "ok", RealMachine, installedPath, true, true, "Host"));
        licencesMock.Setup(l => l.GetStatus(It.IsAny<string?>())).Returns(new LicenseStatusInfo(50, "ok", RealMachine, installedPath, true, true, "Host"));
        licencesMock.Setup(l => l.Apply(It.IsAny<string?>())).Returns(new LicenseStatusInfo(50, "ok", RealMachine, installedPath, true, true, "Host"));
        var serversMock = new Mock<IServerProvider>();
        serversMock.SetupGet(s => s.Servers).Returns([]);
        var service = new DeveloperHubWeeklyService(serversMock.Object, licencesMock.Object, NullLogger<DeveloperHubWeeklyService>.Instance, isPrimaryHub: () => true);

        using var client = new HttpClient(new RecordingHandler(HttpStatusCode.OK, this.SignLeaseJson(
            "lic-l4", RealMachine, bootId, hubUtc, "active", false, 1, 1, false, true, true, "", "", 2, migratedLicence: migrated)));
        var res = await service.SendLicenceHeartbeatAsync(client, hasRealMachineIdOverride: true).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(res.Verified, Is.True);
            Assert.That(res.LegacyMoved, Is.True);
            Assert.That(res.LegacyRetired, Is.True);
            Assert.That(File.Exists(installedPath), Is.False);
            Assert.That(FolderLicenceFiles.ReadStored(DeveloperHub.StateFile!), Is.EqualTo(migrated));
            Assert.That(DeveloperHub.ReadState().RetiredLegacyLicenceIds, Does.Contain("lic-l4"));

            // It moved to this very computer: a restored licence file from before the move still is this computer's own.
            Assert.That(DeveloperHub.IsLegacyRetired("lic-l4"), Is.False);
        });

        Assert.That(PlayerLicense.Check(oldLegacy, this._hubPubPem, RealMachine, Today, LegacyMachine, season: "s6", legacyRetired: true).IsValid, Is.False);
        Assert.That(PlayerLicense.Check(Encoding.UTF8.GetBytes(migrated), this._hubPubPem, RealMachine, Today, LegacyMachine, season: "s6", legacyRetired: true).IsValid, Is.True);
    }

    /// <summary>Main answer #2: legacyAllowed=false rejects legacyMachineId immediately; omitted stays allowed unless retired.</summary>
    [Test]
    public void SecurityLicenseParser_HonoursSignedLegacyAllowedFlag()
    {
        var disallowed = this.SignLicenceJson($$"""{"id":"lic-new","licensee":"Host","maxPlayers":50,"machine":"{{LegacyMachine}}","legacyAllowed":false}""");
        var checkDisallowed = SecurityLicenseParser.Verify(disallowed, this._hubPubPem, RealMachine, Today, LegacyMachine, "s6");
        Assert.That(checkDisallowed.IsValid, Is.False);
        Assert.That(checkDisallowed.Status, Is.EqualTo(LicenseValidationStatus.MachineMismatch));

        var omitted = this.SignLicenceJson($$"""{"id":"lic-old","licensee":"Host","maxPlayers":50,"machine":"{{LegacyMachine}}"}""");
        Assert.That(SecurityLicenseParser.Verify(omitted, this._hubPubPem, RealMachine, Today, LegacyMachine, "s6").IsValid, Is.True);
        Assert.That(SecurityLicenseParser.Verify(omitted, this._hubPubPem, RealMachine, Today, LegacyMachine, "s6", legacyRetired: true).IsValid, Is.False);
    }

    /// <summary>L3 high-water survives deleting developer-hub.json; the limit is 10 once the hub-offline days are over, and a clock behind the stored time changes nothing.</summary>
    [Test]
    public void PaidLicence_HighWater_HubOfflineDaysOver_FallsBackToFree10()
    {
        var licence = this.SignLicenceJson($$"""{"id":"lic-hw","licensee":"Host","maxPlayers":50,"expires":"2027-12-31","machine":"{{RealMachine}}"}""");
        DeveloperHub.LicenceFile = Encoding.UTF8.GetString(licence);
        LicensedPlayerLimit.ConfigureBuildIntegrity(() => IntegrityStatus.Ok, (b, d) => PlayerLicense.Check(b, this._hubPubPem, RealMachine, d));

        var t0 = new DateTimeOffset(2026, 12, 20, 12, 0, 0, TimeSpan.Zero);
        Assert.That(LicenceHighWaterStore.TryAdvance("lic-hw", RealMachine, t0), Is.True);
        if (File.Exists(DeveloperHub.StateFile!))
        {
            File.Delete(DeveloperHub.StateFile!);
        }

        foreach (var day in new[] { 0, 6, 12 })
        {
            LicenceHighWaterStore.MarkUnconfirmed("lic-hw", RealMachine, t0.AddDays(day));
        }

        Assert.That(LicensedPlayerLimit.ApplyLicence(licence, t0.AddDays(DeveloperHub.HubOfflineGraceDays).AddHours(-1).UtcDateTime), Is.EqualTo(50));
        Assert.That(LicensedPlayerLimit.ReevaluateAndEnforce(t0.AddDays(DeveloperHub.HubOfflineGraceDays).UtcDateTime), Is.EqualTo(10));
        Assert.That(LicensedPlayerLimit.IsWaitingForConfirmation, Is.True);
        Assert.That(LicensedPlayerLimit.ApplyLicence(licence, t0.AddMinutes(-10).UtcDateTime), Is.EqualTo(50));
        Assert.That(LicensedPlayerLimit.IsWaitingForConfirmation, Is.False);
    }

    /// <summary>Non-primary hub instance never runs heartbeat or reports.</summary>
    [Test]
    public async Task NonPrimaryHubInstance_DoesNotSendHeartbeatAsync()
    {
        var licence = this.SignLicenceJson($$"""{"id":"lic-sec","licensee":"Host","maxPlayers":50,"machine":"{{RealMachine}}"}""");
        DeveloperHub.LicenceFile = Encoding.UTF8.GetString(licence);
        var serversMock = new Mock<IServerProvider>();
        serversMock.SetupGet(s => s.Servers).Returns([]);
        var licencesMock = new Mock<IHostLicenseProvider>();
        var secondary = new DeveloperHubWeeklyService(serversMock.Object, licencesMock.Object, NullLogger<DeveloperHubWeeklyService>.Instance, isPrimaryHub: () => false);

        Assert.That(await secondary.RunOnceIfPrimaryAsync().ConfigureAwait(false), Is.False);
        Assert.That(DeveloperHub.ReadState().LastHeartbeatUtc, Is.Null);
    }

    /// <summary>L5 Unix grandfather seal v3 requires non-machine-derivable secret and never regenerates over an existing seal.</summary>
    [Test]
    public void GrandfatherSealV3_RequiresNonMachineSecretAndDoesNotRegenerateOverExistingSeal()
    {
        GrandfatherSealStore.ForceUnixFormatForTests = true;
        var secretA = Encoding.UTF8.GetBytes("secret-key-A-32-bytes-minimum-!!");
        var secretB = Encoding.UTF8.GetBytes("secret-key-B-32-bytes-minimum-!!");
        var saveDir = Path.Combine(this._tempDir.FullName, "save-v3");
        Directory.CreateDirectory(saveDir);

        GrandfatherSealStore.UnixSecretOverrideForTests = () => [.. secretA];
        var granted = GrandfatherSealStore.EvaluateOrRecordFirstStart(saveDir, _ => ["s6", "s9"]);
        Assert.That(granted, Is.EqualTo(new[] { "s6", "s9" }));
        Assert.That(GrandfatherSealStore.IsChecked(saveDir), Is.True);

        // Wrong secret fails verification (not grandfathered).
        GrandfatherSealStore.UnixSecretOverrideForTests = () => [.. secretB];
        Assert.That(GrandfatherSealStore.EvaluateOrRecordFirstStart(saveDir, _ => ["s6", "s9"]), Is.Empty);
        Assert.That(GrandfatherSealStore.IsChecked(saveDir), Is.False);

        // Missing/unreadable secret fails closed without throwing or granting.
        GrandfatherSealStore.UnixSecretOverrideForTests = () => null;
        Assert.That(GrandfatherSealStore.EvaluateOrRecordFirstStart(saveDir, _ => ["s6", "s9"]), Is.Empty);

        // Original secret still reads cleanly.
        GrandfatherSealStore.UnixSecretOverrideForTests = () => [.. secretA];
        Assert.That(GrandfatherSealStore.EvaluateOrRecordFirstStart(saveDir, _ => ["s6", "s9"]), Is.EqualTo(new[] { "s6", "s9" }));
    }

    /// <summary>L5 Unix high-water store detects a wrong secret; the next verified lease records the time again.</summary>
    [Test]
    public void LicenceHighWaterStore_UnixSecretMismatchTreatedAsTampered()
    {
        LicenceHighWaterStore.ForceUnixFormatForTests = true;
        var secretA = Encoding.UTF8.GetBytes("hw-secret-A-32-bytes-minimum-!!!");
        var secretB = Encoding.UTF8.GetBytes("hw-secret-B-32-bytes-minimum-!!!");
        var t0 = new DateTimeOffset(2026, 12, 20, 12, 0, 0, TimeSpan.Zero);

        LicenceHighWaterStore.UnixSecretOverrideForTests = () => [.. secretA];
        Assert.That(LicenceHighWaterStore.TryAdvance("lic-uhw", RealMachine, t0), Is.True);
        Assert.That(LicenceHighWaterStore.Read("lic-uhw", RealMachine).IsValid, Is.True);

        LicenceHighWaterStore.UnixSecretOverrideForTests = () => [.. secretB];
        var tampered = LicenceHighWaterStore.Read("lic-uhw", RealMachine);
        Assert.That(tampered.Exists, Is.True);
        Assert.That(tampered.IsTampered, Is.True);
        Assert.That(LicenceHighWaterStore.TryAdvance("lic-uhw", RealMachine, t0.AddHours(1)), Is.True);
        Assert.That(LicenceHighWaterStore.Read("lic-uhw", RealMachine).Record?.LastHubUtc, Is.EqualTo(t0.AddHours(1)));
    }

    /// <summary>L5 fallback seat directory is machine-wide (never temp or home) and fails closed if unwritable.</summary>
    [Test]
    public void FolderSeat_FallbackDirectoryIsMachineWideAndFailsClosedIfUnwritable()
    {
        var resolved = FolderSeat.ResolveFallbackDirectory();
        if (resolved is not null)
        {
            var tempRoot = Path.GetFullPath(Path.GetTempPath()).TrimEnd(Path.DirectorySeparatorChar);
            var homeRoot = Path.GetFullPath(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)).TrimEnd(Path.DirectorySeparatorChar);
            Assert.That(Path.GetFullPath(resolved), Does.Not.StartWith(tempRoot).IgnoreCase);
            Assert.That(Path.GetFullPath(resolved), Does.Not.StartWith(homeRoot).IgnoreCase);
            if (OperatingSystem.IsWindows())
            {
                Assert.That(resolved, Does.EndWith(Path.Combine("HNMO", "seats-fallback")));
            }
        }

        var blocker = Path.Combine(this._tempDir.FullName, "file-not-dir");
        File.WriteAllText(blocker, "x");
        FolderSeat.FallbackDirectoryOverrideForTests = blocker;
        FolderSeat.Configure(new FolderSeats(blocker, RealMachine, "folder-x", this._tempDir.FullName), null);
        var status = FolderSeat.Evaluate(DateTime.UtcNow);
        Assert.That(status.Enforced, Is.True);
        Assert.That(status.HasSeat, Is.False);
        Assert.That(status.IsBlocked, Is.True);
    }

    /// <summary>DeveloperHubAddress.LicenceHeartbeat follows HNMO_DEVELOPER_HUB.</summary>
    [Test]
    public void DeveloperHubAddress_LicenceHeartbeatFollowsHubUrl()
    {
        Environment.SetEnvironmentVariable(DeveloperHubAddress.EnvironmentVariableName, "https://hub.example/");
        Assert.That(DeveloperHubAddress.LicenceHeartbeat, Is.EqualTo("https://hub.example/api/licence-heartbeat"));
        Environment.SetEnvironmentVariable(DeveloperHubAddress.EnvironmentVariableName, "off");
        Assert.That(DeveloperHubAddress.LicenceHeartbeat, Is.Empty);
    }

    private byte[] SignLicenceJson(string payloadJson)
    {
        var payload = Encoding.UTF8.GetBytes(payloadJson);
        var signer = new Ed25519Signer();
        signer.Init(true, this._hubPriv);
        signer.BlockUpdate(payload, 0, payload.Length);
        var sig = signer.GenerateSignature();
        return Encoding.UTF8.GetBytes($$"""{"payload":"{{Convert.ToBase64String(payload)}}","signature":"{{Convert.ToBase64String(sig)}}"}""");
    }

    private string SignLeaseJson(
        string licenceId,
        string machine,
        string bootId,
        DateTimeOffset hubUtc,
        string status,
        bool withdrawnExtras,
        int allowedBoots,
        int observedBoots,
        bool concurrentFlag,
        bool legacyMoved,
        bool legacyRetired,
        string noticeEn,
        string noticeVi,
        long revision,
        string? migratedLicence = null)
    {
        var graceUtc = hubUtc.AddDays(7);
        var claimsObj = new JsonObject
        {
            ["version"] = 1,
            ["licenceId"] = licenceId,
            ["machine"] = machine,
            ["bootId"] = bootId,
            ["hubUtc"] = hubUtc.ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture),
            ["graceExpiresUtc"] = graceUtc.ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture),
            ["status"] = status,
            ["withdrawnExtras"] = withdrawnExtras,
            ["allowedConcurrentBoots"] = allowedBoots,
            ["observedConcurrentBoots"] = observedBoots,
            ["concurrentFlag"] = concurrentFlag,
            ["legacyMoved"] = legacyMoved,
            ["legacyRetired"] = legacyRetired,
            ["noticeEn"] = noticeEn,
            ["noticeVi"] = noticeVi,
            ["revision"] = revision,
        };
        if (migratedLicence is not null)
        {
            claimsObj["migratedLicence"] = migratedLicence;
        }

        var payloadBytes = Encoding.UTF8.GetBytes(claimsObj.ToJsonString());
        var prefix = LicenceHeartbeatVerifier.LeaseDomainPrefix;
        var input = new byte[prefix.Length + payloadBytes.Length];
        prefix.CopyTo(input);
        payloadBytes.CopyTo(input.AsSpan(prefix.Length));

        var signer = new Ed25519Signer();
        signer.Init(true, this._hubPriv);
        signer.BlockUpdate(input, 0, input.Length);
        var sig = signer.GenerateSignature();

        var envelope = claimsObj.DeepClone().AsObject();
        envelope["payload"] = Convert.ToBase64String(payloadBytes);
        envelope["signature"] = Convert.ToBase64String(sig);
        return envelope.ToJsonString();
    }

    private sealed class RecordingHandler : HttpMessageHandler
    {
        private readonly HttpStatusCode _status;
        private readonly Func<string, string> _responseFactory;

        public RecordingHandler(HttpStatusCode status, string responseBody)
            : this(status, _ => responseBody)
        {
        }

        public RecordingHandler(HttpStatusCode status, Func<string, string> responseFactory)
        {
            this._status = status;
            this._responseFactory = responseFactory;
        }

        public int CallCount { get; private set; }

        public string? Path { get; private set; }

        public string? LastBody { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            this.CallCount++;
            this.Path = request.RequestUri?.AbsolutePath;
            this.LastBody = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            var body = this._responseFactory(this.LastBody ?? string.Empty);
            return new HttpResponseMessage(this._status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        }
    }
}
