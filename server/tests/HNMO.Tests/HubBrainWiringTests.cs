// <copyright file="HubBrainWiringTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using HNMO.GameLogic;
using HNMO.GameLogic.CustomModules;
using HNMO.GameLogic.HubBrain;
using HNMO.Interfaces.SignedStudio;
using NUnit.Framework;

/// <summary>End-to-end wiring tests for rows 29, 28, 27, and 25 (<see cref="HubBrainRuntimeCoordinator"/> and <see cref="DeveloperHub"/>).</summary>
[TestFixture]
public sealed class HubBrainWiringTests
{
    private const string HostId = "0123456789abcdef";
    private const string Kid = "hub-ed25519-2026-q4";
    private static readonly DateTimeOffset BaseNow = new(2026, 12, 31, 11, 0, 0, TimeSpan.Zero);

    private static SignedPackVerificationContext CreateContext(byte[] pub, string realmKey = "s6-main", string seasonCode = "s6.3") => new()
    {
        HostId = HostId,
        RealmKey = realmKey,
        SeasonCode = seasonCode,
        NowUtc = BaseNow,
        TrustedKeysByKid = new Dictionary<string, byte[]>(StringComparer.Ordinal) { [Kid] = pub },
        VerifiedPolicySwitches = new Dictionary<string, bool>(StringComparer.Ordinal)
        {
            ["hub-brain:holiday-scheduler"] = true,
            ["hub-brain:anticheat-reputation-feed"] = true,
            ["hub-brain:preset-library"] = true,
            ["hub-brain:cloud-brand-studio"] = true,
            ["custom:titles-and-crest-glow"] = true,
            ["custom:shader-tint-reskin"] = true,
            ["custom:monster-invasion-builder"] = true,
            ["custom:map-weather-festival"] = true,
            ["custom:rank-badge-and-rings"] = true,
        },
    };

    /// <summary>Verifies N120: only hostPhoneReach.PublicDirectoryOptIn controls public directory listing (not hub-brain-settings.json).</summary>
    [Test]
    public void DirectoryOptIn_UsesSingleSwitchInHostPhoneReach()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"hnmo-hb-dir-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var statePath = Path.Combine(tempDir, "hnmo-state.json");
            var brainPath = Path.Combine(tempDir, HubBrainSettingsStore.DefaultFileName);

            Assert.That(DeveloperHub.TryReadDirectoryOptIn(statePath, out var initial), Is.True);
            Assert.That(initial.OptIn, Is.False);

            // Setting the old Hub Brain flag alone must NOT list the server publicly.
            HubBrainSettingsStore.Save(brainPath, new HubBrainSettingsStore.HubBrainHostSettings { DirectoryOptIn = true });
            Assert.That(DeveloperHub.TryReadDirectoryOptIn(statePath, out var stillOff), Is.True);
            Assert.That(stillOff.OptIn, Is.False);

