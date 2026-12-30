// <copyright file="HubBrainVerifiersTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using HNMO.GameLogic.HubBrain;
using HNMO.GameLogic.LiveReload;
using HNMO.Interfaces.LiveReload;
using HNMO.Interfaces.SignedStudio;
using NUnit.Framework;

/// <summary>
/// Deterministic tests for <see cref="BrandAndFeedVerifiers"/> and <see cref="HolidayOptInApplier"/> (<c>HBX-AE-01</c>).
/// </summary>
[TestFixture]
public class HubBrainVerifiersTests
{
    private static readonly DateTimeOffset BaseNow = new(2026, 12, 30, 9, 0, 0, TimeSpan.Zero);

    /// <summary>
    /// Verifies <c>HNMO-BRAIN-MANIFEST-V2\n</c> preset packs and Classic 0.97d bounds.
    /// </summary>
    [Test]
    public void BrainManifestVerifier_ValidAndClassicGuard()
    {
        var (priv, pub) = TestEd25519Helper.GenerateKeyPair();
        var payload = new BrainPresetManifestPayload
        {
            ManifestKind = "preset-pack",
            PresetId = "balanced-s6",
            SeasonCode = "s6.3",
            Revision = 2,
            IssuedAtUtc = BaseNow.AddMinutes(-5),
            ExpiresAtUtc = BaseNow.AddDays(14),
            Nonce = "m_11223344",
            ExpMultiplier = 50.0,
            DropRatePercent = 40.0,
            MaxMapId = 30,
        };

        var env = TestEd25519Helper.SignEnvelope(
            SignedStudioDomains.BrainManifestDomain,
            SignedStudioDomains.BrainManifestPrefix,
            "hub-ed25519-2026-q4",
            2,
            payload,
            priv);

        var ctx = CreateContext(pub, "hub-brain:preset-library");
        var ok = BrandAndFeedVerifiers.VerifyBrainManifest(env, ctx);
        Assert.That(ok.IsValid, Is.True);

        ctx.RealmKey = "classic";
        ctx.SeasonCode = "s6.3";
        var classicFail = BrandAndFeedVerifiers.VerifyBrainManifest(env, ctx);
        Assert.That(classicFail.Status, Is.EqualTo(SignedEnvelopeStatus.ClassicPurityViolation));
    }

    /// <summary>
    /// Verifies <c>HNMO-BRAND-PACK-V1\n</c> allows png/webp/ico &lt;= 2 MB and rejects SVG/HTML/oversized packs.
    /// </summary>
    [Test]
    public void BrandPackVerifier_RejectsSvgAndOversizedAssets()
    {
        var (priv, pub) = TestEd25519Helper.GenerateKeyPair();
        var validPayload = new BrandPackPayload
        {
            FeatureSwitch = "hub-brain:cloud-brand-studio",
            HostId = "0123456789abcdef",
            Tier = "tier_1_brand",
            Revision = 2,
            IssuedAtUtc = BaseNow.AddMinutes(-5),
            ExpiresAtUtc = BaseNow.AddDays(30),
            Nonce = "b_7d12e84a91c05f3b",
            ServerName = "Sample Classic",
            Assets =
            [
                new BrandAssetEntry
                {
                    Slot = "logo",
                    Url = "https://download.hnmo.au/brand/0123456789abcdef/2/logo.webp",
                    Sha256 = new string('a', 64),
                    Bytes = 42180,
                },
            ],
        };

        var validEnv = TestEd25519Helper.SignEnvelope(
            SignedStudioDomains.BrandPackDomain,
            SignedStudioDomains.BrandPackPrefix,
            "hub-ed25519-2026-q4",
            1,
            validPayload,
            priv);
        Assert.That(BrandAndFeedVerifiers.VerifyBrandPack(validEnv, CreateContext(pub, "hub-brain:cloud-brand-studio")).IsValid, Is.True);

        validPayload.Assets[0].Url = "https://download.hnmo.au/brand/0123456789abcdef/2/evil.svg";
        var svgEnv = TestEd25519Helper.SignEnvelope(
            SignedStudioDomains.BrandPackDomain,
            SignedStudioDomains.BrandPackPrefix,
            "hub-ed25519-2026-q4",
            1,
            validPayload,
            priv);
        Assert.That(BrandAndFeedVerifiers.VerifyBrandPack(svgEnv, CreateContext(pub, "hub-brain:cloud-brand-studio")).Status, Is.EqualTo(SignedEnvelopeStatus.BoundsViolation));

        validPayload.Assets[0].Url = "https://download.hnmo.au/brand/0123456789abcdef/2/bg.png";
        validPayload.Assets[0].Bytes = BrandAndFeedVerifiers.MaxBrandTotalAssetBytes + 1;
        var bigEnv = TestEd25519Helper.SignEnvelope(
            SignedStudioDomains.BrandPackDomain,
            SignedStudioDomains.BrandPackPrefix,
            "hub-ed25519-2026-q4",
            1,
            validPayload,
            priv);
        Assert.That(BrandAndFeedVerifiers.VerifyBrandPack(bigEnv, CreateContext(pub, "hub-brain:cloud-brand-studio")).Status, Is.EqualTo(SignedEnvelopeStatus.Oversized));
    }

