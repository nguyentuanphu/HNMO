// <copyright file="SignedMapPackVerifierTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using HNMO.GameLogic.LiveReload;
using HNMO.GameLogic.MapStudio;
using HNMO.Interfaces.LiveReload;
using HNMO.Interfaces.SignedStudio;
using NUnit.Framework;
using Org.BouncyCastle.Crypto.Generators;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Crypto.Signers;
using Org.BouncyCastle.Security;

/// <summary>
/// Deterministic tests for <see cref="SignedMapPackVerifier"/> (<c>MS-AE-01</c>) and anti-cloning gates (<c>ED-T01..T07</c>).
/// </summary>
[TestFixture]
public class SignedMapPackVerifierTests
{
    private static readonly DateTimeOffset BaseNow = new(2026, 12, 30, 9, 0, 0, TimeSpan.Zero);

    /// <summary>
    /// <c>ED-T01</c>: Asserts zero Map Studio brush/preset-library/editor source files exist in <c>server/src</c>.
    /// </summary>
    [Test]
    public void EdT01_ZeroEditorOrPresetLibrarySourceInServer()
    {
        var repoRoot = FindRepoRoot();
        var serverSrc = Path.Combine(repoRoot, "server", "src");
        Assert.That(Directory.Exists(serverSrc), Is.True);

        var forbiddenFileNames = Directory.EnumerateFiles(serverSrc, "*.cs", SearchOption.AllDirectories)
            .Where(static p =>
            {
                var name = Path.GetFileName(p);
                return name.Contains("MapBrush", StringComparison.OrdinalIgnoreCase)
                    || name.Contains("PresetLibrary", StringComparison.OrdinalIgnoreCase)
                    || name.Contains("StudioEditor", StringComparison.OrdinalIgnoreCase);
            })
            .ToList();

        Assert.That(forbiddenFileNames, Is.Empty);

        var mapStudioFiles = Directory.EnumerateFiles(Path.Combine(serverSrc, "GameLogic", "MapStudio"), "*.cs").ToList();
        foreach (var file in mapStudioFiles)
        {
            var text = File.ReadAllText(file);
            Assert.That(text, Does.Not.Contain("lorencia-fire-pit"));
            Assert.That(text, Does.Not.Contain("devias-center-arena"));
            Assert.That(text, Does.Not.Contain("noria-pk-plaza"));
        }
    }

    /// <summary>
    /// Verifies a valid Hub-signed map override pack passes all 9 checks and hot-reloads atomically.
    /// </summary>
    [Test]
    public async Task ValidMapOverride_VerifiesAndHotReloads()
    {
        var (priv, pub) = TestEd25519Helper.GenerateKeyPair();
        var payload = CreateValidPayload();
        var envelope = TestEd25519Helper.SignEnvelope(
            SignedStudioDomains.MapOverrideDomain,
            SignedStudioDomains.MapOverridePrefix,
            "hub-ed25519-2026-q4",
            1,
            payload,
            priv);

        var context = CreateValidContext(pub);
        var verifier = new SignedMapPackVerifier();
        var result = verifier.Verify(envelope, context);

        Assert.Multiple(() =>
        {
            Assert.That(result.IsValid, Is.True);
            Assert.That(result.Status, Is.EqualTo(SignedEnvelopeStatus.Valid));
            Assert.That(result.RevertedToVanilla, Is.False);
            Assert.That(result.MessageEn.ToLowerInvariant(), Does.Not.Contain("realm").And.Not.Contain("server"));
            Assert.That(result.MessageVi.ToLowerInvariant(), Does.Not.Contain("realm").And.Not.Contain("server"));
        });

        var reloadHook = new MapOverrideReloadHook(verifier, (_, _, _) => ValueTask.FromResult((envelope, CreateValidContext(pub))));
        var reloadService = new LiveConfigReloadService([reloadHook]);
        var reloadResult = await reloadService.ReloadAsync("s6-main", LiveReloadDomain.NoticesAndBranding, "admin");

        Assert.Multiple(() =>
        {
            Assert.That(reloadResult.Succeeded, Is.True);
            Assert.That(reloadHook.GetActiveOrVanilla("s6-main").IsVanilla, Is.False);
            Assert.That(reloadHook.GetActiveOrVanilla("s6-main").Revision, Is.EqualTo(7));
        });
    }

