// <copyright file="FeatureGateRuntimeLayer2Tests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using HNMO.AttributeSystem;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Offline;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.ChatCommands;
using HNMO.GameLogic.PlugIns.UltimateAutoPlay;
using HNMO.GameLogic.Views;
using HNMO.Integrity;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.PlugIns;
using HNMO.Security.Core;
using Moq;
using NUnit.Framework;
using Org.BouncyCastle.Crypto.Generators;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Crypto.Signers;
using Org.BouncyCastle.OpenSsl;
using Org.BouncyCastle.Security;
using Org.BouncyCastle.X509;

/// <summary>
/// Unit tests for Side B Layer 2 runtime feature enforcement:
/// <see cref="HubFeatureGate"/>, <see cref="UltimateAutoPlayPolicyWriter"/>, <see cref="UltimateAutoPlayPlugIn"/>,
/// <see cref="OfflinePlayerManager"/>, <see cref="OfflineLevelingChatCommandPlugIn"/>,
/// <see cref="DeveloperHub"/> shop refusal and opt-in directory sync.
/// </summary>
[TestFixture]
[NonParallelizable]
public class FeatureGateRuntimeLayer2Tests
{
    private string? _savedStateFile;
    private string _savedMachineId = string.Empty;
    private string _savedLegacyMachineId = string.Empty;
    private string? _savedHubEnv;
    private Func<string?>? _savedDefaultPauseOverride;
    private string _tempDir = string.Empty;
    private string _pauseStatePath = string.Empty;

