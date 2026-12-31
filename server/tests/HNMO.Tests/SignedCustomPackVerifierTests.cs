// <copyright file="SignedCustomPackVerifierTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using HNMO.GameLogic.CustomModules;
using HNMO.GameLogic.LiveReload;
using HNMO.Interfaces.LiveReload;
using HNMO.Interfaces.SignedStudio;
using NUnit.Framework;

/// <summary>
/// Deterministic tests for <see cref="SignedCustomPackVerifier"/> and <see cref="PvMRewardGuard"/> (<c>MS-AE-02</c>).
/// </summary>
[TestFixture]
public class SignedCustomPackVerifierTests
{
    private static readonly DateTimeOffset BaseNow = new(2026, 12, 30, 9, 0, 0, TimeSpan.Zero);

    /// <summary>
    /// Verifies a valid Hub-signed custom pack passes all 9 checks and hot-reloads via <see cref="CustomModulesReloadHook"/>.
    /// </summary>
    [Test]
    public async Task ValidCustomPack_VerifiesAndHotReloads()
    {
        var (priv, pub) = TestEd25519Helper.GenerateKeyPair();
        var payload = CreateValidPayload();
        var envelope = TestEd25519Helper.SignEnvelope(
            SignedStudioDomains.CustomPackDomain,
            SignedStudioDomains.CustomPackPrefix,
            "hub-ed25519-2026-q4",
            1,
            payload,
            priv);

        var verifier = new SignedCustomPackVerifier();
        var result = verifier.Verify(envelope, CreateValidContext(pub));

        Assert.Multiple(() =>
        {
            Assert.That(result.IsValid, Is.True);
            Assert.That(result.Status, Is.EqualTo(SignedEnvelopeStatus.Valid));
            Assert.That(result.MessageEn.ToLowerInvariant(), Does.Not.Contain("realm").And.Not.Contain("server"));
            Assert.That(result.MessageVi.ToLowerInvariant(), Does.Not.Contain("realm").And.Not.Contain("server"));
        });

        var hook = new CustomModulesReloadHook((_, _, _) =>
            ValueTask.FromResult(SignedCustomPackVerifier.ToBundleOrDefault(verifier.Verify(envelope, CreateValidContext(pub)))));
        var reloadService = new LiveConfigReloadService([hook]);
        var reloadResult = await reloadService.ReloadAsync("s6-main", LiveReloadDomain.EventsAndRewards, "admin");

        Assert.Multiple(() =>
        {
            Assert.That(reloadResult.Succeeded, Is.True);
            Assert.That(hook.GetActiveOrDefault("s6-main").Config.CustomTitles.IsEffectiveEnabled(), Is.True);
            Assert.That(hook.GetActiveOrDefault("s6-main").Config.ShaderTintReskin.IsEffectiveEnabled(), Is.True);
        });
    }

    /// <summary>
    /// Rejects titles with script tags, BiDi overrides, GitHub links, or &gt; 24 codepoints.
    /// </summary>
    [TestCase("<script>alert(1)</script>")]
    [TestCase("https://github" + ".com/test")]
    [TestCase("Bad\u202ETitle")]
    [TestCase("1234567890123456789012345")]
    public void UnsafeOrOversizedTitle_RejectedFailClosed(string badTitle)
    {
        var (priv, pub) = TestEd25519Helper.GenerateKeyPair();
        var payload = CreateValidPayload();
        payload.TitlesConfig[0].TitleText.En = badTitle;
        var envelope = TestEd25519Helper.SignEnvelope(
            SignedStudioDomains.CustomPackDomain,
            SignedStudioDomains.CustomPackPrefix,
            "hub-ed25519-2026-q4",
            1,
            payload,
            priv);

        var result = new SignedCustomPackVerifier().Verify(envelope, CreateValidContext(pub));
        Assert.That(result.IsValid, Is.False);
        Assert.That(result.Status, Is.EqualTo(SignedEnvelopeStatus.BoundsViolation));
    }

