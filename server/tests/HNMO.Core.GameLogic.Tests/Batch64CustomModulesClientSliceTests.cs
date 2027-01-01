// <copyright file="Batch64CustomModulesClientSliceTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using HNMO.GameLogic.CustomModules;
using HNMO.GameLogic.Seasons;
using HNMO.GameLogic.Tests.Players;

/// <summary>Tests for Batch #64 Point 5: host-only custom module reload, atomic snapshot swap, bounds, client-slice sanitization, tint 5,120 B cap, PvP zero bonuses, and all 4 realms.</summary>
[TestFixture]
internal sealed class Batch64CustomModulesClientSliceTests
{
    private const string HostId = "host-b64-01";

    private string _tempDir = string.Empty;

    /// <summary>Creates an isolated temp directory per test.</summary>
    [SetUp]
    public void SetUp()
    {
        this._tempDir = Path.Combine(Path.GetTempPath(), "hnmo-b64-cm-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(this._tempDir);
    }

    /// <summary>Deletes the isolated temp directory.</summary>
    [TearDown]
    public void TearDown()
    {
        if (Directory.Exists(this._tempDir))
        {
            Directory.Delete(this._tempDir, recursive: true);
        }
    }

    /// <summary>Host-only reload rejects anonymous and player callers, swaps valid bundle atomically under 1 second, and preserves previous snapshot on invalid reload.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task HostOnlyReloadRejectsNonHostSwapsAtomicallyAndPreservesPreviousOnFailureAsync()
    {
        using var signer = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var clock = new ManualClock();
        var world = new PlayerWorld();
        await using var context = new GameContext(world.Configuration, world.PersistenceContextProvider, world.PlugInManager, world, RealmKind.SeasonSix, clock);

        var allOn = new CustomModuleSwitches
        {
            TitlesAndCrestGlow = true,
            ShaderTints = true,
            WeatherAndFestivals = true,
            PvmRanksAndTransformRings = true,
        };
        var config = new CustomModuleBundleConfig { LocalHostSwitches = allOn };
        var (env1, sig1, pub1) = this.WriteSignedPack(signer, RealmKind.SeasonSix, clock.UtcNow, revision: 1, allOn, BuildSampleData());

        // Anonymous & player callers rejected.
        var anonRes = CustomModuleReloadFacade.ReloadForHost(CustomModuleReloadCaller.Anonymous(), context, env1, sig1, pub1, HostId, config);
        var playerRes = CustomModuleReloadFacade.ReloadForHost(CustomModuleReloadCaller.Player("hero", vietnamese: true), context, env1, sig1, pub1, HostId, config);
        Assert.Multiple(() =>
        {
            Assert.That(anonRes.IsValid, Is.False);
            Assert.That(anonRes.ErrorCode, Is.EqualTo("unauthorized"));
            Assert.That(playerRes.IsValid, Is.False);
            Assert.That(playerRes.ReasonVi, Does.Contain("máy chủ"));
            Assert.That(context.CustomModules.Current.IsLoaded, Is.False);
        });

        // Authorized host reload succeeds atomically under 1 second.
        var sw = Stopwatch.StartNew();
        var hostRes = CustomModuleReloadFacade.ReloadForHost(CustomModuleReloadCaller.Host("op"), context, env1, sig1, pub1, HostId, config);
        sw.Stop();
        Assert.Multiple(() =>
        {
            Assert.That(hostRes.IsValid, Is.True);
            Assert.That(sw.Elapsed, Is.LessThan(TimeSpan.FromSeconds(1)));
            Assert.That(context.CustomModules.Current.Revision, Is.EqualTo(1));
        });

        // Out-of-bounds config rejected and preserves revision 1.
        var badConfig = new CustomModuleBundleConfig { MaxActiveTitlesPerPlayer = 17 };
        var badRes = CustomModuleReloadFacade.ReloadForHost(CustomModuleReloadCaller.Host("op"), context, env1, sig1, pub1, HostId, badConfig);
        Assert.Multiple(() =>
        {
            Assert.That(badRes.IsValid, Is.False);
            Assert.That(badRes.ErrorCode, Is.EqualTo("configMaxActiveTitles"));
            Assert.That(badRes.PreservedPrevious, Is.True);
            Assert.That(context.CustomModules.Current.Revision, Is.EqualTo(1));
        });
    }

    /// <summary>Bundle config validation enforces all five module bounds including null config rejection.</summary>
    [Test]
    public void ValidateBundleConfigEnforcesAllModuleBounds()
    {
        Assert.Multiple(() =>
        {
            Assert.That(CustomModuleReloadFacade.ValidateBundleConfig(null, out var c1, out _, out _), Is.False);
            Assert.That(c1, Is.EqualTo("nullConfig"));
            Assert.That(CustomModuleReloadFacade.ValidateBundleConfig(new CustomModuleBundleConfig { MaxTitles = 65 }, out var c2, out _, out _), Is.False);
            Assert.That(c2, Is.EqualTo("configMaxTitles"));
            Assert.That(CustomModuleReloadFacade.ValidateBundleConfig(new CustomModuleBundleConfig { MaxActiveTitlesPerPlayer = 17 }, out var c3, out _, out _), Is.False);
            Assert.That(c3, Is.EqualTo("configMaxActiveTitles"));
            Assert.That(CustomModuleReloadFacade.ValidateBundleConfig(new CustomModuleBundleConfig { MaxTints = 33 }, out var c4, out _, out _), Is.False);
            Assert.That(c4, Is.EqualTo("configMaxTints"));
            Assert.That(CustomModuleReloadFacade.ValidateBundleConfig(new CustomModuleBundleConfig { MaxWeatherEntries = 65 }, out var c5, out _, out _), Is.False);
            Assert.That(c5, Is.EqualTo("configMaxWeather"));
            Assert.That(CustomModuleReloadFacade.ValidateBundleConfig(new CustomModuleBundleConfig { MaxPvmRanks = 51 }, out var c6, out _, out _), Is.False);
            Assert.That(c6, Is.EqualTo("configMaxRanks"));
            Assert.That(CustomModuleReloadFacade.ValidateBundleConfig(new CustomModuleBundleConfig { MaxConcurrentInvasionSpawns = 201 }, out var c7, out _, out _), Is.False);
            Assert.That(c7, Is.EqualTo("configMaxSpawns"));
            Assert.That(CustomModuleReloadFacade.ValidateBundleConfig(new CustomModuleBundleConfig(), out _, out _, out _), Is.True);
        });
    }

    /// <summary>Title sanitizer strips markup tags, newlines, control/direction chars, caps at 24 Unicode code points, and falls back invalid hex colors to neutral #FFFFFF.</summary>
    [Test]
    public void TitleClientSanitizerAndHexFallbackWork()
    {
        var raw = "<b>Hero\r\n\u202E\u0007</b> Champion Of The Realm";
        var cleaned = CustomModuleTextSanitizer.SanitizeForClientDisplay(raw);
        Assert.Multiple(() =>
        {
            Assert.That(cleaned, Is.EqualTo("Hero Champion Of The Rea"));
            Assert.That(cleaned.Contains('\u202E'), Is.False);
            Assert.That(cleaned.Contains('\u0007'), Is.False);
            Assert.That(cleaned.EnumerateRunes().Count(), Is.LessThanOrEqualTo(24));
            Assert.That(CustomModuleTextSanitizer.NormalizeColorOrDefault("not-a-color"), Is.EqualTo("#FFFFFF"));
            Assert.That(CustomModuleTextSanitizer.NormalizeColorOrDefault("#12ab34"), Is.EqualTo("#12AB34"));
        });
    }

    /// <summary>Client slice builds sanitized titles, clamped tints (dropping entire tint list at &gt;= 5,120 bytes), weather, and up to 12 PvM-only ranks with PvP bonuses strictly zero across all 4 realms.</summary>
    [Test]
    public void ClientSliceFailsClosedWhenUnknownInactiveOrExpiredAndCoversAllFourRealms()
    {
        var clock = new ManualClock();
        Assert.Multiple(() =>
        {
            Assert.That(CustomModuleReloadFacade.BuildClientSliceForRealm("unknown", null, clock.UtcNow).Enabled, Is.False);
            Assert.That(CustomModuleReloadFacade.BuildClientSliceForRealm("s6", null, clock.UtcNow).Enabled, Is.False);
        });

        using var signer = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var allOn = new CustomModuleSwitches
        {
            TitlesAndCrestGlow = true,
            ShaderTints = true,
            WeatherAndFestivals = true,
            PvmRanksAndTransformRings = true,
        };

        foreach (var realm in new[] { RealmKind.SeasonSix, RealmKind.SeasonNine, RealmKind.Arena, RealmKind.Classic })
        {
            var manager = new CustomModuleBundleManager(realm, HostId, new CustomModuleBundleConfig { LocalHostSwitches = allOn }, CustomModuleBundleManager.CreateEcdsaVerifier(signer), clock);
            var env = this.BuildEnvelope(realm, clock.UtcNow, revision: 1, allOn, BuildSampleData());
            var bytes = CustomModuleBundleManager.SerializeEnvelope(env);
            var sig = signer.SignData(bytes, HashAlgorithmName.SHA256);
            Assert.That(manager.ReloadFromSignedBytes(bytes, sig).IsValid, Is.True);

            var slice = CustomModuleReloadFacade.BuildClientSliceForRealm(SeasonRegistry.ToFeatureSeasonKey(realm), manager, clock.UtcNow);
            Assert.Multiple(() =>
            {
                Assert.That(slice.Enabled, Is.True);
                Assert.That(slice.RealmKey, Is.EqualTo(SeasonRegistry.ToFeatureSeasonKey(realm)));
                Assert.That(slice.CosmeticStatChangeAlwaysZero, Is.True);
                Assert.That(slice.PvpBonusAlwaysZero, Is.True);
                Assert.That(slice.Titles, Has.Count.EqualTo(1));
                Assert.That(slice.Titles[0].ZeroStatChange, Is.True);
                Assert.That(slice.Tints, Has.Count.EqualTo(1));
                Assert.That(slice.Tints[0].StatBonus, Is.Zero);
                Assert.That(slice.Weather, Has.Count.EqualTo(1));
                Assert.That(slice.Ranks, Has.Count.EqualTo(1));
                Assert.That(slice.Ranks[0].TierIndex, Is.EqualTo(1));
                Assert.That(slice.Ranks[0].PvpDamageBonusPercent, Is.Zero);
                Assert.That(slice.Ranks[0].PvpDefenseBonusPercent, Is.Zero);
                Assert.That(slice.Ranks[0].PvpExperienceBonusPercent, Is.Zero);
                Assert.That(JsonSerializer.SerializeToUtf8Bytes(slice.Tints).Length, Is.LessThan(5_120));
            });

            // Once expired, client slice silently fails closed to empty disabled slice.
            var expired = manager.BuildClientSlice(clock.UtcNow.AddHours(2));
            Assert.Multiple(() =>
            {
                Assert.That(expired.Enabled, Is.False);
                Assert.That(expired.Titles, Is.Empty);
                Assert.That(expired.Tints, Is.Empty);
                Assert.That(expired.Weather, Is.Empty);
                Assert.That(expired.Ranks, Is.Empty);
            });
        }
    }

    private static CustomModulePackData BuildSampleData() => new()
    {
        Titles = [new CustomTitleDefinition { Id = "t1", NameEn = "Champion", NameVi = "Nhà Vô Địch", ColorHex = "#FFD700", HasGuildCrestGlow = true }],
        Tints = [new ShaderTintPreset { Id = "s1", ItemGroup = 0, ItemNumber = 1, MinUpgradeLevel = 7, BaseColorHex = "#112233", EmissiveColorHex = "#FF6600", EmissiveStrength = 1.2 }],
        Weather = [new MapWeatherEntry { MapNumber = 0, Mode = CustomWeatherMode.FestivalLanterns, Intensity = 0.8, ParticleDensityPercent = 60, TransitionDurationSeconds = 15, FestivalLabelEn = "Tet", FestivalLabelVi = "Tết" }],
        PvmRanks = [new PvmRankTier { Id = "r1", NameEn = "Scout", NameVi = "Trinh Sát", MinPvmPoints = 50, PvmDamageBonusPercent = 5, PvmDefenseBonusPercent = 4, PvmExperienceBonusPercent = 10, AllowPvpBonus = false }],
    };

    private CustomModuleEnvelope BuildEnvelope(RealmKind realm, DateTime nowUtc, long revision, CustomModuleSwitches switches, CustomModulePackData data) => new()
    {
        HostId = HostId,
        SeasonKey = SeasonRegistry.ToFeatureSeasonKey(realm),
        SeasonCode = SeasonRegistry.Get(realm).Key,
        Tier = "supporter",
        Revision = revision,
        IssuedAtUtc = nowUtc.AddMinutes(-1),
        ExpiresAtUtc = nowUtc.AddHours(1),
        Nonce = Guid.NewGuid().ToString("N"),
        IntegrityHashSha256 = CustomModuleBundleManager.ComputeDataHash(data),
        ModuleSwitches = switches,
        PolicySwitches = switches,
        Data = data,
    };

    private (string EnvPath, string SigPath, string PubPath) WriteSignedPack(
        ECDsa signer,
        RealmKind realm,
        DateTime nowUtc,
        long revision,
        CustomModuleSwitches switches,
        CustomModulePackData data)
    {
        var env = this.BuildEnvelope(realm, nowUtc, revision, switches, data);
        var bytes = CustomModuleBundleManager.SerializeEnvelope(env);
        var sig = signer.SignData(bytes, HashAlgorithmName.SHA256);

        var envPath = Path.Combine(this._tempDir, $"bundle-{revision}.json");
        var sigPath = Path.Combine(this._tempDir, $"bundle-{revision}.sig");
        var pubPath = Path.Combine(this._tempDir, "bundle.pub.pem");
        File.WriteAllBytes(envPath, bytes);
        File.WriteAllBytes(sigPath, sig);
        File.WriteAllText(pubPath, signer.ExportSubjectPublicKeyInfoPem());
        return (envPath, sigPath, pubPath);
    }
}