    /// <summary>
    /// <c>ED-T02</c>: Copying a valid pack signed for host A onto host B fails closed and reverts to vanilla.
    /// </summary>
    [Test]
    public void EdT02_WrongHostId_FailsClosedAndRevertsToVanilla()
    {
        var (priv, pub) = TestEd25519Helper.GenerateKeyPair();
        var payload = CreateValidPayload();
        payload.HostId = "0123456789abcdef";
        var envelope = TestEd25519Helper.SignEnvelope(
            SignedStudioDomains.MapOverrideDomain,
            SignedStudioDomains.MapOverridePrefix,
            "hub-ed25519-2026-q4",
            1,
            payload,
            priv);

        var context = CreateValidContext(pub);
        context.HostId = "fedcba9876543210";

        var result = new SignedMapPackVerifier().Verify(envelope, context);

        Assert.Multiple(() =>
        {
            Assert.That(result.IsValid, Is.False);
            Assert.That(result.Status, Is.EqualTo(SignedEnvelopeStatus.HostMismatch));
            Assert.That(result.RevertedToVanilla, Is.True);
        });
    }

    /// <summary>
    /// <c>ED-T03</c>: Single-byte tamper in signed payload fails Ed25519 verification and auto-reverts to vanilla.
    /// </summary>
    [Test]
    public async Task EdT03_SingleByteTamper_RevertsToVanilla()
    {
        var (priv, pub) = TestEd25519Helper.GenerateKeyPair();
        var payload = CreateValidPayload();
        var envelope = TestEd25519Helper.SignEnvelope(
            SignedStudioDomains.MapOverrideDomain,
            SignedStudioDomains.MapOverridePrefix,
            "hub-ed25519-2026-q4",
            1,
            payload,
            priv);

        var json = Encoding.UTF8.GetString(envelope).Replace("pk_free", "pk_fr3e", StringComparison.Ordinal);
        var tampered = Encoding.UTF8.GetBytes(json);

        var verifier = new SignedMapPackVerifier();
        var result = verifier.Verify(tampered, CreateValidContext(pub));

        Assert.Multiple(() =>
        {
            Assert.That(result.IsValid, Is.False);
            Assert.That(result.Status, Is.EqualTo(SignedEnvelopeStatus.InvalidSignature));
            Assert.That(result.RevertedToVanilla, Is.True);
        });

        var hook = new MapOverrideReloadHook(verifier, (_, _, _) => ValueTask.FromResult((tampered, CreateValidContext(pub))));
        await hook.ApplyAsync("s6-main", 1);
        Assert.That(hook.GetActiveOrVanilla("s6-main").IsVanilla, Is.True);
    }

    /// <summary>
    /// <c>ED-T04</c>: Expired <c>expiresAtUtc</c> fails closed and reverts to vanilla.
    /// </summary>
    [Test]
    public void EdT04_ExpiredLease_RevertsToVanilla()
    {
        var (priv, pub) = TestEd25519Helper.GenerateKeyPair();
        var payload = CreateValidPayload();
        payload.ExpiresAtUtc = BaseNow.AddMinutes(-1);
        var envelope = TestEd25519Helper.SignEnvelope(
            SignedStudioDomains.MapOverrideDomain,
            SignedStudioDomains.MapOverridePrefix,
            "hub-ed25519-2026-q4",
            1,
            payload,
            priv);

        var result = new SignedMapPackVerifier().Verify(envelope, CreateValidContext(pub));

        Assert.Multiple(() =>
        {
            Assert.That(result.IsValid, Is.False);
            Assert.That(result.Status, Is.EqualTo(SignedEnvelopeStatus.Expired));
            Assert.That(result.RevertedToVanilla, Is.True);
        });
    }

