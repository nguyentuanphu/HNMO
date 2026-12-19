// <copyright file="FeatureGateLayer2EnforcementTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Bots;
using HNMO.GameLogic.MuHelper;
using HNMO.GameLogic.Offline;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.AccountSafety;
using HNMO.GameLogic.PlugIns.ChatCommands;
using HNMO.GameLogic.PlugIns.CombiningLeftovers;
using HNMO.GameLogic.PlugIns.JewelBank;
using HNMO.GameLogic.PlugIns.LuckyNumber;
using HNMO.GameLogic.PlugIns.OfflineTrade;
using HNMO.GameLogic.PlugIns.UltimateAutoPlay;
using HNMO.GameLogic.PlugIns.Vip;
using HNMO.GameLogic.PlugIns.WanderingMerchants;
using HNMO.GameLogic.ServerImporter;
using HNMO.GameLogic.Views;
using HNMO.GameServer.MessageHandler;
using HNMO.Integrity;
using HNMO.Interfaces;
using HNMO.Network.Packets.ClientToServer;
using HNMO.Persistence;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;
using HNMO.Security.Core;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using NUnit.Framework;
using Org.BouncyCastle.Crypto.Generators;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Crypto.Signers;
using Org.BouncyCastle.OpenSsl;
using Org.BouncyCastle.Security;
using Org.BouncyCastle.X509;
using BasicModel = HNMO.Persistence.BasicModel;

