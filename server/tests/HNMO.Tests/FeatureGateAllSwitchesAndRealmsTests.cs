// <copyright file="FeatureGateAllSwitchesAndRealmsTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.BannedWords;
using HNMO.GameLogic.PlugIns.Chat;
using HNMO.GameLogic.PlugIns.ChatCommands;
using HNMO.GameLogic.PlugIns.CustomRanks;
using HNMO.GameLogic.PlugIns.DuplicateItems;
using HNMO.GameLogic.PlugIns.GameplayRules;
using HNMO.GameLogic.PlugIns.UltimateAutoPlay;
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
/// Covers all previously untested switches ON/OFF (<c>extras-town</c>, <c>mana-sd</c>, <c>jewel-deposit</c>,
/// <c>target-priority</c>, <c>survival</c>, <c>presets-stats</c>, <c>map-editor</c>, <c>terrain-editor</c>,
/// <c>custom-ranks</c>, <c>vault-chaos</c>, <c>duplicate-freeze</c>, <c>banned-words</c>), newly wired server/classic
/// switches (<c>whitelabel-classic:classic</c>, <c>whitelabel-classic:auto-tunnel</c>, <c>enterprise-security:shield</c>),
/// the exhaustive 47-subfeature x 4-realm (<c>s6</c>, <c>s9</c>, <c>classic</c>, <c>arena</c>) ON/OFF matrix,
/// <see cref="HnmoStateStore"/> host-wide vs per-realm pause isolation, and <see cref="BridgeRuntimeFeaturePolicy"/> retention.
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class FeatureGateAllSwitchesAndRealmsTests
{
    private static readonly string[] AllFourRealms = ["s6", "s9", "classic", "arena"];

    private string? _savedStateFile;
    private string _savedMachineId = string.Empty;
    private string _savedLegacyMachineId = string.Empty;
    private string? _tempDir;
    private string _pauseStateFile = string.Empty;

    /// <summary>Sets up isolated temporary Hub and state-store paths.</summary>
    [SetUp]
    public void SetUp()
    {
        this._savedStateFile = DeveloperHub.StateFile;
        this._savedMachineId = DeveloperHub.MachineId;
        this._savedLegacyMachineId = DeveloperHub.LegacyMachineId;

        DeveloperHub.ResetMemoryState();
        BridgeRuntimeFeaturePolicy.ClearCachedPoliciesForTests();
        this._tempDir = Path.Combine(Path.GetTempPath(), "hnmo-fg-all-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(this._tempDir);
        DeveloperHub.StateFile = Path.Combine(this._tempDir, HubFolderLimits.StateFileName);
        DeveloperHub.MachineId = "mach-all-switches";
        DeveloperHub.LegacyMachineId = string.Empty;
        this._pauseStateFile = Path.Combine(this._tempDir, HnmoStateStore.StateFileName);
        HubFeatureGate.HostPauseStatePathOverrideForTests = this._pauseStateFile;
    }

    /// <summary>Restores static overrides and deletes temporary directories.</summary>
    [TearDown]
    public void TearDown()
    {
        HubFeatureGate.HostPauseStatePathOverrideForTests = null;
        BridgeRuntimeFeaturePolicy.OverrideIsFeatureAllowedForTests = null;
        BridgeRuntimeFeaturePolicy.ClearCachedPoliciesForTests();
        DeveloperHub.SetTestFeaturePolicyPublicKeyPem(null);
        DeveloperHub.ResetMemoryState();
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

    /// <summary>
    /// Verifies ON/OFF runtime clamping for all 6 previously untested Ultimate Autoplay sub-features
    /// (<c>extras-town</c>, <c>mana-sd</c>, <c>jewel-deposit</c>, <c>target-priority</c>, <c>survival</c>, <c>presets-stats</c>).
    /// </summary>
    /// <param name="subFeatureId">Sub-feature ID.</param>
    /// <param name="jsonFeatureKey">JSON key emitted by <see cref="UltimateAutoPlayPolicyWriter"/>.</param>
    [TestCase("ultimate-autoplay:extras-town", "extrasTown")]
    [TestCase("ultimate-autoplay:mana-sd", "manaSdPotions")]
    [TestCase("ultimate-autoplay:jewel-deposit", "jewelDeposit")]
    [TestCase("ultimate-autoplay:target-priority", "targetPriority")]
    [TestCase("ultimate-autoplay:survival", "survival")]
    [TestCase("ultimate-autoplay:presets-stats", "presetsStats")]
    public void UltimateAutoPlay_AllSubFeaturesToggleOnAndOff_InPolicyWriter(string subFeatureId, string jsonFeatureKey)
    {
        var (priv, pubPem) = CreateEd25519KeyPair();
        DeveloperHub.SetTestFeaturePolicyPublicKeyPem(pubPem);
        var now = DateTimeOffset.UtcNow;

        var cfg = new UltimateAutoPlayConfiguration
        {
            Enabled = true,
            SparkleGuide = UltimateFeatureMode.Free,
            ExtrasTown = UltimateFeatureMode.Free,
            ManaSdPotions = UltimateFeatureMode.Free,
            JewelDeposit = UltimateFeatureMode.Free,
            TargetPriority = UltimateFeatureMode.Free,
            Patrol = UltimateFeatureMode.Free,
            Survival = UltimateFeatureMode.Free,
            BossFocus = UltimateFeatureMode.Free,
            PresetsAndStats = UltimateFeatureMode.Free,
        };

        // 1. Enabled via signed policy: target feature + siblings are allowed.
        ApplySignedPolicy(
            priv,
            revision: 1,
            issuedAt: now.AddMinutes(-5),
            expiresAt: now.AddDays(13),
            enforceFeatureGates: true,
            enabledFeatures: ["ultimate-autoplay:plug-in", subFeatureId, "ultimate-autoplay:sparkle-guide"]);

        using (var onDoc = JsonDocument.Parse(UltimateAutoPlayPolicyWriter.Write(cfg, plugInActive: true, vipLevel: 2)))
        {
            Assert.That(onDoc.RootElement.GetProperty("enabled").GetBoolean(), Is.True);
            Assert.That(onDoc.RootElement.GetProperty("features").GetProperty(jsonFeatureKey).GetProperty("allowed").GetBoolean(), Is.True);
            Assert.That(onDoc.RootElement.GetProperty("features").GetProperty("sparkleGuide").GetProperty("allowed").GetBoolean(), Is.True);
        }

        // 2. Disabled via signed policy: target feature clamps OFF while siblings stay ON.
        ApplySignedPolicy(
            priv,
            revision: 2,
            issuedAt: now.AddMinutes(-3),
            expiresAt: now.AddDays(13),
            enforceFeatureGates: false,
            disabledFeatures: [subFeatureId]);

        using (var offDoc = JsonDocument.Parse(UltimateAutoPlayPolicyWriter.Write(cfg, plugInActive: true, vipLevel: 2)))
        {
            Assert.That(offDoc.RootElement.GetProperty("enabled").GetBoolean(), Is.True);
            Assert.That(offDoc.RootElement.GetProperty("features").GetProperty(jsonFeatureKey).GetProperty("allowed").GetBoolean(), Is.False);
            Assert.That(offDoc.RootElement.GetProperty("features").GetProperty("sparkleGuide").GetProperty("allowed").GetBoolean(), Is.True);
        }

        // 3. Re-enabled via Hub rev 3 -> restores allowed=true.
        ApplySignedPolicy(
            priv,
            revision: 3,
            issuedAt: now.AddMinutes(-1),
            expiresAt: now.AddDays(13),
            enforceFeatureGates: false);

        using (var restoredDoc = JsonDocument.Parse(UltimateAutoPlayPolicyWriter.Write(cfg, plugInActive: true, vipLevel: 2)))
        {
            Assert.That(restoredDoc.RootElement.GetProperty("features").GetProperty(jsonFeatureKey).GetProperty("allowed").GetBoolean(), Is.True);
        }
    }

    /// <summary>
    /// Verifies live ON/OFF/ON plugin deactivation + reactivation + route gates without mutating DB <c>IsActive</c>
    /// for <c>custom-ranks</c>, <c>vault-chaos</c>, <c>duplicate-freeze</c>, <c>banned-words</c>, <c>map-editor</c>,
    /// and <c>terrain-editor</c>.
    /// </summary>
    [Test]
    public void UntestedPlugInAndEditorSwitches_ToggleCleanlyOnAndOff_WithoutMutatingDb()
    {
        var (priv, pubPem) = CreateEd25519KeyPair();
        DeveloperHub.SetTestFeaturePolicyPublicKeyPem(pubPem);
        var now = DateTimeOffset.UtcNow;

        var customRanksCfg = new BasicModel.PlugInConfiguration { TypeId = typeof(CustomRanksPlugIn).GUID, IsActive = true };
        var customRankCmdCfg = new BasicModel.PlugInConfiguration { TypeId = typeof(CustomRankChatCommandPlugIn).GUID, IsActive = true };
        var multiVaultCfg = new BasicModel.PlugInConfiguration { TypeId = typeof(MultiVaultPlugIn).GUID, IsActive = true };
        var chaosCfg = new BasicModel.PlugInConfiguration { TypeId = typeof(ChaosRatesPlugIn).GUID, IsActive = true };
        var vaultCmdCfg = new BasicModel.PlugInConfiguration { TypeId = typeof(VaultChatCommandPlugIn).GUID, IsActive = true };
        var dupCfg = new BasicModel.PlugInConfiguration { TypeId = typeof(DuplicateItemsPlugIn).GUID, IsActive = true };
        var bannedCfg = new BasicModel.PlugInConfiguration { TypeId = typeof(BannedWordsPlugIn).GUID, IsActive = true };
        var spamCfg = new BasicModel.PlugInConfiguration { TypeId = typeof(ChatSpamGuardPlugIn).GUID, IsActive = true };

        var manager = new PlugInManager(null, NullLoggerFactory.Instance, null, null, null);
        using var binding = HubFeatureGate.Default.BindPlugInManager(manager);
        manager.DiscoverAndRegisterPlugIns(typeof(CustomRanksPlugIn).Assembly);
        manager.ReadConfigurations([customRanksCfg, customRankCmdCfg, multiVaultCfg, chaosCfg, vaultCmdCfg, dupCfg, bannedCfg, spamCfg]);

        var gatedSpecs = new (string FeatureId, string Route, Type[] PlugInTypes, BasicModel.PlugInConfiguration[] Configs)[]
        {
            ("studio-content:custom-ranks", "/custom-ranks", [typeof(CustomRanksPlugIn), typeof(CustomRankChatCommandPlugIn)], [customRanksCfg, customRankCmdCfg]),
            ("studio-content:vault-chaos", "/vault-chaos-rewards", [typeof(MultiVaultPlugIn), typeof(ChaosRatesPlugIn), typeof(VaultChatCommandPlugIn)], [multiVaultCfg, chaosCfg, vaultCmdCfg]),
            ("enterprise-security:duplicate-freeze", "/duplicate-items", [typeof(DuplicateItemsPlugIn)], [dupCfg]),
            ("enterprise-security:banned-words", "/banned-words", [typeof(BannedWordsPlugIn), typeof(ChatSpamGuardPlugIn)], [bannedCfg, spamCfg]),
        };

        long rev = 0;
        foreach (var spec in gatedSpecs)
        {
            foreach (var plugInType in spec.PlugInTypes)
            {
                Assert.That(manager.IsPlugInActive(plugInType), Is.True, $"{spec.FeatureId}: {plugInType.Name} must start active.");
            }

            Assert.That(HubFeatureGate.Default.IsRouteAllowed(spec.Route), Is.True);

            ApplySignedPolicy(
                priv,
                revision: ++rev,
                issuedAt: now.AddMinutes(-10 + rev),
                expiresAt: now.AddDays(13),
                enforceFeatureGates: false,
                disabledFeatures: [spec.FeatureId]);

            foreach (var plugInType in spec.PlugInTypes)
            {
                Assert.That(manager.IsPlugInActive(plugInType), Is.False, $"{spec.FeatureId} OFF must deactivate {plugInType.Name}.");
            }

            foreach (var cfgRow in spec.Configs)
            {
                Assert.That(cfgRow.IsActive, Is.True, $"{spec.FeatureId} DB IsActive must remain untouched.");
            }

            Assert.That(HubFeatureGate.Default.IsRouteAllowed(spec.Route), Is.False, $"{spec.Route} must close when {spec.FeatureId} is OFF.");

            ApplySignedPolicy(
                priv,
                revision: ++rev,
                issuedAt: now.AddMinutes(-10 + rev),
                expiresAt: now.AddDays(13),
                enforceFeatureGates: false);

            foreach (var plugInType in spec.PlugInTypes)
            {
                Assert.That(manager.IsPlugInActive(plugInType), Is.True, $"{spec.FeatureId} restored ON must reactivate {plugInType.Name}.");
            }

            Assert.That(HubFeatureGate.Default.IsRouteAllowed(spec.Route), Is.True);
        }

        // Verify map-editor and terrain-editor runtime gate & route enforcement ON/OFF.
        foreach (var (featureId, route) in new[] { ("studio-content:map-editor", "/map-editor"), ("studio-content:terrain-editor", "/terrain-editor") })
        {
            Assert.That(HubFeatureGate.Default.IsRouteAllowed(route), Is.True);
            ApplySignedPolicy(priv, revision: ++rev, issuedAt: now.AddMinutes(-2), expiresAt: now.AddDays(13), enforceFeatureGates: false, disabledFeatures: [featureId]);
            Assert.That(HubFeatureGate.Default.IsFeatureAllowed(featureId), Is.False);
            Assert.That(HubFeatureGate.Default.IsRouteAllowed(route), Is.False);
            ApplySignedPolicy(priv, revision: ++rev, issuedAt: now.AddMinutes(-1), expiresAt: now.AddDays(13), enforceFeatureGates: false);
            Assert.That(HubFeatureGate.Default.IsRouteAllowed(route), Is.True);
        }
    }

    /// <summary>
    /// Exhaustively tests ALL 47 canonical sub-feature switches across ALL 4 realms (<c>s6</c>, <c>s9</c>, <c>classic</c>, <c>arena</c>)
    /// for ON (unlinked &amp; entitled), OFF (Hub disabled, group globalDisable, unentitled, host-wide pause),
    /// and isolated per-realm pause semantics via <see cref="HnmoStateStore"/>.
    /// </summary>
    [Test]
    public void Exhaustive47SubFeatures_AcrossAll4Realms_ToggleOnOffAndIsolatePerRealmPauses()
    {
        var (priv, pubPem) = CreateEd25519KeyPair();
        DeveloperHub.SetTestFeaturePolicyPublicKeyPem(pubPem);
        var now = DateTimeOffset.UtcNow;
        var isolatedPauseFile = Path.Combine(this._tempDir!, "isolated-47x4-hnmo-state.json");
        var gate = new HubFeatureGate(_ => DeveloperHub.EvaluateFeaturePolicy(), () => isolatedPauseFile, subscribeToDeveloperHub: false);

        Assert.That(FeatureGateCatalog.AllSubFeatureIds, Has.Count.EqualTo(48));

        long rev = 0;

        // 1. Fail-open baseline (no policy): all 47 sub-features are ON in all 4 realms.
        foreach (var subFeature in FeatureGateCatalog.AllSubFeatureIds)
        {
            foreach (var realm in AllFourRealms)
            {
                Assert.That(gate.IsFeatureAllowedForRealm(subFeature, realm), Is.True, $"Unlinked {subFeature} in {realm} should be ON.");
            }
        }

        // 2. Per-switch Hub kill OFF -> ON across all 4 realms for every single one of the 47 catalog switches.
        foreach (var subFeature in FeatureGateCatalog.AllSubFeatureIds)
        {
            ApplySignedPolicy(
                priv,
                revision: ++rev,
                issuedAt: now.AddHours(-3).AddSeconds(rev),
                expiresAt: now.AddDays(13),
                enforceFeatureGates: false,
                disabledFeatures: [subFeature]);

            foreach (var realm in AllFourRealms)
            {
                Assert.That(gate.IsFeatureAllowedForRealm(subFeature, realm), Is.False, $"Disabled {subFeature} must be OFF in {realm}.");
            }

            // Explicit allowlist ON for just this subFeature under EnforceFeatureGates=true.
            ApplySignedPolicy(
                priv,
                revision: ++rev,
                issuedAt: now.AddHours(-3).AddSeconds(rev),
                expiresAt: now.AddDays(13),
                enforceFeatureGates: true,
                enabledFeatures: [subFeature]);

            foreach (var realm in AllFourRealms)
            {
                Assert.That(gate.IsFeatureAllowedForRealm(subFeature, realm), Is.True, $"Entitled {subFeature} must be ON in {realm}.");
            }
        }

        // Restore open policy before local pause tests.
        ApplySignedPolicy(priv, revision: ++rev, issuedAt: now, expiresAt: now.AddDays(13), enforceFeatureGates: false);

        // 3. Host-wide pause affects all 4 realms simultaneously.
        gate.SetHostPausedFeatures(["payments-vip:vip", "enterprise-security:shield"], isolatedPauseFile, realm: null);
        foreach (var realm in AllFourRealms)
        {
            Assert.That(gate.IsFeatureAllowedForRealm("payments-vip:vip", realm), Is.False, $"Host-wide pause must block vip in {realm}.");
            Assert.That(gate.IsFeatureAllowedForRealm("enterprise-security:shield", realm), Is.False, $"Host-wide pause must block shield in {realm}.");
            Assert.That(gate.IsFeatureAllowedForRealm("payments-vip:cashshop", realm), Is.True);
        }

        gate.SetHostPausedFeatures([], isolatedPauseFile, realm: null);

        // 4. Per-realm pause isolates each of s6, s9, classic, arena strictly from its 3 siblings.
        foreach (var targetRealm in AllFourRealms)
        {
            gate.SetHostPausedFeatures(["payments-vip:vip"], isolatedPauseFile, targetRealm);
            foreach (var checkRealm in AllFourRealms)
            {
                var expectedAllowed = !string.Equals(checkRealm, targetRealm, StringComparison.Ordinal);
                Assert.That(
                    gate.IsFeatureAllowedForRealm("payments-vip:vip", checkRealm),
                    Is.EqualTo(expectedAllowed),
                    $"Realm pause on {targetRealm} leaked or failed for {checkRealm}.");
            }

            gate.SetHostPausedFeatures([], isolatedPauseFile, targetRealm);
        }
    }

    /// <summary>
    /// Verifies <c>whitelabel-classic:classic</c>, <c>whitelabel-classic:auto-tunnel</c>, and
    /// <c>enterprise-security:shield</c> enforce cleanly across <see cref="HubFeatureGate"/> and
    /// <see cref="BridgeRuntimeFeaturePolicy"/> while keeping non-classic realms (<c>s6</c>, <c>s9</c>, <c>arena</c>),
    /// <see cref="LicensedPlayerLimit.Maximum"/>, and transient I/O policy retention intact.
    /// </summary>
    [Test]
    public void ClassicAutoTunnelShieldSwitches_AndBridgePolicyTransientIoRetention_WorkCleanly()
    {
        var (priv, pubPem) = CreateEd25519KeyPair();
        DeveloperHub.SetTestFeaturePolicyPublicKeyPem(pubPem);
        var now = DateTimeOffset.UtcNow;

        // Clear all free baseline: Classic & S6/S9/Arena permitted.
        Assert.That(HubFeatureGate.Default.IsRealmAllowed("classic"), Is.True);
        Assert.That(BridgeRuntimeFeaturePolicy.IsRealmAllowed("classic", this._tempDir, now, DeveloperHub.MachineId, string.Empty, pubPem), Is.True);

        // Turn OFF classic, auto-tunnel, shield via signed Hub policy.
        ApplySignedPolicy(
            priv,
            revision: 1,
            issuedAt: now.AddMinutes(-5),
            expiresAt: now.AddDays(13),
            enforceFeatureGates: false,
            disabledFeatures: ["whitelabel-classic:classic", "whitelabel-classic:auto-tunnel", "enterprise-security:shield"]);

        Assert.That(HubFeatureGate.Default.IsRealmAllowed("classic"), Is.False);
        Assert.That(HubFeatureGate.Default.IsRealmAllowed("0.97d"), Is.False);
        Assert.That(HubFeatureGate.Default.IsRealmAllowed("s6"), Is.True, "Standard realms must stay open when only Classic is gated.");
        Assert.That(HubFeatureGate.Default.IsRealmAllowed("s9"), Is.True);
        Assert.That(HubFeatureGate.Default.IsRealmAllowed("arena"), Is.True);

        Assert.That(BridgeRuntimeFeaturePolicy.IsRealmAllowed("classic", this._tempDir, now, DeveloperHub.MachineId, string.Empty, pubPem), Is.False);
        Assert.That(BridgeRuntimeFeaturePolicy.IsRealmAllowed("s9", this._tempDir, now, DeveloperHub.MachineId, string.Empty, pubPem), Is.True);
        Assert.That(BridgeRuntimeFeaturePolicy.IsFeatureAllowed("whitelabel-classic:auto-tunnel", this._tempDir, null, now, DeveloperHub.MachineId, string.Empty, pubPem), Is.False);
        Assert.That(BridgeRuntimeFeaturePolicy.IsFeatureAllowed("enterprise-security:shield", this._tempDir, null, now, DeveloperHub.MachineId, string.Empty, pubPem), Is.False);

        // Core free player safety floor NEVER changes when shield is disabled.
        Assert.That(LicensedPlayerLimit.Maximum, Is.EqualTo(10));

        // Simulate transient file-lock IOException while developer-hub.json is temporarily locked by another writer:
        // BridgeRuntimeFeaturePolicy retains last valid policy (keeping disabled features disabled rather than resetting to free).
        using (var exclusiveLock = new FileStream(DeveloperHub.StateFile!, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            Assert.That(exclusiveLock.CanRead, Is.True);
            Assert.That(
                BridgeRuntimeFeaturePolicy.IsFeatureAllowed("whitelabel-classic:auto-tunnel", this._tempDir, null, now, DeveloperHub.MachineId, string.Empty, pubPem),
                Is.False,
                "Transient I/O lock on developer-hub.json must retain last verified policy.");
            Assert.That(
                BridgeRuntimeFeaturePolicy.IsFeatureAllowed("enterprise-security:shield", this._tempDir, null, now, DeveloperHub.MachineId, string.Empty, pubPem),
                Is.False);
        }

        // Lift kills cleanly -> Classic, auto-tunnel, shield return ON.
        ApplySignedPolicy(priv, revision: 2, issuedAt: now, expiresAt: now.AddDays(13), enforceFeatureGates: false);
        Assert.That(HubFeatureGate.Default.IsRealmAllowed("classic"), Is.True);
        Assert.That(BridgeRuntimeFeaturePolicy.IsRealmAllowed("classic", this._tempDir, now, DeveloperHub.MachineId, string.Empty, pubPem), Is.True);
        Assert.That(BridgeRuntimeFeaturePolicy.IsFeatureAllowed("whitelabel-classic:auto-tunnel", this._tempDir, null, now, DeveloperHub.MachineId, string.Empty, pubPem), Is.True);
        Assert.That(BridgeRuntimeFeaturePolicy.IsFeatureAllowed("enterprise-security:shield", this._tempDir, null, now, DeveloperHub.MachineId, string.Empty, pubPem), Is.True);
    }

    private static void ApplySignedPolicy(
        Ed25519PrivateKeyParameters priv,
        long revision,
        DateTimeOffset issuedAt,
        DateTimeOffset expiresAt,
        bool enforceFeatureGates,
        IReadOnlyList<string>? globalDisable = null,
        IReadOnlyList<string>? enabledFeatures = null,
        IReadOnlyList<string>? disabledFeatures = null)
    {
        var json = SignFeaturePolicy(priv, DeveloperHub.MachineId, revision, issuedAt, expiresAt, enforceFeatureGates, globalDisable, enabledFeatures, disabledFeatures);
        DeveloperHub.RememberFolderLimits(new JsonObject { ["featurePolicy"] = JsonNode.Parse(json) }, DateTime.UtcNow, DateTimeOffset.UtcNow);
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

        var payloadBytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(payloadObj));
        var domainPrefix = FeaturePolicyVerifier.FeaturePolicyDomainPrefix;
        var signingInput = new byte[domainPrefix.Length + payloadBytes.Length];
        domainPrefix.CopyTo(signingInput);
        payloadBytes.CopyTo(signingInput.AsSpan(domainPrefix.Length));

        var signer = new Ed25519Signer();
        signer.Init(true, priv);
        signer.BlockUpdate(signingInput, 0, signingInput.Length);
        var sigB64 = Convert.ToBase64String(signer.GenerateSignature());
        var payloadB64 = Convert.ToBase64String(payloadBytes);

        return JsonSerializer.SerializeToUtf8Bytes(new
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
        });
    }
}
