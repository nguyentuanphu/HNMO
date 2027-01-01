// <copyright file="CustomVisualsSliceTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using HNMO.GameLogic.CustomModules;
using NUnit.Framework;

/// <summary>
/// Verifies the server-side Custom Visuals slice (<see cref="CustomVisualsSliceBuilder"/>)
/// and the fixed Hub Studio link in <c>CustomModulesStatus.razor</c>.
/// </summary>
[TestFixture]
public sealed class CustomVisualsSliceTests
{
    private static CustomModulesPackStore CreateStoreWithPack(string realmKey, SignedCustomPackPayload payload)
    {
        var store = new CustomModulesPackStore();
        var field = typeof(CustomModulesPackStore).GetField("_packsByRealm", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var dict = (Dictionary<string, SignedCustomPackPayload>)field.GetValue(store)!;
        dict[realmKey] = payload;
        return store;
    }

    /// <summary>When off, missing, or expired, BuildSlice fails closed with empty disabled slice.</summary>
    [TestCase("s6")]
    [TestCase("s9")]
    [TestCase("arena")]
    [TestCase("classic")]
    public void BuildSlice_OffOrExpired_FailsClosed(string realm)
    {
        var now = new DateTimeOffset(2027, 1, 1, 12, 0, 0, TimeSpan.Zero);

        // Missing pack -> disabled
        var empty = CustomVisualsSliceBuilder.BuildSlice(realm, now, new CustomModulesPackStore());
        Assert.Multiple(() =>
        {
            Assert.That(empty.Enabled, Is.False);
            Assert.That(empty.Titles, Is.Empty);
            Assert.That(empty.Tints, Is.Empty);
            Assert.That(empty.RankBadges, Is.Empty);
        });

        // Expired pack -> disabled
        var expiredStore = CreateStoreWithPack(realm, new SignedCustomPackPayload
        {
            RealmKey = realm,
            ExpiresAtUtc = now.AddMinutes(-1),
            Switches = new Dictionary<string, bool> { ["titles"] = true, ["tints"] = true, ["ranks"] = true },
            TitlesConfig = [new SignedTitleDefinition { Id = "t1", TitleText = new LocalizedLabel { En = "King", Vi = "Vua" } }],
        });
        var expired = CustomVisualsSliceBuilder.BuildSlice(realm, now, expiredStore);
        Assert.That(expired.Enabled, Is.False);
    }

    /// <summary>Active pack returns sanitized EN/VI titles, clamped shader tints, and PvP-zero rank badges across all 4 realms.</summary>
    [TestCase("s6")]
    [TestCase("s9")]
    [TestCase("arena")]
    [TestCase("classic")]
    public void BuildSlice_ActivePack_ReturnsSanitizedPvpSafeSlice(string realm)
    {
        var now = new DateTimeOffset(2027, 1, 1, 12, 0, 0, TimeSpan.Zero);
        var store = CreateStoreWithPack(realm, new SignedCustomPackPayload
        {
            RealmKey = realm,
            Revision = 7,
            ExpiresAtUtc = now.AddDays(7),
            Switches = new Dictionary<string, bool> { ["titles"] = true, ["tints"] = true, ["ranks"] = true },
            TitlesConfig =
            [
                new SignedTitleDefinition
                {
                    Id = "champ",
                    SourceKind = "weekly_top",
                    TitleText = new LocalizedLabel { En = "<b>Hero</b>\u202E!", Vi = "Anh hùng" },
                    ColorHex = "not-a-hex",
                },
            ],
            TintsConfig = new SignedTintsSlice
            {
                Presets =
                [
                    new SignedTintPreset { ItemGroup = 12, ItemNumber = 36, BaseTintRgb = "#ffaa00", EmissiveRgb = "#00ff88", EmissiveStrength = 9.0 },
                ],
            },
            RanksAndRingsConfig = new SignedRanksAndRingsSlice
            {
                Ranks =
                [
                    new SignedPvmRankTier
                    {
                        TierIndex = 1,
                        PvmDamageBonusPercent = 50.0, // clamped to 10.0 by PvMRewardGuard
                        PvmDefenseBonusPercent = 20.0, // clamped to 10.0 by PvMRewardGuard
                        PvmExpBonusPercent = 99.0, // clamped to 15.0 by PvMRewardGuard
                        PvpBonusDisabled = true,
                    },
                ],
            },
        });

        var slice = CustomVisualsSliceBuilder.BuildSlice(realm, now, store);
        Assert.Multiple(() =>
        {
            Assert.That(slice.Enabled, Is.True);
            Assert.That(slice.Revision, Is.EqualTo(7));
            Assert.That(slice.ZeroGameplayStatChange, Is.True);
            Assert.That(slice.PvpBonusZero, Is.True);
            Assert.That(slice.Titles[0].TitleEn, Is.EqualTo("Hero!"));
            Assert.That(slice.Titles[0].TitleVi, Is.EqualTo("Anh hùng"));
            Assert.That(slice.Titles[0].ColorHex, Is.EqualTo("#F1C67E"));
            Assert.That(slice.Tints[0].BaseTintRgb, Is.EqualTo("#FFAA00"));
            Assert.That(slice.Tints[0].EmissiveStrength, Is.EqualTo(1.5).Within(0.001));
            Assert.That(slice.Tints[0].StatBonus, Is.Zero);
            Assert.That(slice.RankBadges[0].PvmDamageBonusPercent, Is.EqualTo(10.0).Within(0.001));
            Assert.That(slice.RankBadges[0].PvmDefenseBonusPercent, Is.EqualTo(10.0).Within(0.001));
            Assert.That(slice.RankBadges[0].PvmExpBonusPercent, Is.EqualTo(15.0).Within(0.001));
            Assert.That(slice.RankBadges[0].PvpDamageBonusPercent, Is.Zero);
            Assert.That(slice.RankBadges[0].PvpDefenseBonusPercent, Is.Zero);
            Assert.That(slice.RankBadges[0].PvpExpBonusPercent, Is.Zero);
        });
    }

    /// <summary>CustomModulesStatus.razor links to /studio/custom (matching Hub), never /studio/customs.</summary>
    [Test]
    public void CustomModulesStatusRazor_UsesSingularStudioCustomUrl()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "server", "src", "Web", "AdminPanel", "Pages")))
        {
            dir = dir.Parent;
        }

        Assert.That(dir, Is.Not.Null, "Could not locate repo root.");
        var razorPath = Path.Combine(dir!.FullName, "server", "src", "Web", "AdminPanel", "Pages", "CustomModulesStatus.razor");
        var text = File.ReadAllText(razorPath);

        Assert.Multiple(() =>
        {
            Assert.That(text, Does.Contain("https://hnmo.au/studio/custom\""));
            Assert.That(text, Does.Not.Contain("https://hnmo.au/studio/customs"));
        });
    }
}