    /// <summary>
    /// Verifies <c>HNMO-REPUTATION-FEED-V1\n</c> rejects raw IPs/emails, honors <c>off/warn_only/auto_block</c>, and auto-expires.
    /// </summary>
    [Test]
    public void ReputationFeedVerifier_EnforcesPrivacyAndHostModes()
    {
        var (priv, pub) = TestEd25519Helper.GenerateKeyPair();
        var hash = new string('b', 64);
        var payload = new ReputationFeedPayload
        {
            Revision = 1,
            IssuedAtUtc = BaseNow.AddMinutes(-5),
            ExpiresAtUtc = BaseNow.AddDays(10),
            Nonce = "r_123456",
            Entries =
            [
                new ReputationFeedEntry { FingerprintHash = hash, Category = "packet_flood", Severity = "high" },
            ],
        };

        var env = TestEd25519Helper.SignEnvelope(
            SignedStudioDomains.ReputationFeedDomain,
            SignedStudioDomains.ReputationFeedPrefix,
            "hub-ed25519-2026-q4",
            1,
            payload,
            priv);
        var verified = BrandAndFeedVerifiers.VerifyReputationFeed(env, CreateContext(pub, "hub-brain:anticheat-reputation-feed"));

        Assert.Multiple(() =>
        {
            Assert.That(verified.IsValid, Is.True);
            Assert.That(BrandAndFeedVerifiers.EvaluateFingerprint(verified, ReputationEnforcementMode.Off, hash, BaseNow), Is.EqualTo(ReputationEnforcementAction.None));
            Assert.That(BrandAndFeedVerifiers.EvaluateFingerprint(verified, ReputationEnforcementMode.WarnOnly, hash, BaseNow), Is.EqualTo(ReputationEnforcementAction.Warn));
            Assert.That(BrandAndFeedVerifiers.EvaluateFingerprint(verified, ReputationEnforcementMode.AutoBlock, hash, BaseNow), Is.EqualTo(ReputationEnforcementAction.Block));
            Assert.That(BrandAndFeedVerifiers.EvaluateFingerprint(verified, ReputationEnforcementMode.AutoBlock, hash, BaseNow.AddDays(11)), Is.EqualTo(ReputationEnforcementAction.None));
        });

        payload.Entries[0].FingerprintHash = "203.0.113.5";
        var rawIpEnv = TestEd25519Helper.SignEnvelope(
            SignedStudioDomains.ReputationFeedDomain,
            SignedStudioDomains.ReputationFeedPrefix,
            "hub-ed25519-2026-q4",
            1,
            payload,
            priv);
        Assert.That(BrandAndFeedVerifiers.VerifyReputationFeed(rawIpEnv, CreateContext(pub, "hub-brain:anticheat-reputation-feed")).Status, Is.EqualTo(SignedEnvelopeStatus.BoundsViolation));
    }

    /// <summary>
    /// Verifies <c>HNMO-SEASONAL-PACK-V1\n</c> requires <c>hostOptIn == true</c>, enforces Classic 0.97d, and auto-reverts past <c>endUtc</c>.
    /// </summary>
    [Test]
    public async Task HolidayOptInApplier_RequiresOptInAndAutoRevertsPastEndUtc()
    {
        var (priv, pub) = TestEd25519Helper.GenerateKeyPair();
        var payload = new SeasonalPackPayload
        {
            HolidayId = "tet-lanterns",
            Revision = 4,
            IssuedAtUtc = BaseNow.AddMinutes(-5),
            ExpiresAtUtc = BaseNow.AddDays(14),
            StartUtc = BaseNow.AddHours(-1),
            EndUtc = BaseNow.AddDays(7),
            Nonce = "h_987654",
            WeatherOverrides =
            [
                new GameLogic.CustomModules.SignedWeatherEntry { MapId = 0, WeatherMode = "festival_lanterns", Intensity = 0.9 },
            ],
        };

        var env = TestEd25519Helper.SignEnvelope(
            SignedStudioDomains.SeasonalPackDomain,
            SignedStudioDomains.SeasonalPackPrefix,
            "hub-ed25519-2026-q4",
            1,
            payload,
            priv);

        var noOptInCtx = CreateContext(pub, "hub-brain:holiday-scheduler");
        noOptInCtx.HostOptIn = false;
        Assert.That(HolidayOptInApplier.Verify(env, noOptInCtx).Status, Is.EqualTo(SignedEnvelopeStatus.OptInRequired));

        var optInCtx = CreateContext(pub, "hub-brain:holiday-scheduler");
        optInCtx.HostOptIn = true;
        var applier = new HolidayOptInApplier((_, _, _) => ValueTask.FromResult((env, optInCtx)));
        var reloadService = new LiveConfigReloadService([applier]);
        var reloadResult = await reloadService.ReloadAsync("s6-main", LiveReloadDomain.EventsAndRewards, "admin");

        Assert.Multiple(() =>
        {
            Assert.That(reloadResult.Succeeded, Is.True);
            Assert.That(applier.GetActiveOrVanilla("s6-main", BaseNow).IsActive, Is.True);
            Assert.That(applier.GetActiveOrVanilla("s6-main", BaseNow.AddDays(8)).IsActive, Is.False);
        });
    }