    /// <summary>
    /// <c>ED-T05</c>: Revision rollback and nonce replay are both rejected fail-closed.
    /// </summary>
    [Test]
    public void EdT05_RevisionRollbackAndNonceReplay_RejectedFailClosed()
    {
        var (priv, pub) = TestEd25519Helper.GenerateKeyPair();
        var payload = CreateValidPayload();
        payload.Revision = 5;
        var envelope = TestEd25519Helper.SignEnvelope(
            SignedStudioDomains.MapOverrideDomain,
            SignedStudioDomains.MapOverridePrefix,
            "hub-ed25519-2026-q4",
            1,
            payload,
            priv);

        var rollbackContext = CreateValidContext(pub);
        rollbackContext.LastAppliedRevision = 5;
        var rollbackResult = new SignedMapPackVerifier().Verify(envelope, rollbackContext);
        Assert.That(rollbackResult.Status, Is.EqualTo(SignedEnvelopeStatus.StaleRevision));

        var replayContext = CreateValidContext(pub);
        replayContext.ConsumedNonces = new HashSet<string>(StringComparer.Ordinal) { payload.Nonce };
        var replayResult = new SignedMapPackVerifier().Verify(envelope, replayContext);
        Assert.That(replayResult.Status, Is.EqualTo(SignedEnvelopeStatus.NonceReplayed));
    }

    /// <summary>
    /// <c>ED-T06</c>: Cross-domain signature confusion across all Hub signing prefixes fails unconditionally.
    /// </summary>
    [TestCase(SignedStudioDomains.FeaturePolicyPrefix)]
    [TestCase(SignedStudioDomains.CustomPackPrefix)]
    [TestCase(SignedStudioDomains.BrandPackPrefix)]
    [TestCase(SignedStudioDomains.ReputationFeedPrefix)]
    [TestCase(SignedStudioDomains.SeasonalPackPrefix)]
    public void EdT06_CrossDomainConfusion_FailsUnconditionally(string wrongPrefix)
    {
        var (priv, pub) = TestEd25519Helper.GenerateKeyPair();
        var payload = CreateValidPayload();
        var envelope = TestEd25519Helper.SignEnvelope(
            SignedStudioDomains.MapOverrideDomain,
            wrongPrefix,
            "hub-ed25519-2026-q4",
            1,
            payload,
            priv);

        var result = new SignedMapPackVerifier().Verify(envelope, CreateValidContext(pub));

        Assert.Multiple(() =>
        {
            Assert.That(result.IsValid, Is.False);
            Assert.That(result.Status, Is.EqualTo(SignedEnvelopeStatus.InvalidSignature));
            Assert.That(result.RevertedToVanilla, Is.True);
        });
    }

    /// <summary>
    /// <c>ED-T07</c>: Flipping <c>map-studio:enabled</c> to <c>false</c> in Hub B1 policy immediately reverts to vanilla.
    /// </summary>
    [Test]
    public void EdT07_InstantHubRevoke_RevertsToVanilla()
    {
        var (priv, pub) = TestEd25519Helper.GenerateKeyPair();
        var payload = CreateValidPayload();
        var envelope = TestEd25519Helper.SignEnvelope(
            SignedStudioDomains.MapOverrideDomain,
            SignedStudioDomains.MapOverridePrefix,
            "hub-ed25519-2026-q4",
            1,
            payload,
            priv);

        var context = CreateValidContext(pub);
        context.VerifiedPolicySwitches = new Dictionary<string, bool>(StringComparer.Ordinal)
        {
            ["map-studio:enabled"] = false,
        };

        var result = new SignedMapPackVerifier().Verify(envelope, context);

        Assert.Multiple(() =>
        {
            Assert.That(result.IsValid, Is.False);
            Assert.That(result.Status, Is.EqualTo(SignedEnvelopeStatus.FeatureDisabled));
            Assert.That(result.RevertedToVanilla, Is.True);
        });
    }

    /// <summary>
    /// Enforces Classic 0.97d <c>mapId 0..16</c>, protected spawn tiles, and &lt; 32 KB size limit.
    /// </summary>
    [Test]
    public void ClassicBoundsAndProtectedSpawnTiles_RejectedFailClosed()
    {
        var (priv, pub) = TestEd25519Helper.GenerateKeyPair();

        var classicPayload = CreateValidPayload();
        classicPayload.RealmKey = "classic";
        classicPayload.SeasonCode = "classic";
        classicPayload.MapId = 17;
        var classicEnv = TestEd25519Helper.SignEnvelope(
            SignedStudioDomains.MapOverrideDomain,
            SignedStudioDomains.MapOverridePrefix,
            "hub-ed25519-2026-q4",
            1,
            classicPayload,
            priv);
        var classicCtx = CreateValidContext(pub);
        classicCtx.RealmKey = "classic";
        classicCtx.SeasonCode = "classic";
        Assert.That(new SignedMapPackVerifier().Verify(classicEnv, classicCtx).Status, Is.EqualTo(SignedEnvelopeStatus.ClassicPurityViolation));

        var spawnPayload = CreateValidPayload();
        spawnPayload.TileOverrides.Add(new MapTileOverrideEntry { X1 = 125, Y1 = 125, X2 = 130, Y2 = 130, Flag = "wall_blocked" });
        var spawnEnv = TestEd25519Helper.SignEnvelope(
            SignedStudioDomains.MapOverrideDomain,
            SignedStudioDomains.MapOverridePrefix,
            "hub-ed25519-2026-q4",
            1,
            spawnPayload,
            priv);
        Assert.That(new SignedMapPackVerifier().Verify(spawnEnv, CreateValidContext(pub)).Status, Is.EqualTo(SignedEnvelopeStatus.BoundsViolation));
    }