            // Corrupt hnmo-state.json still reports unknown (false return).
            File.WriteAllText(statePath, "{corrupt");
            Assert.That(DeveloperHub.TryReadDirectoryOptIn(statePath, out _), Is.False);
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    /// <summary>Verifies Row 28 + 27 + 25: HolidayOptIn, ReputationFeedMode, and CustomModulesPack wire cleanly.</summary>
    [Test]
    public void Coordinator_WiresHolidayOptIn_ReputationFeedMode_AndCustomModulesPack()
    {
        var (priv, pub) = TestEd25519Helper.GenerateKeyPair();
        var tempDir = Path.Combine(Path.GetTempPath(), $"hnmo-hb-coord-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var brainPath = Path.Combine(tempDir, HubBrainSettingsStore.DefaultFileName);
            var coordinator = new HubBrainRuntimeCoordinator(brainPath);

            // Row 28: Holiday pack stays off while HolidayOptIn is false, then activates when true.
            var holidayPayload = new SeasonalPackPayload
            {
                HolidayId = "tet-lanterns",
                Revision = 1,
                IssuedAtUtc = BaseNow.AddMinutes(-5),
                ExpiresAtUtc = BaseNow.AddDays(5),
                StartUtc = BaseNow.AddHours(-1),
                EndUtc = BaseNow.AddDays(3),
                Nonce = "h_12345678",
                WeatherOverrides = [new SignedWeatherEntry { MapId = 0, WeatherMode = "snow", Intensity = 0.6 }],
            };
            var holidayEnv = TestEd25519Helper.SignEnvelope("HNMO-SEASONAL-PACK-V1", "HNMO-SEASONAL-PACK-V1\n", Kid, 1, holidayPayload, priv);
            var offHoliday = coordinator.ApplyHolidayPack("s6-main", holidayEnv, CreateContext(pub));
            Assert.That(offHoliday.IsActive, Is.False);

            HubBrainSettingsStore.Save(brainPath, new HubBrainSettingsStore.HubBrainHostSettings
            {
                HolidayOptIn = true,
                ReputationFeedMode = "auto_block",
            });
            var onHoliday = coordinator.ApplyHolidayPack("s6-main", holidayEnv, CreateContext(pub));
            Assert.That(onHoliday.IsActive, Is.True);
            Assert.That(coordinator.Holidays.GetActiveOrVanilla("s6-main", BaseNow).IsActive, Is.True);

            // Row 27: Reputation feed enforces auto_block when enabled.
            var fp = Convert.ToHexString(SHA256.HashData("bad-actor"u8)).ToLowerInvariant();
            var repPayload = new ReputationFeedPayload
            {
                Revision = 1,
                IssuedAtUtc = BaseNow.AddMinutes(-5),
                ExpiresAtUtc = BaseNow.AddDays(7),
                Nonce = "r_12345678",
                Entries = [new ReputationFeedEntry { FingerprintHash = fp, Category = "packet_flood", Severity = "high" }],
            };
            var repEnv = TestEd25519Helper.SignEnvelope("HNMO-REPUTATION-FEED-V1", "HNMO-REPUTATION-FEED-V1\n", Kid, 1, repPayload, priv);
            Assert.That(coordinator.ApplyReputationFeed(repEnv, CreateContext(pub)).IsValid, Is.True);
            Assert.That(coordinator.EvaluateReputation(fp, BaseNow), Is.EqualTo(ReputationEnforcementAction.Block));

            // Row 25: Custom modules pack verifies and swaps into CustomModulesReloadHook.
            var customCore = new SignedCustomPackPayload
            {
                HostId = HostId,
                RealmKey = "s6-main",
                SeasonCode = "s6.3",
                Tier = "tier_3_custom_modules",
                Revision = 3,
                IssuedAtUtc = BaseNow.AddMinutes(-5),
                ExpiresAtUtc = BaseNow.AddDays(5),
                Nonce = "c_12345678",
                Switches = new Dictionary<string, bool> { ["custom:titles-and-crest-glow"] = true },
                TitlesConfig =
                [
                    new SignedTitleDefinition
                    {
                        Id = "vip",
                        SourceKind = "reset_milestone",
                        TitleText = new LocalizedLabel { En = "Legend", Vi = "Huyền Thoại" },
                        ColorHex = "#FFD700",
                    },
                ],
            };
            customCore.Sha256 = Convert.ToHexString(SHA256.HashData(CanonicalJsonCodec.SerializeCanonical(customCore))).ToLowerInvariant();
            var customEnv = TestEd25519Helper.SignEnvelope(SignedStudioDomains.CustomPackDomain, SignedStudioDomains.CustomPackPrefix, Kid, 1, customCore, priv);

            var customSnap = coordinator.ApplyCustomModulesPack("s6-main", customEnv, CreateContext(pub));
            Assert.That(customSnap.Revision, Is.EqualTo(3));
            Assert.That(coordinator.CustomModules.GetActiveOrDefault("s6-main").Config.CustomTitles.IsEffectiveEnabled(), Is.True);
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    /// <summary>
    /// Verifies that holiday EXP and drop multipliers stay at 1.0 until host opts in, activate during
    /// [StartUtc, EndUtc), and automatically revert to 1.0 after EndUtc — including across a server restart.
    /// </summary>
    [Test]
    public void HolidayRates_RequireHostOptIn_AndAutoRevertAfterEndUtcAcrossRestart()
    {
        var (priv, pub) = TestEd25519Helper.GenerateKeyPair();
        var tempDir = Path.Combine(Path.GetTempPath(), $"hnmo-hb-rates-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var statePath = Path.Combine(tempDir, "hnmo-state.json");
            var brainPath = Path.Combine(tempDir, HubBrainSettingsStore.DefaultFileName);
            using var _ = HolidayRuntimeState.OverrideDefaultFilesForTests(statePath, brainPath);

            var payload = new SeasonalPackPayload
            {
                HolidayId = "tet-2x",
                Revision = 2,
                IssuedAtUtc = BaseNow.AddMinutes(-5),
                ExpiresAtUtc = BaseNow.AddDays(5),
                StartUtc = BaseNow.AddHours(-1),
                EndUtc = BaseNow.AddHours(2),
                Nonce = "h_rates_001",
                ExperienceMultiplier = 2.5,
                ItemDropMultiplier = 1.75,
                ZenDropMultiplier = 2.0,
            };
            var env = TestEd25519Helper.SignEnvelope("HNMO-SEASONAL-PACK-V1", "HNMO-SEASONAL-PACK-V1\n", Kid, 1, payload, priv);
            var coordinator = new HubBrainRuntimeCoordinator(brainPath, statePath);

            // 1. Host has not opted in yet -> stays at 1.0x.
            coordinator.ApplyHolidayPack("s6-main", env, CreateContext(pub));
            Assert.That(HolidayRuntimeState.GetExperienceMultiplier(BaseNow), Is.EqualTo(1.0f));
            Assert.That(HolidayRuntimeState.GetDropMultipliers(BaseNow), Is.EqualTo((1.0f, 1.0f)));

            // 2. Host opts in -> multipliers become 2.5x EXP, 1.75x item drop, 2.0x Zen drop.
            HubBrainSettingsStore.Save(brainPath, new HubBrainSettingsStore.HubBrainHostSettings { HolidayOptIn = true });
            var active = coordinator.ApplyHolidayPack("s6-main", env, CreateContext(pub));
            Assert.That(active.IsActive, Is.True);
            Assert.That(HolidayRuntimeState.GetExperienceMultiplier(BaseNow), Is.EqualTo(2.5f));
            Assert.That(HolidayRuntimeState.GetDropMultipliers(BaseNow), Is.EqualTo((1.75f, 2.0f)));

            // 3. Simulated server restart while still inside window -> reloads from disk and stays active.
            HolidayRuntimeState.ClearInMemoryCacheOnlyForTests();
            Assert.That(HolidayRuntimeState.GetExperienceMultiplier(BaseNow.AddMinutes(30)), Is.EqualTo(2.5f));
            Assert.That(HolidayRuntimeState.GetDropMultipliers(BaseNow.AddMinutes(30)), Is.EqualTo((1.75f, 2.0f)));

            // 4. Simulated server restart after EndUtc -> old 1.0x values come back automatically.
            HolidayRuntimeState.ClearInMemoryCacheOnlyForTests();
            var afterEnd = BaseNow.AddHours(2);
            Assert.That(HolidayRuntimeState.GetExperienceMultiplier(afterEnd), Is.EqualTo(1.0f));
            Assert.That(HolidayRuntimeState.GetDropMultipliers(afterEnd), Is.EqualTo((1.0f, 1.0f)));

            // 5. Re-activate, verify host opt-in is cached in memory until Save/StopNow, then StopNow stops it.
            coordinator.ApplyHolidayPack("s6-main", env, CreateContext(pub));
            Assert.That(HolidayRuntimeState.GetExperienceMultiplier(BaseNow), Is.EqualTo(2.5f));
            File.Delete(brainPath); // Cached in memory: does not re-read settings file on every EXP/drop.
            Assert.That(HolidayRuntimeState.GetExperienceMultiplier(BaseNow), Is.EqualTo(2.5f));

            HolidayRuntimeState.StopNow(statePath);
            Assert.That(HolidayRuntimeState.GetExperienceMultiplier(BaseNow), Is.EqualTo(1.0f));
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }
}