    /// <summary>
    /// Verifies monotonic <c>ClockHighWaterUtc</c> rollback rejection, future <c>issuedAtUtc</c> skew rejection,
    /// and raw-envelope disk reload across Hub Brain and Holiday verifiers.
    /// </summary>
    [Test]
    public void ClockRollbackFutureSkewAndDiskReload_FailClosed()
    {
        var (priv, pub) = TestEd25519Helper.GenerateKeyPair();
        var payload = new BrainPresetManifestPayload
        {
            ManifestKind = "preset-pack",
            PresetId = "balanced-s6",
            SeasonCode = "s6.3",
            Revision = 2,
            IssuedAtUtc = BaseNow.AddMinutes(-5),
            ExpiresAtUtc = BaseNow.AddDays(14),
            Nonce = "m_hw_11223344",
            ExpMultiplier = 50.0,
            DropRatePercent = 40.0,
            MaxMapId = 30,
        };

        var env = TestEd25519Helper.SignEnvelope(
            SignedStudioDomains.BrainManifestDomain,
            SignedStudioDomains.BrainManifestPrefix,
            "hub-ed25519-2026-q4",
            2,
            payload,
            priv);

        var rollbackCtx = CreateContext(pub, "hub-brain:preset-library");
        rollbackCtx.PersistedClockHighWaterUtc = BaseNow.AddMinutes(10);
        Assert.That(BrandAndFeedVerifiers.VerifyBrainManifest(env, rollbackCtx).Status, Is.EqualTo(SignedEnvelopeStatus.ClockSkew));

        payload.IssuedAtUtc = BaseNow.AddMinutes(6);
        var futureEnv = TestEd25519Helper.SignEnvelope(
            SignedStudioDomains.BrainManifestDomain,
            SignedStudioDomains.BrainManifestPrefix,
            "hub-ed25519-2026-q4",
            2,
            payload,
            priv);
        Assert.That(BrandAndFeedVerifiers.VerifyBrainManifest(futureEnv, CreateContext(pub, "hub-brain:preset-library")).Status, Is.EqualTo(SignedEnvelopeStatus.ClockSkew));

        var tempDir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "hnmo-brain-reload-" + Guid.NewGuid().ToString("N"));
        System.IO.Directory.CreateDirectory(tempDir);
        try
        {
            var envPath = System.IO.Path.Combine(tempDir, "brain.json");
            var hwPath = System.IO.Path.Combine(tempDir, "brain.clock-hw.json");
            System.IO.File.WriteAllBytes(envPath, env);

            var ok = BrandAndFeedVerifiers.ReloadBrainManifestFromDisk(envPath, CreateContext(pub, "hub-brain:preset-library"), hwPath);
            Assert.That(ok.IsValid, Is.True);

            var tampered = System.Text.Encoding.UTF8.GetString(env).Replace("\"revision\":2", "\"revision\":9", StringComparison.Ordinal);
            System.IO.File.WriteAllText(envPath, tampered);
            var fail = BrandAndFeedVerifiers.ReloadBrainManifestFromDisk(envPath, CreateContext(pub, "hub-brain:preset-library"), hwPath);
            Assert.That(fail.Status, Is.EqualTo(SignedEnvelopeStatus.InvalidSignature));
        }
        finally
        {
            HNMO.Security.Core.MonotonicClockHighWaterStore.ClearCacheForTests();
            System.IO.Directory.Delete(tempDir, recursive: true);
        }
    }

    private static SignedPackVerificationContext CreateContext(byte[] pub, string switchName) => new()
    {
        HostId = "0123456789abcdef",
        RealmKey = "s6-main",
        SeasonCode = "s6.3",
        NowUtc = BaseNow,
        TrustedKeysByKid = new Dictionary<string, byte[]>(StringComparer.Ordinal)
        {
            ["hub-ed25519-2026-q4"] = pub,
        },
        VerifiedPolicySwitches = new Dictionary<string, bool>(StringComparer.Ordinal)
        {
            [switchName] = true,
        },
    };
}