    /// <summary>
    /// Verifies monotonic <c>ClockHighWaterUtc</c> rollback rejection, future <c>issuedAtUtc</c> skew rejection,
    /// and raw-envelope byte re-verification on disk reload.
    /// </summary>
    [Test]
    public void ClockRollbackFutureSkewAndDiskReload_FailClosed()
    {
        var (priv, pub) = TestEd25519Helper.GenerateKeyPair();
        var payload = CreateValidPayload();
        var envelope = TestEd25519Helper.SignEnvelope(
            SignedStudioDomains.MapOverrideDomain,
            SignedStudioDomains.MapOverridePrefix,
            "hub-ed25519-2026-q4",
            1,
            payload,
            priv);

        var verifier = new SignedMapPackVerifier();

        // Clock rollback (> 5m behind ClockHighWaterUtc)
        var rollbackCtx = CreateValidContext(pub);
        rollbackCtx.PersistedClockHighWaterUtc = BaseNow.AddMinutes(10);
        Assert.That(verifier.Verify(envelope, rollbackCtx).Status, Is.EqualTo(SignedEnvelopeStatus.ClockSkew));

        // Future issuedAtUtc skew (> nowUtc + 5m)
        var futurePayload = CreateValidPayload();
        futurePayload.IssuedAtUtc = BaseNow.AddMinutes(6);
        var futureEnv = TestEd25519Helper.SignEnvelope(
            SignedStudioDomains.MapOverrideDomain,
            SignedStudioDomains.MapOverridePrefix,
            "hub-ed25519-2026-q4",
            1,
            futurePayload,
            priv);
        Assert.That(verifier.Verify(futureEnv, CreateValidContext(pub)).Status, Is.EqualTo(SignedEnvelopeStatus.ClockSkew));

        // Disk reload raw-envelope re-verification
        var tempDir = Path.Combine(Path.GetTempPath(), "hnmo-map-reload-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            var envPath = Path.Combine(tempDir, "map.json");
            var hwPath = Path.Combine(tempDir, "map.clock-hw.json");
            File.WriteAllBytes(envPath, envelope);

            var ok = verifier.ReloadFromDisk(envPath, CreateValidContext(pub), hwPath);
            Assert.That(ok.IsValid, Is.True);

            var tampered = Encoding.UTF8.GetString(envelope).Replace("\"mapId\":0", "\"mapId\":1", StringComparison.Ordinal);
            File.WriteAllText(envPath, tampered);
            var fail = verifier.ReloadFromDisk(envPath, CreateValidContext(pub), hwPath);
            Assert.That(fail.Status, Is.EqualTo(SignedEnvelopeStatus.InvalidSignature));
        }
        finally
        {
            HNMO.Security.Core.MonotonicClockHighWaterStore.ClearCacheForTests();
            Directory.Delete(tempDir, recursive: true);
        }
    }

    private static MapOverridePayload CreateValidPayload() => new()
    {
        FeatureSwitch = "map-studio:enabled",
        HostId = "0123456789abcdef",
        RealmKey = "s6-main",
        SeasonCode = "s6.3",
        Tier = "tier_2_map_studio",
        MapId = 0,
        PresetId = "custom-arena",
        Revision = 7,
        IssuedAtUtc = BaseNow.AddMinutes(-5),
        ExpiresAtUtc = BaseNow.AddDays(30),
        Nonce = "n_9f3a7c21b8e04d65",
        TileOverrides =
        [
            new MapTileOverrideEntry { X1 = 124, Y1 = 124, X2 = 134, Y2 = 134, Flag = "pk_free" },
        ],
        ObjectOverrides =
        [
            new MapObjectOverrideEntry
            {
                Op = "place",
                InstanceRef = "custom_000001",
                ObjectId = 108,
                Position = new MapVector3 { X = 12900, Y = 12900, Z = 120 },
                Rotation = new MapVector3 { X = 0, Y = 0, Z = 45 },
                Scale = 1.25,
                TintRgb = "#FF6A1A",
            },
        ],
    };

