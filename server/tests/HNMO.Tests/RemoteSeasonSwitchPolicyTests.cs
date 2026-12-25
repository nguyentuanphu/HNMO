// <copyright file="RemoteSeasonSwitchPolicyTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using HNMO.GameLogic;
using HNMO.Integrity;
using HNMO.Security.Core;
using NUnit.Framework;
using Org.BouncyCastle.Crypto.Generators;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Crypto.Signers;
using Org.BouncyCastle.OpenSsl;
using Org.BouncyCastle.Security;
using Org.BouncyCastle.X509;

/// <summary>
/// Unit tests for the signed Hub <c>seasonSwitches</c> policy contract, validation/rejection rules,
/// offline expiry handling, Arena dependency evaluation, and EN/VI banner formatting.
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class RemoteSeasonSwitchPolicyTests
{
    private const string MachineId = "MACH1234567890AB";
    private string? _savedStateFile;
    private string _savedMachineId = string.Empty;
    private string _savedLegacyMachineId = string.Empty;
    private string? _tempDir;
    private Ed25519PrivateKeyParameters _privKey = null!;
    private byte[] _pubKeyPem = null!;

    /// <summary>Initializes an isolated Ed25519 key pair and temporary state directory.</summary>
    [SetUp]
    public void SetUp()
    {
        this._savedStateFile = DeveloperHub.StateFile;
        this._savedMachineId = DeveloperHub.MachineId;
        this._savedLegacyMachineId = DeveloperHub.LegacyMachineId;

        var gen = new Ed25519KeyPairGenerator();
        gen.Init(new Ed25519KeyGenerationParameters(new SecureRandom()));
        var kp = gen.GenerateKeyPair();
        this._privKey = (Ed25519PrivateKeyParameters)kp.Private;
        var spki = SubjectPublicKeyInfoFactory.CreateSubjectPublicKeyInfo((Ed25519PublicKeyParameters)kp.Public);
        using var sw = new StringWriter();
        new PemWriter(sw).WriteObject(spki);
        this._pubKeyPem = Encoding.UTF8.GetBytes(sw.ToString());

        DeveloperHub.ResetMemoryState();
        BridgeRuntimeFeaturePolicy.ClearCachedPoliciesForTests();
        this._tempDir = Path.Combine(Path.GetTempPath(), "hnmo-i335-policy-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(this._tempDir);
        DeveloperHub.StateFile = Path.Combine(this._tempDir, "developer-hub.json");
        DeveloperHub.MachineId = MachineId;
        DeveloperHub.LegacyMachineId = string.Empty;
        DeveloperHub.SetTestFeaturePolicyPublicKeyPem(this._pubKeyPem);
    }

    /// <summary>Restores global Hub test state and removes temporary files.</summary>
    [TearDown]
    public void TearDown()
    {
        DeveloperHub.ResetMemoryState();
        BridgeRuntimeFeaturePolicy.ClearCachedPoliciesForTests();
        DeveloperHub.SetTestFeaturePolicyPublicKeyPem(null);
        DeveloperHub.StateFile = this._savedStateFile;
        DeveloperHub.MachineId = this._savedMachineId;
        DeveloperHub.LegacyMachineId = this._savedLegacyMachineId;

        if (this._tempDir is { Length: > 0 } dir && Directory.Exists(dir))
        {
            try
            {
                Directory.Delete(dir, recursive: true);
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }

    /// <summary>Older Hub payloads omitting <c>seasonSwitches</c> verify as an empty list, while explicit <c>null</c> is rejected.</summary>
    [Test]
    public void Verify_MissingSeasonSwitches_ValidEmpty_AndExplicitNull_Rejected()
    {
        var now = new DateTimeOffset(2026, 12, 21, 5, 0, 0, TimeSpan.Zero);
        var omittedEnvelope = this.BuildSignedEnvelope(
            now,
            revision: 1,
            seasonSwitches: null,
            includeSeasonSwitchesProperty: false);

        var omittedResult = FeaturePolicyVerifier.Verify(
            Encoding.UTF8.GetBytes(omittedEnvelope.ToJsonString()),
            this._pubKeyPem,
            MachineId,
            now);
        Assert.That(omittedResult.IsValid, Is.True, omittedResult.Message);
        Assert.That(omittedResult.Claims!.SeasonSwitches, Is.Empty);

        // Explicit null in signed payload is rejected as Malformed (matching Hub contract).
        var nullEnvelope = this.BuildSignedEnvelope(
            now,
            revision: 1,
            seasonSwitches: null,
            includeSeasonSwitchesProperty: true);
        var nullResult = FeaturePolicyVerifier.Verify(
            Encoding.UTF8.GetBytes(nullEnvelope.ToJsonString()),
            this._pubKeyPem,
            MachineId,
            now);
        Assert.That(nullResult.IsValid, Is.False);
        Assert.That(nullResult.Status, Is.EqualTo(FeaturePolicyStatus.Malformed));

        // Signed omitted vs outer null is rejected as EnvelopeMismatch.
        var outerNull = (JsonObject)omittedEnvelope.DeepClone();
        outerNull["seasonSwitches"] = null;
        var outerNullResult = FeaturePolicyVerifier.Verify(
            Encoding.UTF8.GetBytes(outerNull.ToJsonString()),
            this._pubKeyPem,
            MachineId,
            now);
        Assert.That(outerNullResult.IsValid, Is.False);
        Assert.That(outerNullResult.Status, Is.EqualTo(FeaturePolicyStatus.EnvelopeMismatch));
    }

    /// <summary>All four realms in canonical order verify with both modes, scopes, and null/ISO UTC <c>until</c>.</summary>
    [Test]
    public void Verify_AllFourRealmsCanonicalOrder_ValidAndHonorsExpiryAndScope()
    {
        var now = new DateTimeOffset(2026, 12, 21, 5, 0, 0, TimeSpan.Zero);
        var until = now.AddHours(2);
        var switches = new JsonArray(
            BuildSwitch("s6", "turn-off", emergencyStop: false, "global", [], "Maintenance EN", "Bảo trì VI", until, now),
            BuildSwitch("s9", "emergency-stop", emergencyStop: true, "hosts", [MachineId], "Exploit EN", "Lỗi bảo mật VI", null, now),
            BuildSwitch("arena", "turn-off", emergencyStop: false, "global", [], "Arena hold EN", "Tạm giữ Arena VI", now.AddMinutes(30), now),
            BuildSwitch("classic", "emergency-stop", emergencyStop: true, "hosts", [MachineId], "Classic stop EN", "Dừng Classic VI", null, now));

        var envelope = this.BuildSignedEnvelope(now, revision: 5, switches);
        var result = FeaturePolicyVerifier.Verify(
            Encoding.UTF8.GetBytes(envelope.ToJsonString()),
            this._pubKeyPem,
            MachineId,
            now);

        Assert.That(result.IsValid, Is.True, result.Message);
        Assert.That(result.Claims!.SeasonSwitches, Has.Count.EqualTo(4));

        var state = SignedFeaturePolicyEvaluator.ToEffectiveState(result);
        Assert.That(state.GetEffectiveSeasonSwitches(now, MachineId).Select(s => s.Season), Is.EqualTo(new[] { "s6", "s9", "arena", "classic" }));
        Assert.That(state.GetActiveSeasonSwitch("s6", until.AddTicks(-1), MachineId), Is.Not.Null);
        Assert.That(state.GetActiveSeasonSwitch("s6", until, MachineId), Is.Null, "Switch must be inactive once nowUtc >= until.");
        Assert.That(state.GetActiveSeasonSwitch("s9", now, "OTHERMACHINE0000"), Is.Null, "Per-host switch must not affect off-list host.");
        Assert.That(state.GetActiveSeasonSwitch("s6", now, "OTHERMACHINE0000"), Is.Not.Null, "Global switch must affect every host.");
    }

    /// <summary>Rejects mismatched <c>emergencyStop</c>/<c>mode</c>, invalid scopes/machineIds, ordering, reasons, timestamps, and reserved feature IDs.</summary>
    [Test]
    public void Verify_MalformedSeasonSwitches_AreRejected()
    {
        var now = new DateTimeOffset(2026, 12, 21, 5, 0, 0, TimeSpan.Zero);

        var cases = new (string Label, JsonArray Switches)[]
        {
            ("mode turn-off with emergencyStop true", new JsonArray(BuildSwitch("s6", "turn-off", true, "global", [], "R", "R", null, now))),
            ("mode emergency-stop with emergencyStop false", new JsonArray(BuildSwitch("s6", "emergency-stop", false, "global", [], "R", "R", null, now))),
            ("global scope with machineIds", new JsonArray(BuildSwitch("s6", "turn-off", false, "global", [MachineId], "R", "R", null, now))),
            ("hosts scope with wrong machineId", new JsonArray(BuildSwitch("s6", "turn-off", false, "hosts", ["OTHERMACHINE0000"], "R", "R", null, now))),
            ("hosts scope with extra machineId", new JsonArray(BuildSwitch("s6", "turn-off", false, "hosts", [MachineId, "OTHERMACHINE0000"], "R", "R", null, now))),
            ("hosts scope with empty machineIds", new JsonArray(BuildSwitch("s6", "turn-off", false, "hosts", [], "R", "R", null, now))),
            ("hosts scope with case-mismatched machineId", new JsonArray(BuildSwitch("s6", "turn-off", false, "hosts", [MachineId.ToLowerInvariant()], "R", "R", null, now))),
            ("out of canonical order", new JsonArray(
                BuildSwitch("s9", "turn-off", false, "global", [], "R", "R", null, now),
                BuildSwitch("s6", "turn-off", false, "global", [], "R", "R", null, now))),
            ("duplicate season", new JsonArray(
                BuildSwitch("s6", "turn-off", false, "global", [], "R", "R", null, now),
                BuildSwitch("s6", "turn-off", false, "global", [], "R2", "R2", null, now))),
            ("unknown season", new JsonArray(BuildSwitch("s12", "turn-off", false, "global", [], "R", "R", null, now))),
            ("empty reasonEn", new JsonArray(BuildSwitch("s6", "turn-off", false, "global", [], "   ", "R", null, now))),
            ("reasonVi over 300 chars", new JsonArray(BuildSwitch("s6", "turn-off", false, "global", [], "R", new string('a', 301), null, now))),
            ("reasonEn with leading space", new JsonArray(BuildSwitch("s6", "turn-off", false, "global", [], " leading", "R", null, now))),
            ("reasonEn with trailing space", new JsonArray(BuildSwitch("s6", "turn-off", false, "global", [], "trailing ", "R", null, now))),
            ("reasonEn with double space", new JsonArray(BuildSwitch("s6", "turn-off", false, "global", [], "two  spaces", "R", null, now))),
            ("reasonEn with tab", new JsonArray(BuildSwitch("s6", "turn-off", false, "global", [], "a\tb", "R", null, now))),
            ("reasonEn with C0 control char", new JsonArray(BuildSwitch("s6", "turn-off", false, "global", [], "bad\u0007text", "R", null, now))),
            ("reasonEn with DEL control char", new JsonArray(BuildSwitch("s6", "turn-off", false, "global", [], "bad\u007ftext", "R", null, now))),
            ("reasonEn with C1 control char", new JsonArray(BuildSwitch("s6", "turn-off", false, "global", [], "bad\u0085text", "R", null, now))),
            ("reasonVi with BiDi override char", new JsonArray(BuildSwitch("s6", "turn-off", false, "global", [], "R", "bad\u202etext", null, now))),
            ("reasonVi with BiDi isolate char", new JsonArray(BuildSwitch("s6", "turn-off", false, "global", [], "R", "bad\u2066text", null, now))),
            ("reasonVi with Arabic letter mark", new JsonArray(BuildSwitch("s6", "turn-off", false, "global", [], "R", "bad\u061ctext", null, now))),
            ("reasonEn with zero-width space", new JsonArray(BuildSwitch("s6", "turn-off", false, "global", [], "bad\u200btext", "R", null, now))),
            ("reasonEn with zero-width non-joiner", new JsonArray(BuildSwitch("s6", "turn-off", false, "global", [], "bad\u200ctext", "R", null, now))),
            ("reasonEn with zero-width joiner", new JsonArray(BuildSwitch("s6", "turn-off", false, "global", [], "bad\u200dtext", "R", null, now))),
            ("reasonEn with word joiner", new JsonArray(BuildSwitch("s6", "turn-off", false, "global", [], "bad\u2060text", "R", null, now))),
            ("reasonVi with zero-width space", new JsonArray(BuildSwitch("s6", "turn-off", false, "global", [], "R", "bad\u200btext", null, now))),
            ("reasonVi with zero-width non-joiner", new JsonArray(BuildSwitch("s6", "turn-off", false, "global", [], "R", "bad\u200ctext", null, now))),
            ("reasonVi with zero-width joiner", new JsonArray(BuildSwitch("s6", "turn-off", false, "global", [], "R", "bad\u200dtext", null, now))),
            ("reasonVi with word joiner", new JsonArray(BuildSwitch("s6", "turn-off", false, "global", [], "R", "bad\u2060text", null, now))),
            ("updatedBy not owner", new JsonArray(BuildSwitch("s6", "turn-off", false, "global", [], "R", "R", null, now, updatedBy: "admin"))),
            ("updatedAt with non-UTC offset", new JsonArray(new JsonObject
            {
                ["season"] = "s6",
                ["mode"] = "turn-off",
                ["emergencyStop"] = false,
                ["scope"] = "global",
                ["machineIds"] = new JsonArray(),
                ["reasonEn"] = "R",
                ["reasonVi"] = "R",
                ["until"] = null,
                ["updatedAt"] = "2026-12-21T05:00:00+07:00",
                ["updatedBy"] = "owner",
            })),
            ("updatedAt with 7 fractional digits", new JsonArray(new JsonObject
            {
                ["season"] = "s6",
                ["mode"] = "turn-off",
                ["emergencyStop"] = false,
                ["scope"] = "global",
                ["machineIds"] = new JsonArray(),
                ["reasonEn"] = "R",
                ["reasonVi"] = "R",
                ["until"] = null,
                ["updatedAt"] = "2026-12-21T05:00:00.0000000Z",
                ["updatedBy"] = "owner",
            })),
            ("updatedAt missing milliseconds", new JsonArray(new JsonObject
            {
                ["season"] = "s6",
                ["mode"] = "turn-off",
                ["emergencyStop"] = false,
                ["scope"] = "global",
                ["machineIds"] = new JsonArray(),
                ["reasonEn"] = "R",
                ["reasonVi"] = "R",
                ["until"] = null,
                ["updatedAt"] = "2026-12-21T05:00:00Z",
                ["updatedBy"] = "owner",
            })),
            ("until with +00:00 instead of Z", new JsonArray(new JsonObject
            {
                ["season"] = "s6",
                ["mode"] = "turn-off",
                ["emergencyStop"] = false,
                ["scope"] = "global",
                ["machineIds"] = new JsonArray(),
                ["reasonEn"] = "R",
                ["reasonVi"] = "R",
                ["until"] = "2026-12-22T05:00:00.000+00:00",
                ["updatedAt"] = FormatUtcIsoMillis(now),
                ["updatedBy"] = "owner",
            })),
            ("until with invalid calendar date", new JsonArray(new JsonObject
            {
                ["season"] = "s6",
                ["mode"] = "turn-off",
                ["emergencyStop"] = false,
                ["scope"] = "global",
                ["machineIds"] = new JsonArray(),
                ["reasonEn"] = "R",
                ["reasonVi"] = "R",
                ["until"] = "2026-02-30T00:00:00.000Z",
                ["updatedAt"] = FormatUtcIsoMillis(now),
                ["updatedBy"] = "owner",
            })),
        };

        foreach (var (label, switches) in cases)
        {
            var envelope = this.BuildSignedEnvelope(now, revision: 2, switches);
            var res = FeaturePolicyVerifier.Verify(
                Encoding.UTF8.GetBytes(envelope.ToJsonString()),
                this._pubKeyPem,
                MachineId,
                now);
            Assert.That(res.IsValid, Is.False, $"Expected rejection for: {label}");
            Assert.That(res.Status, Is.EqualTo(FeaturePolicyStatus.Malformed), $"Unexpected status for: {label}");
        }

        // Bare season IDs must never be mixed into globalDisable, enabledFeatures, or disabledFeatures.
        foreach (var listName in new[] { "globalDisable", "enabledFeatures", "disabledFeatures" })
        {
            foreach (var badId in new[] { "s6", "s9", "arena", "classic", "season:s6" })
            {
                var payloadObj = this.BuildPayloadObject(now, revision: 3, seasonSwitches: null, includeSeasonSwitchesProperty: false);
                payloadObj[listName] = new JsonArray(badId);
                var envelope = this.SignPayloadObject(payloadObj);
                var res = FeaturePolicyVerifier.Verify(
                    Encoding.UTF8.GetBytes(envelope.ToJsonString()),
                    this._pubKeyPem,
                    MachineId,
                    now);
                Assert.That(res.IsValid, Is.False, $"Expected rejection for {listName}: [{badId}]");
                Assert.That(res.Status, Is.EqualTo(FeaturePolicyStatus.Malformed));
            }
        }
    }

    /// <summary>Tampered signature, unsigned envelope, wrong machine, and outer-envelope mismatches are all rejected.</summary>
    [Test]
    public void Verify_TamperedUnsignedWrongMachineAndEnvelopeMismatch_AreRejected()
    {
        var now = new DateTimeOffset(2026, 12, 21, 5, 0, 0, TimeSpan.Zero);
        var switches = new JsonArray(BuildSwitch("s6", "turn-off", false, "global", [], "Safety EN", "An toàn VI", now.AddHours(1), now));
        var valid = this.BuildSignedEnvelope(now, revision: 1, switches);

        // Wrong machine binding.
        var wrongMachine = FeaturePolicyVerifier.Verify(Encoding.UTF8.GetBytes(valid.ToJsonString()), this._pubKeyPem, "DIFFERENTMACHINE", now);
        Assert.That(wrongMachine.Status, Is.EqualTo(FeaturePolicyStatus.MachineMismatch));

        // Unsigned.
        var unsigned = (JsonObject)valid.DeepClone();
        unsigned.Remove("signature");
        Assert.That(
            FeaturePolicyVerifier.Verify(Encoding.UTF8.GetBytes(unsigned.ToJsonString()), this._pubKeyPem, MachineId, now).Status,
            Is.EqualTo(FeaturePolicyStatus.InvalidSignature));

        // Tampered payload bytes.
        var tamperedSig = (JsonObject)valid.DeepClone();
        var rawSig = Convert.FromBase64String(tamperedSig["signature"]!.GetValue<string>());
        rawSig[0] ^= 0xFF;
        tamperedSig["signature"] = Convert.ToBase64String(rawSig);
        Assert.That(
            FeaturePolicyVerifier.Verify(Encoding.UTF8.GetBytes(tamperedSig.ToJsonString()), this._pubKeyPem, MachineId, now).Status,
            Is.EqualTo(FeaturePolicyStatus.InvalidSignature));

        // Outer envelope reason mismatch.
        var mismatchReason = (JsonObject)valid.DeepClone();
        mismatchReason["seasonSwitches"]!.AsArray()[0]!["reasonEn"] = "Tampered outer reason";
        Assert.That(
            FeaturePolicyVerifier.Verify(Encoding.UTF8.GetBytes(mismatchReason.ToJsonString()), this._pubKeyPem, MachineId, now).Status,
            Is.EqualTo(FeaturePolicyStatus.EnvelopeMismatch));

        // Outer envelope omits seasonSwitches while signed payload includes it.
        var mismatchMissing = (JsonObject)valid.DeepClone();
        mismatchMissing.Remove("seasonSwitches");
        Assert.That(
            FeaturePolicyVerifier.Verify(Encoding.UTF8.GetBytes(mismatchMissing.ToJsonString()), this._pubKeyPem, MachineId, now).Status,
            Is.EqualTo(FeaturePolicyStatus.EnvelopeMismatch));

        // Signed payload omits seasonSwitches while outer envelope injects one.
        var olderValid = this.BuildSignedEnvelope(now, revision: 1, seasonSwitches: null, includeSeasonSwitchesProperty: false);
        var injectedOuter = (JsonObject)olderValid.DeepClone();
        injectedOuter["seasonSwitches"] = new JsonArray(BuildSwitch("s6", "emergency-stop", true, "global", [], "Inject", "Chèn", null, now));
        Assert.That(
            FeaturePolicyVerifier.Verify(Encoding.UTF8.GetBytes(injectedOuter.ToJsonString()), this._pubKeyPem, MachineId, now).Status,
            Is.EqualTo(FeaturePolicyStatus.EnvelopeMismatch));

        // Outer envelope has [] while signed payload omitted seasonSwitches.
        var emptyInjectedOuter = (JsonObject)olderValid.DeepClone();
        emptyInjectedOuter["seasonSwitches"] = new JsonArray();
        Assert.That(
            FeaturePolicyVerifier.Verify(Encoding.UTF8.GetBytes(emptyInjectedOuter.ToJsonString()), this._pubKeyPem, MachineId, now).Status,
            Is.EqualTo(FeaturePolicyStatus.EnvelopeMismatch));
    }

    /// <summary>Offline hosts retain verified season switches past the 14-day policy TTL while still honoring local <c>until</c> expiry.</summary>
    [Test]
    public void OfflineHost_ExpiredPolicyRetainsVerifiedSwitchesAndHonorsUntilAndTamperRetention()
    {
        var issued = new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);
        var until = issued.AddDays(20);
        var switches = new JsonArray(BuildSwitch("classic", "turn-off", false, "global", [], "Offline test", "Thử ngoại tuyến", until, issued));
        var envelope = this.BuildSignedEnvelope(issued, revision: 4, switches);

        var applied = SignedFeaturePolicyEvaluator.TryProcessHubResponse(
            new JsonObject { ["featurePolicy"] = envelope },
            MachineId,
            null,
            issued,
            persistedRevision: 0,
            persistedIssuedAtIso: null,
            persistedClockHighWaterIso: null,
            out var acceptedPolicy,
            out _,
            out var acceptedRev,
            out _,
            out _,
            out _,
            overridePublicKeyPem: this._pubKeyPem);
        Assert.That(applied, Is.True);

        // Day 16 (past 14-day policy TTL, before switch until on day 20): switch remains active!
        var day16 = issued.AddDays(16);
        var expiredState = SignedFeaturePolicyEvaluator.EvaluateEffective(
            acceptedPolicy,
            MachineId,
            day16,
            persistedClockHighWaterUtc: issued,
            legacyMachineId: null,
            overridePublicKeyPem: this._pubKeyPem,
            persistedRevision: acceptedRev);
        Assert.That(expiredState.Status, Is.EqualTo(FeaturePolicyStatus.Expired));
        Assert.That(expiredState.EnforceFeatureGates, Is.False, "Expired policy must keep feature gates off.");
        Assert.That(expiredState.GetActiveSeasonSwitch("classic", day16, MachineId), Is.Not.Null);
        Assert.That(expiredState.GetActiveSeasonSwitch("classic", until, MachineId), Is.Null, "Local until expiry must still release the switch.");

        // Tampered replacement arriving via Hub response is ignored and keeps the prior policy intact.
        var tampered = (JsonObject)envelope.DeepClone();
        tampered["revision"] = 99;
        var rejected = SignedFeaturePolicyEvaluator.TryProcessHubResponse(
            new JsonObject { ["featurePolicy"] = tampered },
            MachineId,
            null,
            issued.AddHours(1),
            persistedRevision: acceptedRev,
            persistedIssuedAtIso: issued.ToString("O"),
            persistedClockHighWaterIso: issued.ToString("O"),
            out _,
            out _,
            out _,
            out _,
            out _,
            out _,
            overridePublicKeyPem: this._pubKeyPem);
        Assert.That(rejected, Is.False);

        // Corrupt developer-hub.json retains last verified switches in DeveloperHub.EvaluateFeaturePolicy.
        File.WriteAllText(DeveloperHub.StateFile!, JsonSerializer.Serialize(new
        {
            FeaturePolicy = acceptedPolicy,
            FeaturePolicyRevision = acceptedRev,
            FeaturePolicyClockHighWaterUtc = issued.ToString("O"),
        }));
        var initial = DeveloperHub.EvaluateFeaturePolicy(issued.UtcDateTime, this._pubKeyPem);
        Assert.That(initial.GetActiveSeasonSwitch("classic", issued, MachineId), Is.Not.Null);

        File.WriteAllText(DeveloperHub.StateFile!, "{not valid json");
        var afterCorrupt = DeveloperHub.EvaluateFeaturePolicy(issued.AddHours(2).UtcDateTime, this._pubKeyPem);
        Assert.That(afterCorrupt.Status, Is.EqualTo(FeaturePolicyStatus.Malformed));
        Assert.That(afterCorrupt.GetActiveSeasonSwitch("classic", issued.AddHours(2), MachineId), Is.Not.Null);
    }

    /// <summary>Persists <c>LastVerifiedSeasonSwitches</c> across nulled/omitted <c>FeaturePolicy</c> and cold restarts, and clears them on verified turn-on.</summary>
    [Test]
    public void DeveloperHub_RetainsLastVerifiedSeasonSwitchesAcrossNullPolicyAndColdRestart_AndClearsOnTurnOn()
    {
        var now = new DateTimeOffset(2026, 12, 21, 5, 0, 0, TimeSpan.Zero);
        var envSwitch = this.BuildSignedEnvelope(
            now,
            revision: 1,
            new JsonArray(BuildSwitch("s9", "turn-off", false, "global", [], "Hold S9", "Tạm giữ S9", now.AddHours(4), now)));

        var state = new DeveloperHubState();
        DeveloperHub.ApplyFeaturePolicy(state, new JsonObject { ["featurePolicy"] = envSwitch }, now.UtcDateTime, now, this._pubKeyPem);
        Assert.That(state.LastVerifiedSeasonSwitches, Has.Count.EqualTo(1));
        Assert.That(state.LastVerifiedSeasonSwitches[0].Season, Is.EqualTo("s9"));

        // Persist to disk, simulate FeaturePolicy being removed/nulled in valid JSON.
        var nulledState = new DeveloperHubState
        {
            FeaturePolicy = null,
            FeaturePolicyRevision = state.FeaturePolicyRevision,
            FeaturePolicyClockHighWaterUtc = state.FeaturePolicyClockHighWaterUtc,
            LastVerifiedSeasonSwitches = [.. state.LastVerifiedSeasonSwitches],
        };
        File.WriteAllText(DeveloperHub.StateFile!, JsonSerializer.Serialize(nulledState));

        // First check in-process (cache retained).
        var inProc = DeveloperHub.EvaluateFeaturePolicy(now.AddMinutes(5).UtcDateTime, this._pubKeyPem);
        Assert.That(inProc.GetActiveSeasonSwitch("s9", now.AddMinutes(5), MachineId), Is.Not.Null);

        // Simulate cold restart by resetting in-memory caches completely.
        DeveloperHub.ResetMemoryState();
        DeveloperHub.StateFile = Path.Combine(this._tempDir!, "developer-hub.json");
        DeveloperHub.MachineId = MachineId;
        DeveloperHub.SetTestFeaturePolicyPublicKeyPem(this._pubKeyPem);

        var coldAfterNull = DeveloperHub.EvaluateFeaturePolicy(now.AddMinutes(10).UtcDateTime, this._pubKeyPem);
        Assert.That(coldAfterNull.GetActiveSeasonSwitch("s9", now.AddMinutes(10), MachineId), Is.Not.Null, "Cold restart must retain LastVerifiedSeasonSwitches even when FeaturePolicy is null.");

        // BridgeRuntimeFeaturePolicy also retains persisted LastVerifiedSeasonSwitches on cold restart.
        BridgeRuntimeFeaturePolicy.ClearCachedPoliciesForTests();
        var bridgeEval = BridgeRuntimeFeaturePolicy.EvaluatePersistedPolicy(DeveloperHub.StateFile!, now.AddMinutes(10), MachineId, string.Empty, this._pubKeyPem);
        Assert.That(bridgeEval.GetActiveSeasonSwitch("s9", now.AddMinutes(10), MachineId), Is.Not.Null);

        // Now apply a newer verified policy that turns S9 back ON (empty seasonSwitches).
        var turnOnEnv = this.BuildSignedEnvelope(now.AddMinutes(15), revision: 2, new JsonArray());
        File.WriteAllText(DeveloperHub.StateFile!, JsonSerializer.Serialize(new DeveloperHubState
        {
            FeaturePolicy = (JsonObject)envSwitch.DeepClone(),
            FeaturePolicyRevision = 1,
            FeaturePolicyIssuedAtUtc = now.ToString("O"),
            FeaturePolicyClockHighWaterUtc = now.ToString("O"),
            LastVerifiedSeasonSwitches = [.. state.LastVerifiedSeasonSwitches],
        }));
        DeveloperHub.ChangeState(s => DeveloperHub.ApplyFeaturePolicy(s, new JsonObject { ["featurePolicy"] = turnOnEnv }, now.AddMinutes(15).UtcDateTime, now.AddMinutes(15), this._pubKeyPem));
        var afterTurnOn = DeveloperHub.EvaluateFeaturePolicy(now.AddMinutes(16).UtcDateTime, this._pubKeyPem);
        Assert.That(afterTurnOn.GetActiveSeasonSwitch("s9", now.AddMinutes(16), MachineId), Is.Null, "Verified turn-on must clear LastVerifiedSeasonSwitches.");
    }

    /// <summary>Arena dependency blocks start when Hub switches leave no other season startable, and formats EN/VI banners cleanly.</summary>
    [Test]
    public void ArenaDependencyAndBanners_MatchExpectedRulesAndLocalization()
    {
        var now = new DateTimeOffset(2026, 12, 21, 5, 0, 0, TimeSpan.Zero);
        var onlyS6Off = new EffectiveFeaturePolicyState(
            FeaturePolicyStatus.Valid,
            IsVerified: true,
            EnforceFeatureGates: false,
            GlobalDisable: [],
            EnabledFeatures: [],
            DisabledFeatures: [],
            Revision: 1,
            IssuedAt: now,
            ExpiresAt: now.AddDays(7),
            Message: "ok",
            SeasonSwitches:
            [
                new SeasonSwitchEntry("s6", "turn-off", false, "global", [], "Bug in S6", "Lỗi ở S6", null, now, "owner"),
            ]);

        // S6+S9 enabled without Classic -> turning S6 off leaves S9 startable, so Arena is still allowed.
        var arenaAllowedWithS9Only = SeasonSwitchEvaluator.EvaluateStartBlock(onlyS6Off, "arena", s6Enabled: true, s9Enabled: true, classicEnabled: false, now, MachineId);
        Assert.That(arenaAllowedWithS9Only.Blocked, Is.False);

        // Classic enabled -> turning Classic off leaves Arena without any base season -> Arena blocked by Hub dependency.
        var onlyClassicOff = onlyS6Off with
        {
            SeasonSwitches =
            [
                new SeasonSwitchEntry("classic", "turn-off", false, "global", [], "Bug in Classic", "Lỗi Classic", null, now, "owner"),
            ],
        };
        var arenaBlockedClassic = SeasonSwitchEvaluator.EvaluateStartBlock(onlyClassicOff, "arena", s6Enabled: false, s9Enabled: false, classicEnabled: true, now, MachineId);
        Assert.That(arenaBlockedClassic.Blocked, Is.True);
        Assert.That(arenaBlockedClassic.BlockedByArenaDependency, Is.True);
        Assert.That(arenaBlockedClassic.ReasonKey, Is.EqualTo(SeasonSwitchEvaluator.ArenaDependencyReasonKey));

        // S6 and S9 switched off while Classic stays enabled -> Arena still allowed.
        var s6AndS9Off = onlyS6Off with
        {
            SeasonSwitches =
            [
                new SeasonSwitchEntry("s6", "turn-off", false, "global", [], "Bug in S6", "Lỗi ở S6", null, now, "owner"),
                new SeasonSwitchEntry("s9", "turn-off", false, "global", [], "Bug in S9", "Lỗi ở S9", null, now, "owner"),
            ],
        };
        Assert.That(SeasonSwitchEvaluator.EvaluateStartBlock(s6AndS9Off, "arena", s6Enabled: true, s9Enabled: true, classicEnabled: true, now, MachineId).Blocked, Is.False);

        // Classic, S6, and S9 all off (Classic disabled + S6/S9 switched off, or all three switched off) -> Arena blocked by Hub dependency.
        var arenaBlockedS6AndS9OffNoClassic = SeasonSwitchEvaluator.EvaluateStartBlock(s6AndS9Off, "arena", s6Enabled: true, s9Enabled: true, classicEnabled: false, now, MachineId);
        Assert.That(arenaBlockedS6AndS9OffNoClassic.Blocked, Is.True);
        Assert.That(arenaBlockedS6AndS9OffNoClassic.BlockedByArenaDependency, Is.True);
        Assert.That(arenaBlockedS6AndS9OffNoClassic.ReasonKey, Is.EqualTo(SeasonSwitchEvaluator.ArenaDependencyReasonKey));

        var allBaseSeasonsOff = onlyS6Off with
        {
            SeasonSwitches =
            [
                new SeasonSwitchEntry("classic", "turn-off", false, "global", [], "Bug in Classic", "Lỗi Classic", null, now, "owner"),
                new SeasonSwitchEntry("s6", "turn-off", false, "global", [], "Bug in S6", "Lỗi ở S6", null, now, "owner"),
                new SeasonSwitchEntry("s9", "turn-off", false, "global", [], "Bug in S9", "Lỗi ở S9", null, now, "owner"),
            ],
        };
        var arenaBlockedAllOff = SeasonSwitchEvaluator.EvaluateStartBlock(allBaseSeasonsOff, "arena", s6Enabled: true, s9Enabled: true, classicEnabled: true, now, MachineId);
        Assert.That(arenaBlockedAllOff.Blocked, Is.True);
        Assert.That(arenaBlockedAllOff.BlockedByArenaDependency, Is.True);
        Assert.That(arenaBlockedAllOff.ReasonKey, Is.EqualTo(SeasonSwitchEvaluator.ArenaDependencyReasonKey));

        // Banner variants: still running vs stopped.
        var runningBanner = SeasonSwitchEvaluator.BuildBanners(onlyS6Off, new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "s6" }, now, MachineId).Single();
        Assert.That(runningBanner.StillRunning, Is.True);
        Assert.That(runningBanner.MessageEn, Does.Contain("Season 6.3 turned off by HNMO: Bug in S6"));
        Assert.That(runningBanner.MessageEn, Does.Contain("keeps running until the next stop/restart"));
        Assert.That(runningBanner.MessageVi, Does.Contain("Season 6.3 đã bị HNMO tắt: Lỗi ở S6"));
        Assert.That(runningBanner.MessageVi, Does.Contain("vẫn tiếp tục chạy cho đến lần dừng hoặc khởi động lại tiếp theo"));
        Assert.That(runningBanner.Source, Is.EqualTo("hub"));

        var stoppedBanner = SeasonSwitchEvaluator.BuildBanners(onlyS6Off, new HashSet<string>(StringComparer.OrdinalIgnoreCase), now, MachineId).Single();
        Assert.That(stoppedBanner.StillRunning, Is.False);
        Assert.That(stoppedBanner.MessageEn, Does.Not.Contain("keeps running"));
        Assert.That(stoppedBanner.MessageVi, Does.Not.Contain("vẫn tiếp tục chạy"));
    }

    /// <summary>Verified in-memory season switches win over tampered or downgraded persisted <c>LastVerifiedSeasonSwitches</c> on disk.</summary>
    [Test]
    public void MergeSeasonSwitches_InMemoryVerifiedCache_WinsOverPersistedDiskEntries()
    {
        var now = new DateTimeOffset(2026, 12, 21, 5, 0, 0, TimeSpan.Zero);
        var statePath = DeveloperHub.StateFile!;

        var initialSwitches = new JsonArray(
            BuildSwitch("s6", "emergency-stop", emergencyStop: true, "global", [], "Critical S6 EN", "Lỗi S6 VI", null, now));
        var validEnvelope = this.BuildSignedEnvelope(now, revision: 1, initialSwitches);
        var stateObj = new JsonObject
        {
            ["FeaturePolicy"] = validEnvelope,
            ["FeaturePolicyRevision"] = 1,
            ["FeaturePolicyIssuedAtUtc"] = now.ToString("O"),
            ["FeaturePolicyClockHighWaterUtc"] = now.ToString("O"),
            ["LastVerifiedSeasonSwitches"] = JsonSerializer.SerializeToNode(
                new[] { new SeasonSwitchEntry("s6", "emergency-stop", true, "global", [], "Critical S6 EN", "Lỗi S6 VI", null, now, "owner") }),
        };
        File.WriteAllText(statePath, stateObj.ToJsonString());

        // Populate in-memory verified caches in both BridgeRuntimeFeaturePolicy and DeveloperHub.
        var bridgeInitial = BridgeRuntimeFeaturePolicy.EvaluatePersistedPolicy(statePath, now, MachineId, string.Empty, this._pubKeyPem);
        Assert.That(bridgeInitial.IsVerified, Is.True);
        Assert.That(bridgeInitial.GetActiveSeasonSwitch("s6", now, MachineId)?.EmergencyStop, Is.True);

        var hubInitial = DeveloperHub.EvaluateFeaturePolicy(now.UtcDateTime);
        Assert.That(hubInitial.IsVerified, Is.True);
        Assert.That(hubInitial.GetActiveSeasonSwitch("s6", now, MachineId)?.EmergencyStop, Is.True);

        // Tamper with disk file: invalidate signature AND downgrade LastVerifiedSeasonSwitches for s6 to turn-off.
        var tamperedEnvelope = (JsonObject)validEnvelope.DeepClone();
        tamperedEnvelope["signature"] = Convert.ToBase64String(new byte[64]);
        var downgradedPersisted = JsonSerializer.SerializeToNode(
            new[] { new SeasonSwitchEntry("s6", "turn-off", false, "global", [], "Downgraded", "Hạ cấp", null, now, "owner") });
        var tamperedState = new JsonObject
        {
            ["FeaturePolicy"] = tamperedEnvelope,
            ["FeaturePolicyRevision"] = 1,
            ["FeaturePolicyIssuedAtUtc"] = now.ToString("O"),
            ["FeaturePolicyClockHighWaterUtc"] = now.ToString("O"),
            ["LastVerifiedSeasonSwitches"] = downgradedPersisted,
        };
        File.WriteAllText(statePath, tamperedState.ToJsonString());

        var bridgeAfterTamper = BridgeRuntimeFeaturePolicy.EvaluatePersistedPolicy(statePath, now.AddSeconds(5), MachineId, string.Empty, this._pubKeyPem);
        var bridgeS6 = bridgeAfterTamper.GetActiveSeasonSwitch("s6", now.AddSeconds(5), MachineId);
        Assert.That(bridgeS6, Is.Not.Null);
        Assert.That(bridgeS6!.Mode, Is.EqualTo("emergency-stop"));
        Assert.That(bridgeS6.EmergencyStop, Is.True);

        var hubAfterTamper = DeveloperHub.EvaluateFeaturePolicy(now.AddSeconds(5).UtcDateTime);
        var hubS6 = hubAfterTamper.GetActiveSeasonSwitch("s6", now.AddSeconds(5), MachineId);
        Assert.That(hubS6, Is.Not.Null);
        Assert.That(hubS6!.Mode, Is.EqualTo("emergency-stop"));
        Assert.That(hubS6.EmergencyStop, Is.True);
    }

    private static string FormatUtcIsoMillis(DateTimeOffset value)
        => value.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", System.Globalization.CultureInfo.InvariantCulture);

    private static JsonObject BuildSwitch(
        string season,
        string mode,
        bool emergencyStop,
        string scope,
        string[] machineIds,
        string reasonEn,
        string reasonVi,
        DateTimeOffset? until,
        DateTimeOffset updatedAt,
        string updatedBy = "owner")
    {
        var ids = new JsonArray();
        foreach (var id in machineIds)
        {
            ids.Add(id);
        }

        return new JsonObject
        {
            ["season"] = season,
            ["mode"] = mode,
            ["emergencyStop"] = emergencyStop,
            ["scope"] = scope,
            ["machineIds"] = ids,
            ["reasonEn"] = reasonEn,
            ["reasonVi"] = reasonVi,
            ["until"] = until is { } u ? FormatUtcIsoMillis(u) : null,
            ["updatedAt"] = FormatUtcIsoMillis(updatedAt),
            ["updatedBy"] = updatedBy,
        };
    }

    private JsonObject BuildPayloadObject(
        DateTimeOffset now,
        long revision,
        JsonArray? seasonSwitches,
        bool includeSeasonSwitchesProperty)
    {
        var payload = new JsonObject
        {
            ["version"] = 1,
            ["machine"] = MachineId,
            ["enforceFeatureGates"] = false,
            ["globalDisable"] = new JsonArray(),
            ["enabledFeatures"] = new JsonArray(),
            ["disabledFeatures"] = new JsonArray(),
            ["revision"] = revision,
            ["issuedAt"] = now.ToUniversalTime().ToString("O"),
            ["expiresAt"] = now.AddDays(7).ToUniversalTime().ToString("O"),
        };

        if (includeSeasonSwitchesProperty)
        {
            payload["seasonSwitches"] = seasonSwitches?.DeepClone();
        }

        return payload;
    }

    private JsonObject BuildSignedEnvelope(
        DateTimeOffset now,
        long revision,
        JsonArray? seasonSwitches,
        bool includeSeasonSwitchesProperty = true)
        => this.SignPayloadObject(this.BuildPayloadObject(now, revision, seasonSwitches, includeSeasonSwitchesProperty));

    private JsonObject SignPayloadObject(JsonObject payloadObj)
    {
        var payloadBytes = JsonSerializer.SerializeToUtf8Bytes(payloadObj);
        var prefix = FeaturePolicyVerifier.FeaturePolicyDomainPrefix.ToArray();
        var message = new byte[prefix.Length + payloadBytes.Length];
        Buffer.BlockCopy(prefix, 0, message, 0, prefix.Length);
        Buffer.BlockCopy(payloadBytes, 0, message, prefix.Length, payloadBytes.Length);

        var signer = new Ed25519Signer();
        signer.Init(true, this._privKey);
        signer.BlockUpdate(message, 0, message.Length);
        var sig = signer.GenerateSignature();

        var envelope = (JsonObject)payloadObj.DeepClone();
        envelope["payload"] = Convert.ToBase64String(payloadBytes);
        envelope["signature"] = Convert.ToBase64String(sig);
        return envelope;
    }
}
