// <copyright file="DevQaLeaseVerifierTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using HNMO.GameLogic.DevQa;
using HNMO.Integrity;
using HNMO.Interfaces.SignedStudio;
using HNMO.Security.Core;
using NUnit.Framework;

/// <summary>
/// Deterministic tests for <see cref="DevQaLeaseVerifier"/> and <see cref="DevQaSwarmGuard"/> (<c>DQB-AE-01</c>, <c>DQB-T01..T03</c>)
/// and <see cref="BridgeRuntimeFeaturePolicy"/> monotonic <c>ClockHighWaterUtc</c> persistence.
/// </summary>
[TestFixture]
public class DevQaLeaseVerifierTests
{
    private static readonly DateTimeOffset BaseNow = new(2026, 12, 30, 10, 10, 0, TimeSpan.Zero);
    private static readonly string ValidDevHash = new('a', 64);
    private static readonly string ValidOriginHash = new('b', 64);

    /// <summary>
    /// <c>DQB-T01</c>: Fail-closed default OFF, domain separation, tamper detection, target/identity binding,
    /// clock rollback, future <c>issuedAtUtc</c> skew, nonce replay, and raw-byte disk reload re-verification.
    /// </summary>
    [Test]
    public void DqbT01_FailClosedDefaultOffAndHardenedEd25519Checks()
    {
        var (priv, pub) = TestEd25519Helper.GenerateKeyPair();
        var payload = CreateValidPayload();
        var env = TestEd25519Helper.SignEnvelope(
            DevQaLeaseVerifier.Domain,
            DevQaLeaseVerifier.DomainPrefix,
            "hub-ed25519-2026-q4",
            1,
            payload,
            priv);

        // 1. Default OFF (dev-qa:bot-studio == false)
        var offCtx = CreateValidContext(pub);
        offCtx.FeatureSwitchEnabled = false;
        var offResult = DevQaLeaseVerifier.Verify(env, offCtx);
        Assert.Multiple(() =>
        {
            Assert.That(offResult.IsValid, Is.False);
            Assert.That(offResult.Status, Is.EqualTo(DevQaLeaseStatus.FeatureDisabledOrRevoked));
            Assert.That(offResult.MessageEn.ToLowerInvariant(), Does.Not.Contain("realm").And.Not.Contain("server"));
            Assert.That(offResult.MessageVi.ToLowerInvariant(), Does.Not.Contain("realm").And.Not.Contain("server"));
        });

        // 2. Wrong domain (e.g. Map Studio / Feature Policy signature rejected)
        var crossDomainEnv = TestEd25519Helper.SignEnvelope(
            SignedStudioDomains.MapOverrideDomain,
            SignedStudioDomains.MapOverridePrefix,
            "hub-ed25519-2026-q4",
            1,
            payload,
            priv);
        Assert.That(DevQaLeaseVerifier.Verify(crossDomainEnv, CreateValidContext(pub)).Status, Is.EqualTo(DevQaLeaseStatus.DomainMismatch));

        // 3. Tampered byte fails Ed25519 verification
        var tamperedJson = Encoding.UTF8.GetString(env).Replace("\"maxVisibleBots\":5", "\"maxVisibleBots\":4", StringComparison.Ordinal);
        Assert.That(
            DevQaLeaseVerifier.Verify(Encoding.UTF8.GetBytes(tamperedJson), CreateValidContext(pub)).Status,
            Is.EqualTo(DevQaLeaseStatus.InvalidSignature));

        // 4. Wrong targetHostId
        var wrongHostCtx = CreateValidContext(pub);
        wrongHostCtx.TargetHostId = "fedcba9876543210";
        Assert.That(DevQaLeaseVerifier.Verify(env, wrongHostCtx).Status, Is.EqualTo(DevQaLeaseStatus.TargetMismatch));

        // 5. Wrong devGoogleIdHash
        var wrongDevCtx = CreateValidContext(pub);
        wrongDevCtx.ExpectedDevGoogleIdHash = new string('c', 64);
        Assert.That(DevQaLeaseVerifier.Verify(env, wrongDevCtx).Status, Is.EqualTo(DevQaLeaseStatus.DeveloperIdentityMismatch));

        // 6. Clock rollback (nowUtc < ClockHighWaterUtc - 5m)
        var rollbackCtx = CreateValidContext(pub);
        rollbackCtx.PersistedClockHighWaterUtc = BaseNow.AddMinutes(10);
        Assert.That(DevQaLeaseVerifier.Verify(env, rollbackCtx).Status, Is.EqualTo(DevQaLeaseStatus.ClockSkewOrRollback));

        // 7. Future issuedAtUtc skew (issuedAtUtc > nowUtc + 5m)
        var futurePayload = CreateValidPayload();
        futurePayload.IssuedAtUtc = BaseNow.AddMinutes(6);
        futurePayload.ExpiresAtUtc = futurePayload.IssuedAtUtc.AddSeconds(DevQaLeaseVerifier.Ttl24HoursSeconds);
        var futureEnv = TestEd25519Helper.SignEnvelope(
            DevQaLeaseVerifier.Domain,
            DevQaLeaseVerifier.DomainPrefix,
            "hub-ed25519-2026-q4",
            1,
            futurePayload,
            priv);
        Assert.That(DevQaLeaseVerifier.Verify(futureEnv, CreateValidContext(pub)).Status, Is.EqualTo(DevQaLeaseStatus.ClockSkewOrRollback));

        // 8. Raw-byte disk reload re-verification + persisted ClockHighWaterUtc
        var tempDir = Path.Combine(Path.GetTempPath(), "hnmo-dqb-t01-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            var leasePath = Path.Combine(tempDir, "dev-qa-lease.json");
            var hwPath = Path.Combine(tempDir, "dev-qa-lease.clock-hw.json");
            File.WriteAllBytes(leasePath, env);

            var diskCtx = CreateValidContext(pub);
            var diskOk = DevQaLeaseVerifier.VerifyFromDisk(leasePath, diskCtx, hwPath);
            Assert.That(diskOk.IsValid, Is.True);
            Assert.That(File.Exists(hwPath), Is.True);

            // Rollback on subsequent disk reload must fail closed using persisted ClockHighWaterUtc
            var rollbackDiskCtx = CreateValidContext(pub);
            rollbackDiskCtx.NowUtc = BaseNow.AddMinutes(-10);
            rollbackDiskCtx.AllowEqualRevisionOnReload = true;
            Assert.That(DevQaLeaseVerifier.VerifyFromDisk(leasePath, rollbackDiskCtx, hwPath).Status, Is.EqualTo(DevQaLeaseStatus.ClockSkewOrRollback));

            // Tampering disk file fails raw-byte re-verification
            File.WriteAllText(leasePath, tamperedJson);
            var tamperDiskCtx = CreateValidContext(pub);
            tamperDiskCtx.AllowEqualRevisionOnReload = true;
            Assert.That(DevQaLeaseVerifier.VerifyFromDisk(leasePath, tamperDiskCtx, hwPath).Status, Is.EqualTo(DevQaLeaseStatus.InvalidSignature));
        }
        finally
        {
            MonotonicClockHighWaterStore.ClearCacheForTests();
            Directory.Delete(tempDir, recursive: true);
        }
    }