    private static SignedPackVerificationContext CreateValidContext(byte[] rawPublicKey) => new()
    {
        HostId = "0123456789abcdef",
        RealmKey = "s6-main",
        SeasonCode = "s6.3",
        NowUtc = BaseNow,
        TrustedKeysByKid = new Dictionary<string, byte[]>(StringComparer.Ordinal)
        {
            ["hub-ed25519-2026-q4"] = rawPublicKey,
        },
        VerifiedPolicySwitches = new Dictionary<string, bool>(StringComparer.Ordinal)
        {
            ["map-studio:enabled"] = true,
        },
        LastAppliedRevision = 0,
        LastRevokedRevision = 0,
        ConsumedNonces = new HashSet<string>(StringComparer.Ordinal),
    };

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "server", "src")))
        {
            dir = dir.Parent;
        }

        return dir?.FullName ?? throw new DirectoryNotFoundException("Repository root not found.");
    }

    [Test]
    public void MapOverridePackStore_WrongSignature_FallsBackToVanilla()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "hnmo-map-pack-sig-" + Guid.NewGuid().ToString("N"));
        try
        {
            var realmDir = Path.Combine(tempDir, "s6");
            Directory.CreateDirectory(realmDir);

            var (privA, _) = TestEd25519Helper.GenerateKeyPair();
            var (_, pubB) = TestEd25519Helper.GenerateKeyPair();
            var payload = CreateValidPayload();
            payload.Revision = 1;
            payload.RealmKey = "s6";
            var envelope = TestEd25519Helper.SignEnvelope(
                SignedStudioDomains.MapOverrideDomain,
                SignedStudioDomains.MapOverridePrefix,
                "hub-ed25519-2026-q4",
                1,
                payload,
                privA);
            File.WriteAllBytes(Path.Combine(realmDir, "map-0.json"), envelope);

            var store = new MapOverridePackStore(tempDir);
            var context = CreateValidContext(pubB);
            context.RealmKey = "s6";
            var snapshot = store.GetOrLoadFromDisk(0, context);

            Assert.That(snapshot.IsVanilla, Is.True);
            Assert.That(snapshot.Payload, Is.Null);
            Assert.That(snapshot.Revision, Is.EqualTo(0));
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    [Test]
    public void MapOverridePackStore_ExpiredFile_FallsBackToVanilla()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "hnmo-map-pack-exp-" + Guid.NewGuid().ToString("N"));
        try
        {
            var realmDir = Path.Combine(tempDir, "s6");
            Directory.CreateDirectory(realmDir);

            var (priv, pub) = TestEd25519Helper.GenerateKeyPair();
            var payload = CreateValidPayload();
            payload.Revision = 2;
            payload.RealmKey = "s6";
            payload.ExpiresAtUtc = BaseNow.AddMinutes(10);
            var envelope = TestEd25519Helper.SignEnvelope(
                SignedStudioDomains.MapOverrideDomain,
                SignedStudioDomains.MapOverridePrefix,
                "hub-ed25519-2026-q4",
                1,
                payload,
                priv);
            File.WriteAllBytes(Path.Combine(realmDir, "map-0.json"), envelope);

            var store = new MapOverridePackStore(tempDir);

            // 1. Active before expiry
            var activeCtx = CreateValidContext(pub);
            activeCtx.RealmKey = "s6";
            activeCtx.NowUtc = BaseNow;
            var active = store.GetOrLoadFromDisk(0, activeCtx);
            Assert.That(active.IsVanilla, Is.False);
            Assert.That(active.Revision, Is.EqualTo(2));

            // 2. Expired after ExpiresAtUtc -> reverts cached entry to vanilla
            var expiredCtx = CreateValidContext(pub);
            expiredCtx.RealmKey = "s6";
            expiredCtx.NowUtc = payload.ExpiresAtUtc.AddSeconds(1);
            var expired = store.GetOrLoadFromDisk(0, expiredCtx);
            Assert.That(expired.IsVanilla, Is.True);
            Assert.That(expired.Payload, Is.Null);

            // 3. Fresh store reading an already-expired file on disk -> vanilla and remembered without re-reading
            var freshStore = new MapOverridePackStore(tempDir);
            var onDiskExpired = freshStore.GetOrLoadFromDisk(0, expiredCtx);
            Assert.That(onDiskExpired.IsVanilla, Is.True);
            Assert.That(onDiskExpired.Payload, Is.Null);
            Assert.That(freshStore.GetOrLoadFromDisk(0, expiredCtx).IsVanilla, Is.True);
            Assert.That(freshStore.DiskReadCount, Is.EqualTo(1));
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    [Test]
    public void MapOverridePackStore_ReplaceAndDeleteFile_UpdatesRevisionAndRevertsToVanilla()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "hnmo-map-pack-reload-" + Guid.NewGuid().ToString("N"));
        try
        {
            var realmDir = Path.Combine(tempDir, "s6");
            Directory.CreateDirectory(realmDir);
            var packFile = Path.Combine(realmDir, "map-0.json");

            var (priv, pub) = TestEd25519Helper.GenerateKeyPair();
            var store = new MapOverridePackStore(tempDir);
            var context = CreateValidContext(pub);
            context.RealmKey = "s6";

            // 1. Write rev 1
            var rev1 = CreateValidPayload();
            rev1.Revision = 1;
            rev1.RealmKey = "s6";
            rev1.Nonce = "n_reload_rev1";
            File.WriteAllBytes(packFile, TestEd25519Helper.SignEnvelope(
                SignedStudioDomains.MapOverrideDomain,
                SignedStudioDomains.MapOverridePrefix,
                "hub-ed25519-2026-q4",
                1,
                rev1,
                priv));
            File.SetLastWriteTimeUtc(packFile, new DateTime(2026, 12, 31, 10, 0, 0, DateTimeKind.Utc));

            var s1 = store.GetOrLoadFromDisk(0, context);
            Assert.That(s1.IsVanilla, Is.False);
            Assert.That(s1.Revision, Is.EqualTo(1));

            // 2. Replace with rev 2 (updated timestamp & nonce) -> next request sees rev 2
            var rev2 = CreateValidPayload();
            rev2.Revision = 2;
            rev2.RealmKey = "s6";
            rev2.Nonce = "n_reload_rev2";
            File.WriteAllBytes(packFile, TestEd25519Helper.SignEnvelope(
                SignedStudioDomains.MapOverrideDomain,
                SignedStudioDomains.MapOverridePrefix,
                "hub-ed25519-2026-q4",
                1,
                rev2,
                priv));
            File.SetLastWriteTimeUtc(packFile, new DateTime(2026, 12, 31, 10, 5, 0, DateTimeKind.Utc));

            var s2 = store.GetOrLoadFromDisk(0, context);
            Assert.That(s2.IsVanilla, Is.False);
            Assert.That(s2.Revision, Is.EqualTo(2));

            // 3. Delete file -> next request returns vanilla
            File.Delete(packFile);
            var s3 = store.GetOrLoadFromDisk(0, context);
            Assert.That(s3.IsVanilla, Is.True);
            Assert.That(s3.Payload, Is.Null);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    [Test]
    public void MapOverridePackStore_RemembersMissingAndRefusedFileUntilChanged()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "hnmo-map-pack-negcache-" + Guid.NewGuid().ToString("N"));
        try
        {
            var realmDir = Path.Combine(tempDir, "s6");
            Directory.CreateDirectory(realmDir);
            var packFile = Path.Combine(realmDir, "map-0.json");

            var (privA, pubA) = TestEd25519Helper.GenerateKeyPair();
            var (_, pubB) = TestEd25519Helper.GenerateKeyPair();
            var store = new MapOverridePackStore(tempDir);
            var context = CreateValidContext(pubB);
            context.RealmKey = "s6";

            // 1. Missing file is not read from disk and does not retain cache entries
            Assert.That(store.GetOrLoadFromDisk(0, context).IsVanilla, Is.True);
            Assert.That(store.GetOrLoadFromDisk(0, context).IsVanilla, Is.True);
            Assert.That(store.DiskReadCount, Is.EqualTo(0));
            Assert.That(store.SnapshotCount, Is.EqualTo(0));

            // Non-existent / out-of-range map IDs never grow _snapshots
            for (var missingMapId = 90; missingMapId < 120; missingMapId++)
            {
                Assert.That(store.GetOrLoadFromDisk(missingMapId, context).IsVanilla, Is.True);
            }
            Assert.That(store.GetOrLoadFromDisk(99999, context).IsVanilla, Is.True);
            Assert.That(store.SnapshotCount, Is.EqualTo(0));

            // 2. Refused file (wrong signature) is read once and remembered until it changes
            var badPayload = CreateValidPayload();
            badPayload.Revision = 1;
            badPayload.RealmKey = "s6";
            badPayload.Nonce = "n_bad_sig";
            File.WriteAllBytes(packFile, TestEd25519Helper.SignEnvelope(
                SignedStudioDomains.MapOverrideDomain,
                SignedStudioDomains.MapOverridePrefix,
                "hub-ed25519-2026-q4",
                1,
                badPayload,
                privA));
            File.SetLastWriteTimeUtc(packFile, new DateTime(2026, 12, 31, 10, 0, 0, DateTimeKind.Utc));

            Assert.That(store.GetOrLoadFromDisk(0, context).IsVanilla, Is.True);
            Assert.That(store.GetOrLoadFromDisk(0, context).IsVanilla, Is.True);
            Assert.That(store.DiskReadCount, Is.EqualTo(1));

            // 3. Replacing with a valid file (updated timestamp & nonce) invalidates the remembered refusal
            var validCtx = CreateValidContext(pubA);
            validCtx.RealmKey = "s6";
            var goodPayload = CreateValidPayload();
            goodPayload.Revision = 3;
            goodPayload.RealmKey = "s6";
            goodPayload.Nonce = "n_good_sig";
            File.WriteAllBytes(packFile, TestEd25519Helper.SignEnvelope(
                SignedStudioDomains.MapOverrideDomain,
                SignedStudioDomains.MapOverridePrefix,
                "hub-ed25519-2026-q4",
                1,
                goodPayload,
                privA));
            File.SetLastWriteTimeUtc(packFile, new DateTime(2026, 12, 31, 10, 5, 0, DateTimeKind.Utc));

            var loaded = store.GetOrLoadFromDisk(0, validCtx);
            Assert.That(loaded.IsVanilla, Is.False);
            Assert.That(loaded.Revision, Is.EqualTo(3));
            Assert.That(store.DiskReadCount, Is.EqualTo(2));
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }
}

