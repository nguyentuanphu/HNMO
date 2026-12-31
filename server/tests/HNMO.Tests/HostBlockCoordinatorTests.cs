// <copyright file="HostBlockCoordinatorTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Collections.Concurrent;
using System.IO;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading;
using HNMO.GameLogic;
using HNMO.Integrity;
using HNMO.Interfaces;
using HNMO.Security.Core;
using Moq;
using Org.BouncyCastle.Crypto.Generators;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Crypto.Signers;
using Org.BouncyCastle.Security;
using Org.BouncyCastle.X509;

/// <summary>Tests for Hub-signed all-seasons emergency stop (host block) lifecycle, notices, login refusal, start refusal, and unblock recovery.</summary>
[TestFixture]
[NonParallelizable]
public class HostBlockCoordinatorTests
{
    private readonly Ed25519PrivateKeyParameters _key = NewKey();
    private string _folder = string.Empty;
    private (string? StateFile, string FolderCode, string MachineId, string LegacyMachineId) _before;

    [SetUp]
    public void SetUp()
    {
        this._folder = Directory.CreateTempSubdirectory("hnmo-host-block-").FullName;
        this._before = (DeveloperHub.StateFile, DeveloperHub.FolderCode, DeveloperHub.MachineId, DeveloperHub.LegacyMachineId);
        DeveloperHub.StateFile = Path.Combine(this._folder, "developer-hub.json");
        DeveloperHub.FolderCode = "TESTFOLDER";
        DeveloperHub.MachineId = HostMachineIdentity.MachineId;
        DeveloperHub.LegacyMachineId = string.Empty;
        LicenceHighWaterStore.StoreDirectoryOverrideForTests = Path.Combine(this._folder, "records");
        LicenceHighWaterStore.ClearReadCache();
        BridgeRuntimeFeaturePolicy.ClearCachedPoliciesForTests();
        DeveloperHub.SetTestFeaturePolicyPublicKeyPem(Pem(this._key));
    }

    [TearDown]
    public void TearDown()
    {
        DeveloperHub.SetTestFeaturePolicyPublicKeyPem(null);
        LicenceHighWaterStore.StoreDirectoryOverrideForTests = null;
        LicenceHighWaterStore.ClearReadCache();
        BridgeRuntimeFeaturePolicy.ClearCachedPoliciesForTests();
        (DeveloperHub.StateFile, DeveloperHub.FolderCode, DeveloperHub.MachineId, DeveloperHub.LegacyMachineId) = this._before;
        if (Directory.Exists(this._folder))
        {
            Directory.Delete(this._folder, true);
        }
    }

    [Test]
    public void DefaultGracePeriod_IsTenMinutes()
    {
        Assert.That(HostBlockCoordinator.DefaultGracePeriod, Is.EqualTo(TimeSpan.FromMinutes(10)));
    }

    [Test]
    public void InvalidExpiredOrMissingPolicy_NeverStartsBlock()
    {
        var now = DateTimeOffset.UtcNow;
        var coordinator = new HostBlockCoordinator();

        coordinator.EvaluatePolicy(null);
        Assert.That(coordinator.IsBlocked, Is.False);

        var expired = new EffectiveFeaturePolicyState(
            Status: FeaturePolicyStatus.Expired,
            IsVerified: false,
            EnforceFeatureGates: false,
            GlobalDisable: [],
            EnabledFeatures: [],
            DisabledFeatures: [],
            Revision: 1,
            IssuedAt: now.AddDays(-20),
            ExpiresAt: now.AddDays(-1),
            Message: "Expired",
            SeasonSwitches: AllFourEmergencyStops(now, "Should be ignored", "Bỏ qua"));
        coordinator.EvaluatePolicy(expired, immediateStopIfBlocked: true);
        Assert.That(coordinator.IsBlocked, Is.False);

        // Tampered policy on disk is also ignored by BridgeRuntimeFeaturePolicy.IsHostBlocked.
        var signedJson = this.SignPolicyJson(revision: 1, issuedAt: now, expiresAt: now.AddDays(7), blocked: true);
        var tamperedNode = JsonNode.Parse(signedJson)!.AsObject();
        tamperedNode["seasonSwitches"]![0]!["reasonEn"] = "Tampered";
        File.WriteAllText(
            Path.Combine(this._folder, HubFolderLimits.StateFileName),
            new JsonObject { ["FeaturePolicy"] = tamperedNode }.ToJsonString());

        Assert.That(
            BridgeRuntimeFeaturePolicy.IsHostBlocked(this._folder, now, HostMachineIdentity.MachineId, string.Empty, Pem(this._key)),
            Is.False);
    }