    /// <summary>
    /// Enforces strict &lt; 5 KB (5,120 bytes) client slice cap.
    /// </summary>
    [Test]
    public void ClientSliceOver5Kb_RejectedFailClosed()
    {
        var (priv, pub) = TestEd25519Helper.GenerateKeyPair();
        var payload = CreateValidPayload();
        for (var i = 0; i < 35; i++)
        {
            payload.TitlesConfig.Add(new SignedTitleDefinition
            {
                Id = $"title_{i}_{new string('x', 140)}",
                SourceKind = "reset_milestone",
                TitleText = new LocalizedLabel { En = $"Title {i}", Vi = $"Danh Hieu {i}" },
                ColorHex = "#FFD700",
            });
        }

        var envelope = TestEd25519Helper.SignEnvelope(
            SignedStudioDomains.CustomPackDomain,
            SignedStudioDomains.CustomPackPrefix,
            "hub-ed25519-2026-q4",
            1,
            payload,
            priv);

        var result = new SignedCustomPackVerifier().Verify(envelope, CreateValidContext(pub));
        Assert.That(result.IsValid, Is.False);
        Assert.That(result.Status, Is.EqualTo(SignedEnvelopeStatus.Oversized));
    }

    /// <summary>
    /// Enforces <see cref="PvMRewardGuard"/> returning strictly 0% in PK, Duel, Castle Siege, Guild War, and Cross-Host Arena.
    /// </summary>
    [Test]
    public void PvMRewardGuard_DropsToZeroInAllPvpContextsAndBlocksCurrencyDrops()
    {
        var rank = new SignedPvmRankTier
        {
            TierIndex = 5,
            PvmDamageBonusPercent = 10,
            PvmDefenseBonusPercent = 8,
            PvmExpBonusPercent = 15,
            PvpBonusDisabled = true,
        };
        var ring = new SignedTransformRingEntry
        {
            TransformMonsterId = 20,
            SafezoneOnly = true,
            ZeroPvpAdvantage = true,
        };

        var pvm = PvMRewardGuard.EvaluateCombatBonus(true, rank, ring, CombatRewardContext.PvM, inSafezone: true);
        Assert.Multiple(() =>
        {
            Assert.That(pvm.DamageBonusPercent, Is.EqualTo(10.0));
            Assert.That(pvm.DefenseBonusPercent, Is.EqualTo(8.0));
            Assert.That(pvm.ExpBonusPercent, Is.EqualTo(15.0));
            Assert.That(pvm.TransformRingActive, Is.True);
        });

        foreach (var pvpCtx in new[]
        {
            CombatRewardContext.PvpPk,
            CombatRewardContext.PvpDuel,
            CombatRewardContext.PvpCastleSiege,
            CombatRewardContext.PvpGuildWar,
            CombatRewardContext.PvpCrossHostArena,
        })
        {
            var pvp = PvMRewardGuard.EvaluateCombatBonus(true, rank, ring, pvpCtx, inSafezone: true);
            Assert.Multiple(() =>
            {
                Assert.That(pvp.DamageBonusPercent, Is.Zero);
                Assert.That(pvp.DefenseBonusPercent, Is.Zero);
                Assert.That(pvp.ExpBonusPercent, Is.Zero);
                Assert.That(pvp.TransformRingActive, Is.False);
            });
        }

        var allowed = new HashSet<(int Group, int Number)> { (14, 13), (12, 36) };
        Assert.That(PvMRewardGuard.IsAuthorizedInvasionDrop(true, 14, 13, 0, 0, 25.0, 2, grantsCurrency: false, "s6-main", allowed), Is.True);
        Assert.That(PvMRewardGuard.IsAuthorizedInvasionDrop(true, 14, 13, 0, 0, 25.0, 2, grantsCurrency: true, "s6-main", allowed), Is.False);
        Assert.That(PvMRewardGuard.IsAuthorizedInvasionDrop(true, 12, 36, 0, 13, 10.0, 1, grantsCurrency: false, "classic", allowed), Is.False);
        Assert.That(PvMRewardGuard.MutatesItemSerialization, Is.False);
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
            SignedStudioDomains.CustomPackDomain,
            SignedStudioDomains.CustomPackPrefix,
            "hub-ed25519-2026-q4",
            1,
            payload,
            priv);

        var verifier = new SignedCustomPackVerifier();

        var rollbackCtx = CreateValidContext(pub);
        rollbackCtx.PersistedClockHighWaterUtc = BaseNow.AddMinutes(10);
        Assert.That(verifier.Verify(envelope, rollbackCtx).Status, Is.EqualTo(SignedEnvelopeStatus.ClockSkew));