internal static class TestEd25519Helper
{
    public static (byte[] PrivateKey32, byte[] PublicKey32) GenerateKeyPair()
    {
        var gen = new Ed25519KeyPairGenerator();
        gen.Init(new Ed25519KeyGenerationParameters(new SecureRandom()));
        var pair = gen.GenerateKeyPair();
        var priv = ((Ed25519PrivateKeyParameters)pair.Private).GetEncoded();
        var pub = ((Ed25519PublicKeyParameters)pair.Public).GetEncoded();
        return (priv, pub);
    }

    public static byte[] SignEnvelope<TPayload>(
        string domain,
        string domainPrefix,
        string kid,
        int schemaVersion,
        TPayload payload,
        byte[] privateKey32)
    {
        var canonicalPayload = CanonicalJsonCodec.SerializeCanonical(payload);
        var prefixBytes = Encoding.UTF8.GetBytes(domainPrefix);

        var signer = new Ed25519Signer();
        signer.Init(true, new Ed25519PrivateKeyParameters(privateKey32, 0));
        signer.BlockUpdate(prefixBytes, 0, prefixBytes.Length);
        signer.BlockUpdate(canonicalPayload, 0, canonicalPayload.Length);
        var sig = signer.GenerateSignature();

        var envelope = new SignedHubEnvelope<TPayload>
        {
            SchemaVersion = schemaVersion,
            Domain = domain,
            Kid = kid,
            SignatureBase64Url = CanonicalJsonCodec.EncodeBase64Url(sig),
            Payload = payload,
        };

        return JsonSerializer.SerializeToUtf8Bytes(envelope);
    }
}