    /// <summary>Captures static Hub state and configures isolated temp state paths.</summary>
    [SetUp]
    public void SetUp()
    {
        this._savedStateFile = DeveloperHub.StateFile;
        this._savedMachineId = DeveloperHub.MachineId;
        this._savedLegacyMachineId = DeveloperHub.LegacyMachineId;
        this._savedHubEnv = Environment.GetEnvironmentVariable(DeveloperHubAddress.EnvironmentVariableName);
        this._savedDefaultPauseOverride = HubFeatureGate.DefaultPauseStatePathOverrideForTests;

        this._tempDir = Path.Combine(Path.GetTempPath(), "hnmo-fg-l2-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(this._tempDir);
        this._pauseStatePath = Path.Combine(this._tempDir, HnmoStateStore.StateFileName);

        DeveloperHub.ResetMemoryState();
        DeveloperHub.ResetShopCache();
        BridgeRuntimeFeaturePolicy.ClearCachedPoliciesForTests();
        DeveloperHub.StateFile = Path.Combine(this._tempDir, "developer-hub.json");
        DeveloperHub.MachineId = "mach-l2-runtime-tests";
        DeveloperHub.LegacyMachineId = string.Empty;
        HubFeatureGate.DefaultPauseStatePathOverrideForTests = () => this._pauseStatePath;
    }

    /// <summary>Restores static Hub state and cleans temporary test directories.</summary>
    [TearDown]
    public void TearDown()
    {
        DeveloperHub.ResetMemoryState();
        DeveloperHub.ResetShopCache();
        BridgeRuntimeFeaturePolicy.ClearCachedPoliciesForTests();
        DeveloperHub.SetTestFeaturePolicyPublicKeyPem(null);
        DeveloperHub.StateFile = this._savedStateFile;
        DeveloperHub.MachineId = this._savedMachineId;
        DeveloperHub.LegacyMachineId = this._savedLegacyMachineId;
        Environment.SetEnvironmentVariable(DeveloperHubAddress.EnvironmentVariableName, this._savedHubEnv);
        HubFeatureGate.DefaultPauseStatePathOverrideForTests = this._savedDefaultPauseOverride;
        HubFeatureGate.Default.NotifyChanged();

        if (Directory.Exists(this._tempDir))
        {
            try
            {
                Directory.Delete(this._tempDir, recursive: true);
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
    /// Verifies <see cref="HubFeatureGate"/> persists disable-only pauses in <c>hnmo-state.json</c>,
    /// canonicalizes <c>boss-alerts</c> aliases, enforces parent-group pauses, cannot override Hub kills/gates,
    /// keeps core routes always open, and forwards change notifications.
    /// </summary>
    [Test]
    public void HubFeatureGate_HostPausesAreDisableOnly_NormalizeAliasesAndPreserveCoreRoutes()
    {
        var hubKilledVipAndGated = new EffectiveFeaturePolicyState(
            FeaturePolicyStatus.Valid,
            IsVerified: true,
            EnforceFeatureGates: true,
            GlobalDisable: ["scale-bots"],
            EnabledFeatures: ["payments-vip:bank-topups", "ultimate-autoplay", "studio-content"],
            DisabledFeatures: ["payments-vip:vip"],
            Revision: 7,
            IssuedAt: DateTimeOffset.UtcNow.AddHours(-1),
            ExpiresAt: DateTimeOffset.UtcNow.AddDays(13),
            Message: string.Empty);

        EffectiveFeaturePolicyState currentPolicy = AllowAllFree();

        var gate = new HubFeatureGate(_ => currentPolicy, () => this._pauseStatePath, subscribeToDeveloperHub: false);
        var changes = 0;
        gate.FeatureAvailabilityChanged += (_, _) => changes++;

        gate.SetHostPausedFeatures(["  ULTIMATE-AUTOPLAY:BOSS-ALERTS  ", "payments-vip:vip", "ultimate-autoplay:boss-focus", ""]);
        Assert.That(changes, Is.EqualTo(1));
        Assert.That(gate.GetHostPausedFeatures(), Is.EqualTo(new[] { "ultimate-autoplay:boss-focus", "payments-vip:vip" }));

        // Persisted state is readable by another instance pointing at the same file.
        var reloadedGate = new HubFeatureGate(_ => currentPolicy, () => this._pauseStatePath, subscribeToDeveloperHub: false);
        Assert.That(reloadedGate.IsFeatureAllowed("ultimate-autoplay:boss-alerts"), Is.False);
        Assert.That(reloadedGate.IsFeatureAllowed("ultimate-autoplay:boss-focus"), Is.False);
        Assert.That(reloadedGate.IsFeatureAllowed("payments-vip:vip"), Is.False);
        Assert.That(reloadedGate.IsFeatureAllowed("payments-vip:bank-topups"), Is.True);

        // Parent group pause blocks all child sub-features.
        reloadedGate.SetHostPausedFeatures(["ultimate-autoplay"]);
        Assert.That(reloadedGate.IsFeatureAllowed("ultimate-autoplay:plug-in"), Is.False);
        Assert.That(reloadedGate.IsFeatureAllowed("ultimate-autoplay:offlevel"), Is.False);

        // Clearing local host pauses NEVER overrides Hub kills or commercial gates.
        currentPolicy = hubKilledVipAndGated;
        reloadedGate.SetHostPausedFeatures([]);
        Assert.That(reloadedGate.IsFeatureAllowed("scale-bots:ai-bots"), Is.False);
        Assert.That(reloadedGate.IsFeatureAllowed("payments-vip:vip"), Is.False);
        Assert.That(reloadedGate.IsFeatureAllowed("payments-vip:escrow"), Is.False, "Unentitled commercial feature must remain blocked under EnforceFeatureGates=true.");
        Assert.That(reloadedGate.IsFeatureAllowed("payments-vip:bank-topups"), Is.True);
        Assert.That(reloadedGate.IsFeatureAllowed("ultimate-autoplay:boss-alerts"), Is.True);

        // Route allowance respects core exemptions even under gated mode.
        Assert.That(reloadedGate.IsRouteAllowed(string.Empty), Is.True);
        Assert.That(reloadedGate.IsRouteAllowed("/"), Is.True);
        Assert.That(reloadedGate.IsRouteAllowed("/server-plan"), Is.True);
        Assert.That(reloadedGate.IsRouteAllowed("/licence"), Is.True);
        Assert.That(reloadedGate.IsRouteAllowed("/account/security"), Is.True);
        Assert.That(reloadedGate.IsRouteAllowed("/host-profile"), Is.True);
        Assert.That(reloadedGate.IsRouteAllowed("/vip"), Is.False);
        Assert.That(reloadedGate.IsRouteAllowed("/escrow-contracts?page=2"), Is.False);
        Assert.That(reloadedGate.IsRouteAllowed("/world-editor"), Is.True);
    }

    /// <summary>
    /// Verifies <see cref="UltimateAutoPlayPolicyWriter"/> clamps disabled sub-features (with <c>boss-alerts</c> alias),
    /// emits <see cref="UltimateAutoPlayPolicyWriter.DisabledPolicyJson"/> when <c>ultimate-autoplay:plug-in</c> is disabled,
    /// and pushes refreshed <c>F5 57</c> policy packets live to online players on availability change.
    /// </summary>
    /// <returns>Async task.</returns>
    [Test]
    public async Task UltimateAutoPlayPolicyWriterAndPlugIn_ClampSubFeaturesDisableAllAndPushF557LiveAsync()
    {
        var pausedGate = new HubFeatureGate(
            _ => AllowAllFree(),
            () => null,
            () => ["ultimate-autoplay:boss-alerts", "ultimate-autoplay:patrol"],
            subscribeToDeveloperHub: false);

        var config = new UltimateAutoPlayConfiguration();
        var clampedJson = UltimateAutoPlayPolicyWriter.Write(config, plugInActive: true, vipLevel: 2, pausedGate);
        using (var clampedDoc = JsonDocument.Parse(clampedJson))
        {
            Assert.That(clampedDoc.RootElement.GetProperty("enabled").GetBoolean(), Is.True);
            var features = clampedDoc.RootElement.GetProperty("features");
            Assert.That(features.GetProperty("bossFocus").GetProperty("allowed").GetBoolean(), Is.False);
            Assert.That(features.GetProperty("bossFocus").GetProperty("vipRequired").GetBoolean(), Is.False);
            Assert.That(features.GetProperty("patrol").GetProperty("allowed").GetBoolean(), Is.False);
            Assert.That(features.GetProperty("sparkleGuide").GetProperty("allowed").GetBoolean(), Is.True);
            Assert.That(features.GetProperty("manaSdPotions").GetProperty("allowed").GetBoolean(), Is.True);
        }

        var plugInKilledGate = new HubFeatureGate(
            _ => AllowAllFree(),
            () => null,
            () => ["ultimate-autoplay:plug-in"],
            subscribeToDeveloperHub: false);
        Assert.That(
            UltimateAutoPlayPolicyWriter.Write(config, plugInActive: true, vipLevel: 2, plugInKilledGate),
            Is.EqualTo(UltimateAutoPlayPolicyWriter.DisabledPolicyJson));

        // Broadcast refreshed F5 57 packet to entered players on both explicit push and HubFeatureGate.Default changes.
        var pluginCfg = new PlugInConfiguration
        {
            TypeId = typeof(UltimateAutoPlayPlugIn).GUID,
            IsActive = true,
            CustomConfiguration = JsonSerializer.Serialize(new UltimateAutoPlayConfiguration()),
        };
        var gameContext = GameContextTestHelper.CreateGameContext([pluginCfg]);
        var player = await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);
        await gameContext.AddPlayerAsync(player).ConfigureAwait(false);
        var plugin = UltimateAutoPlayPlugIn.Get(gameContext)!;
        var sentPayloads = new List<string>();
        var viewMock = Mock.Get(player.ViewPlugIns.GetPlugIn<IHnmoUltimateAutoPlayViewPlugIn>()!);
        viewMock.Setup(v => v.ShowUltimateAutoPlayPolicyAsync(It.IsAny<string>()))
            .Callback<string>(sentPayloads.Add)
            .Returns(ValueTask.CompletedTask);

        await plugin.PlayerStateChangedAsync(player, PlayerState.CharacterSelection, PlayerState.EnteredWorld).ConfigureAwait(false);
        Assert.That(sentPayloads, Has.Count.EqualTo(1));
        Assert.That(JsonDocument.Parse(sentPayloads[0]).RootElement.GetProperty("enabled").GetBoolean(), Is.True);

        await plugin.PushPolicyToEveryoneAsync(gameContext, config, pausedGate).ConfigureAwait(false);
        Assert.That(sentPayloads, Has.Count.EqualTo(2));
        using (var pushedDoc = JsonDocument.Parse(sentPayloads[1]))
        {
            Assert.That(pushedDoc.RootElement.GetProperty("features").GetProperty("bossFocus").GetProperty("allowed").GetBoolean(), Is.False);
        }

        // Now pause ultimate-autoplay:plug-in on HubFeatureGate.Default and verify WatchSettings pushes DisabledPolicyJson live.
        HubFeatureGate.Default.SetHostPausedFeatures(["ultimate-autoplay:plug-in"], this._pauseStatePath);
        var deadline = DateTime.UtcNow.AddSeconds(3);
        while (DateTime.UtcNow < deadline && (sentPayloads.Count < 3 || sentPayloads[^1] != UltimateAutoPlayPolicyWriter.DisabledPolicyJson))
        {
            await Task.Delay(20).ConfigureAwait(false);
        }

        Assert.That(sentPayloads.Count, Is.GreaterThanOrEqualTo(3));
        Assert.That(sentPayloads[^1], Is.EqualTo(UltimateAutoPlayPolicyWriter.DisabledPolicyJson));
    }

    /// <summary>
    /// Verifies <see cref="OfflinePlayerManager"/> and <see cref="OfflineLevelingChatCommandPlugIn"/> gate <c>/offlevel</c>
    /// on <c>ultimate-autoplay:offlevel</c>, leave <c>/offtrade</c> unaffected, and stop live non-offtrade sessions on kill.
    /// </summary>
    /// <returns>Async task.</returns>
    [Test]
    public async Task OfflinePlayerManagerAndChatCommand_GateOffLevelKeepOffTradeAndStopLiveSessionsAsync()
    {
        var gameContext = GameContextTestHelper.CreateGameContext();
        var realPlayer = await this.CreatePersistedPlayerAsync(gameContext, "offuser1", "OffChar1").ConfigureAwait(false);
        realPlayer.TryAddMoney(1_000_000);
        realPlayer.Attributes![Stats.Level] = 100;

        var manager = new OfflinePlayerManager();
        var pausedGate = new HubFeatureGate(
            _ => AllowAllFree(),
            () => null,
            () => ["ultimate-autoplay:offlevel"],
            subscribeToDeveloperHub: false);
        var allowedGate = new HubFeatureGate(
            _ => AllowAllFree(),
            () => null,
            () => [],
            subscribeToDeveloperHub: false);

        // StartAsync refuses cleanly while offlevel is disabled.
        var startedWhileBlocked = await manager.StartAsync(realPlayer, "offuser1", pausedGate).ConfigureAwait(false);
        Assert.That(startedWhileBlocked, Is.False);
        Assert.That(manager.IsActive("offuser1"), Is.False);

        // /offlevel chat command shows localized EN/VI blue refusal without touching OfflinePlayerManager.
        HubFeatureGate.Default.SetHostPausedFeatures(["ultimate-autoplay:offlevel"], this._pauseStatePath);
        var chatCmd = new OfflineLevelingChatCommandPlugIn();
        var messageMock = Mock.Get(realPlayer.ViewPlugIns.GetPlugIn<IShowMessagePlugIn>()!);
        realPlayer.Culture = CultureInfo.GetCultureInfo("en");
        await chatCmd.HandleCommandAsync(realPlayer, "/offlevel").ConfigureAwait(false);
        messageMock.Verify(v => v.ShowMessageAsync(It.Is<string>(m => m.Contains("/offlevel") && m.Contains("disabled")), MessageType.BlueNormal), Times.Once);

        realPlayer.Culture = CultureInfo.GetCultureInfo("vi");
        await chatCmd.HandleCommandAsync(realPlayer, "/offlevel").ConfigureAwait(false);
        messageMock.Verify(v => v.ShowMessageAsync(It.Is<string>(m => m.Contains("/offlevel") && m.Contains("tắt")), MessageType.BlueNormal), Times.Once);

        // Active /offlevel sessions stop when offlevel becomes disallowed, while /offtrade sessions stay running.
        var offLevelSession = await PlayerTestHelper.CreateOfflineLevelingPlayerAsync(gameContext).ConfigureAwait(false);
        var offTradeSession = await PlayerTestHelper.CreateOfflineLevelingPlayerAsync(gameContext).ConfigureAwait(false);
        Assert.That(manager.TryAdd("offlevel-acc", offLevelSession, isOffTrade: false), Is.True);
        Assert.That(manager.TryAdd("offtrade-acc", offTradeSession, isOffTrade: true), Is.True);

        Assert.That(await manager.StopDisallowedOffLevelSessionsAsync(allowedGate).ConfigureAwait(false), Is.EqualTo(0));
        Assert.That(manager.IsActive("offlevel-acc"), Is.True);
        Assert.That(manager.IsActive("offtrade-acc"), Is.True);

        Assert.That(await manager.StopDisallowedOffLevelSessionsAsync(pausedGate).ConfigureAwait(false), Is.EqualTo(1));
        Assert.That(manager.IsActive("offlevel-acc"), Is.False);
        Assert.That(manager.IsActive("offtrade-acc"), Is.True);
        await manager.StopAsync("offtrade-acc").ConfigureAwait(false);

        // StartOffTradeAsync itself does NOT check ultimate-autoplay:offlevel and stays runnable even when offlevel is paused.
        var tradeManager = new OfflinePlayerManager();
        var offTrader = await this.CreatePersistedPlayerAsync(gameContext, "trader-keep", "TraderKeep").ConfigureAwait(false);
        var offTradeAttempt = await tradeManager.StartOffTradeAsync(offTrader, "trader-keep", 12, true).ConfigureAwait(false);
        Assert.That(offTradeAttempt, Is.True);
        Assert.That(tradeManager.IsActive("trader-keep"), Is.True);
        await tradeManager.StopAsync("trader-keep").ConfigureAwait(false);
    }

    /// <summary>
    /// Verifies live <c>/offlevel</c> sessions (<see cref="OfflinePlayerMuHelper"/> + <see cref="OfflinePlayerManager"/>)
    /// and all 4 realms (<c>s6</c>, <c>s9</c>, <c>classic</c>, <c>arena</c>) stay up across (a) corrupt
    /// <c>developer-hub.json</c> on an unlinked host, (b) machine-id mismatch, and (c) expired policy with
    /// <c>EnforceFeatureGates=true</c>, and stop ONLY on an explicit verified kill-switch (<c>GlobalDisable</c> /
    /// <c>DisabledFeatures</c>) or local host pause.
    /// </summary>
    /// <returns>Async task.</returns>
    [Test]
    public async Task OfflevelAndAll4Realms_StayUpOnCorruptMismatchedAndExpiredPolicies_AndStopOnlyOnVerifiedKillOrPauseAsync()
    {
        var (priv, pubPem) = CreateEd25519KeyPair();
        DeveloperHub.SetTestFeaturePolicyPublicKeyPem(pubPem);
        var allRealms = new[] { "s6", "s9", "classic", "arena" };

        var gameContext = GameContextTestHelper.CreateGameContext();
        var offLevelPlayer = await PlayerTestHelper.CreateOfflineLevelingPlayerAsync(gameContext).ConfigureAwait(false);
        offLevelPlayer.Account!.LoginName = "off-live";
        var offTradePlayer = await PlayerTestHelper.CreateOfflineLevelingPlayerAsync(gameContext).ConfigureAwait(false);
        offTradePlayer.Account!.LoginName = "trade-live";

        Assert.That(gameContext.OfflinePlayerManager.TryAdd("off-live", offLevelPlayer, isOffTrade: false), Is.True);
        Assert.That(gameContext.OfflinePlayerManager.TryAdd("trade-live", offTradePlayer, isOffTrade: true), Is.True);
        var liveHelper = new OfflinePlayerMuHelper(offLevelPlayer);
        liveHelper.Start();

        try
        {
            // (a) Corrupt developer-hub.json on an unlinked host -> all 4 realms + live /offlevel stay up across helper ticks.
            File.WriteAllText(DeveloperHub.StateFile!, "{corrupt-unlinked");
            HubFeatureGate.Default.NotifyChanged();
            await Task.Delay(700).ConfigureAwait(false);

            var corruptPolicy = DeveloperHub.EvaluateFeaturePolicy();
            Assert.That(corruptPolicy.Status, Is.EqualTo(FeaturePolicyStatus.Malformed));
            Assert.That(corruptPolicy.EnforceFeatureGates, Is.False);
            foreach (var realm in allRealms)
            {
                Assert.That(HubFeatureGate.Default.IsRealmAllowed(realm), Is.True, $"Corrupt unlinked policy must not disable {realm}.");
                Assert.That(BridgeRuntimeFeaturePolicy.IsRealmAllowed(realm, this._tempDir, DateTimeOffset.UtcNow, DeveloperHub.MachineId, string.Empty, pubPem), Is.True);
            }

            Assert.That(await gameContext.OfflinePlayerManager.StopDisallowedOffLevelSessionsAsync().ConfigureAwait(false), Is.EqualTo(0));
            Assert.That(gameContext.OfflinePlayerManager.IsActive("off-live"), Is.True);
            Assert.That(gameContext.OfflinePlayerManager.IsActive("trade-live"), Is.True);

            // (b) Machine-id mismatch (even if mismatched payload asserts enforceFeatureGates=true + Classic/offlevel kills).
            var now = DateTimeOffset.UtcNow;
            var mismatchedBytes = SignFeaturePolicy(
                priv,
                "mach-foreign-host",
                revision: 2,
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
                    ["FeaturePolicy"] = JsonNode.Parse(mismatchedBytes),
                    ["FeaturePolicyRevision"] = 2,
                }.ToJsonString());
            BridgeRuntimeFeaturePolicy.ClearCachedPoliciesForTests();
            HubFeatureGate.Default.NotifyChanged();
            await Task.Delay(700).ConfigureAwait(false);

            var mismatchPolicy = DeveloperHub.EvaluateFeaturePolicy();
            Assert.That(mismatchPolicy.Status, Is.EqualTo(FeaturePolicyStatus.MachineMismatch));
            Assert.That(mismatchPolicy.EnforceFeatureGates, Is.False);
            foreach (var realm in allRealms)
            {
                Assert.That(HubFeatureGate.Default.IsRealmAllowed(realm), Is.True, $"Mismatched policy must not disable {realm}.");
                Assert.That(BridgeRuntimeFeaturePolicy.IsRealmAllowed(realm, this._tempDir, now, DeveloperHub.MachineId, string.Empty, pubPem), Is.True);
            }

            Assert.That(await gameContext.OfflinePlayerManager.StopDisallowedOffLevelSessionsAsync().ConfigureAwait(false), Is.EqualTo(0));
            Assert.That(gameContext.OfflinePlayerManager.IsActive("off-live"), Is.True);

            // (c) Expired policy with EnforceFeatureGates=true and enabledFeatures omitting Classic and offlevel.
            DeveloperHub.ResetMemoryState();
            DeveloperHub.SetTestFeaturePolicyPublicKeyPem(pubPem);
            File.Delete(DeveloperHub.StateFile!);
            BridgeRuntimeFeaturePolicy.ClearCachedPoliciesForTests();
            var issued = now.AddDays(-16);
            var expiredBytes = SignFeaturePolicy(
                priv,
                DeveloperHub.MachineId,
                revision: 3,
                issuedAt: issued,
                expiresAt: now.AddDays(-2),
                enforceFeatureGates: true,
                enabledFeatures: ["payments-vip:vip"]);
            DeveloperHub.RememberFolderLimits(new JsonObject { ["featurePolicy"] = JsonNode.Parse(expiredBytes) }, issued.UtcDateTime, issued);
            HubFeatureGate.Default.NotifyChanged();
            await Task.Delay(700).ConfigureAwait(false);

            var expiredPolicy = DeveloperHub.EvaluateFeaturePolicy();
            Assert.That(expiredPolicy.Status, Is.EqualTo(FeaturePolicyStatus.Expired));
            Assert.That(expiredPolicy.EnforceFeatureGates, Is.False);
            foreach (var realm in allRealms)
            {
                Assert.That(HubFeatureGate.Default.IsRealmAllowed(realm), Is.True, $"Expired policy must not disable {realm}.");
                Assert.That(BridgeRuntimeFeaturePolicy.IsRealmAllowed(realm, this._tempDir, now, DeveloperHub.MachineId, string.Empty, pubPem), Is.True);
            }

            Assert.That(await gameContext.OfflinePlayerManager.StopDisallowedOffLevelSessionsAsync().ConfigureAwait(false), Is.EqualTo(0));
            Assert.That(gameContext.OfflinePlayerManager.IsActive("off-live"), Is.True);

            // Verified explicit DisabledFeatures kill-switch DOES stop live /offlevel (via TriggerStopOfflevelOnRevoke / GameContext handler).
            var killOfflevelBytes = SignFeaturePolicy(
                priv,
                DeveloperHub.MachineId,
                revision: 4,
                issuedAt: now.AddMinutes(-1),
                expiresAt: now.AddDays(13),
                enforceFeatureGates: false,
                disabledFeatures: ["ultimate-autoplay:offlevel"]);
            DeveloperHub.RememberFolderLimits(new JsonObject { ["featurePolicy"] = JsonNode.Parse(killOfflevelBytes) }, now.UtcDateTime, now);

            var deadline = DateTime.UtcNow.AddSeconds(5);
            while (DateTime.UtcNow < deadline && gameContext.OfflinePlayerManager.IsActive("off-live"))
            {
                await Task.Delay(25).ConfigureAwait(false);
            }

            Assert.That(gameContext.OfflinePlayerManager.IsActive("off-live"), Is.False, "Verified DisabledFeatures kill must stop /offlevel live.");
            Assert.That(gameContext.OfflinePlayerManager.IsActive("trade-live"), Is.True, "/offtrade must remain spared.");

            // Lift Hub kill cleanly, re-seed live /offlevel session, verify GlobalDisable and Host Pause also stop /offlevel cleanly.
            var clearKillsBytes = SignFeaturePolicy(
                priv,
                DeveloperHub.MachineId,
                revision: 5,
                issuedAt: now,
                expiresAt: now.AddDays(13),
                enforceFeatureGates: false);
            DeveloperHub.RememberFolderLimits(new JsonObject { ["featurePolicy"] = JsonNode.Parse(clearKillsBytes) }, now.UtcDateTime, now);

            var globalKilledPlayer = await PlayerTestHelper.CreateOfflineLevelingPlayerAsync(gameContext).ConfigureAwait(false);
            globalKilledPlayer.Account!.LoginName = "off-global";
            Assert.That(gameContext.OfflinePlayerManager.TryAdd("off-global", globalKilledPlayer, isOffTrade: false), Is.True);
            await using (var globalHelper = new OfflinePlayerMuHelper(globalKilledPlayer))
            {
                globalHelper.Start();
                var globalKillBytes = SignFeaturePolicy(
                    priv,
                    DeveloperHub.MachineId,
                    revision: 6,
                    issuedAt: now.AddSeconds(1),
                    expiresAt: now.AddDays(13),
                    enforceFeatureGates: false,
                    globalDisable: ["ultimate-autoplay"]);
                DeveloperHub.RememberFolderLimits(new JsonObject { ["featurePolicy"] = JsonNode.Parse(globalKillBytes) }, now.UtcDateTime, now);

                var globalDeadline = DateTime.UtcNow.AddSeconds(5);
                while (DateTime.UtcNow < globalDeadline && gameContext.OfflinePlayerManager.IsActive("off-global"))
                {
                    await Task.Delay(25).ConfigureAwait(false);
                }

                Assert.That(gameContext.OfflinePlayerManager.IsActive("off-global"), Is.False, "Verified GlobalDisable kill must stop /offlevel live.");
            }

            var clearAgainBytes = SignFeaturePolicy(
                priv,
                DeveloperHub.MachineId,
                revision: 7,
                issuedAt: now.AddSeconds(2),
                expiresAt: now.AddDays(13),
                enforceFeatureGates: false);
            DeveloperHub.RememberFolderLimits(new JsonObject { ["featurePolicy"] = JsonNode.Parse(clearAgainBytes) }, now.UtcDateTime, now);

            var pausedPlayer = await PlayerTestHelper.CreateOfflineLevelingPlayerAsync(gameContext).ConfigureAwait(false);
            pausedPlayer.Account!.LoginName = "off-paused";
            Assert.That(gameContext.OfflinePlayerManager.TryAdd("off-paused", pausedPlayer, isOffTrade: false), Is.True);
            await using (var pausedHelper = new OfflinePlayerMuHelper(pausedPlayer))
            {
                pausedHelper.Start();
                HubFeatureGate.Default.SetHostPausedFeatures(["ultimate-autoplay:offlevel"], this._pauseStatePath);

                var pauseDeadline = DateTime.UtcNow.AddSeconds(5);
                while (DateTime.UtcNow < pauseDeadline && gameContext.OfflinePlayerManager.IsActive("off-paused"))
                {
                    await Task.Delay(25).ConfigureAwait(false);
                }

                Assert.That(gameContext.OfflinePlayerManager.IsActive("off-paused"), Is.False, "Local host pause must stop /offlevel live.");
            }

            Assert.That(gameContext.OfflinePlayerManager.IsActive("trade-live"), Is.True, "/offtrade must still be running after pause.");
        }
        finally
        {
            await liveHelper.DisposeAsync().ConfigureAwait(false);
            await gameContext.OfflinePlayerManager.StopAsync("off-live").ConfigureAwait(false);
            await gameContext.OfflinePlayerManager.StopAsync("off-global").ConfigureAwait(false);
            await gameContext.OfflinePlayerManager.StopAsync("off-paused").ConfigureAwait(false);
            await gameContext.OfflinePlayerManager.StopAsync("trade-live").ConfigureAwait(false);
            if (gameContext is IAsyncDisposable asyncContext)
            {
                await asyncContext.DisposeAsync().ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    /// Verifies <see cref="DeveloperHub.GetPackagesAsync"/> marks packages matching Hub kills via
    /// <see cref="HubLicencePackage.IsFeatureDisabled"/> and <see cref="DeveloperHub.StartCheckoutAsync"/>
    /// returns <c>Code == "feature-disabled"</c> cleanly on HTTP 403 refusal.
    /// </summary>
    /// <returns>Async task.</returns>
    [Test]
    public async Task DeveloperHubShop_FlagsDisabledFeaturePackagesAndRefusesFeatureDisabledCheckoutAsync()
    {
        var (priv, pubPem) = CreateEd25519KeyPair();
        var now = DateTimeOffset.UtcNow;
        DeveloperHub.SetTestFeaturePolicyPublicKeyPem(pubPem);
        try
        {
            Environment.SetEnvironmentVariable(DeveloperHubAddress.EnvironmentVariableName, "http://127.0.0.1:57998");
            DeveloperHub.RememberFolderLimits(
                new JsonObject
                {
                    ["request"] = new JsonObject { ["id"] = "req-shop", ["token"] = "tok-shop" },
                    ["featurePolicy"] = JsonNode.Parse(SignFeaturePolicy(
                        priv,
                        DeveloperHub.MachineId,
                        revision: 1,
                        issuedAt: now,
                        expiresAt: now.AddDays(14),
                        enforceFeatureGates: false,
                        globalDisable: ["payments-vip:vip"],
                        enabledFeatures: [],
                        disabledFeatures: [])),
                },
                now.UtcDateTime,
                now);

            var catalogueJson = """
                {
                  "packages": [
                    {
                      "id": "vip-addon",
                      "kind": "addon",
                      "addon": "feature",
                      "features": ["payments-vip:vip"],
                      "name": { "en": "VIP Module", "vi": "Module VIP" },
                      "description": { "en": "VIP", "vi": "VIP" },
                      "billing": "month",
                      "prices": { "vnd": 200000 },
                      "order": 1
                    },
                    {
                      "id": "bots-addon",
                      "kind": "addon",
                      "addon": "feature:scale-bots:ai-bots",
                      "name": { "en": "AI Bots", "vi": "Bot AI" },
                      "description": { "en": "Bots", "vi": "Bot" },
                      "billing": "month",
                      "prices": { "vnd": 250000 },
                      "order": 2
                    }
                  ],
                  "providers": { "stripe": true, "payos": false, "bank": true }
                }
                """;

            using var handler = new StubRouterHttpHandler(req =>
            {
                if (req.RequestUri!.AbsolutePath.EndsWith("/api/request", StringComparison.Ordinal))
                {
                    return (HttpStatusCode.OK, "{\"ok\":true,\"request\":\"2026-07-01-reqshop\"}");
                }

                if (req.RequestUri.AbsolutePath.EndsWith("/api/licence-packages", StringComparison.Ordinal))
                {
                    return (HttpStatusCode.OK, catalogueJson);
                }

                if (req.RequestUri.AbsolutePath.EndsWith("/api/licence-checkout", StringComparison.Ordinal))
                {
                    return (HttpStatusCode.Forbidden, "{\"error\":\"feature-disabled\"}");
                }

                return (HttpStatusCode.NotFound, "{}");
            });
            using var client = new HttpClient(handler);

            var cat = await DeveloperHub.GetPackagesAsync(force: true, nowUtc: now.UtcDateTime, client: client).ConfigureAwait(false);
            Assert.That(cat.Ok, Is.True);
            Assert.That(cat.Packages, Has.Count.EqualTo(2));
            var vipAddon = cat.Packages.Single(p => p.Id == "vip-addon");
            var botsAddon = cat.Packages.Single(p => p.Id == "bots-addon");
            Assert.That(vipAddon.IsFeatureDisabled, Is.True);
            Assert.That(botsAddon.IsFeatureDisabled, Is.False);
            Assert.That(botsAddon.Features, Is.EqualTo(new[] { "scale-bots:ai-bots" }));

            // Distinguish HasDisabledFeature (includes commercial gate) vs HasKilledFeature (explicit kill only).
            var gatedPolicy = new EffectiveFeaturePolicyState(
                FeaturePolicyStatus.Valid,
                IsVerified: true,
                EnforceFeatureGates: true,
                GlobalDisable: [],
                EnabledFeatures: [],
                DisabledFeatures: [],
                Revision: 2,
                IssuedAt: now,
                ExpiresAt: now.AddDays(14),
                Message: string.Empty);
            Assert.That(botsAddon.HasDisabledFeature(gatedPolicy), Is.True);
            Assert.That(botsAddon.HasKilledFeature(gatedPolicy), Is.False);

            var checkout = await DeveloperHub.StartCheckoutAsync("vip-addon", "vnd", "stripe", "Host", "host@example.test", client: client).ConfigureAwait(false);
            Assert.That(checkout.Code, Is.EqualTo("feature-disabled"));
            Assert.That(checkout.Url, Is.Null);
            Assert.That(checkout.Bank, Is.Null);
            Assert.That(checkout.En, Does.Contain("disabled"));
            Assert.That(checkout.Vi, Does.Contain("bị tắt"));
        }
        finally
        {
            DeveloperHub.SetTestFeaturePolicyPublicKeyPem(null);
        }
    }

    /// <summary>
    /// Verifies <see cref="DeveloperHub.SyncDirectoryAsync"/> makes zero HTTP calls when off, not opted in, or <c>directory:listing</c>
    /// is disabled while unlisted; omits <c>ShortUrl</c> when <c>directory:join-links</c> is disabled; delists cleanly when
    /// <c>directory:listing</c> is killed after listing; and reads opt-in state cleanly via <see cref="DeveloperHub.ReadDirectoryOptIn"/>.
    /// </summary>
    /// <returns>Async task.</returns>
    [Test]
    public async Task DeveloperHubDirectory_RespectsOptInListingAndJoinLinksAsync()
    {
        var requests = new List<(HttpMethod Method, string Path, string Body)>();
        using var handler = new StubRouterHttpHandler(async req =>
        {
            var body = req.Content is null ? string.Empty : await req.Content.ReadAsStringAsync().ConfigureAwait(false);
            if (req.RequestUri!.AbsolutePath.EndsWith("/api/request", StringComparison.Ordinal))
            {
                return (HttpStatusCode.OK, "{\"ok\":true,\"request\":\"2026-07-01-reqdir\"}");
            }

            if (req.RequestUri.AbsolutePath.EndsWith("/api/licence-checkout", StringComparison.Ordinal))
            {
                return (HttpStatusCode.Forbidden, "{\"error\":\"feature-disabled\"}");
            }

            requests.Add((req.Method, req.RequestUri.AbsolutePath, body));
            if (req.Method == HttpMethod.Post)
            {
                return (HttpStatusCode.OK, "{\"listed\":true,\"code\":\"hnmo-play\",\"shortUrl\":\"https://hnmo.au/j/hnmo-play\"}");
            }

            if (req.Method == HttpMethod.Delete)
            {
                return (HttpStatusCode.OK, "{\"listed\":false}");
            }

            return (HttpStatusCode.NotFound, "{}");
        });
        using var client = new HttpClient(handler);

        var input = new DeveloperHub.DirectorySyncInput(true, "HNMO Realm", "https://play.example.com/", Code: "HNMO Play", Seasons: ["s6", "s9"]);

        // 1. HNMO_DEVELOPER_HUB=off -> 0 HTTP requests.
        Environment.SetEnvironmentVariable(DeveloperHubAddress.EnvironmentVariableName, "off");
        var offRes = await DeveloperHub.SyncDirectoryAsync(input, client: client).ConfigureAwait(false);
        Assert.That(offRes.Status, Is.EqualTo("off"));
        Assert.That(requests, Is.Empty);

        // Prepare linked Hub credentials + active URL (EnsureRequestAsync triggered via StartCheckoutAsync).
        Environment.SetEnvironmentVariable(DeveloperHubAddress.EnvironmentVariableName, "http://127.0.0.1:57997");
        _ = await DeveloperHub.StartCheckoutAsync("_bootstrap", "vnd", "stripe", "Host", "host@example.test", client: client).ConfigureAwait(false);
        Assert.That(DeveloperHub.ReadState().Request, Is.Not.Null);
        requests.Clear();

        // 2. Non-opted-in & unlisted -> 0 HTTP requests.
        var pausedNone = new HubFeatureGate(_ => AllowAllFree(), () => null, () => [], false);
        var optOutRes = await DeveloperHub.SyncDirectoryAsync(input with { OptIn = false }, pausedNone, client).ConfigureAwait(false);
        Assert.That(optOutRes.Status, Is.EqualTo("not-opted-in"));
        Assert.That(requests, Is.Empty);

        // 3. directory:listing disabled while unlisted -> 0 HTTP requests.
        var listingDisabled = new HubFeatureGate(_ => AllowAllFree(), () => null, () => ["directory:listing"], false);
        var disabledRes = await DeveloperHub.SyncDirectoryAsync(input, listingDisabled, client).ConfigureAwait(false);
        Assert.That(disabledRes.Status, Is.EqualTo("feature-disabled"));
        Assert.That(requests, Is.Empty);

        // 4. Opted in & allowed -> POST /api/directory with ShortUrl returned and DirectoryListed persisted.
        var okRes = await DeveloperHub.SyncDirectoryAsync(input, pausedNone, client).ConfigureAwait(false);
        Assert.That(okRes.Ok, Is.True);
        Assert.That(okRes.Listed, Is.True);
        Assert.That(okRes.ShortUrl, Is.EqualTo("https://hnmo.au/j/hnmo-play"));
        Assert.That(DeveloperHub.ReadState().DirectoryListed, Is.True);
        Assert.That(requests, Has.Count.EqualTo(1));
        Assert.That(requests[0].Method, Is.EqualTo(HttpMethod.Post));

        // 5. directory:join-links disabled -> still lists via POST, omits ShortUrl.
        var joinDisabled = new HubFeatureGate(_ => AllowAllFree(), () => null, () => ["directory:join-links"], false);
        var noJoinRes = await DeveloperHub.SyncDirectoryAsync(input, joinDisabled, client).ConfigureAwait(false);
        Assert.That(noJoinRes.Ok, Is.True);
        Assert.That(noJoinRes.Listed, Is.True);
        Assert.That(noJoinRes.ShortUrl, Is.Null);
        Assert.That(requests, Has.Count.EqualTo(2));

        // 6. directory:listing becomes killed while listed -> DELETE /api/directory delists and further syncs make 0 calls.
        var delistRes = await DeveloperHub.SyncDirectoryAsync(input, listingDisabled, client).ConfigureAwait(false);
        Assert.That(delistRes.Ok, Is.True);
        Assert.That(delistRes.Listed, Is.False);
        Assert.That(delistRes.Status, Is.EqualTo("delisted"));
        Assert.That(DeveloperHub.ReadState().DirectoryListed, Is.False);
        Assert.That(requests, Has.Count.EqualTo(3));
        Assert.That(requests[2].Method, Is.EqualTo(HttpMethod.Delete));

        await DeveloperHub.SyncDirectoryAsync(input, listingDisabled, client).ConfigureAwait(false);
        Assert.That(requests, Has.Count.EqualTo(3), "Subsequent unlisted checks must not hit the network.");

        // 7. ReadDirectoryOptIn reads hostPhoneReach section from hnmo-state.json cleanly.
        var phoneStatePath = Path.Combine(this._tempDir, "phone-state.json");
        HnmoStateStore.Open(phoneStatePath)!.WriteSection(
            "hostPhoneReach",
            new { PublicDirectoryOptIn = true, TunnelUrl = "https://tunnel.example.com/", PublicDirectoryLabel = "s6-eu" },
            JsonSerializerOptions.Default);
        var parsedOptIn = DeveloperHub.ReadDirectoryOptIn(phoneStatePath);
        Assert.That(parsedOptIn.OptIn, Is.True);
        Assert.That(parsedOptIn.TunnelUrl, Is.EqualTo("https://tunnel.example.com/"));
        Assert.That(parsedOptIn.Label, Is.EqualTo("s6-eu"));
    }

    private async ValueTask<Player> CreatePersistedPlayerAsync(IGameContext gameContext, string loginName, string characterName)
    {
        var config = gameContext.Configuration;
        using (var ctx = gameContext.PersistenceContextProvider.CreateNewPlayerContext(config))
        {
            var account = ctx.CreateNew<Account>();
            account.LoginName = loginName;
            var character = ctx.CreateNew<Character>();
            character.Name = characterName;
            character.CharacterClass = config.CharacterClasses.FirstOrDefault() ?? CreateFallbackClass(ctx, config);
            account.Characters.Add(character);
            await ctx.SaveChangesAsync().ConfigureAwait(false);
        }

        var player = await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);
        player.Account!.LoginName = loginName;
        player.SelectedCharacter!.Name = characterName;
        player.SelectedCharacter.CharacterClass ??= config.CharacterClasses.FirstOrDefault();
        return player;
    }

    private static EffectiveFeaturePolicyState AllowAllFree() => new(
        FeaturePolicyStatus.Missing,
        IsVerified: false,
        EnforceFeatureGates: false,
        GlobalDisable: [],
        EnabledFeatures: [],
        DisabledFeatures: [],
        Revision: 0,
        IssuedAt: null,
        ExpiresAt: null,
        Message: string.Empty);

    private static HNMO.DataModel.Configuration.CharacterClass CreateFallbackClass(IPlayerContext ctx, HNMO.DataModel.Configuration.GameConfiguration config)
    {
        var cc = ctx.CreateNew<HNMO.DataModel.Configuration.CharacterClass>();
        cc.HomeMap = config.Maps.FirstOrDefault();
        return cc;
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

    private sealed class StubRouterHttpHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, Task<(HttpStatusCode Status, string Json)>> _handler;

        public StubRouterHttpHandler(Func<HttpRequestMessage, (HttpStatusCode Status, string Json)> syncHandler)
            => this._handler = req => Task.FromResult(syncHandler(req));

        public StubRouterHttpHandler(Func<HttpRequestMessage, Task<(HttpStatusCode Status, string Json)>> asyncHandler)
            => this._handler = asyncHandler;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var (status, json) = await this._handler(request).ConfigureAwait(false);
            return new HttpResponseMessage(status)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json"),
            };
        }
    }
}
