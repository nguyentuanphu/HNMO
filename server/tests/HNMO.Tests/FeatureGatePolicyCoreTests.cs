// <copyright file="FeatureGatePolicyCoreTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.IO;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using HNMO.GameLogic;
using HNMO.GameLogic.Administration;
using HNMO.GameLogic.Bots;
using HNMO.GameLogic.CashShop;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.LuckyNumber;
using HNMO.GameLogic.PlugIns.UltimateAutoPlay;
using HNMO.GameLogic.PlugIns.Vip;
using HNMO.Integrity;
using HNMO.Interfaces;
using HNMO.PlugIns;
using HNMO.Security.Core;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;
using Org.BouncyCastle.Crypto.Generators;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Crypto.Signers;
using Org.BouncyCastle.OpenSsl;
using Org.BouncyCastle.Security;
using Org.BouncyCastle.X509;
using BasicModel = HNMO.Persistence.BasicModel;

/// <summary>
/// Unit tests for Side B Layer 1 tamper- and expiry-safe Hub feature policy evaluation,
/// >64 feature capacity, <c>boss-alerts</c> alias normalization, package feature propagation,
/// <see cref="DeveloperHub.FeaturePolicyChanged"/> notifications, <see cref="FeaturePolicyMap"/>,
/// and non-destructive runtime <see cref="PlugInManager"/> policy gating.
/// </summary>
[TestFixture]
[NonParallelizable]
public class FeatureGatePolicyCoreTests
{
    private string? _savedStateFile;
    private string _savedMachineId = string.Empty;
    private string _savedLegacyMachineId = string.Empty;
    private string? _savedHubEnv;
    private string? _tempDir;