        var futurePayload = CreateValidPayload();
        futurePayload.IssuedAtUtc = BaseNow.AddMinutes(6);
        var futureEnv = TestEd25519Helper.SignEnvelope(
            SignedStudioDomains.CustomPackDomain,
            SignedStudioDomains.CustomPackPrefix,
            "hub-ed25519-2026-q4",
            1,
            futurePayload,
            priv);
        Assert.That(verifier.Verify(futureEnv, CreateValidContext(pub)).Status, Is.EqualTo(SignedEnvelopeStatus.ClockSkew));

        var tempDir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "hnmo-custom-reload-" + Guid.NewGuid().ToString("N"));
        System.IO.Directory.CreateDirectory(tempDir);
        try
        {
            var envPath = System.IO.Path.Combine(tempDir, "custom.json");
            var hwPath = System.IO.Path.Combine(tempDir, "custom.clock-hw.json");
            System.IO.File.WriteAllBytes(envPath, envelope);

            var ok = verifier.ReloadFromDisk(envPath, CreateValidContext(pub), hwPath);
            Assert.That(ok.IsValid, Is.True);

            var tampered = System.Text.Encoding.UTF8.GetString(envelope).Replace("\"revision\":3", "\"revision\":4", StringComparison.Ordinal);
            System.IO.File.WriteAllText(envPath, tampered);
            var fail = verifier.ReloadFromDisk(envPath, CreateValidContext(pub), hwPath);
            Assert.That(fail.Status, Is.EqualTo(SignedEnvelopeStatus.InvalidSignature));
        }
        finally
        {
            HNMO.Security.Core.MonotonicClockHighWaterStore.ClearCacheForTests();
            System.IO.Directory.Delete(tempDir, recursive: true);
        }
    }

    private static SignedCustomPackPayload CreateValidPayload() => new()
    {
        HostId = "0123456789abcdef",
        RealmKey = "s6-main",
        SeasonCode = "s6.3",
        Tier = "tier_3_custom_modules",
        Revision = 3,
        IssuedAtUtc = BaseNow.AddMinutes(-5),
        ExpiresAtUtc = BaseNow.AddDays(30),
        Nonce = "c_4e81d0a72b6c913f",
        Switches = new Dictionary<string, bool>(StringComparer.Ordinal)
        {
            ["custom:titles-and-crest-glow"] = true,
            ["custom:shader-tint-reskin"] = true,
            ["custom:monster-invasion-builder"] = false,
            ["custom:map-weather-festival"] = true,
            ["custom:rank-badge-and-rings"] = true,
        },
        TitlesConfig =
        [
            new SignedTitleDefinition
            {
                Id = "champion",
                SourceKind = "reset_milestone",
                TitleText = new LocalizedLabel { En = "Champion", Vi = "Nhà Vô Địch" },
                ColorHex = "#FFD700",
            },
        ],
        TintsConfig = new SignedTintsSlice
        {
            MaxBytes = 5120,
            Presets =
            [
                new SignedTintPreset
                {
                    ItemGroup = 7,
                    ItemNumber = 1,
                    MinUpgradeLevel = 9,
                    BaseTintRgb = "#FFAA00",
                    EmissiveRgb = "#FF5500",
                    EmissiveStrength = 1.2,
                },
            ],
        },
        WeatherConfig =
        [
            new SignedWeatherEntry { MapId = 0, WeatherMode = "festival_lanterns", Intensity = 0.8 },
        ],
        RanksAndRingsConfig = new SignedRanksAndRingsSlice
        {
            Ranks =
            [
                new SignedPvmRankTier
                {
                    TierIndex = 1,
                    PvmDamageBonusPercent = 5,
                    PvmDefenseBonusPercent = 5,
                    PvmExpBonusPercent = 10,
                    PvpBonusDisabled = true,
                },
            ],
            TransformRings =
            [
                new SignedTransformRingEntry
                {
                    TransformMonsterId = 20,
                    SafezoneOnly = true,
                    ZeroPvpAdvantage = true,
                },
            ],
        },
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
            ["custom:titles-and-crest-glow"] = true,
            ["custom:shader-tint-reskin"] = true,
            ["custom:monster-invasion-builder"] = true,
            ["custom:map-weather-festival"] = true,
            ["custom:rank-badge-and-rings"] = true,
        },
    };
}