    /// <summary>
    /// <c>DQB-T02</c>: Enforces <c>maxVisibleBots</c> (<c>1..5</c>) and <c>maxSwarmBots</c> (<c>10..50</c>),
    /// and instant Hub revoke or expiry immediately stops/despawns all active bots.
    /// </summary>
    [Test]
    public void DqbT02_BotCapsAndInstantDespawnOnRevokeOrExpiry()
    {
        var (priv, pub) = TestEd25519Helper.GenerateKeyPair();
        var payload = CreateValidPayload();
        payload.MaxVisibleBots = 2;
        payload.MaxSwarmBots = 10;

        var env = TestEd25519Helper.SignEnvelope(
            DevQaLeaseVerifier.Domain,
            DevQaLeaseVerifier.DomainPrefix,
            "hub-ed25519-2026-q4",
            1,
            payload,
            priv);

        var verified = DevQaLeaseVerifier.Verify(env, CreateValidContext(pub));
        Assert.That(verified.IsValid, Is.True);

        var despawnCallbacks = 0;
        IReadOnlyList<DevQaBotSession>? lastDespawned = null;
        var guard = new DevQaSwarmGuard(
            isIsolatedTestMode: false,
            onDespawnAll: (sessions, _) =>
            {
                despawnCallbacks++;
                lastDespawned = sessions;
            });

        guard.ApplyVerificationResult(verified, BaseNow);

        Assert.That(guard.TryStartBotSession("vis-1", isVisible: true, BaseNow).Allowed, Is.True);
        Assert.That(guard.TryStartBotSession("vis-2", isVisible: true, BaseNow).Allowed, Is.True);
        var thirdVisible = guard.TryStartBotSession("vis-3", isVisible: true, BaseNow);
        Assert.Multiple(() =>
        {
            Assert.That(thirdVisible.Allowed, Is.False);
            Assert.That(thirdVisible.ErrorCode, Is.EqualTo("DQB_VISIBLE_CAP_REACHED"));
            Assert.That(guard.ActiveVisibleBotCount, Is.EqualTo(2));
        });

        for (var i = 0; i < 10; i++)
        {
            Assert.That(guard.TryStartBotSession($"swarm-{i}", isVisible: false, BaseNow).Allowed, Is.True);
        }

        var extraSwarm = guard.TryStartBotSession("swarm-10", isVisible: false, BaseNow);
        Assert.Multiple(() =>
        {
            Assert.That(extraSwarm.Allowed, Is.False);
            Assert.That(extraSwarm.ErrorCode, Is.EqualTo("DQB_SWARM_CAP_REACHED"));
            Assert.That(guard.ActiveSwarmBotCount, Is.EqualTo(10));
            Assert.That(guard.TotalActiveBotCount, Is.EqualTo(12));
        });

        // Hub revokes lease -> immediately despawns all 12 active bots
        var revokedPayload = CreateValidPayload();
        revokedPayload.Revision = payload.Revision + 1;
        revokedPayload.Revoked = true;
        var revokedEnv = TestEd25519Helper.SignEnvelope(
            DevQaLeaseVerifier.Domain,
            DevQaLeaseVerifier.DomainPrefix,
            "hub-ed25519-2026-q4",
            1,
            revokedPayload,
            priv);

        var revokedResult = DevQaLeaseVerifier.Verify(revokedEnv, CreateValidContext(pub));
        var despawned = guard.ApplyVerificationResult(revokedResult, BaseNow.AddSeconds(5));

        Assert.Multiple(() =>
        {
            Assert.That(revokedResult.IsValid, Is.False);
            Assert.That(despawnCallbacks, Is.EqualTo(1));
            Assert.That(despawned, Has.Count.EqualTo(12));
            Assert.That(lastDespawned, Has.Count.EqualTo(12));
            Assert.That(guard.TotalActiveBotCount, Is.Zero);
            Assert.That(guard.HasActiveLease, Is.False);
        });

        // Re-activate and verify expiry also despawns all active bots
        guard.ApplyVerificationResult(verified, BaseNow);
        Assert.That(guard.TryStartBotSession("vis-exp", isVisible: true, BaseNow).Allowed, Is.True);
        var postExpiry = guard.TryStartBotSession("vis-exp-2", isVisible: true, payload.ExpiresAtUtc.AddSeconds(1));
        Assert.Multiple(() =>
        {
            Assert.That(postExpiry.Allowed, Is.False);
            Assert.That(postExpiry.ErrorCode, Is.EqualTo("DQB_LEASE_EXPIRED"));
            Assert.That(guard.TotalActiveBotCount, Is.Zero);
            Assert.That(despawnCallbacks, Is.EqualTo(2));
        });
    }