    /// <summary>Captures static Hub configuration and creates an isolated temporary state folder.</summary>
    [SetUp]
    public void SetUp()
    {
        this._savedStateFile = DeveloperHub.StateFile;
        this._savedMachineId = DeveloperHub.MachineId;
        this._savedLegacyMachineId = DeveloperHub.LegacyMachineId;
        this._savedHubEnv = Environment.GetEnvironmentVariable(DeveloperHubAddress.EnvironmentVariableName);

        DeveloperHub.ResetMemoryState();
        BridgeRuntimeFeaturePolicy.ClearCachedPoliciesForTests();
        this._tempDir = Path.Combine(Path.GetTempPath(), "hnmo-fg-core-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(this._tempDir);
        DeveloperHub.StateFile = Path.Combine(this._tempDir, "developer-hub.json");
        DeveloperHub.MachineId = "mach-core-policy-tests";
        DeveloperHub.LegacyMachineId = string.Empty;
    }

    /// <summary>Restores static Hub state and deletes temporary test files.</summary>
    [TearDown]
    public void TearDown()
    {
        DeveloperHub.ResetMemoryState();
        BridgeRuntimeFeaturePolicy.ClearCachedPoliciesForTests();
        DeveloperHub.SetTestFeaturePolicyPublicKeyPem(null);
        DeveloperHub.StateFile = this._savedStateFile;
        DeveloperHub.MachineId = this._savedMachineId;
        DeveloperHub.LegacyMachineId = this._savedLegacyMachineId;
        Environment.SetEnvironmentVariable(DeveloperHubAddress.EnvironmentVariableName, this._savedHubEnv);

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

    /// <summary>Verifies unlinked hosts (<c>Missing</c> with revision 0) and <c>HNMO_DEVELOPER_HUB=off</c> keep free features enabled.</summary>
    [Test]
    public void EvaluateEffective_NeverLinkedOrHubOff_AllowsFreeFeatures()
    {
        Environment.SetEnvironmentVariable(DeveloperHubAddress.EnvironmentVariableName, "off");
        Assert.That(DeveloperHub.Url, Is.Empty);

        var now = new DateTimeOffset(2026, 7, 1, 12, 0, 0, TimeSpan.Zero);
        var eval = SignedFeaturePolicyEvaluator.EvaluateEffective(
            policyNode: null,
            machineId: DeveloperHub.MachineId,
            nowUtc: now,
            persistedClockHighWaterUtc: null,
            legacyMachineId: null,
            overridePublicKeyPem: null,
            persistedRevision: 0);

        Assert.That(eval.Status, Is.EqualTo(FeaturePolicyStatus.Missing));
        Assert.That(eval.IsVerified, Is.False);
        Assert.That(eval.EnforceFeatureGates, Is.False);
        Assert.That(eval.IsFeatureAllowed("scale-bots:ai-bots"), Is.True);
        Assert.That(eval.IsFeatureAllowed("payments-vip:vip"), Is.True);
        Assert.That(eval.IsFeatureAllowed("whitelabel-classic:classic"), Is.True);

        var hubEval = DeveloperHub.EvaluateFeaturePolicy(now.UtcDateTime);
        Assert.That(hubEval.Status, Is.EqualTo(FeaturePolicyStatus.Missing));
        Assert.That(hubEval.EnforceFeatureGates, Is.False);
        Assert.That(DeveloperHub.IsFeatureAllowed("scale-bots:ai-bots", now.UtcDateTime), Is.True);
    }

    /// <summary>
    /// Verifies expired (>14d offline) policies with valid Ed25519 signature and matching machine ID
    /// preserve explicit verified Hub kill-switches while keeping <c>EnforceFeatureGates = false</c>
    /// so non-killed features, realms, and <c>/offlevel</c> stay enabled.
    /// </summary>
    [Test]
    public void EvaluateEffective_ExpiredVerifiedPolicy_PreservesKillsAndGateMode()
    {
        var (priv, pubPem) = CreateEd25519KeyPair();
        var machineId = "mach-expired-check";
        var issued = new DateTimeOffset(2026, 7, 1, 12, 0, 0, TimeSpan.Zero);
        var expires = issued.AddDays(14);
        var afterExpiry = issued.AddDays(25);

        // Case 1: free-mode (enforceFeatureGates = false) with kills on scale-bots + payments-vip:escrow.
        var freeNode = JsonNode.Parse(SignFeaturePolicy(
            priv,
            machineId,
            revision: 4,
            issuedAt: issued,
            expiresAt: expires,
            enforceFeatureGates: false,
            globalDisable: ["scale-bots"],
            enabledFeatures: ["payments-vip:bank-topups"],
            disabledFeatures: ["payments-vip:escrow"]));

        var expiredFree = SignedFeaturePolicyEvaluator.EvaluateEffective(
            freeNode,
            machineId,
            afterExpiry,
            persistedClockHighWaterUtc: null,
            legacyMachineId: null,
            overridePublicKeyPem: pubPem,
            persistedRevision: 4);

        Assert.That(expiredFree.Status, Is.EqualTo(FeaturePolicyStatus.Expired));
        Assert.That(expiredFree.IsVerified, Is.False);
        Assert.That(expiredFree.EnforceFeatureGates, Is.False);
        Assert.That(expiredFree.IsFeatureAllowed("scale-bots:ai-bots"), Is.False, "Expired policy must keep globalDisable kills blocked.");
        Assert.That(expiredFree.IsFeatureAllowed("payments-vip:escrow"), Is.False, "Expired policy must keep disabledFeatures kills blocked.");
        Assert.That(expiredFree.IsFeatureAllowed("payments-vip:bank-topups"), Is.True, "Unkilled free features remain allowed.");

        // Case 2: gated-mode (enforceFeatureGates = true) expires commercial gating (EnforceFeatureGates=false) while keeping explicit verified kills.
        var gatedNode = JsonNode.Parse(SignFeaturePolicy(
            priv,
            machineId,
            revision: 5,
            issuedAt: issued,
            expiresAt: expires,
            enforceFeatureGates: true,
            globalDisable: ["scale-bots"],
            enabledFeatures: ["payments-vip:bank-topups", "payments-vip:vip"],
            disabledFeatures: ["payments-vip:vip"]));

        var expiredGated = SignedFeaturePolicyEvaluator.EvaluateEffective(
            gatedNode,
            machineId,
            afterExpiry,
            persistedClockHighWaterUtc: null,
            legacyMachineId: null,
            overridePublicKeyPem: pubPem,
            persistedRevision: 5);

        Assert.That(expiredGated.Status, Is.EqualTo(FeaturePolicyStatus.Expired));
        Assert.That(expiredGated.IsVerified, Is.False);
        Assert.That(expiredGated.EnforceFeatureGates, Is.False, "Expired policies must never keep EnforceFeatureGates enabled.");
        Assert.That(expiredGated.EnabledFeatures, Is.Empty, "Expired gated policy must clear unlocked commercial grants.");
        Assert.That(expiredGated.IsFeatureAllowed("scale-bots:ai-bots"), Is.False);
        Assert.That(expiredGated.IsFeatureAllowed("payments-vip:vip"), Is.False);
        Assert.That(expiredGated.IsFeatureAllowed("payments-vip:bank-topups"), Is.True);
        Assert.That(expiredGated.IsFeatureAllowed("whitelabel-classic:classic"), Is.True);
        Assert.That(expiredGated.IsFeatureAllowed("ultimate-autoplay:offlevel"), Is.True);

        // Case 3: expired policy older than persistedRevision is rejected as stale revision, retains only verified kills, and never turns gating on.
        var expiredLowerRev = SignedFeaturePolicyEvaluator.EvaluateEffective(
            freeNode,
            machineId,
            afterExpiry,
            persistedClockHighWaterUtc: null,
            legacyMachineId: null,
            overridePublicKeyPem: pubPem,
            persistedRevision: 9,
            lastVerifiedGlobalDisable: ["enterprise-security"],
            lastVerifiedDisabledFeatures: ["studio-content:arena"]);

        Assert.That(expiredLowerRev.Status, Is.EqualTo(FeaturePolicyStatus.StaleRevision));
        Assert.That(expiredLowerRev.EnforceFeatureGates, Is.False);
        Assert.That(expiredLowerRev.EnabledFeatures, Is.Empty);
        Assert.That(expiredLowerRev.IsFeatureAllowed("enterprise-security:anti-cheat"), Is.False);
        Assert.That(expiredLowerRev.IsFeatureAllowed("studio-content:arena"), Is.False);
        Assert.That(expiredLowerRev.IsFeatureAllowed("payments-vip:bank-topups"), Is.True);
        Assert.That(expiredLowerRev.IsFeatureAllowed("whitelabel-classic:classic"), Is.True);
        Assert.That(expiredLowerRev.IsFeatureAllowed("ultimate-autoplay:offlevel"), Is.True);
    }

    /// <summary>
    /// Verifies tampering, envelope mismatch, machine mismatch, clock rollback, stale revision,
    /// stripped <c>featurePolicy</c>, and corrupt <c>developer-hub.json</c> retain last-verified
    /// kill-switches while keeping <c>EnforceFeatureGates = false</c>.
    /// </summary>
    [Test]
    public void EvaluateEffective_TamperAndRollback_RetainLastVerifiedKillsAndCloseCommercialGates()
    {
        var (priv, pubPem) = CreateEd25519KeyPair();
        var machineId = DeveloperHub.MachineId;
        var now = new DateTimeOffset(2026, 7, 1, 12, 0, 0, TimeSpan.Zero);
        IReadOnlyList<string> cachedGlobalKills = ["enterprise-security"];
        IReadOnlyList<string> cachedDisabled = ["payments-vip:market"];

        var validBytes = SignFeaturePolicy(
            priv,
            machineId,
            revision: 7,
            issuedAt: now.AddMinutes(-5),
            expiresAt: now.AddDays(13),
            enforceFeatureGates: false,
            globalDisable: cachedGlobalKills,
            enabledFeatures: ["payments-vip:bank-topups"],
            disabledFeatures: cachedDisabled);

        static void AssertRetainedKillsWithFailOpenGates(EffectiveFeaturePolicyState state, FeaturePolicyStatus expectedStatus)
        {
            Assert.That(state.Status, Is.EqualTo(expectedStatus));
            Assert.That(state.IsVerified, Is.False);
            Assert.That(state.EnforceFeatureGates, Is.False);
            Assert.That(state.EnabledFeatures, Is.Empty);
            Assert.That(state.IsFeatureAllowed("enterprise-security:anti-cheat"), Is.False);
            Assert.That(state.IsFeatureAllowed("payments-vip:market"), Is.False);
            Assert.That(state.IsFeatureAllowed("payments-vip:bank-topups"), Is.True);
            Assert.That(state.IsFeatureAllowed("whitelabel-classic:classic"), Is.True);
            Assert.That(state.IsFeatureAllowed("ultimate-autoplay:offlevel"), Is.True);
        }

        // 1. InvalidSignature
        var badSigNode = JsonNode.Parse(validBytes)!.AsObject();
        badSigNode["signature"] = Convert.ToBase64String(new byte[64]);
        AssertRetainedKillsWithFailOpenGates(
            SignedFeaturePolicyEvaluator.EvaluateEffective(badSigNode, machineId, now, null, null, pubPem, 7, cachedGlobalKills, cachedDisabled),
            FeaturePolicyStatus.InvalidSignature);

        // 2. EnvelopeMismatch (outer globalDisable altered without touching payload/signature)
        var envelopeTamperNode = JsonNode.Parse(validBytes)!.AsObject();
        envelopeTamperNode["globalDisable"] = new JsonArray();
        AssertRetainedKillsWithFailOpenGates(
            SignedFeaturePolicyEvaluator.EvaluateEffective(envelopeTamperNode, machineId, now, null, null, pubPem, 7, cachedGlobalKills, cachedDisabled),
            FeaturePolicyStatus.EnvelopeMismatch);

        // 3. MachineMismatch
        AssertRetainedKillsWithFailOpenGates(
            SignedFeaturePolicyEvaluator.EvaluateEffective(JsonNode.Parse(validBytes), "other-machine", now, null, null, pubPem, 7, cachedGlobalKills, cachedDisabled),
            FeaturePolicyStatus.MachineMismatch);

        // 4. Malformed node
        AssertRetainedKillsWithFailOpenGates(
            SignedFeaturePolicyEvaluator.EvaluateEffective(JsonValue.Create("corrupted-string"), machineId, now, null, null, pubPem, 7, cachedGlobalKills, cachedDisabled),
            FeaturePolicyStatus.Malformed);

        // 5. ClockRollback
        AssertRetainedKillsWithFailOpenGates(
            SignedFeaturePolicyEvaluator.EvaluateEffective(JsonNode.Parse(validBytes), machineId, now, now.AddHours(1), null, pubPem, 7, cachedGlobalKills, cachedDisabled),
            FeaturePolicyStatus.ClockRollback);

        // 6. StaleRevision
        AssertRetainedKillsWithFailOpenGates(
            SignedFeaturePolicyEvaluator.EvaluateEffective(JsonNode.Parse(validBytes), machineId, now, null, null, pubPem, 10, cachedGlobalKills, cachedDisabled),
            FeaturePolicyStatus.StaleRevision);

        // 7. Stripped featurePolicy with persistedRevision > 0
        AssertRetainedKillsWithFailOpenGates(
            SignedFeaturePolicyEvaluator.EvaluateEffective(null, machineId, now, null, null, pubPem, 7, cachedGlobalKills, cachedDisabled),
            FeaturePolicyStatus.Missing);

        // 8. Corrupt developer-hub.json on disk after Hub synced verified kill-switches
        DeveloperHub.SetTestFeaturePolicyPublicKeyPem(pubPem);
        var hubNow = DateTimeOffset.UtcNow;
        var liveBytes = SignFeaturePolicy(
            priv,
            machineId,
            revision: 8,
            issuedAt: hubNow.AddMinutes(-5),
            expiresAt: hubNow.AddDays(13),
            enforceFeatureGates: false,
            globalDisable: cachedGlobalKills,
            enabledFeatures: ["payments-vip:bank-topups"],
            disabledFeatures: cachedDisabled);
        DeveloperHub.RememberFolderLimits(new JsonObject { ["featurePolicy"] = JsonNode.Parse(liveBytes) }, hubNow.UtcDateTime, hubNow);
        Assert.That(DeveloperHub.EvaluateFeaturePolicy(hubNow.UtcDateTime).IsVerified, Is.True);

        File.WriteAllText(DeveloperHub.StateFile!, "{corrupted-json");
        var corruptEval = DeveloperHub.EvaluateFeaturePolicy(hubNow.UtcDateTime);
        AssertRetainedKillsWithFailOpenGates(corruptEval, FeaturePolicyStatus.Malformed);
    }

    /// <summary>
    /// Verifies corrupt <c>developer-hub.json</c> on an unlinked host, machine-id mismatch, and expired policies
    /// with <c>enforceFeatureGates=true</c> always keep <c>EnforceFeatureGates=false</c>, all 4 realms (including Classic)
    /// open, and <c>/offlevel</c> allowed.
    /// </summary>
    [Test]
    public void CorruptUnlinked_MachineMismatch_AndExpiredGatedPolicy_KeepAll4RealmsAndOffLevelAllowed()
    {
        var (priv, pubPem) = CreateEd25519KeyPair();
        DeveloperHub.SetTestFeaturePolicyPublicKeyPem(pubPem);
        var now = DateTimeOffset.UtcNow;
        var allRealms = new[] { "s6", "s9", "classic", "arena" };

        void AssertAllRealmsAndOffLevelOpen(string scenario, FeaturePolicyStatus expectedStatus, DateTimeOffset evalTime)
        {
            var hubState = DeveloperHub.EvaluateFeaturePolicy(evalTime.UtcDateTime);
            Assert.That(hubState.Status, Is.EqualTo(expectedStatus), scenario);
            Assert.That(hubState.IsVerified, Is.False, scenario);
            Assert.That(hubState.EnforceFeatureGates, Is.False, scenario);
            Assert.That(hubState.GlobalDisable, Is.Empty, scenario);
            Assert.That(hubState.DisabledFeatures, Is.Empty, scenario);

            var gate = new HubFeatureGate(_ => DeveloperHub.EvaluateFeaturePolicy(evalTime.UtcDateTime), () => null, subscribeToDeveloperHub: false);
            foreach (var realm in allRealms)
            {
                Assert.That(gate.IsRealmAllowed(realm, evalTime.UtcDateTime), Is.True, $"{scenario}: {realm} must stay allowed.");
                Assert.That(
                    BridgeRuntimeFeaturePolicy.IsRealmAllowed(realm, this._tempDir, evalTime, DeveloperHub.MachineId, string.Empty, pubPem),
                    Is.True,
                    $"{scenario}: bridge {realm} must stay allowed.");
            }

            Assert.That(gate.IsFeatureAllowed("ultimate-autoplay:offlevel", evalTime.UtcDateTime), Is.True, $"{scenario}: /offlevel must stay allowed.");
        }

        // (a) Corrupt developer-hub.json on an unlinked host.
        File.WriteAllText(DeveloperHub.StateFile!, "{corrupt-unlinked-json");
        AssertAllRealmsAndOffLevelOpen("CorruptUnlinked", FeaturePolicyStatus.Malformed, now);

        // (b) Machine-id mismatch (even when mismatched envelope asserts enforceFeatureGates=true and kills Classic + offlevel).
        DeveloperHub.ResetMemoryState();
        DeveloperHub.SetTestFeaturePolicyPublicKeyPem(pubPem);
        var otherMachineBytes = SignFeaturePolicy(
            priv,
            "mach-completely-different",
            revision: 3,
            issuedAt: now.AddMinutes(-5),
            expiresAt: now.AddDays(13),
            enforceFeatureGates: true,
            globalDisable: ["whitelabel-classic", "ultimate-autoplay"],
            enabledFeatures: ["payments-vip:vip"],
            disabledFeatures: ["whitelabel-classic:classic", "ultimate-autoplay:offlevel"]);
        File.WriteAllText(
            DeveloperHub.StateFile!,
            new JsonObject
            {
                ["FeaturePolicy"] = JsonNode.Parse(otherMachineBytes),
                ["FeaturePolicyRevision"] = 3,
            }.ToJsonString());
        AssertAllRealmsAndOffLevelOpen("MachineMismatch", FeaturePolicyStatus.MachineMismatch, now);

        var directMismatch = SignedFeaturePolicyEvaluator.EvaluateEffective(
            JsonNode.Parse(otherMachineBytes),
            DeveloperHub.MachineId,
            now,
            overridePublicKeyPem: pubPem);
        Assert.That(directMismatch.Status, Is.EqualTo(FeaturePolicyStatus.MachineMismatch));
        Assert.That(directMismatch.EnforceFeatureGates, Is.False);
        Assert.That(directMismatch.IsFeatureAllowed("whitelabel-classic:classic"), Is.True);
        Assert.That(directMismatch.IsFeatureAllowed("ultimate-autoplay:offlevel"), Is.True);

        // (c) Expired policy with enforceFeatureGates=true and enabledFeatures excluding Classic and offlevel.
        DeveloperHub.ResetMemoryState();
        DeveloperHub.SetTestFeaturePolicyPublicKeyPem(pubPem);
        File.Delete(DeveloperHub.StateFile!);
        var issued = now.AddDays(-16);
        var expires = now.AddDays(-2);
        var expiredGatedBytes = SignFeaturePolicy(
            priv,
            DeveloperHub.MachineId,
            revision: 4,
            issuedAt: issued,
            expiresAt: expires,
            enforceFeatureGates: true,
            enabledFeatures: ["payments-vip:vip"]);
        DeveloperHub.RememberFolderLimits(new JsonObject { ["featurePolicy"] = JsonNode.Parse(expiredGatedBytes) }, issued.UtcDateTime, issued);
        AssertAllRealmsAndOffLevelOpen("ExpiredGated", FeaturePolicyStatus.Expired, now);
    }

    /// <summary>Verifies >64 feature IDs are verified without truncation and <c>boss-alerts</c> aliases to <c>boss-focus</c>.</summary>
    [Test]
    public void FeaturePolicyVerifier_SupportsOver64Features_AndNormalizesBossAlertsAlias()
    {
        var (priv, pubPem) = CreateEd25519KeyPair();
        var machineId = "mach-cap-256";
        var now = new DateTimeOffset(2026, 7, 1, 12, 0, 0, TimeSpan.Zero);

        var manyEnabled = Enumerable.Range(0, 120)
            .Select(i => $"custom:feature-{i:000}")
            .ToArray();
        var policyBytes = SignFeaturePolicy(
            priv,
            machineId,
            revision: 1,
            issuedAt: now.AddMinutes(-2),
            expiresAt: now.AddDays(13),
            enforceFeatureGates: true,
            globalDisable: [],
            enabledFeatures: manyEnabled,
            disabledFeatures: ["ultimate-autoplay:boss-alerts"]);

        var eval = SignedFeaturePolicyEvaluator.EvaluateEffective(
            JsonNode.Parse(policyBytes),
            machineId,
            now,
            overridePublicKeyPem: pubPem);

        Assert.That(SecurityLicenseParser.MaxFeatureCount, Is.EqualTo(256));
        Assert.That(SecurityLicenseParser.NormalizeFeatureId("ultimate-autoplay:boss-alerts"), Is.EqualTo("ultimate-autoplay:boss-focus"));
        Assert.That(SecurityLicenseParser.NormalizeFeatureId("  ULTIMATE-AUTOPLAY:BOSS-ALERTS  "), Is.EqualTo("ultimate-autoplay:boss-focus"));

        Assert.That(eval.IsVerified, Is.True);
        Assert.That(eval.EnabledFeatures.Count, Is.EqualTo(120), "Features beyond index 64 must not be truncated.");
        Assert.That(eval.IsFeatureAllowed("custom:feature-000"), Is.True);
        Assert.That(eval.IsFeatureAllowed("custom:feature-064"), Is.True);
        Assert.That(eval.IsFeatureAllowed("custom:feature-119"), Is.True);
        Assert.That(eval.IsFeatureAllowed("ultimate-autoplay:boss-focus"), Is.False);
        Assert.That(eval.IsFeatureAllowed("ultimate-autoplay:boss-alerts"), Is.False);
        Assert.That(eval.DisabledFeatures, Does.Contain("ultimate-autoplay:boss-focus"));

        var globalAliasPolicy = SignFeaturePolicy(
            priv,
            machineId,
            revision: 2,
            issuedAt: now.AddMinutes(-1),
            expiresAt: now.AddDays(13),
            enforceFeatureGates: false,
            globalDisable: ["ultimate-autoplay:boss-alerts"],
            enabledFeatures: ["ultimate-autoplay:boss-focus"],
            disabledFeatures: []);
        var evalAliasGlobal = SignedFeaturePolicyEvaluator.EvaluateEffective(
            JsonNode.Parse(globalAliasPolicy),
            machineId,
            now,
            overridePublicKeyPem: pubPem);
        Assert.That(evalAliasGlobal.IsFeatureAllowed("ultimate-autoplay:boss-focus"), Is.False);
        Assert.That(evalAliasGlobal.IsFeatureAllowed("ultimate-autoplay:boss-alerts"), Is.False);
    }

    /// <summary>Verifies <see cref="DeveloperHub.GetPackagesAsync"/> preserves package <c>features</c> >64 and normalizes aliases.</summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task DeveloperHub_GetPackagesAsync_PreservesPackageFeatures_Over64AndAliasesAsync()
    {
        Environment.SetEnvironmentVariable(DeveloperHubAddress.EnvironmentVariableName, "https://hub.example.test");
        var features80 = Enumerable.Range(0, 79).Select(i => $"custom:pkg-{i:000}").Append("ultimate-autoplay:boss-alerts").ToArray();
        var payload = JsonSerializer.Serialize(new
        {
            packages = new object[]
            {
                new
                {
                    id = "addon-bundle",
                    kind = "addon",
                    addon = "feature",
                    name = new { en = "Feature Bundle", vi = "Goi tinh nang" },
                    description = new { en = "80 features", vi = "80 tinh nang" },
                    seasons = new[] { "s6" },
                    prices = new { usd = 1000 },
                    order = 1,
                    features = features80,
                },
                new
                {
                    id = "bots-pack",
                    kind = "addon",
                    addon = "feature:scale-bots",
                    name = new { en = "Bots", vi = "Bots" },
                    description = new { en = "Bots", vi = "Bots" },
                    seasons = new[] { "s6" },
                    prices = new { usd = 500 },
                    order = 2,
                    features = Array.Empty<string>(),
                },
            },
            providers = new { stripe = true, payos = false, bank = true },
        });

        using var client = new HttpClient(new StubJsonHttpMessageHandler(payload));
        var now = new DateTime(2026, 7, 1, 12, 0, 0, DateTimeKind.Utc);
        var catalogue = await DeveloperHub.GetPackagesAsync(force: true, nowUtc: now, client: client).ConfigureAwait(false);

        Assert.That(catalogue.Ok, Is.True);
        Assert.That(catalogue.Packages.Count, Is.EqualTo(2));

        var bundle = catalogue.Packages.Single(p => p.Id == "addon-bundle");
        Assert.That(bundle.Features, Is.Not.Null);
        Assert.That(bundle.Features!.Count, Is.EqualTo(80));
        Assert.That(bundle.Features, Does.Contain("custom:pkg-078"));
        Assert.That(bundle.Features, Does.Contain("ultimate-autoplay:boss-focus"));
        Assert.That(bundle.Features, Does.Not.Contain("ultimate-autoplay:boss-alerts"));

        var botsPack = catalogue.Packages.Single(p => p.Id == "bots-pack");
        Assert.That(botsPack.Features, Is.EqualTo(new[] { "scale-bots" }));
    }

    /// <summary>Verifies <see cref="DeveloperHub.FeaturePolicyChanged"/> fires outside state locks only on verified policy changes.</summary>
    [Test]
    public void DeveloperHub_FeaturePolicyChanged_FiresOutsideLockOnlyOnVerifiedChange()
    {
        var (priv, pubPem) = CreateEd25519KeyPair();
        DeveloperHub.SetTestFeaturePolicyPublicKeyPem(pubPem);
        var now = DateTimeOffset.UtcNow;

        var events = new List<EffectiveFeaturePolicyState>();
        DeveloperHubState? readInsideHandler = null;
        void OnChanged(object? sender, EffectiveFeaturePolicyState state)
        {
            events.Add(state);
            // Calling ReadState() inside the handler succeeds immediately only if internal StateLock was released.
            readInsideHandler = DeveloperHub.ReadState();
        }

        DeveloperHub.FeaturePolicyChanged += OnChanged;
        try
        {
            var policyRev1 = SignFeaturePolicy(
                priv,
                DeveloperHub.MachineId,
                revision: 1,
                issuedAt: now.AddMinutes(-5),
                expiresAt: now.AddDays(13),
                enforceFeatureGates: false,
                globalDisable: ["scale-bots"],
                enabledFeatures: [],
                disabledFeatures: ["payments-vip:escrow"]);

            DeveloperHub.RememberFolderLimits(new JsonObject { ["featurePolicy"] = JsonNode.Parse(policyRev1) }, now.UtcDateTime, now);

            Assert.That(events.Count, Is.EqualTo(1));
            Assert.That(events[0].Revision, Is.EqualTo(1));
            Assert.That(events[0].IsFeatureAllowed("scale-bots:ai-bots"), Is.False);
            Assert.That(events[0].IsFeatureAllowed("payments-vip:escrow"), Is.False);
            Assert.That(readInsideHandler, Is.Not.Null);
            Assert.That(readInsideHandler!.LastVerifiedGlobalDisable, Is.EqualTo(new[] { "scale-bots" }));
            Assert.That(readInsideHandler.LastVerifiedDisabledFeatures, Is.EqualTo(new[] { "payments-vip:escrow" }));

            // Tampered signature must NOT raise FeaturePolicyChanged or overwrite rev 1 kills.
            var tamperedNode = JsonNode.Parse(policyRev1)!.AsObject();
            tamperedNode["revision"] = 2;
            tamperedNode["signature"] = Convert.ToBase64String(new byte[64]);
            DeveloperHub.RememberFolderLimits(new JsonObject { ["featurePolicy"] = tamperedNode }, now.UtcDateTime, now);

            Assert.That(events.Count, Is.EqualTo(1));
            Assert.That(DeveloperHub.ReadState().FeaturePolicyRevision, Is.EqualTo(1));
        }
        finally
        {
            DeveloperHub.FeaturePolicyChanged -= OnChanged;
        }
    }

    /// <summary>
    /// Verifies <see cref="PlugInManager"/> + <see cref="FeaturePolicyMap.BindToDeveloperHub"/> block killed plugins
    /// without mutating persisted <c>PlugInConfiguration.IsActive</c>, reconcile live on
    /// <see cref="DeveloperHub.FeaturePolicyChanged"/>, and never auto-enable admin-disabled plugins when un-killed.
    /// </summary>
    [Test]
    public void PlugInManager_And_FeaturePolicyMap_GateRuntimeWithoutMutatingDbIsActive()
    {
        var (priv, pubPem) = CreateEd25519KeyPair();
        DeveloperHub.SetTestFeaturePolicyPublicKeyPem(pubPem);
        var now = DateTimeOffset.UtcNow;

        // Revision 1: kill payments-vip:vip upfront.
        DeveloperHub.RememberFolderLimits(
            new JsonObject
            {
                ["featurePolicy"] = JsonNode.Parse(SignFeaturePolicy(
                    priv,
                    DeveloperHub.MachineId,
                    revision: 1,
                    issuedAt: now.AddMinutes(-5),
                    expiresAt: now.AddDays(13),
                    enforceFeatureGates: false,
                    globalDisable: [],
                    enabledFeatures: [],
                    disabledFeatures: ["payments-vip:vip"])),
            },
            now.UtcDateTime,
            now);

        var vipConfig = new BasicModel.PlugInConfiguration { TypeId = typeof(VipPlugIn).GUID, IsActive = true };
        var botConfig = new BasicModel.PlugInConfiguration { TypeId = typeof(BotFeaturePlugIn).GUID, IsActive = true };
        var autoPlayConfig = new BasicModel.PlugInConfiguration { TypeId = typeof(UltimateAutoPlayPlugIn).GUID, IsActive = true };
        var gameNameConfig = new BasicModel.PlugInConfiguration { TypeId = typeof(GameNamePlugIn).GUID, IsActive = true };
        var luckyConfig = new BasicModel.PlugInConfiguration { TypeId = typeof(LuckyNumberPlugIn).GUID, IsActive = false };

        var manager = new PlugInManager(null, NullLoggerFactory.Instance, serviceProvider: null, customConfigReferenceHandler: null, isPlugInAllowed: null);
        using var binding = FeaturePolicyMap.BindToDeveloperHub(manager);
        manager.DiscoverAndRegisterPlugIns(typeof(VipPlugIn).Assembly);
        manager.ReadConfigurations([vipConfig, botConfig, autoPlayConfig, gameNameConfig, luckyConfig]);

        Assert.That(manager.IsPlugInActive(typeof(VipPlugIn)), Is.False, "Killed plugin must not activate at runtime.");
        Assert.That(vipConfig.IsActive, Is.True, "Runtime policy kill must NEVER mutate persisted PlugInConfiguration.IsActive.");
        Assert.That(manager.IsPlugInActive(typeof(BotFeaturePlugIn)), Is.True);
        Assert.That(manager.IsPlugInActive(typeof(UltimateAutoPlayPlugIn)), Is.True);
        Assert.That(manager.IsPlugInActive(typeof(GameNamePlugIn)), Is.True);
        Assert.That(manager.IsPlugInActive(typeof(LuckyNumberPlugIn)), Is.False);

        // Admin toggling BotFeaturePlugIn off/on while permitted works normally.
        botConfig.IsActive = false;
        Assert.That(manager.IsPlugInActive(typeof(BotFeaturePlugIn)), Is.False);
        botConfig.IsActive = true;
        Assert.That(manager.IsPlugInActive(typeof(BotFeaturePlugIn)), Is.True);

        // Admin trying to re-activate a Hub-killed plugin leaves DB IsActive=true while staying inactive at runtime.
        vipConfig.IsActive = false;
        vipConfig.IsActive = true;
        Assert.That(manager.IsPlugInActive(typeof(VipPlugIn)), Is.False);
        Assert.That(vipConfig.IsActive, Is.True);

        // Live kill of scale-bots via revision 2 deactivates BotFeaturePlugIn automatically without changing DB IsActive.
        var deactivated = new List<Type>();
        var activated = new List<Type>();
        manager.PlugInDeactivated += (_, args) => deactivated.Add(args.PlugInType);
        manager.PlugInActivated += (_, args) => activated.Add(args.PlugInType);

        DeveloperHub.RememberFolderLimits(
            new JsonObject
            {
                ["featurePolicy"] = JsonNode.Parse(SignFeaturePolicy(
                    priv,
                    DeveloperHub.MachineId,
                    revision: 2,
                    issuedAt: now.AddMinutes(-3),
                    expiresAt: now.AddDays(13),
                    enforceFeatureGates: false,
                    globalDisable: ["scale-bots"],
                    enabledFeatures: [],
                    disabledFeatures: ["payments-vip:vip"])),
            },
            now.UtcDateTime,
            now);

        Assert.That(manager.IsPlugInActive(typeof(BotFeaturePlugIn)), Is.False);
        Assert.That(botConfig.IsActive, Is.True);
        Assert.That(deactivated, Does.Contain(typeof(BotFeaturePlugIn)));

        // Revision 3 lifts kills -> VipPlugIn & BotFeaturePlugIn reactivate, LuckyNumberPlugIn stays inactive (IsActive=false).
        activated.Clear();
        DeveloperHub.RememberFolderLimits(
            new JsonObject
            {
                ["featurePolicy"] = JsonNode.Parse(SignFeaturePolicy(
                    priv,
                    DeveloperHub.MachineId,
                    revision: 3,
                    issuedAt: now.AddMinutes(-1),
                    expiresAt: now.AddDays(13),
                    enforceFeatureGates: false,
                    globalDisable: [],
                    enabledFeatures: [],
                    disabledFeatures: [])),
            },
            now.UtcDateTime,
            now);

        Assert.That(manager.IsPlugInActive(typeof(VipPlugIn)), Is.True);
        Assert.That(manager.IsPlugInActive(typeof(BotFeaturePlugIn)), Is.True);
        Assert.That(manager.IsPlugInActive(typeof(LuckyNumberPlugIn)), Is.False, "Admin-disabled plugin must stay off after Hub un-kill.");
        Assert.That(activated, Does.Contain(typeof(VipPlugIn)));
        Assert.That(activated, Does.Contain(typeof(BotFeaturePlugIn)));
    }

    /// <summary>Verifies <see cref="FeaturePolicyMap"/> exposes all 7 Hub groups, 47 sub-features, and valid plugin GUIDs.</summary>
    [Test]
    public void FeaturePolicyMap_CoversAllGroupsSubFeaturesAndRealPlugInGuids()
    {
        Assert.That(FeaturePolicyMap.AllGroupIds, Is.EqualTo(new[]
        {
            "payments-vip",
            "ultimate-autoplay",
            "studio-content",
            "scale-bots",
            "enterprise-security",
            "whitelabel-classic",
            "directory",
        }));
        Assert.That(FeaturePolicyMap.SubFeaturesByGroup.Keys, Is.EquivalentTo(FeaturePolicyMap.AllGroupIds));
        Assert.That(FeaturePolicyMap.AllSubFeatureIds.Count, Is.EqualTo(48));
        Assert.That(FeaturePolicyMap.AllCanonicalFeatureIds.Count, Is.EqualTo(55));

        foreach (var (groupId, subFeatures) in FeaturePolicyMap.SubFeaturesByGroup)
        {
            Assert.That(subFeatures.Count, Is.GreaterThanOrEqualTo(2));
            foreach (var subFeature in subFeatures)
            {
                Assert.That(subFeature, Does.StartWith(groupId + ":"));
            }
        }

        // Verify every mapped plugin GUID exists on a real [PlugIn] type in HNMO.GameLogic or HNMO.GameServer.
        var gameLogicAsm = typeof(FeaturePolicyMap).Assembly;
        var gameServerAsm = Assembly.Load("HNMO.GameServer");
        var realPlugInGuids = new[] { gameLogicAsm, gameServerAsm }
            .SelectMany(a => a.DefinedTypes)
            .Where(t => t.GetCustomAttribute<PlugInAttribute>() is not null)
            .Select(t => t.AsType().GUID)
            .ToHashSet();

        foreach (var (guid, featureId) in FeaturePolicyMap.PlugInFeatureIds)
        {
            Assert.That(FeaturePolicyMap.AllCanonicalFeatureIds, Does.Contain(featureId), $"Unrecognized feature mapping '{featureId}' for {guid}.");
            Assert.That(realPlugInGuids, Does.Contain(guid), $"Mapped plugin GUID {guid} ({featureId}) was not found on any [PlugIn] type.");
        }

        var paymentsGuids = FeaturePolicyMap.GetPlugInIdsForFeature("payments-vip");
        Assert.That(paymentsGuids, Does.Contain(typeof(VipPlugIn).GUID));
        Assert.That(paymentsGuids, Does.Contain(typeof(CashShopFeaturePlugIn).GUID));
        Assert.That(FeaturePolicyMap.GetPlugInIdsForFeature("ULTIMATE-AUTOPLAY:BOSS-ALERTS"), Is.Empty);
        Assert.That(FeaturePolicyMap.TryGetFeatureId(typeof(VipPlugIn).GUID, out var vipFeature), Is.True);
        Assert.That(vipFeature, Is.EqualTo("payments-vip:vip"));
    }

    /// <summary>
    /// Verifies <see cref="DeveloperHub.EvaluateFeaturePolicy"/> retains the last verified signed policy across transient
    /// file-lock <see cref="IOException"/>s, enforces wall-clock expiry on retained policies, preserves default-ON fallback
    /// when no policy has ever been persisted, and never masks tampered or corrupt disk files.
    /// </summary>
    [Test]
    public void EvaluateFeaturePolicy_TransientIoLock_RetainsLastVerifiedPolicy_RespectsExpiry_AndDefaultsOnUnlinked()
    {
        var now = DateTimeOffset.UtcNow;

        // Cold unlinked / Hub-off state defaults ON and stays fail-open if transient I/O happens with no prior policy.
        Environment.SetEnvironmentVariable(DeveloperHubAddress.EnvironmentVariableName, "off");
        var offEval = DeveloperHub.EvaluateFeaturePolicy(now.UtcDateTime);
        Assert.That(offEval.Status, Is.EqualTo(FeaturePolicyStatus.Missing));
        Assert.That(offEval.IsVerified, Is.False);
        Assert.That(offEval.IsFeatureAllowed("scale-bots:ai-bots"), Is.True);
        Assert.That(offEval.IsFeatureAllowed("payments-vip:vip"), Is.True);

        Environment.SetEnvironmentVariable(DeveloperHubAddress.EnvironmentVariableName, "https://hub.example.test");
        File.WriteAllText(DeveloperHub.StateFile!, "{}");
        using (var coldLock = FolderLimitTests.HoldFile(DeveloperHub.StateFile!))
        {
            var coldLockedEval = DeveloperHub.EvaluateFeaturePolicy(now.AddSeconds(1).UtcDateTime);
            Assert.That(coldLockedEval.Status, Is.EqualTo(FeaturePolicyStatus.Missing));
            Assert.That(coldLockedEval.IsFeatureAllowed("payments-vip:vip"), Is.True);
        }

        // Persist and verify a signed gated policy, then lock developer-hub.json exclusively.
        var (priv, pubPem) = CreateEd25519KeyPair();
        DeveloperHub.SetTestFeaturePolicyPublicKeyPem(pubPem);
        var policyBytes = SignFeaturePolicy(
            priv,
            DeveloperHub.MachineId,
            revision: 10,
            issuedAt: now.AddMinutes(-5),
            expiresAt: now.AddDays(10),
            enforceFeatureGates: true,
            globalDisable: ["scale-bots"],
            enabledFeatures: ["payments-vip:vip", "ultimate-autoplay:plug-in"],
            disabledFeatures: ["payments-vip:escrow"]);
        DeveloperHub.RememberFolderLimits(new JsonObject { ["featurePolicy"] = JsonNode.Parse(policyBytes) }, now.UtcDateTime, now);

        using (var locked = FolderLimitTests.HoldFile(DeveloperHub.StateFile!))
        {
            var cachedDuringLock = DeveloperHub.EvaluateFeaturePolicy();
            Assert.That(cachedDuringLock.Status, Is.EqualTo(FeaturePolicyStatus.Valid));
            Assert.That(cachedDuringLock.IsVerified, Is.True);
            Assert.That(cachedDuringLock.Revision, Is.EqualTo(10));
            Assert.That(cachedDuringLock.IsFeatureAllowed("payments-vip:vip"), Is.True);
            Assert.That(cachedDuringLock.IsFeatureAllowed("ultimate-autoplay:plug-in"), Is.True);
            Assert.That(cachedDuringLock.IsFeatureAllowed("scale-bots:ai-bots"), Is.False);
            Assert.That(cachedDuringLock.IsFeatureAllowed("payments-vip:escrow"), Is.False);
            Assert.That(cachedDuringLock.IsFeatureAllowed("payments-vip:bank-topups"), Is.False);

            // Explicit non-null nowUtc bypasses _cachedFeaturePolicy and exercises LastVerifiedPoliciesByStore.
            var uncachedDuringLock = DeveloperHub.EvaluateFeaturePolicy(now.AddHours(2).UtcDateTime);
            Assert.That(uncachedDuringLock.Status, Is.EqualTo(FeaturePolicyStatus.Valid));
            Assert.That(uncachedDuringLock.IsVerified, Is.True);
            Assert.That(uncachedDuringLock.Revision, Is.EqualTo(10));
            Assert.That(uncachedDuringLock.IsFeatureAllowed("payments-vip:vip"), Is.True);
            Assert.That(uncachedDuringLock.IsFeatureAllowed("ultimate-autoplay:plug-in"), Is.True);
            Assert.That(uncachedDuringLock.IsFeatureAllowed("scale-bots:ai-bots"), Is.False);
            Assert.That(uncachedDuringLock.IsFeatureAllowed("payments-vip:escrow"), Is.False);
            Assert.That(uncachedDuringLock.IsFeatureAllowed("payments-vip:bank-topups"), Is.False);

            // Wall-clock past ExpiresAt while file stays locked must expire cleanly, turn gating off, and retain verified kills.
            var expiredDuringLock = DeveloperHub.EvaluateFeaturePolicy(now.AddDays(11).UtcDateTime);
            Assert.That(expiredDuringLock.Status, Is.EqualTo(FeaturePolicyStatus.Expired));
            Assert.That(expiredDuringLock.IsVerified, Is.False);
            Assert.That(expiredDuringLock.EnforceFeatureGates, Is.False);
            Assert.That(expiredDuringLock.IsFeatureAllowed("payments-vip:vip"), Is.True);
            Assert.That(expiredDuringLock.IsFeatureAllowed("ultimate-autoplay:plug-in"), Is.True);
            Assert.That(expiredDuringLock.IsFeatureAllowed("scale-bots:ai-bots"), Is.False);
            Assert.That(expiredDuringLock.IsFeatureAllowed("payments-vip:escrow"), Is.False);
        }

        // Once unlocked cleanly, valid policy remains readable; corrupt JSON keeps gates off while retaining verified kills.
        var afterUnlock = DeveloperHub.EvaluateFeaturePolicy(now.AddHours(2).UtcDateTime);
        Assert.That(afterUnlock.Status, Is.EqualTo(FeaturePolicyStatus.Valid));
        Assert.That(afterUnlock.IsFeatureAllowed("payments-vip:vip"), Is.True);

        File.WriteAllText(DeveloperHub.StateFile!, "{corrupted-json");
        var corruptEval = DeveloperHub.EvaluateFeaturePolicy(now.AddHours(3).UtcDateTime);
        Assert.That(corruptEval.Status, Is.EqualTo(FeaturePolicyStatus.Malformed));
        Assert.That(corruptEval.IsVerified, Is.False);
        Assert.That(corruptEval.EnforceFeatureGates, Is.False);
        Assert.That(corruptEval.IsFeatureAllowed("scale-bots:ai-bots"), Is.False);
        Assert.That(corruptEval.IsFeatureAllowed("payments-vip:escrow"), Is.False);
        Assert.That(corruptEval.IsFeatureAllowed("payments-vip:vip"), Is.True);
        Assert.That(corruptEval.IsFeatureAllowed("payments-vip:bank-topups"), Is.True);
    }

    /// <summary>
    /// Verifies that deleting <see cref="DeveloperHub.StateFile"/> while the server is running does not re-enable
    /// features or host-choice switches that the Hub previously disabled in a verified policy.
    /// </summary>
    [Test]
    public void EvaluateFeaturePolicy_MissingStateFile_RetainsLastVerifiedSwitchOffsWhileServerRuns()
    {
        var now = DateTimeOffset.UtcNow;
        Environment.SetEnvironmentVariable(DeveloperHubAddress.EnvironmentVariableName, "https://hub.example.test");
        var (priv, pubPem) = CreateEd25519KeyPair();
        DeveloperHub.SetTestFeaturePolicyPublicKeyPem(pubPem);
        var policyBytes = SignFeaturePolicy(
            priv,
            DeveloperHub.MachineId,
            revision: 12,
            issuedAt: now.AddMinutes(-5),
            expiresAt: now.AddDays(10),
            enforceFeatureGates: true,
            globalDisable: ["scale-bots"],
            enabledFeatures: ["payments-vip:vip"],
            disabledFeatures: ["fun_lucky_dupe_mode", "payments-vip:escrow"]);
        DeveloperHub.RememberFolderLimits(new JsonObject { ["featurePolicy"] = JsonNode.Parse(policyBytes) }, now.UtcDateTime, now);

        var beforeDelete = DeveloperHub.EvaluateFeaturePolicy(now.UtcDateTime);
        Assert.That(beforeDelete.IsFeatureAllowed("scale-bots:ai-bots"), Is.False);
        Assert.That(beforeDelete.IsFeatureAllowed("payments-vip:escrow"), Is.False);
        Assert.That(HNMO.Integrity.HostChoiceFeatures.IsOpen("fun_lucky_dupe_mode", beforeDelete), Is.False);

        File.Delete(DeveloperHub.StateFile!);
        var afterDelete = DeveloperHub.EvaluateFeaturePolicy(now.AddSeconds(1).UtcDateTime);
        Assert.Multiple(() =>
        {
            Assert.That(afterDelete.Status, Is.EqualTo(FeaturePolicyStatus.Missing));
            Assert.That(afterDelete.IsFeatureAllowed("scale-bots:ai-bots"), Is.False);
            Assert.That(afterDelete.IsFeatureAllowed("payments-vip:escrow"), Is.False);
            Assert.That(HNMO.Integrity.HostChoiceFeatures.IsOpen("fun_lucky_dupe_mode", afterDelete), Is.False);
        });
    }

    /// <summary>
    /// Verifies Hub HTTP transport outages, timeouts, 5xx failures, and malformed Hub payloads retain the last verified
    /// signed feature policy and cached licence packages both in memory and across a simulated host restart.
    /// </summary>
    /// <returns>Async test task.</returns>
    [Test]
    public async Task DeveloperHub_HubUnreachableAndServerErrors_RetainPolicyAndPackagesAcrossRestartAsync()
    {
        Environment.SetEnvironmentVariable(DeveloperHubAddress.EnvironmentVariableName, "https://hub.example.test");
        var (priv, pubPem) = CreateEd25519KeyPair();
        DeveloperHub.SetTestFeaturePolicyPublicKeyPem(pubPem);
        var now = DateTimeOffset.UtcNow;

        var policyBytes = SignFeaturePolicy(
            priv,
            DeveloperHub.MachineId,
            revision: 21,
            issuedAt: now.AddMinutes(-5),
            expiresAt: now.AddDays(13),
            enforceFeatureGates: true,
            globalDisable: ["studio-content"],
            enabledFeatures: ["payments-vip:vip", "payments-vip:stripe"],
            disabledFeatures: ["payments-vip:escrow"]);

        var packagesJson = JsonSerializer.Serialize(new
        {
            packages = new object[]
            {
                new
                {
                    id = "vip-pack",
                    kind = "addon",
                    addon = "feature",
                    name = new { en = "VIP Pack", vi = "Goi VIP" },
                    description = new { en = "VIP + Stripe", vi = "VIP + Stripe" },
                    seasons = new[] { "s6", "s9", "classic", "arena" },
                    prices = new { usd = 1000 },
                    order = 1,
                    features = new[] { "payments-vip:vip", "payments-vip:stripe" },
                },
            },
            providers = new { stripe = true, payos = false, bank = true },
        });

        using var onlineClient = new HttpClient(new DelegateHttpMessageHandler((request, _) =>
        {
            var path = request.RequestUri?.AbsolutePath ?? string.Empty;
            if (path.EndsWith("/api/licence-packages", StringComparison.OrdinalIgnoreCase))
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(packagesJson, Encoding.UTF8, "application/json"),
                });
            }

            var updateJson = new JsonObject
            {
                ["authorized"] = true,
                ["denied"] = false,
                ["manifestVersion"] = "v1",
                ["downloadBase"] = "https://hub.example.test/dl",
                ["token"] = "tok-1",
                ["files"] = new JsonArray
                {
                    new JsonObject
                    {
                        ["path"] = "HNMO.exe",
                        ["sha256"] = "abc123",
                        ["size"] = 1,
                        ["exec"] = false,
                    },
                },
                ["featurePolicy"] = JsonNode.Parse(policyBytes),
            }.ToJsonString();

            var response = new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(updateJson, Encoding.UTF8, "application/json"),
            };
            response.Headers.Date = now;
            return Task.FromResult(response);
        }));

        var updateOk = await DeveloperHub.CheckForUpdateAsync("v1", client: onlineClient).ConfigureAwait(false);
        Assert.That(updateOk.Authorized, Is.True);
        var catalogueOk = await DeveloperHub.GetPackagesAsync(force: true, nowUtc: now.UtcDateTime, client: onlineClient).ConfigureAwait(false);
        Assert.That(catalogueOk.Ok, Is.True);
        Assert.That(catalogueOk.Packages, Has.Count.EqualTo(1));
        Assert.That(catalogueOk.Packages[0].Id, Is.EqualTo("vip-pack"));

        using var offlineClient = new HttpClient(new DelegateHttpMessageHandler((_, _) => throw new HttpRequestException("hub unreachable")));
        using var timeoutClient = new HttpClient(new DelegateHttpMessageHandler((_, _) => throw new TaskCanceledException("hub timeout")));
        using var serverErrorClient = new HttpClient(new DelegateHttpMessageHandler((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.InternalServerError)
        {
            Content = new StringContent("{}", Encoding.UTF8, "application/json"),
        })));
        using var corruptHubBodyClient = new HttpClient(new DelegateHttpMessageHandler((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("{corrupted-hub-body", Encoding.UTF8, "application/json"),
        })));

        foreach (var badClient in new[] { offlineClient, timeoutClient, serverErrorClient, corruptHubBodyClient })
        {
            _ = await DeveloperHub.CheckForUpdateAsync("v1", client: badClient).ConfigureAwait(false);
            _ = await DeveloperHub.GetPackagesAsync(force: true, nowUtc: now.AddMinutes(2).UtcDateTime, client: badClient).ConfigureAwait(false);
            _ = await DeveloperHub.FetchAnswerAsync(badClient).ConfigureAwait(false);
            _ = await DeveloperHub.SendWeeklyAsync(new JsonObject { ["season"] = "s6" }, badClient).ConfigureAwait(false);
            _ = await DeveloperHub.SendSetupAsync(new JsonObject { ["step"] = "ready" }, badClient).ConfigureAwait(false);
        }

        static void AssertRetainedPolicy(EffectiveFeaturePolicyState state)
        {
            Assert.That(state.Status, Is.EqualTo(FeaturePolicyStatus.Valid));
            Assert.That(state.IsVerified, Is.True);
            Assert.That(state.Revision, Is.EqualTo(21));
            Assert.That(state.IsFeatureAllowed("payments-vip:vip"), Is.True);
            Assert.That(state.IsFeatureAllowed("payments-vip:stripe"), Is.True);
            Assert.That(state.IsFeatureAllowed("payments-vip:escrow"), Is.False);
            Assert.That(state.IsFeatureAllowed("studio-content:arena"), Is.False);
            Assert.That(state.IsFeatureAllowed("payments-vip:bank-topups"), Is.False);
        }

        AssertRetainedPolicy(DeveloperHub.EvaluateFeaturePolicy(now.AddMinutes(5).UtcDateTime));
        var cachedAfterErrors = await DeveloperHub.GetPackagesAsync(force: true, nowUtc: now.AddMinutes(5).UtcDateTime, client: offlineClient).ConfigureAwait(false);
        Assert.That(cachedAfterErrors.Ok, Is.True);
        Assert.That(cachedAfterErrors.Packages, Has.Count.EqualTo(1));
        Assert.That(cachedAfterErrors.Packages[0].GetEffectiveFeatures(), Is.EquivalentTo(new[] { "payments-vip:vip", "payments-vip:stripe" }));

        // Simulate host restart with Hub unreachable: disk state keeps policy and packages intact.
        DeveloperHub.ResetMemoryState();
        DeveloperHub.SetTestFeaturePolicyPublicKeyPem(pubPem);
        AssertRetainedPolicy(DeveloperHub.EvaluateFeaturePolicy(now.AddMinutes(10).UtcDateTime));

        var restartPackages = await DeveloperHub.GetPackagesAsync(force: false, nowUtc: now.AddMinutes(10).UtcDateTime, client: offlineClient).ConfigureAwait(false);
        Assert.That(restartPackages.Ok, Is.True);
        Assert.That(restartPackages.Packages, Has.Count.EqualTo(1));
        Assert.That(restartPackages.Packages[0].Id, Is.EqualTo("vip-pack"));

        // Past TTL while Hub stays unreachable: policy expires cleanly, turns gating off, and retains verified kills only.
        var postTtl = DeveloperHub.EvaluateFeaturePolicy(now.AddDays(14).UtcDateTime);
        Assert.That(postTtl.Status, Is.EqualTo(FeaturePolicyStatus.Expired));
        Assert.That(postTtl.IsVerified, Is.False);
        Assert.That(postTtl.EnforceFeatureGates, Is.False);
        Assert.That(postTtl.IsFeatureAllowed("payments-vip:vip"), Is.True);
        Assert.That(postTtl.IsFeatureAllowed("whitelabel-classic:classic"), Is.True);
        Assert.That(postTtl.IsFeatureAllowed("ultimate-autoplay:offlevel"), Is.True);
        Assert.That(postTtl.IsFeatureAllowed("payments-vip:escrow"), Is.False);
        Assert.That(postTtl.IsFeatureAllowed("studio-content:arena"), Is.False);
    }

    /// <summary>
    /// Verifies <see cref="DeveloperHub.EvaluateFeaturePolicy"/> serves from memory within the 500 ms cache window
    /// without touching the file, still applies Hub switch-offs immediately, and re-checks file time/size/existence
    /// after the cache window expires so removed or changed files never open gated features.
    /// </summary>
    [Test]
    public async Task EvaluateFeaturePolicy_UsesMemoryWithinCacheWindow_AppliesHubSwitchOffImmediately_AndChecksTimeSizeAfterAsync()
    {
        var now = DateTimeOffset.UtcNow;
        var (priv, pubPem) = CreateEd25519KeyPair();
        DeveloperHub.SetTestFeaturePolicyPublicKeyPem(pubPem);
        Environment.SetEnvironmentVariable(DeveloperHubAddress.EnvironmentVariableName, "https://hub.example.test");

        var policy1 = SignFeaturePolicy(
            priv,
            DeveloperHub.MachineId,
            revision: 1,
            issuedAt: now.AddMinutes(-5),
            expiresAt: now.AddDays(7),
            enforceFeatureGates: true,
            globalDisable: [],
            enabledFeatures: ["payments-vip:vip"],
            disabledFeatures: []);
        DeveloperHub.RememberFolderLimits(new JsonObject { ["featurePolicy"] = JsonNode.Parse(policy1) }, now.UtcDateTime, now);

        // Prime cache.
        var primed = DeveloperHub.EvaluateFeaturePolicy();
        Assert.That(primed.IsFeatureAllowed("payments-vip:vip"), Is.True);

        // Within 500 ms, Hub switch-off (RememberFolderLimits) must take effect immediately.
        var policy2 = SignFeaturePolicy(
            priv,
            DeveloperHub.MachineId,
            revision: 2,
            issuedAt: now.AddMinutes(-4),
            expiresAt: now.AddDays(7),
            enforceFeatureGates: true,
            globalDisable: [],
            enabledFeatures: [],
            disabledFeatures: ["payments-vip:vip"]);
        DeveloperHub.RememberFolderLimits(new JsonObject { ["featurePolicy"] = JsonNode.Parse(policy2) }, now.UtcDateTime, now);
        var switchedOff = DeveloperHub.EvaluateFeaturePolicy();
        Assert.That(switchedOff.IsFeatureAllowed("payments-vip:vip"), Is.False);

        // Wait past 500 ms TTL, then delete the state file -> must not open gated feature.
        await Task.Delay(600).ConfigureAwait(false);
        File.Delete(DeveloperHub.StateFile!);
        var afterDelete = DeveloperHub.EvaluateFeaturePolicy();
        Assert.That(afterDelete.Status, Is.EqualTo(FeaturePolicyStatus.Missing));
        Assert.That(afterDelete.IsVerified, Is.False);
    }

    private static (Ed25519PrivateKeyParameters PrivateKey, byte[] PublicKeyPem) CreateEd25519KeyPair()
    {
        var gen = new Ed25519KeyPairGenerator();
        gen.Init(new Ed25519KeyGenerationParameters(new SecureRandom()));
        var kp = gen.GenerateKeyPair();
        using var sw = new StringWriter();
        var pw = new PemWriter(sw);
        pw.WriteObject(SubjectPublicKeyInfoFactory.CreateSubjectPublicKeyInfo(kp.Public));
        pw.Writer.Flush();
        return ((Ed25519PrivateKeyParameters)kp.Private, Encoding.UTF8.GetBytes(sw.ToString()));
    }

    private static byte[] SignFeaturePolicy(
        Ed25519PrivateKeyParameters priv,
        string machineId,
        long revision,
        DateTimeOffset issuedAt,
        DateTimeOffset expiresAt,
        bool enforceFeatureGates,
        IReadOnlyList<string>? globalDisable = null,
        IReadOnlyList<string>? enabledFeatures = null,
        IReadOnlyList<string>? disabledFeatures = null)
    {
        var globalList = globalDisable ?? [];
        var enabledList = enabledFeatures ?? [];
        var disabledList = disabledFeatures ?? [];
        var payloadObj = new
        {
            version = 1,
            machine = machineId,
            enforceFeatureGates,
            globalDisable = globalList,
            enabledFeatures = enabledList,
            disabledFeatures = disabledList,
            revision,
            issuedAt = issuedAt.ToString("O"),
            expiresAt = expiresAt.ToString("O"),
        };

        var payloadJson = JsonSerializer.Serialize(payloadObj);
        var payloadBytes = Encoding.UTF8.GetBytes(payloadJson);
        var domainPrefix = FeaturePolicyVerifier.FeaturePolicyDomainPrefix;
        var signingInput = new byte[domainPrefix.Length + payloadBytes.Length];
        domainPrefix.CopyTo(signingInput);
        payloadBytes.CopyTo(signingInput.AsSpan(domainPrefix.Length));

        var signer = new Ed25519Signer();
        signer.Init(true, priv);
        signer.BlockUpdate(signingInput, 0, signingInput.Length);
        var sigB64 = Convert.ToBase64String(signer.GenerateSignature());
        var payloadB64 = Convert.ToBase64String(payloadBytes);

        var envelope = new
        {
            version = 1,
            machine = machineId,
            enforceFeatureGates,
            globalDisable = globalList,
            enabledFeatures = enabledList,
            disabledFeatures = disabledList,
            revision,
            issuedAt = issuedAt.ToString("O"),
            expiresAt = expiresAt.ToString("O"),
            payload = payloadB64,
            signature = sigB64,
        };
        return JsonSerializer.SerializeToUtf8Bytes(envelope);
    }

    private sealed class StubJsonHttpMessageHandler(string jsonResponse) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var response = new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(jsonResponse, Encoding.UTF8, "application/json"),
            };
            return Task.FromResult(response);
        }
    }

    private sealed class DelegateHttpMessageHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> handler) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => handler(request, cancellationToken);
    }
}