/// <summary>
/// Comprehensive Layer 2 tests for Hub runtime feature-gate enforcement across <see cref="FeatureGateCatalog"/>,
/// <see cref="HubFeatureGate"/>, <see cref="FeaturePlugInContainer"/>, <see cref="UltimateAutoPlayPolicyWriter"/>,
/// Classic <see cref="MuHelperFeaturePlugIn"/> preservation, <see cref="BotManager"/>, <c>/offlevel</c> vs <c>/offtrade</c>,
/// <see cref="LegacyServerImportEngine"/>, <see cref="LoginLimitsStore"/>, <see cref="AccountSafetyEngine"/> fail-safe,
/// and <see cref="HubLicencePackage"/> / <see cref="DeveloperHub"/> shop refusals.
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class FeatureGateLayer2EnforcementTests
{
    private string? _savedStateFile;
    private string _savedMachineId = string.Empty;
    private string _savedLegacyMachineId = string.Empty;
    private string? _savedHubEnv;
    private Func<bool>? _savedLoginLimitsGate;
    private string? _tempDir;
    private string _pauseStateFile = string.Empty;

    /// <summary>Captures static Hub &amp; runtime gate configuration into isolated temporary paths.</summary>
    [SetUp]
    public void SetUp()
    {
        this._savedStateFile = DeveloperHub.StateFile;
        this._savedMachineId = DeveloperHub.MachineId;
        this._savedLegacyMachineId = DeveloperHub.LegacyMachineId;
        this._savedHubEnv = Environment.GetEnvironmentVariable(DeveloperHubAddress.EnvironmentVariableName);
        this._savedLoginLimitsGate = LoginLimitsStore.IsConnectionLimitsFeatureEnabled;

        DeveloperHub.ResetMemoryState();
        this._tempDir = Path.Combine(Path.GetTempPath(), "hnmo-fg-l2-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(this._tempDir);
        DeveloperHub.StateFile = Path.Combine(this._tempDir, "developer-hub.json");
        DeveloperHub.MachineId = "mach-layer2-tests";
        DeveloperHub.LegacyMachineId = string.Empty;
        this._pauseStateFile = Path.Combine(this._tempDir, HnmoStateStore.StateFileName);
        HubFeatureGate.HostPauseStatePathOverrideForTests = this._pauseStateFile;
        AccountSafetyEngine.WorkFactor = 4;
    }

    /// <summary>Restores static Hub state, host-pause overrides, and removes temp files.</summary>
    [TearDown]
    public void TearDown()
    {
        HubFeatureGate.HostPauseStatePathOverrideForTests = null;
        DeveloperHub.SetTestFeaturePolicyPublicKeyPem(null);
        DeveloperHub.ResetMemoryState();
        DeveloperHub.StateFile = this._savedStateFile;
        DeveloperHub.MachineId = this._savedMachineId;
        DeveloperHub.LegacyMachineId = this._savedLegacyMachineId;
        Environment.SetEnvironmentVariable(DeveloperHubAddress.EnvironmentVariableName, this._savedHubEnv);
        LoginLimitsStore.IsConnectionLimitsFeatureEnabled = this._savedLoginLimitsGate;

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

    /// <summary>Verifies catalog counts (7 groups, 47 sub-features), boss-alerts alias canonicalization, and core route exclusions.</summary>
    [Test]
    public void FeatureGateCatalog_Has7Groups47SubFeatures_CanonicalizesAliasesAndExemptsCoreRoutes()
    {
        Assert.That(FeatureGateCatalog.AllGroupIds, Has.Count.EqualTo(7));
        Assert.That(FeatureGateCatalog.AllSubFeatureIds, Has.Count.EqualTo(47));
        Assert.That(FeatureGateCatalog.AllCanonicalFeatureIds, Has.Count.EqualTo(54));

        Assert.That(FeatureGateCatalog.NormalizeFeatureId("ultimate-autoplay:boss-alerts"), Is.EqualTo("ultimate-autoplay:boss-focus"));
        Assert.That(FeatureGateCatalog.NormalizeFeatureId("  ULTIMATE-AUTOPLAY:BOSS-ALERTS "), Is.EqualTo("ultimate-autoplay:boss-focus"));
        Assert.That(FeatureGateCatalog.NormalizeFeatureId("not valid!"), Is.Null);
        Assert.That(FeatureGateCatalog.IsCanonicalSubFeatureId("ultimate-autoplay:boss-alerts"), Is.True);

        Assert.That(FeatureGateCatalog.TryGetFeatureIdForRoute(string.Empty, out _), Is.False);
        Assert.That(FeatureGateCatalog.TryGetFeatureIdForRoute("/server-plan", out _), Is.False);
        Assert.That(FeatureGateCatalog.TryGetFeatureIdForRoute("/licence", out _), Is.False);
        Assert.That(FeatureGateCatalog.TryGetFeatureIdForRoute("/account/security", out _), Is.False);
        Assert.That(FeatureGateCatalog.TryGetFeatureIdForRoute("/login", out _), Is.False);

        Assert.That(FeatureGateCatalog.TryGetFeatureIdForRoute("/accounts/alice/cash-shop?tab=1", out var cashShopFeature), Is.True);
        Assert.That(cashShopFeature, Is.EqualTo("payments-vip:cashshop"));
        Assert.That(FeatureGateCatalog.TryGetFeatureIdForRoute("/world-editor/" + Guid.Empty, out var worldEditorFeature), Is.True);
        Assert.That(worldEditorFeature, Is.EqualTo("studio-content:world-editor"));
        Assert.That(FeatureGateCatalog.TryGetFeatureIdForRoute("/merchants/legacy", out var npcsFeature), Is.True);
        Assert.That(npcsFeature, Is.EqualTo("studio-content:npcs"));

        Assert.That(FeatureGateCatalog.TryGetFeatureIdForOperation("world_ensure_default", out _), Is.False);
        Assert.That(FeatureGateCatalog.TryGetFeatureIdForOperation("world_upsert", out var multiWorldOp), Is.True);
        Assert.That(multiWorldOp, Is.EqualTo("enterprise-security:multi-world"));
        Assert.That(FeatureGateCatalog.TryGetFeatureIdForOperation("vip_grant", out var vipOp), Is.True);
        Assert.That(vipOp, Is.EqualTo("payments-vip:vip"));
    }

    /// <summary>Verifies <see cref="FeaturePlugInContainer"/> auto-binds <see cref="HubFeatureGate"/>, toggles plugins ON-&gt;OFF-&gt;ON without mutating DB IsActive, and obeys host-side pauses.</summary>
    [Test]
    public void HubFeatureGate_LiveOnOffOn_AndHostPause_WithoutMutatingDbIsActive()
    {
        var (priv, pubPem) = CreateEd25519KeyPair();
        DeveloperHub.SetTestFeaturePolicyPublicKeyPem(pubPem);
        var now = DateTimeOffset.UtcNow;

        var vipCfg = new BasicModel.PlugInConfiguration { TypeId = typeof(VipPlugIn).GUID, IsActive = true };
        var leftoversCfg = new BasicModel.PlugInConfiguration { TypeId = typeof(CombiningLeftoversPlugIn).GUID, IsActive = true };
        var jewelBankCfg = new BasicModel.PlugInConfiguration { TypeId = typeof(JewelBankPlugIn).GUID, IsActive = true };
        var merchantCfg = new BasicModel.PlugInConfiguration { TypeId = typeof(WanderingMerchantsPlugIn).GUID, IsActive = true };
        var luckyCfg = new BasicModel.PlugInConfiguration { TypeId = typeof(LuckyNumberPlugIn).GUID, IsActive = false };

        var manager = new PlugInManager(null, NullLoggerFactory.Instance, serviceProvider: null, customConfigReferenceHandler: null, isPlugInAllowed: null);
        using var container = new FeaturePlugInContainer(manager);
        manager.DiscoverAndRegisterPlugIns(typeof(VipPlugIn).Assembly);
        manager.ReadConfigurations([vipCfg, leftoversCfg, jewelBankCfg, merchantCfg, luckyCfg]);

        Assert.That(manager.HasRuntimePolicyGate, Is.True);
        Assert.That(manager.IsPlugInActive(typeof(VipPlugIn)), Is.True);
        Assert.That(manager.IsPlugInActive(typeof(CombiningLeftoversPlugIn)), Is.True);
        Assert.That(manager.IsPlugInActive(typeof(JewelBankPlugIn)), Is.True);
        Assert.That(manager.IsPlugInActive(typeof(WanderingMerchantsPlugIn)), Is.True);
        Assert.That(manager.IsPlugInActive(typeof(LuckyNumberPlugIn)), Is.False);

        // Rev 1: kill studio-content:rules-balance (CombiningLeftovers + JewelBank) & payments-vip:vip.
        ApplySignedPolicy(priv, revision: 1, issuedAt: now.AddMinutes(-5), expiresAt: now.AddDays(13), enforceFeatureGates: false, disabledFeatures: ["studio-content:rules-balance", "payments-vip:vip"]);

        Assert.That(manager.IsPlugInActive(typeof(VipPlugIn)), Is.False);
        Assert.That(manager.IsPlugInActive(typeof(CombiningLeftoversPlugIn)), Is.False);
        Assert.That(manager.IsPlugInActive(typeof(JewelBankPlugIn)), Is.False);
        Assert.That(manager.IsPlugInActive(typeof(WanderingMerchantsPlugIn)), Is.True);
        Assert.That(vipCfg.IsActive, Is.True, "DB IsActive must never be overwritten on Hub policy kill.");
        Assert.That(leftoversCfg.IsActive, Is.True);
        Assert.That(jewelBankCfg.IsActive, Is.True);

        // Rev 2: lift kills (OFF -> ON): admin-enabled plugins reactivate, admin-disabled LuckyNumberPlugIn stays OFF.
        ApplySignedPolicy(priv, revision: 2, issuedAt: now.AddMinutes(-2), expiresAt: now.AddDays(13), enforceFeatureGates: false);
        Assert.That(manager.IsPlugInActive(typeof(VipPlugIn)), Is.True);
        Assert.That(manager.IsPlugInActive(typeof(CombiningLeftoversPlugIn)), Is.True);
        Assert.That(manager.IsPlugInActive(typeof(JewelBankPlugIn)), Is.True);
        Assert.That(manager.IsPlugInActive(typeof(LuckyNumberPlugIn)), Is.False, "Admin-disabled plugins stay off after Hub un-kill.");

        // Local host pause (disable-only) deactivates WanderingMerchantsPlugIn live, then un-pausing restores it.
        WriteHostPauses(["studio-content:npcs"]);
        Assert.That(manager.IsPlugInActive(typeof(WanderingMerchantsPlugIn)), Is.False);
        Assert.That(merchantCfg.IsActive, Is.True);

        WriteHostPauses([]);
        Assert.That(manager.IsPlugInActive(typeof(WanderingMerchantsPlugIn)), Is.True);
    }

    /// <summary>Verifies <see cref="UltimateAutoPlayPolicyWriter"/> clamps sub-features (including alias), clamps VIP when VIP is disabled, and returns DisabledPolicyJson when plug-in or group is off.</summary>
    [Test]
    public void UltimateAutoPlayPolicyWriter_ClampsSubFeatures_Vip_AndReturnsDisabledJson()
    {
        var (priv, pubPem) = CreateEd25519KeyPair();
        DeveloperHub.SetTestFeaturePolicyPublicKeyPem(pubPem);
        var now = DateTimeOffset.UtcNow;

        var cfg = new UltimateAutoPlayConfiguration
        {
            Enabled = true,
            SparkleGuide = UltimateFeatureMode.Free,
            Patrol = UltimateFeatureMode.Free,
            BossFocus = UltimateFeatureMode.VipOnly,
            TargetPriority = UltimateFeatureMode.VipOnly,
        };

        // Kill boss-focus via boss-alerts alias + patrol + payments-vip:vip.
        ApplySignedPolicy(
            priv,
            revision: 1,
            issuedAt: now.AddMinutes(-2),
            expiresAt: now.AddDays(13),
            enforceFeatureGates: false,
            disabledFeatures: ["ultimate-autoplay:boss-alerts", "ultimate-autoplay:patrol", "payments-vip:vip"]);

        using var doc = JsonDocument.Parse(UltimateAutoPlayPolicyWriter.Write(cfg, plugInActive: true, vipLevel: 2));
        var root = doc.RootElement;
        Assert.That(root.GetProperty("enabled").GetBoolean(), Is.True);
        Assert.That(root.GetProperty("isVip").GetBoolean(), Is.False, "VIP must clamp to 0 when payments-vip:vip is disabled.");
        Assert.That(root.GetProperty("vipLevel").GetInt32(), Is.EqualTo(0));

        var features = root.GetProperty("features");
        Assert.That(features.GetProperty("sparkleGuide").GetProperty("allowed").GetBoolean(), Is.True);
        Assert.That(features.GetProperty("patrol").GetProperty("mode").GetInt32(), Is.EqualTo((int)UltimateFeatureMode.Off));
        Assert.That(features.GetProperty("patrol").GetProperty("allowed").GetBoolean(), Is.False);
        Assert.That(features.GetProperty("bossFocus").GetProperty("mode").GetInt32(), Is.EqualTo((int)UltimateFeatureMode.Off));
        Assert.That(features.GetProperty("bossFocus").GetProperty("allowed").GetBoolean(), Is.False);
        Assert.That(features.GetProperty("targetPriority").GetProperty("vipRequired").GetBoolean(), Is.True);

        // Kill ultimate-autoplay:plug-in -> DisabledPolicyJson.
        ApplySignedPolicy(
            priv,
            revision: 2,
            issuedAt: now.AddMinutes(-1),
            expiresAt: now.AddDays(13),
            enforceFeatureGates: true,
            enabledFeatures: ["ultimate-autoplay:sparkle-guide"]);

        Assert.That(
            UltimateAutoPlayPolicyWriter.Write(cfg, plugInActive: true, vipLevel: 2),
            Is.EqualTo(UltimateAutoPlayPolicyWriter.DisabledPolicyJson));

        // Kill parent ultimate-autoplay group -> DisabledPolicyJson.
        ApplySignedPolicy(
            priv,
            revision: 3,
            issuedAt: now,
            expiresAt: now.AddDays(13),
            enforceFeatureGates: false,
            globalDisable: ["ultimate-autoplay"]);

        Assert.That(
            UltimateAutoPlayPolicyWriter.Write(cfg, plugInActive: true, vipLevel: 2),
            Is.EqualTo(UltimateAutoPlayPolicyWriter.DisabledPolicyJson));
    }

    /// <summary>Verifies Classic <see cref="MuHelperFeaturePlugIn"/> stays active when only <c>ultimate-autoplay:plug-in</c> is unentitled, and deactivates only when parent <c>ultimate-autoplay</c> is explicitly killed or paused.</summary>
    [Test]
    public void MuHelper_RemainsActiveWhenOnlyUltimateAutoPlayUnentitled_DeactivatesWhenParentKilledOrPaused()
    {
        var (priv, pubPem) = CreateEd25519KeyPair();
        DeveloperHub.SetTestFeaturePolicyPublicKeyPem(pubPem);
        var now = DateTimeOffset.UtcNow;

        var uapCfg = new BasicModel.PlugInConfiguration { TypeId = typeof(UltimateAutoPlayPlugIn).GUID, IsActive = true };
        var muHelperCfg = new BasicModel.PlugInConfiguration { TypeId = typeof(MuHelperFeaturePlugIn).GUID, IsActive = true };

        var manager = new PlugInManager(null, NullLoggerFactory.Instance, null, null, null);
        using var container = new FeaturePlugInContainer(manager);
        manager.DiscoverAndRegisterPlugIns(typeof(UltimateAutoPlayPlugIn).Assembly);
        manager.ReadConfigurations([uapCfg, muHelperCfg]);

        // Unentitled for ultimate-autoplay:plug-in under enforced gates, but parent ultimate-autoplay is NOT killed.
        ApplySignedPolicy(
            priv,
            revision: 1,
            issuedAt: now.AddMinutes(-5),
            expiresAt: now.AddDays(13),
            enforceFeatureGates: true,
            enabledFeatures: ["studio-content:npcs"]);

        Assert.That(manager.IsPlugInActive(typeof(UltimateAutoPlayPlugIn)), Is.False);
        Assert.That(manager.IsPlugInActive(typeof(MuHelperFeaturePlugIn)), Is.True, "Classic MU Helper must stay ON when only ultimate-autoplay:plug-in is unentitled.");

        // Parent ultimate-autoplay explicitly killed -> Classic MU Helper turns OFF.
        ApplySignedPolicy(
            priv,
            revision: 2,
            issuedAt: now.AddMinutes(-3),
            expiresAt: now.AddDays(13),
            enforceFeatureGates: true,
            globalDisable: ["ultimate-autoplay"],
            enabledFeatures: ["studio-content:npcs"]);

        Assert.That(manager.IsPlugInActive(typeof(MuHelperFeaturePlugIn)), Is.False);

        // Parent kill removed -> Classic MU Helper turns back ON while UltimateAutoPlay remains gated off.
        ApplySignedPolicy(
            priv,
            revision: 3,
            issuedAt: now.AddMinutes(-1),
            expiresAt: now.AddDays(13),
            enforceFeatureGates: true,
            enabledFeatures: ["studio-content:npcs"]);

        Assert.That(manager.IsPlugInActive(typeof(MuHelperFeaturePlugIn)), Is.True);
        Assert.That(manager.IsPlugInActive(typeof(UltimateAutoPlayPlugIn)), Is.False);

        // Host pause on parent ultimate-autoplay also turns Classic MU Helper OFF.
        WriteHostPauses(["ultimate-autoplay"]);
        Assert.That(manager.IsPlugInActive(typeof(MuHelperFeaturePlugIn)), Is.False);
    }

    /// <summary>Verifies <see cref="BotManager"/> refuses spawns when <c>scale-bots:ai-bots</c> is off and disconnects active bots live when deactivated.</summary>
    /// <returns>Async test task.</returns>
    [Test]
    public async Task BotManager_RejectsSpawnWhenDisabled_AndLogsOutActiveBotsOnDeactivationAsync()
    {
        var (priv, pubPem) = CreateEd25519KeyPair();
        DeveloperHub.SetTestFeaturePolicyPublicKeyPem(pubPem);
        var now = DateTimeOffset.UtcNow;

        var gameContext = CreateGameContextWithAccount(
            "bot1",
            "BotOne",
            isBot: true,
            [new PlugInConfiguration { TypeId = typeof(BotFeaturePlugIn).GUID, IsActive = true }],
            typeof(BotFeaturePlugIn).Assembly);
        var botManager = new BotManager();
        try
        {
            Assert.That(await botManager.SpawnBotAsync(gameContext, "bot1", 0).ConfigureAwait(false), Is.True);
            Assert.That(botManager.BotCount, Is.EqualTo(1));

            // Kill scale-bots:ai-bots -> BotFeaturePlugIn deactivates + BotManager.StopAllAsync disconnects active bots.
            ApplySignedPolicy(priv, revision: 1, issuedAt: now.AddMinutes(-1), expiresAt: now.AddDays(13), enforceFeatureGates: false, disabledFeatures: ["scale-bots:ai-bots"]);

            await WaitUntilAsync(() => botManager.BotCount == 0, TimeSpan.FromSeconds(5)).ConfigureAwait(false);
            Assert.That(botManager.BotCount, Is.EqualTo(0));
            Assert.That(gameContext.PlugInManager.IsPlugInActive(typeof(BotFeaturePlugIn)), Is.False);
            Assert.That(await botManager.SpawnBotAsync(gameContext, "bot1", 0).ConfigureAwait(false), Is.False);
        }
        finally
        {
            await botManager.StopAllAsync().ConfigureAwait(false);
            await gameContext.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>Verifies <c>/offlevel</c> is blocked and active sessions stop on revoke while <c>/offtrade</c> remains spared.</summary>
    /// <returns>Async test task.</returns>
    [Test]
    public async Task OfflineLeveling_BlockedAndStoppedOnRevoke_WhileOffTradeRemainsSparedAsync()
    {
        var (priv, pubPem) = CreateEd25519KeyPair();
        DeveloperHub.SetTestFeaturePolicyPublicKeyPem(pubPem);
        var now = DateTimeOffset.UtcNow;

        var offTradeCfg = new PlugInConfiguration
        {
            TypeId = typeof(OfflineTradePlugIn).GUID,
            IsActive = true,
            CustomConfiguration = JsonSerializer.Serialize(new OfflineTradeConfiguration { SafeZoneOnly = false, MinimumLevel = 1, OpenFeeZen = 0 }),
        };
        var gameContext = CreateGameContextWithTwoAccounts("offleveler", "OffHero", "trader", "OffTrader", [offTradeCfg], typeof(OfflineTradePlugIn).Assembly);
        try
        {
            // Seed an /offtrade session and verify it works and stays spared when offlevel turns OFF.
            var tradePlayer = new OfflinePlayer(gameContext);
            Assert.That(gameContext.OfflinePlayerManager.TryAdd("trader", tradePlayer), Is.True);
            Assert.That(await tradePlayer.InitializeOffTradeAsync("trader", "OffTrader", 12, true).ConfigureAwait(false), Is.True);

            // Seed an active /offlevel session directly via OfflinePlayer.
            var levelPlayer = new OfflinePlayer(gameContext);
            Assert.That(gameContext.OfflinePlayerManager.TryAdd("offleveler", levelPlayer), Is.True);
            Assert.That(await levelPlayer.InitializeAsync("offleveler", "OffHero").ConfigureAwait(false), Is.True);
            Assert.That(gameContext.OfflinePlayerManager.IsActive("offleveler"), Is.True);

            // Disable ultimate-autoplay:offlevel.
            ApplySignedPolicy(priv, revision: 1, issuedAt: now.AddMinutes(-1), expiresAt: now.AddDays(13), enforceFeatureGates: false, disabledFeatures: ["ultimate-autoplay:offlevel"]);

            // Active /offlevel session stops live while /offtrade stays active!
            await WaitUntilAsync(() => !gameContext.OfflinePlayerManager.IsActive("offleveler"), TimeSpan.FromSeconds(5)).ConfigureAwait(false);
            Assert.That(gameContext.OfflinePlayerManager.IsActive("offleveler"), Is.False);
            Assert.That(gameContext.OfflinePlayerManager.IsActive("trader"), Is.True, "/offtrade must remain active when only ultimate-autoplay:offlevel is off.");

            // New /offlevel chat command shows EN/VI refusal and does not start an offline session.
            var onlinePlayer = await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);
            onlinePlayer.Account = new BasicModel.Account { LoginName = "cmduser" };
            var cmd = new OfflineLevelingChatCommandPlugIn();
            await cmd.HandleCommandAsync(onlinePlayer, "/offlevel").ConfigureAwait(false);
            Assert.That(gameContext.OfflinePlayerManager.IsActive("cmduser"), Is.False);
            Mock.Get(onlinePlayer.ViewPlugIns.GetPlugIn<IShowMessagePlugIn>()!)
                .Verify(v => v.ShowMessageAsync(It.Is<string>(m => m.Contains("/offlevel", StringComparison.OrdinalIgnoreCase)), MessageType.BlueNormal), Times.Once);
        }
        finally
        {
            await gameContext.OfflinePlayerManager.StopAsync("offleveler").ConfigureAwait(false);
            await gameContext.OfflinePlayerManager.StopAsync("trader").ConfigureAwait(false);
            await gameContext.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>Verifies <see cref="LegacyServerImportEngine"/> rejects preview, apply, and undo when <c>studio-content:import-server</c> is disabled.</summary>
    [Test]
    public void LegacyServerImportEngine_EnforcesImportServerGate()
    {
        var (priv, pubPem) = CreateEd25519KeyPair();
        DeveloperHub.SetTestFeaturePolicyPublicKeyPem(pubPem);
        var now = DateTimeOffset.UtcNow;

        ApplySignedPolicy(priv, revision: 1, issuedAt: now.AddMinutes(-1), expiresAt: now.AddDays(13), enforceFeatureGates: false, disabledFeatures: ["studio-content:import-server"]);

        var options = new LegacyImportOptions { FolderPath = this._tempDir! };
        var config = new BasicModel.GameConfiguration();
        var persistence = new InMemoryPersistenceContextProvider();

        Assert.ThrowsAsync<InvalidOperationException>(() =>
            LegacyServerImportEngine.BuildDryRunPreviewAsync(options, config));
        Assert.ThrowsAsync<InvalidOperationException>(() =>
            LegacyServerImportEngine.ApplyImportAsync(options, persistence.CreateNewContext(), config, this._tempDir!));
        Assert.ThrowsAsync<InvalidOperationException>(() =>
            LegacyServerImportEngine.UndoBackupAsync("missing", this._tempDir!, persistence.CreateNewContext(), config));

        ApplySignedPolicy(priv, revision: 2, issuedAt: now, expiresAt: now.AddDays(13), enforceFeatureGates: false);
        Assert.DoesNotThrowAsync(() => LegacyServerImportEngine.BuildDryRunPreviewAsync(options, config));
    }

    /// <summary>Verifies <see cref="LoginLimitsStore"/> stops enforcing IP/PC caps when <c>enterprise-security:connection-limits</c> turns off.</summary>
    [Test]
    public void LoginLimitsStore_RespectsConnectionLimitsGate()
    {
        var (priv, pubPem) = CreateEd25519KeyPair();
        DeveloperHub.SetTestFeaturePolicyPublicKeyPem(pubPem);
        var now = DateTimeOffset.UtcNow;

        HubFeatureGate.InitializeProcessDefaults();
        var settings = new LoginLimitsSettings { MaxWindowsPerIp = 1, MaxWindowsPerPc = 1, ExemptHostPc = false, OverLimitMode = "block" };

        var blocked = LoginLimitsStore.Evaluate(settings, "203.0.113.10", "pc-1", otherSameIpCount: 3, otherSamePcCount: 1, isHostMachine: false);
        Assert.That(blocked.Allowed, Is.False);
        Assert.That(blocked.Exceeded, Is.True);

        ApplySignedPolicy(priv, revision: 1, issuedAt: now.AddMinutes(-1), expiresAt: now.AddDays(13), enforceFeatureGates: false, disabledFeatures: ["enterprise-security:connection-limits"]);

        var permitted = LoginLimitsStore.Evaluate(settings, "203.0.113.10", "pc-1", otherSameIpCount: 3, otherSamePcCount: 1, isHostMachine: false);
        Assert.That(permitted.Allowed, Is.True);
        Assert.That(permitted.Exceeded, Is.False);
        Assert.That(permitted.EffectiveLimit, Is.EqualTo(0));
    }

    /// <summary>Verifies Account Safety fails safe when disabled: existing locks and PIN checks remain protective while new mutations and commands are blocked.</summary>
    /// <returns>Async test task.</returns>
    [Test]
    public async Task AccountSafety_FailSafe_PreservesExistingLocksAndPin_BlocksNewMutationsAsync()
    {
        var (priv, pubPem) = CreateEd25519KeyPair();
        DeveloperHub.SetTestFeaturePolicyPublicKeyPem(pubPem);
        var now = DateTime.UtcNow;

        var storePath = Path.Combine(this._tempDir!, "safety-l2.json");
        var engine = new AccountSafetyEngine(new AccountSafetyConfiguration { ItemLockEnabled = true, UnlockWaitHours = 24 }, new AccountSafetyStore(storePath));
        var existingItemId = Guid.NewGuid();
        Assert.That(engine.Lock("alice", existingItemId, "Kris +7", "AliceDK", now), Is.EqualTo(ItemLockResult.Locked));
        engine.PinChanged("alice", now);

        // Disable enterprise-security:account-safety.
        ApplySignedPolicy(priv, revision: 1, issuedAt: DateTimeOffset.UtcNow.AddMinutes(-1), expiresAt: DateTimeOffset.UtcNow.AddDays(13), enforceFeatureGates: false, disabledFeatures: ["enterprise-security:account-safety"]);

        Assert.That(HubFeatureGate.Default.IsPlugInAllowed(typeof(AccountSafetyPlugIn).GUID), Is.True, "AccountSafetyPlugIn stays active for fail-safe protection.");

        // Existing lock & PIN check STILL protect the account.
        Assert.That(engine.IsLocked("alice", existingItemId, now.AddMinutes(5)), Is.True);
        Assert.That(engine.Locks("alice", now.AddMinutes(5)), Has.Count.EqualTo(1));
        var storedHash = AccountSafetyEngine.HashPin("1234");
        Assert.That(engine.CheckPin("alice", storedHash, "1234", now.AddMinutes(5)).Result, Is.EqualTo(PinCheckResult.Ok));

        // New mutations are blocked.
        var newItemId = Guid.NewGuid();
        Assert.That(engine.Lock("alice", newItemId, "New Sword", "AliceDK", now.AddMinutes(5)), Is.EqualTo(ItemLockResult.Off));
        Assert.That(engine.Unlock("alice", existingItemId, now.AddMinutes(5)).Result, Is.EqualTo(ItemLockResult.Off));
        Assert.That(engine.IsLocked("alice", existingItemId, now.AddMinutes(5)), Is.True, "Existing lock remains intact after blocked unlock.");
        Assert.That(engine.RecordLogin("alice", "198.51.100.7", "game", true, now.AddMinutes(5)), Is.Null);
        Assert.That(engine.EnterWorld("alice", "198.51.100.7", now.AddMinutes(5)), Is.EqualTo(((SafetyLoginEntry?)null, false)));
        engine.RecordTrade("alice", new SafetyTradeEntry { Kind = "trade", Partner = "Bob" }, now.AddMinutes(5));
        Assert.That(engine.Trades("alice", 10), Is.Empty);

        // Chat commands & web client action handler keep /unlock <pin> + EnterPin for accounts with existing PIN, and block lock mutations.
        var context = GameContextTestHelper.CreateGameContext([
            new PlugInConfiguration
            {
                TypeId = typeof(AccountSafetyPlugIn).GUID,
                IsActive = true,
                CustomConfiguration = JsonSerializer.Serialize(new AccountSafetyConfiguration { FileName = storePath }),
            },
        ]);
        try
        {
            var player = await PlayerTestHelper.CreatePlayerAsync(context).ConfigureAwait(false);
            player.Account = new BasicModel.Account { LoginName = "alice", VaultPassword = storedHash };
            var msgPlugIn = Mock.Get(player.ViewPlugIns.GetPlugIn<IShowMessagePlugIn>()!);

            await new LockItemChatCommandPlugIn().HandleCommandAsync(player, "/lockitem 1").ConfigureAwait(false);
            msgPlugIn.Verify(v => v.ShowMessageAsync(It.Is<string>(m => m.Contains("Account safety", StringComparison.OrdinalIgnoreCase)), MessageType.BlueNormal), Times.Once);

            await new UnlockChatCommandPlugIn().HandleCommandAsync(player, "/unlock 1234").ConfigureAwait(false);
            Assert.That(AccountSafetyPlugIn.Get(context)!.IsEntered(player), Is.True, "/unlock with existing PIN must still work when feature is gated off.");

            var actionPlugIn = new HnmoAccountSafetyActionHandlerPlugIn();
            var enterPinPacket = new byte[HnmoAccountSafetyAction.Length];
            _ = new HnmoAccountSafetyAction(enterPinPacket) { Action = HnmoAccountSafetyAction.HnmoAccountSafetyActionType.EnterPin, Pin = 1234 };
            await actionPlugIn.HandlePacketAsync(player, enterPinPacket).ConfigureAwait(false);

            var lockPacket = new byte[HnmoAccountSafetyAction.Length];
            _ = new HnmoAccountSafetyAction(lockPacket) { Action = HnmoAccountSafetyAction.HnmoAccountSafetyActionType.LockItem, Slot = 20 };
            await actionPlugIn.HandlePacketAsync(player, lockPacket).ConfigureAwait(false);
            msgPlugIn.Verify(v => v.ShowMessageAsync(It.Is<string>(m => m.Contains("Account safety", StringComparison.OrdinalIgnoreCase)), MessageType.BlueNormal), Times.Exactly(2));
        }
        finally
        {
            if (context is IAsyncDisposable asyncDisposable)
            {
                await asyncDisposable.DisposeAsync().ConfigureAwait(false);
            }
        }
    }

    /// <summary>Verifies multi-feature add-on kill cascading on <see cref="HubLicencePackage"/> and <c>feature-disabled</c> shop refusals.</summary>
    /// <returns>Async test task.</returns>
    [Test]
    public async Task HubLicencePackage_MultiFeatureCascade_And_ShopFeatureDisabledRefusalAsync()
    {
        var (priv, pubPem) = CreateEd25519KeyPair();
        DeveloperHub.SetTestFeaturePolicyPublicKeyPem(pubPem);
        var now = DateTimeOffset.UtcNow;

        ApplySignedPolicy(
            priv,
            revision: 1,
            issuedAt: now.AddMinutes(-1),
            expiresAt: now.AddDays(13),
            enforceFeatureGates: true,
            enabledFeatures: ["payments-vip:bank-topups"],
            disabledFeatures: ["payments-vip:vip"]);

        var bundle = new HubLicencePackage(
            "bundle-vip-bank",
            "addon",
            "Payments + VIP",
            "Thanh toan + VIP",
            string.Empty,
            string.Empty,
            0,
            0,
            ["s6"],
            "month",
            30,
            new Dictionary<string, long> { ["usd"] = 1500 },
            false,
            1,
            "feature",
            Features: ["payments-vip:bank-topups", "payments-vip:vip"]);

        Assert.That(bundle.HasKilledFeature(DeveloperHub.EvaluateFeaturePolicy()), Is.True, "Killing one feature in a multi-feature add-on must mark package disabled.");

        Environment.SetEnvironmentVariable(DeveloperHubAddress.EnvironmentVariableName, "https://hub.example.invalid");
        DeveloperHub.ChangeState(s =>
        {
            s.Request = new DeveloperHubRequest { Id = "req-1", Token = "tok-1" };
            s.HostName = "Host";
            s.HostContact = "host@example.com";
        });
        using var client = new HttpClient(new StubJsonHttpMessageHandler(HttpStatusCode.BadRequest, "{\"error\":\"feature-disabled\"}"));
        var checkout = await DeveloperHub.StartCheckoutAsync("bundle-vip-bank", "usd", "stripe", "Host", "host@example.com", client: client).ConfigureAwait(false);
        Assert.That(checkout.Started, Is.False);
        Assert.That(checkout.Code, Is.EqualTo("feature-disabled"));
        Assert.That(checkout.En, Does.Contain("disabled"));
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

    private void WriteHostPauses(IEnumerable<string> features)
    {
        HnmoStateStore.Open(this._pauseStateFile)?.WriteSection("hostFeaturePauses", new { PauseFeatures = features.ToList() }, JsonSerializerOptions.Default);
        HubFeatureGate.Default.NotifyChanged();
    }

    private static async Task WaitUntilAsync(Func<bool> condition, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (!condition() && DateTime.UtcNow < deadline)
        {
            await Task.Delay(25).ConfigureAwait(false);
        }
    }

    private static GameContext CreateGameContextWithAccount(
        string loginName,
        string characterName,
        bool isBot,
        IReadOnlyCollection<PlugInConfiguration> configurations,
        params System.Reflection.Assembly[] plugInAssemblies)
        => CreateGameContextWithTwoAccounts(loginName, characterName, null, null, configurations, isBotFirst: isBot, plugInAssemblies);

    private static GameContext CreateGameContextWithTwoAccounts(
        string loginA,
        string charA,
        string? loginB,
        string? charB,
        IReadOnlyCollection<PlugInConfiguration> configurations,
        params System.Reflection.Assembly[] plugInAssemblies)
        => CreateGameContextWithTwoAccounts(loginA, charA, loginB, charB, configurations, isBotFirst: false, plugInAssemblies);

    private static GameContext CreateGameContextWithTwoAccounts(
        string loginA,
        string charA,
        string? loginB,
        string? charB,
        IReadOnlyCollection<PlugInConfiguration> configurations,
        bool isBotFirst,
        params System.Reflection.Assembly[] plugInAssemblies)
    {
        var persistence = new InMemoryPersistenceContextProvider();
        var baseCtx = persistence.CreateNewContext();
        var gameConfig = baseCtx.CreateNew<BasicModel.GameConfiguration>();
        var mapDef = baseCtx.CreateNew<BasicModel.GameMapDefinition>();
        mapDef.Number = 0;
        mapDef.Name = "Lorencia";
        mapDef.TerrainData = new byte[ushort.MaxValue + 3];
        gameConfig.Maps.Add(mapDef);
        gameConfig.MaximumPartySize = 5;
        gameConfig.RecoveryInterval = int.MaxValue;
        gameConfig.MaximumInventoryMoney = int.MaxValue;
        gameConfig.ItemDropDuration = TimeSpan.FromMinutes(1);
        gameConfig.MaximumLevel = 400;

        var charClass = baseCtx.CreateNew<BasicModel.CharacterClass>();
        charClass.Number = 1;
        charClass.Name = "Dark Knight";
        charClass.HomeMap = mapDef;
        gameConfig.CharacterClasses.Add(charClass);

        AddAccount(baseCtx, mapDef, charClass, loginA, charA, isBotFirst);
        if (loginB is not null && charB is not null)
        {
            AddAccount(baseCtx, mapDef, charClass, loginB, charB, false);
        }

        baseCtx.SaveChangesAsync().GetAwaiter().GetResult();

        var plugInManager = new PlugInManager(configurations.ToList(), NullLoggerFactory.Instance, null, null);
        foreach (var asm in plugInAssemblies)
        {
            plugInManager.DiscoverAndRegisterPlugIns(asm);
        }

        var mapInitializer = new MapInitializer(gameConfig, new NullLogger<MapInitializer>(), NullDropGenerator.Instance, null);
        var context = new GameContext(gameConfig, persistence, mapInitializer, NullLoggerFactory.Instance, plugInManager, NullDropGenerator.Instance, new ConfigurationChangeMediator());
        mapInitializer.PlugInManager = context.PlugInManager;
        mapInitializer.PathFinderPool = context.PathFinderPool;
        return context;
    }

    private static void AddAccount(IContext ctx, BasicModel.GameMapDefinition mapDef, BasicModel.CharacterClass charClass, string loginName, string charName, bool isBot)
    {
        var account = ctx.CreateNew<BasicModel.Account>();
        account.LoginName = loginName;
        account.IsBot = isBot;
        var character = ctx.CreateNew<BasicModel.Character>();
        character.Name = charName;
        character.CharacterSlot = 0;
        character.CharacterClass = charClass;
        character.CurrentMap = mapDef;
        character.PositionX = 120;
        character.PositionY = 120;
        character.Inventory = ctx.CreateNew<BasicModel.ItemStorage>();
        character.Inventory.Money = 10000;
        character.Attributes.Add(new BasicModel.StatAttribute(Stats.Level, 100));
        account.Characters.Add(character);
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

    private sealed class StubJsonHttpMessageHandler(HttpStatusCode statusCode, string jsonResponse) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var response = new HttpResponseMessage(statusCode)
            {
                Content = new StringContent(jsonResponse, Encoding.UTF8, "application/json"),
            };
            return Task.FromResult(response);
        }
    }
}