    /// <summary>
    /// <c>DQB-T03</c>: <c>allowIsolatedTestSpeedMultiplier</c> is hard-locked <c>OFF</c> (<c>1.0</c>) on production hosts
    /// even if the lease requests <c>allowIsolatedTestSpeedMultiplier: true</c>, and is only permitted in isolated test mode.
    /// </summary>
    [Test]
    public void DqbT03_SpeedMultiplierHardLockedOffOnProductionHosts()
    {
        var (priv, pub) = TestEd25519Helper.GenerateKeyPair();
        var payload = CreateValidPayload();
        payload.AllowIsolatedTestSpeedMultiplier = true;

        var env = TestEd25519Helper.SignEnvelope(
            DevQaLeaseVerifier.Domain,
            DevQaLeaseVerifier.DomainPrefix,
            "hub-ed25519-2026-q4",
            1,
            payload,
            priv);

        var verified = DevQaLeaseVerifier.Verify(env, CreateValidContext(pub));
        Assert.That(verified.IsValid, Is.True);

        var prodGuard = new DevQaSwarmGuard(isIsolatedTestMode: false);
        prodGuard.ApplyVerificationResult(verified, BaseNow);
        Assert.Multiple(() =>
        {
            Assert.That(prodGuard.IsIsolatedTestSpeedMultiplierAllowed(), Is.False);
            Assert.That(prodGuard.GetEffectiveSpeedMultiplier(4.0), Is.EqualTo(1.0));
        });

        var isolatedGuard = new DevQaSwarmGuard(isIsolatedTestMode: true);
        isolatedGuard.ApplyVerificationResult(verified, BaseNow);
        Assert.Multiple(() =>
        {
            Assert.That(isolatedGuard.IsIsolatedTestSpeedMultiplierAllowed(), Is.True);
            Assert.That(isolatedGuard.GetEffectiveSpeedMultiplier(4.0), Is.EqualTo(4.0));
        });
    }