    [Test]
    public void OnlyAllFourSeasonsEmergencyStop_CountsAsHostBlock()
    {
        var now = DateTimeOffset.UtcNow;
        var coordinator = new HostBlockCoordinator();

        // Single-season emergency stop is NOT a full host block.
        var singleSeason = new EffectiveFeaturePolicyState(
            Status: FeaturePolicyStatus.Valid,
            IsVerified: true,
            EnforceFeatureGates: false,
            GlobalDisable: [],
            EnabledFeatures: [],
            DisabledFeatures: [],
            Revision: 1,
            IssuedAt: now,
            ExpiresAt: now.AddDays(7),
            Message: "OK",
            SeasonSwitches:
            [
                new SeasonSwitchEntry("s6", SeasonSwitchEntry.ModeEmergencyStop, true, SeasonSwitchEntry.ScopeGlobal, [], "One season", "Một bản", null, now, "hub"),
            ]);
        coordinator.EvaluatePolicy(singleSeason);
        Assert.That(coordinator.IsBlocked, Is.False);
    }

    [Test]
    public async Task BlockCountdown_SendsEnViNoticesAtStartFiveAndOneMinute_BlocksLogins_SavesAndStopsWithoutDeleting()
    {
        var now = DateTimeOffset.UtcNow;
        var s6Messages = new ConcurrentQueue<string>();
        var classicMessages = new ConcurrentQueue<string>();
        var s6ShutdownCalls = 0;
        var classicShutdownCalls = 0;

        var s6 = CreateMockGameServer(1, s6Messages, () => Interlocked.Increment(ref s6ShutdownCalls));
        var classic = CreateMockGameServer(2, classicMessages, () => Interlocked.Increment(ref classicShutdownCalls));

        var sentinelFile = Path.Combine(this._folder, "important-save.bak");
        await File.WriteAllTextAsync(sentinelFile, "keep-me").ConfigureAwait(false);

        var coordinator = new HostBlockCoordinator(
            gracePeriod: TimeSpan.FromMilliseconds(180),
            firstReminderRemaining: TimeSpan.FromMilliseconds(120),
            finalReminderRemaining: TimeSpan.FromMilliseconds(60));
        coordinator.Configure(() => [s6, classic]);

        var signedJson = this.SignPolicyJson(revision: 3, issuedAt: now, expiresAt: now.AddDays(7), blocked: true);
        var effective = SignedFeaturePolicyEvaluator.ToEffectiveState(
            FeaturePolicyVerifier.Verify(Encoding.UTF8.GetBytes(signedJson), Pem(this._key), HostMachineIdentity.MachineId, now));

        coordinator.EvaluatePolicy(effective);

        Assert.That(coordinator.State, Is.EqualTo(HostBlockState.NoticeCountdown));
        Assert.That(coordinator.AreLoginsBlocked, Is.True);
        Assert.That(coordinator.IsStartRefused, Is.True);
        Assert.That(coordinator.IsRemoteControlDisabled, Is.True);

        var task = coordinator.GetCountdownTaskForTests();
        Assert.That(task, Is.Not.Null);
        await task!.ConfigureAwait(false);

        Assert.That(coordinator.State, Is.EqualTo(HostBlockState.StoppedBlocked));
        Assert.That(s6ShutdownCalls, Is.EqualTo(1));
        Assert.That(classicShutdownCalls, Is.EqualTo(1));

        Assert.That(s6Messages.Count, Is.EqualTo(6));
        Assert.That(classicMessages.Count, Is.EqualTo(6));
        Assert.That(s6Messages.Any(m => m.Contains("shut down in", StringComparison.Ordinal)), Is.True);
        Assert.That(s6Messages.Any(m => m.Contains("Máy chủ sẽ dừng sau", StringComparison.Ordinal)), Is.True);

        Assert.That(File.Exists(sentinelFile), Is.True);
        Assert.That(await File.ReadAllTextAsync(sentinelFile).ConfigureAwait(false), Is.EqualTo("keep-me"));
    }