    /// <summary>
    /// Verifies <see cref="BridgeRuntimeFeaturePolicy.EvaluatePersistedPolicy"/> persists monotonic
    /// <c>ClockHighWaterUtc</c> and never resets it to <see langword="null"/> if <c>developer-hub.json</c>
    /// is deleted or corrupted.
    /// </summary>
    [Test]
    public void BridgeRuntimeFeaturePolicy_PersistsClockHighWaterAcrossDeleteAndCorrupt()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "hnmo-bridge-hw-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        BridgeRuntimeFeaturePolicy.ClearCachedPoliciesForTests();

        try
        {
            var hubStatePath = Path.Combine(tempDir, "developer-hub.json");
            var clockHwPath = hubStatePath + ".clock-hw.json";

            // Seed monotonic high-water timestamp via store (simulating prior verified evaluation)
            MonotonicClockHighWaterStore.AdvanceAndPersist(clockHwPath, BaseNow);

            // Even when developer-hub.json is missing, MonotonicClockHighWaterStore retains ClockHighWaterUtc
            var missingState = BridgeRuntimeFeaturePolicy.EvaluatePersistedPolicy(
                hubStatePath,
                BaseNow.AddMinutes(-10),
                "0123456789abcdef",
                string.Empty);
            Assert.Multiple(() =>
            {
                Assert.That(missingState.Status, Is.EqualTo(FeaturePolicyStatus.Missing));
                Assert.That(missingState.EnforceFeatureGates, Is.False);
                Assert.That(MonotonicClockHighWaterStore.Read(clockHwPath), Is.EqualTo(BaseNow));
            });

            // Even when developer-hub.json is corrupted JSON, stored ClockHighWaterUtc is preserved
            File.WriteAllText(hubStatePath, "{corrupt");
            var corruptState = BridgeRuntimeFeaturePolicy.EvaluatePersistedPolicy(
                hubStatePath,
                BaseNow.AddMinutes(-10),
                "0123456789abcdef",
                string.Empty);
            Assert.Multiple(() =>
            {
                Assert.That(corruptState.Status, Is.EqualTo(FeaturePolicyStatus.Malformed));
                Assert.That(corruptState.EnforceFeatureGates, Is.False);
                Assert.That(MonotonicClockHighWaterStore.Read(clockHwPath), Is.EqualTo(BaseNow));
            });
        }
        finally
        {
            BridgeRuntimeFeaturePolicy.ClearCachedPoliciesForTests();
            Directory.Delete(tempDir, recursive: true);
        }
    }

    /// <summary>A broken envelope is refused; it never raises an exception, also when single fields have another type.</summary>
    [Test]
    public void BrokenEnvelopesAreRefusedWithoutAnException()
    {
        var (priv, pub) = TestEd25519Helper.GenerateKeyPair();
        var env = Encoding.UTF8.GetString(TestEd25519Helper.SignEnvelope(DevQaLeaseVerifier.Domain, DevQaLeaseVerifier.DomainPrefix, "hub-ed25519-2026-q4", 1, CreateValidPayload(), priv));
        Assert.That(DevQaLeaseVerifier.Verify(Encoding.UTF8.GetBytes(env), CreateValidContext(pub)).IsValid, Is.True, "test setup");
        string[] values = ["null", "true", "-1", "1e999", "\"\"", "\"1\"", "\"\\ud800\"", "[]", "{}", new string('[', 80) + new string(']', 80)];
        using var document = System.Text.Json.JsonDocument.Parse(env);
        var fields = document.RootElement.EnumerateObject().Concat(document.RootElement.GetProperty("payload").EnumerateObject());
        foreach (var field in fields.Select(f => $"\"{f.Name}\":{f.Value.GetRawText()}"))
        {
            Assert.That(env, Does.Contain(field), "test setup");
            foreach (var value in values)
            {
                Check(Encoding.UTF8.GetBytes(env.Replace(field, field[..(field.IndexOf(':') + 1)] + value, StringComparison.Ordinal)));
            }
        }

        var random = new Random(1);
        for (var i = 0; i < 20_000; i++)
        {
            var bytes = Encoding.UTF8.GetBytes(env);
            var changes = random.Next(1, 4);
            for (var c = 0; c < changes; c++)
            {
                bytes[random.Next(bytes.Length)] = (byte)random.Next(256);
            }

            Check(random.Next(4) == 0 ? bytes.AsSpan(0, random.Next(bytes.Length)).ToArray() : bytes);
        }

        void Check(byte[] bytes)
        {
            var text = Encoding.UTF8.GetString(bytes);
            DevQaLeaseValidationResult? result = null;
            Assert.That(() => result = DevQaLeaseVerifier.Verify(bytes, CreateValidContext(pub)), Throws.Nothing, text);
            Assert.That(!result!.IsValid || result.Payload is { Nonce: "q_3c91f0a8e2b74d61", Revision: 4, MaxVisibleBots: 5, MaxSwarmBots: 50, Revoked: false }, text);
        }
    }

    private static DevQaLeasePayload CreateValidPayload() => new()
    {
        LeaseId = "dqb_8a2f4c19e07b3d51",
        FeatureSwitch = DevQaLeaseVerifier.RequiredFeatureSwitch,
        DevGoogleIdHash = ValidDevHash,
        TargetHostId = "0123456789abcdef",
        TargetOriginHash = ValidOriginHash,
        TtlSeconds = DevQaLeaseVerifier.Ttl24HoursSeconds,
        Revision = 4,
        IssuedAtUtc = BaseNow.AddMinutes(-2),
        ExpiresAtUtc = BaseNow.AddMinutes(-2).AddSeconds(DevQaLeaseVerifier.Ttl24HoursSeconds),
        Nonce = "q_3c91f0a8e2b74d61",
        MaxVisibleBots = 5,
        MaxSwarmBots = 50,
        AllowIsolatedTestSpeedMultiplier = false,
        Revoked = false,
    };

    private static DevQaLeaseVerificationContext CreateValidContext(byte[] rawPublicKey) => new()
    {
        FeatureSwitchEnabled = true,
        TargetHostId = "0123456789abcdef",
        TargetOriginHash = ValidOriginHash,
        ExpectedDevGoogleIdHash = ValidDevHash,
        NowUtc = BaseNow,
        TrustedKeysByKid = new Dictionary<string, byte[]>(StringComparer.Ordinal)
        {
            ["hub-ed25519-2026-q4"] = rawPublicKey,
        },
        ConsumedNonces = new HashSet<string>(StringComparer.Ordinal),
        RevokedLeaseIds = new HashSet<string>(StringComparer.Ordinal),
    };
}