    [Test]
    public async Task UnblockWithinGracePeriod_CancelsStopAndNotifiesPlayersInEnAndVi()
    {
        var now = DateTimeOffset.UtcNow;
        var messages = new ConcurrentQueue<string>();
        var shutdownCalls = 0;
        var s6 = CreateMockGameServer(1, messages, () => Interlocked.Increment(ref shutdownCalls));

        var coordinator = new HostBlockCoordinator(
            gracePeriod: TimeSpan.FromSeconds(5),
            firstReminderRemaining: TimeSpan.FromSeconds(3),
            finalReminderRemaining: TimeSpan.FromSeconds(1));
        coordinator.Configure(() => [s6]);

        var blockedJson = this.SignPolicyJson(revision: 4, issuedAt: now, expiresAt: now.AddDays(7), blocked: true);
        var blockedEffective = SignedFeaturePolicyEvaluator.ToEffectiveState(
            FeaturePolicyVerifier.Verify(Encoding.UTF8.GetBytes(blockedJson), Pem(this._key), HostMachineIdentity.MachineId, now));

        coordinator.EvaluatePolicy(blockedEffective);
        Assert.That(coordinator.State, Is.EqualTo(HostBlockState.NoticeCountdown));
        await Task.Delay(50).ConfigureAwait(false);

        var unblockedJson = this.SignPolicyJson(revision: 5, issuedAt: now.AddMinutes(1), expiresAt: now.AddDays(7), blocked: false);
        var unblockedEffective = SignedFeaturePolicyEvaluator.ToEffectiveState(
            FeaturePolicyVerifier.Verify(Encoding.UTF8.GetBytes(unblockedJson), Pem(this._key), HostMachineIdentity.MachineId, now.AddMinutes(1)));

        coordinator.EvaluatePolicy(unblockedEffective);
        await Task.Delay(50).ConfigureAwait(false);

        Assert.That(coordinator.State, Is.EqualTo(HostBlockState.None));
        Assert.That(coordinator.AreLoginsBlocked, Is.False);
        Assert.That(coordinator.IsStartRefused, Is.False);
        Assert.That(shutdownCalls, Is.EqualTo(0));
        Assert.That(messages.Any(m => m.Contains("cancelled", StringComparison.OrdinalIgnoreCase)), Is.True);
        Assert.That(messages.Any(m => m.Contains("đã được hủy", StringComparison.OrdinalIgnoreCase)), Is.True);
    }

    [Test]
    public async Task UnblockAfterStop_ClearsBlockAndTriggersRestartWithoutRepair()
    {
        var now = DateTimeOffset.UtcNow;
        var restartTriggered = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var coordinator = new HostBlockCoordinator();
        coordinator.Configure(
            getServers: static () => [],
            onUnblockedRestartAsync: _ =>
            {
                restartTriggered.TrySetResult(true);
                return Task.CompletedTask;
            });

        var blockedJson = this.SignPolicyJson(revision: 6, issuedAt: now, expiresAt: now.AddDays(7), blocked: true);
        var blockedEffective = SignedFeaturePolicyEvaluator.ToEffectiveState(
            FeaturePolicyVerifier.Verify(Encoding.UTF8.GetBytes(blockedJson), Pem(this._key), HostMachineIdentity.MachineId, now));

        coordinator.EvaluatePolicy(blockedEffective, immediateStopIfBlocked: true);
        Assert.That(coordinator.State, Is.EqualTo(HostBlockState.StoppedBlocked));
        Assert.That(coordinator.IsStartRefused, Is.True);

        var unblockedJson = this.SignPolicyJson(revision: 7, issuedAt: now.AddMinutes(2), expiresAt: now.AddDays(7), blocked: false);
        var unblockedEffective = SignedFeaturePolicyEvaluator.ToEffectiveState(
            FeaturePolicyVerifier.Verify(Encoding.UTF8.GetBytes(unblockedJson), Pem(this._key), HostMachineIdentity.MachineId, now.AddMinutes(2)));

        coordinator.EvaluatePolicy(unblockedEffective);
        Assert.That(coordinator.State, Is.EqualTo(HostBlockState.None));
        Assert.That(coordinator.IsStartRefused, Is.False);
        Assert.That(await restartTriggered.Task.WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false), Is.True);
    }

    [Test]
    public void WithdrawnLicence_DoesNotTriggerHostBlock()
    {
        var now = DateTimeOffset.UtcNow;
        var coordinator = new HostBlockCoordinator();
        var withdrawn = new EffectiveFeaturePolicyState(
            Status: FeaturePolicyStatus.Valid,
            IsVerified: true,
            EnforceFeatureGates: true,
            GlobalDisable: [],
            EnabledFeatures: [],
            DisabledFeatures: [],
            Revision: 8,
            IssuedAt: now,
            ExpiresAt: now.AddDays(7),
            Message: "Withdrawn",
            IsLicenceWithdrawn: true,
            SeasonSwitches: []);

        coordinator.EvaluatePolicy(withdrawn);
        Assert.That(coordinator.IsBlocked, Is.False);
        Assert.That(coordinator.State, Is.EqualTo(HostBlockState.None));
    }

    [Test]
    public void RestartDuringGracePeriod_UsesRemainingTimeInsteadOfRestartingTenMinutes()
    {
        var now = DateTimeOffset.UtcNow;
        var coordinator = new HostBlockCoordinator();
        var effective = new EffectiveFeaturePolicyState(
            Status: FeaturePolicyStatus.Valid,
            IsVerified: true,
            EnforceFeatureGates: false,
            GlobalDisable: [],
            EnabledFeatures: [],
            DisabledFeatures: [],
            Revision: 9,
            IssuedAt: now,
            ExpiresAt: now.AddDays(7),
            Message: "OK",
            SeasonSwitches: AllFourEmergencyStops(now, "Hold", "Khóa"));

        var startedSixMinutesAgo = now.AddMinutes(-6);
        coordinator.EvaluatePolicy(effective, immediateStopIfBlocked: false, persistedStartedUtc: startedSixMinutesAgo);
        Assert.That(coordinator.State, Is.EqualTo(HostBlockState.NoticeCountdown));
        Assert.That(coordinator.ShutdownAtUtc, Is.EqualTo(startedSixMinutesAgo + HostBlockCoordinator.DefaultGracePeriod));

        coordinator.EvaluatePolicy(effective with { Revision = 10, SeasonSwitches = [] });
    }

    [Test]
    public async Task UnblockWhileShuttingDown_RestartsServersAfterShutdownCompletes()
    {
        var now = DateTimeOffset.UtcNow;
        var shutdownEntered = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var allowShutdownFinish = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var restarted = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

        var state = ServerState.Started;
        var server = new Mock<IGameServer>();
        server.Setup(s => s.Id).Returns(1);
        server.Setup(s => s.ServerState).Returns(() => state);
        server.Setup(s => s.SendGlobalMessageAsync(It.IsAny<string>(), It.IsAny<MessageType>())).Returns(ValueTask.CompletedTask);
        server.Setup(s => s.ShutdownAsync()).Returns(async () =>
        {
            shutdownEntered.TrySetResult(true);
            await allowShutdownFinish.Task.ConfigureAwait(false);
            state = ServerState.Stopped;
        });

        var coordinator = new HostBlockCoordinator(
            gracePeriod: TimeSpan.FromMilliseconds(40),
            firstReminderRemaining: TimeSpan.Zero,
            finalReminderRemaining: TimeSpan.Zero);
        coordinator.Configure(
            getServers: () => [server.Object],
            onUnblockedRestartAsync: _ =>
            {
                restarted.TrySetResult(true);
                return Task.CompletedTask;
            });

        var blocked = new EffectiveFeaturePolicyState(
            Status: FeaturePolicyStatus.Valid,
            IsVerified: true,
            EnforceFeatureGates: false,
            GlobalDisable: [],
            EnabledFeatures: [],
            DisabledFeatures: [],
            Revision: 11,
            IssuedAt: now,
            ExpiresAt: now.AddDays(7),
            Message: "OK",
            SeasonSwitches: AllFourEmergencyStops(now, "Hold", "Khóa"));

        coordinator.EvaluatePolicy(blocked);
        Assert.That(await shutdownEntered.Task.WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false), Is.True);

        // Unblock arrives while ShutdownServersAsync is still in flight.
        coordinator.EvaluatePolicy(blocked with { Revision = 12, SeasonSwitches = [] });
        allowShutdownFinish.TrySetResult(true);

        Assert.That(await restarted.Task.WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false), Is.True);
        Assert.That(coordinator.State, Is.EqualTo(HostBlockState.None));
    }

    [Test]
    public async Task BlockWithUntil_EndsAutomaticallyWhenUntilElapses()
    {
        var now = DateTimeOffset.UtcNow;
        var until = now.AddMilliseconds(150);
        var restarted = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var coordinator = new HostBlockCoordinator();
        coordinator.Configure(
            getServers: static () => [],
            onUnblockedRestartAsync: _ =>
            {
                restarted.TrySetResult(true);
                return Task.CompletedTask;
            });

        var timedSwitches = SeasonSwitchEntry.CanonicalSeasons
            .Select(s => new SeasonSwitchEntry(s, SeasonSwitchEntry.ModeEmergencyStop, true, SeasonSwitchEntry.ScopeGlobal, [], "Timed", "Có thời hạn", until, now, "owner"))
            .ToArray();
        var timedPolicy = new EffectiveFeaturePolicyState(
            Status: FeaturePolicyStatus.Valid,
            IsVerified: true,
            EnforceFeatureGates: false,
            GlobalDisable: [],
            EnabledFeatures: [],
            DisabledFeatures: [],
            Revision: 13,
            IssuedAt: now,
            ExpiresAt: now.AddDays(7),
            Message: "OK",
            SeasonSwitches: timedSwitches);

        coordinator.EvaluatePolicy(timedPolicy, immediateStopIfBlocked: true);
        Assert.That(coordinator.State, Is.EqualTo(HostBlockState.StoppedBlocked));

        Assert.That(await restarted.Task.WaitAsync(TimeSpan.FromSeconds(3)).ConfigureAwait(false), Is.True);
        Assert.That(coordinator.State, Is.EqualTo(HostBlockState.None));
    }

    [Test]
    public void BlockWithFarFutureUntil_DoesNotThrowOnLargeDelayOrRepeatedEvaluate()
    {
        var now = DateTimeOffset.UtcNow;
        var farUntil = now.AddDays(90);
        var coordinator = new HostBlockCoordinator();

        var timedSwitches = SeasonSwitchEntry.CanonicalSeasons
            .Select(s => new SeasonSwitchEntry(s, SeasonSwitchEntry.ModeEmergencyStop, true, SeasonSwitchEntry.ScopeGlobal, [], "Timed", "Có thời hạn", farUntil, now, "owner"))
            .ToArray();
        var timedPolicy = new EffectiveFeaturePolicyState(
            Status: FeaturePolicyStatus.Valid,
            IsVerified: true,
            EnforceFeatureGates: false,
            GlobalDisable: [],
            EnabledFeatures: [],
            DisabledFeatures: [],
            Revision: 14,
            IssuedAt: now,
            ExpiresAt: now.AddDays(7),
            Message: "OK",
            SeasonSwitches: timedSwitches);

        Assert.DoesNotThrow(() =>
        {
            coordinator.EvaluatePolicy(timedPolicy, immediateStopIfBlocked: true);
            coordinator.EvaluatePolicy(timedPolicy, immediateStopIfBlocked: true);
        });
        Assert.That(coordinator.State, Is.EqualTo(HostBlockState.StoppedBlocked));

        coordinator.EvaluatePolicy(timedPolicy with { Revision = 15, SeasonSwitches = [] });
    }

    private static SeasonSwitchEntry[] AllFourEmergencyStops(DateTimeOffset now, string reasonEn, string reasonVi)
        => SeasonSwitchEntry.CanonicalSeasons
            .Select(s => new SeasonSwitchEntry(s, SeasonSwitchEntry.ModeEmergencyStop, true, SeasonSwitchEntry.ScopeGlobal, [], reasonEn, reasonVi, null, now, "hub"))
            .ToArray();

    private static IGameServer CreateMockGameServer(int id, ConcurrentQueue<string> messages, Action onShutdown)
    {
        var state = ServerState.Started;
        var server = new Mock<IGameServer>();
        server.Setup(s => s.Id).Returns(id);
        server.Setup(s => s.ServerState).Returns(() => state);
        server.Setup(s => s.SendGlobalMessageAsync(It.IsAny<string>(), It.IsAny<MessageType>()))
            .Returns((string msg, MessageType _) =>
            {
                messages.Enqueue(msg);
                return ValueTask.CompletedTask;
            });
        server.Setup(s => s.ShutdownAsync())
            .Returns(() =>
            {
                onShutdown();
                state = ServerState.Stopped;
                return ValueTask.CompletedTask;
            });
        return server.Object;
    }

    [Test]
    public async Task ExpiredPersistedStart_WhenServersRunning_SavesAndStopsOnceThenBecomesStoppedBlocked()
    {
        var now = new DateTimeOffset(2026, 12, 31, 10, 20, 0, TimeSpan.Zero);
        var clock = new TestTimeProvider(now);
        var shutdownCalls = 0;
        var server = CreateMockGameServer(1, new ConcurrentQueue<string>(), () => shutdownCalls++);
        var coordinator = new HostBlockCoordinator(
            timeProvider: clock,
            gracePeriod: TimeSpan.FromMinutes(10),
            firstReminderRemaining: TimeSpan.FromMinutes(5),
            finalReminderRemaining: TimeSpan.FromMinutes(1));
        coordinator.Configure(() => [server]);

        var effective = new EffectiveFeaturePolicyState(
            Status: FeaturePolicyStatus.Valid,
            IsVerified: true,
            EnforceFeatureGates: false,
            GlobalDisable: [],
            EnabledFeatures: [],
            DisabledFeatures: [],
            Revision: 11,
            IssuedAt: now,
            ExpiresAt: now.AddDays(7),
            Message: "OK",
            SeasonSwitches: AllFourEmergencyStops(now, "Hold", "Khóa"));

        coordinator.EvaluatePolicy(effective, immediateStopIfBlocked: false, persistedStartedUtc: now.AddMinutes(-12));

        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (coordinator.State != HostBlockState.StoppedBlocked && DateTime.UtcNow < deadline)
        {
            await Task.Delay(20).ConfigureAwait(false);
        }

        Assert.That(shutdownCalls, Is.EqualTo(1));
        Assert.That(server.ServerState, Is.EqualTo(ServerState.Stopped));
        Assert.That(coordinator.State, Is.EqualTo(HostBlockState.StoppedBlocked));
    }

    [Test]
    public void ExpiredPersistedStart_WhenNothingRunning_SkipsShutdownAndBecomesStoppedBlocked()
    {
        var now = new DateTimeOffset(2026, 12, 31, 10, 20, 0, TimeSpan.Zero);
        var clock = new TestTimeProvider(now);
        var shutdownCalls = 0;
        var server = new Mock<IGameServer>();
        server.Setup(s => s.Id).Returns(1);
        server.Setup(s => s.ServerState).Returns(ServerState.Stopped);
        server.Setup(s => s.ShutdownAsync()).Returns(() =>
        {
            shutdownCalls++;
            return ValueTask.CompletedTask;
        });

        var coordinator = new HostBlockCoordinator(
            timeProvider: clock,
            gracePeriod: TimeSpan.FromMinutes(10),
            firstReminderRemaining: TimeSpan.FromMinutes(5),
            finalReminderRemaining: TimeSpan.FromMinutes(1));
        coordinator.Configure(() => [server.Object]);

        var effective = new EffectiveFeaturePolicyState(
            Status: FeaturePolicyStatus.Valid,
            IsVerified: true,
            EnforceFeatureGates: false,
            GlobalDisable: [],
            EnabledFeatures: [],
            DisabledFeatures: [],
            Revision: 12,
            IssuedAt: now,
            ExpiresAt: now.AddDays(7),
            Message: "OK",
            SeasonSwitches: AllFourEmergencyStops(now, "Hold", "Khóa"));

        coordinator.EvaluatePolicy(effective, immediateStopIfBlocked: false, persistedStartedUtc: now.AddMinutes(-12));

        Assert.That(shutdownCalls, Is.EqualTo(0));
        Assert.That(coordinator.State, Is.EqualTo(HostBlockState.StoppedBlocked));
    }

    private sealed class TestTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private string SignPolicyJson(long revision, DateTimeOffset issuedAt, DateTimeOffset expiresAt, bool blocked)
    {
        var switchesJson = blocked
            ? """[{"season":"s6","mode":"emergency-stop","emergencyStop":true,"scope":"global","machineIds":[],"reasonEn":"Policy block","reasonVi":"Khóa từ Hub","until":null,"updatedAt":"2026-12-31T00:00:00.000Z","updatedBy":"owner"},{"season":"s9","mode":"emergency-stop","emergencyStop":true,"scope":"global","machineIds":[],"reasonEn":"Policy block","reasonVi":"Khóa từ Hub","until":null,"updatedAt":"2026-12-31T00:00:00.000Z","updatedBy":"owner"},{"season":"arena","mode":"emergency-stop","emergencyStop":true,"scope":"global","machineIds":[],"reasonEn":"Policy block","reasonVi":"Khóa từ Hub","until":null,"updatedAt":"2026-12-31T00:00:00.000Z","updatedBy":"owner"},{"season":"classic","mode":"emergency-stop","emergencyStop":true,"scope":"global","machineIds":[],"reasonEn":"Policy block","reasonVi":"Khóa từ Hub","until":null,"updatedAt":"2026-12-31T00:00:00.000Z","updatedBy":"owner"}]"""
            : "[]";
        var claimsJson = $$"""
            {"version":1,"machine":"{{HostMachineIdentity.MachineId}}","enforceFeatureGates":false,"globalDisable":[],"enabledFeatures":[],"disabledFeatures":[],"revision":{{revision}},"issuedAt":"{{issuedAt:O}}","expiresAt":"{{expiresAt:O}}","seasonSwitches":{{switchesJson}}}
            """;
        var payloadBytes = Encoding.UTF8.GetBytes(claimsJson);
        byte[] input = [.. FeaturePolicyVerifier.FeaturePolicyDomainPrefix, .. payloadBytes];
        var signer = new Ed25519Signer();
        signer.Init(true, this._key);
        signer.BlockUpdate(input, 0, input.Length);
        var sig = Convert.ToBase64String(signer.GenerateSignature());
        var envelope = JsonNode.Parse(claimsJson)!.AsObject();
        envelope["payload"] = Convert.ToBase64String(payloadBytes);
        envelope["signature"] = sig;
        return envelope.ToJsonString();
    }

    private static Ed25519PrivateKeyParameters NewKey()
    {
        var gen = new Ed25519KeyPairGenerator();
        gen.Init(new Ed25519KeyGenerationParameters(new SecureRandom()));
        return (Ed25519PrivateKeyParameters)gen.GenerateKeyPair().Private;
    }

    private static byte[] Pem(Ed25519PrivateKeyParameters key)
    {
        var spki = SubjectPublicKeyInfoFactory.CreateSubjectPublicKeyInfo(key.GeneratePublicKey()).GetEncoded();
        return Encoding.ASCII.GetBytes($"-----BEGIN PUBLIC KEY-----\n{Convert.ToBase64String(spki)}\n-----END PUBLIC KEY-----\n");
    }
}
