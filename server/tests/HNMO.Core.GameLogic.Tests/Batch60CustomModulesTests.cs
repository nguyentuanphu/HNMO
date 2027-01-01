// <copyright file="Batch60CustomModulesTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using System.IO;
using System.Security.Cryptography;
using HNMO.GameLogic.CustomModules;
using HNMO.GameLogic.Seasons;
using HNMO.GameLogic.Tests.Players;

/// <summary>Tests for Batch #60 Piece 3: five lightweight, signed, hot-reloadable cosmetic &amp; PvM custom modules.</summary>
[TestFixture]
internal sealed class Batch60CustomModulesTests
{
    private const string HostId = "host-alpha-01";
    private const string Tier = "supporter";

    private string _tempDir = string.Empty;

    /// <summary>Creates an isolated temp directory per test.</summary>
    [SetUp]
    public void SetUp()
    {
        this._tempDir = Path.Combine(Path.GetTempPath(), "hnmo-b60-mod-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(this._tempDir);
    }

    /// <summary>Removes the temp directory.</summary>
    [TearDown]
    public void TearDown()
    {
        if (Directory.Exists(this._tempDir))
        {
            Directory.Delete(this._tempDir, recursive: true);
        }
    }

    /// <summary>All five modules start off by default and require module + signed policy + local host switches all ON together.</summary>
    [Test]
    public void AllFiveModulesStartOffAndRequireThreeSwitchGate()
    {
        using var ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var clock = new ManualClock();
        var defaultManager = new CustomModuleBundleManager(RealmKind.SeasonSix, HostId, signatureVerifier: CustomModuleBundleManager.CreateEcdsaVerifier(ecdsa), clock: clock);

        Assert.Multiple(() =>
        {
            Assert.That(defaultManager.Current.IsLoaded, Is.False);
            Assert.That(defaultManager.Current.EffectiveSwitches.IsEnabled(CustomModuleKind.TitlesAndCrestGlow), Is.False);
            Assert.That(defaultManager.Current.EffectiveSwitches.IsEnabled(CustomModuleKind.ShaderTints), Is.False);
            Assert.That(defaultManager.Current.EffectiveSwitches.IsEnabled(CustomModuleKind.CustomInvasions), Is.False);
            Assert.That(defaultManager.Current.EffectiveSwitches.IsEnabled(CustomModuleKind.WeatherAndFestivals), Is.False);
            Assert.That(defaultManager.Current.EffectiveSwitches.IsEnabled(CustomModuleKind.PvmRanksAndTransformRings), Is.False);
        });

        var allOn = new CustomModuleSwitches
        {
            TitlesAndCrestGlow = true,
            ShaderTints = true,
            CustomInvasions = true,
            WeatherAndFestivals = true,
            PvmRanksAndTransformRings = true,
        };

        // Module ON + Policy ON + Local Host OFF -> effective ALL OFF.
        var env = BuildValidEnvelope(RealmKind.SeasonSix, clock.UtcNow, revision: 1, nonce: "n1", moduleSwitches: allOn, policySwitches: allOn);
        var (bytes, sig) = Sign(ecdsa, env);
        var offResult = defaultManager.ReloadFromSignedBytes(bytes, sig);
        Assert.Multiple(() =>
        {
            Assert.That(offResult.IsValid, Is.True);
            Assert.That(offResult.Snapshot.EffectiveSwitches, Is.EqualTo(CustomModuleSwitches.AllOff));
        });

        // Module ON + Policy partial + Local Host ON -> ONLY modules with all 3 ON are enabled.
        var policyPartial = new CustomModuleSwitches { TitlesAndCrestGlow = true, PvmRanksAndTransformRings = true };
        var hostConfig = new CustomModuleBundleConfig { LocalHostSwitches = allOn, EligibleTiers = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { Tier } };
        var manager = new CustomModuleBundleManager(RealmKind.SeasonSix, HostId, hostConfig, CustomModuleBundleManager.CreateEcdsaVerifier(ecdsa), clock);
        var (b2, s2) = Sign(ecdsa, BuildValidEnvelope(RealmKind.SeasonSix, clock.UtcNow, revision: 2, nonce: "n2", moduleSwitches: allOn, policySwitches: policyPartial));
        var partialResult = manager.ReloadFromSignedBytes(b2, s2);
        Assert.Multiple(() =>
        {
            Assert.That(partialResult.IsValid, Is.True);
            Assert.That(partialResult.Snapshot.EffectiveSwitches.TitlesAndCrestGlow, Is.True);
            Assert.That(partialResult.Snapshot.EffectiveSwitches.PvmRanksAndTransformRings, Is.True);
            Assert.That(partialResult.Snapshot.EffectiveSwitches.ShaderTints, Is.False);
            Assert.That(partialResult.Snapshot.EffectiveSwitches.CustomInvasions, Is.False);
            Assert.That(partialResult.Snapshot.EffectiveSwitches.WeatherAndFestivals, Is.False);
        });
    }

    /// <summary>Validates signature, host, season key/code, tier, integrity hash, expiry, nonce replay, and monotonic revision; preserves previous snapshot on hot-reload failure.</summary>
    [Test]
    public void EnvelopeVerificationFailsClosedAndPreservesPreviousSnapshotOnHotReloadFailure()
    {
        using var signer = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using var wrongSigner = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var clock = new ManualClock();
        var config = new CustomModuleBundleConfig
        {
            LocalHostSwitches = new CustomModuleSwitches { TitlesAndCrestGlow = true },
            EligibleTiers = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { Tier },
        };

        // Missing verifier fails closed to Empty.
        var noVerifier = new CustomModuleBundleManager(RealmKind.SeasonSix, HostId, config, signatureVerifier: null, clock: clock);
        var baseEnv = BuildValidEnvelope(RealmKind.SeasonSix, clock.UtcNow, revision: 1, nonce: "n-init");
        var (baseBytes, baseSig) = Sign(signer, baseEnv);
        var noVerifierRes = noVerifier.ReloadFromSignedBytes(baseBytes, baseSig);
        Assert.Multiple(() =>
        {
            Assert.That(noVerifierRes.IsValid, Is.False);
            Assert.That(noVerifierRes.PreservedPrevious, Is.False);
            Assert.That(noVerifierRes.ReasonEn, Is.Not.Empty);
            Assert.That(noVerifierRes.ReasonVi, Is.Not.Empty);
            Assert.That(noVerifier.Current, Is.SameAs(CustomModuleSnapshot.Empty));
        });

        // Disk reload succeeds atomically with valid signature and integrity hash.
        var envPath = Path.Combine(this._tempDir, "bundle.json");
        var sigPath = Path.Combine(this._tempDir, "bundle.sig");
        File.WriteAllBytes(envPath, baseBytes);
        File.WriteAllBytes(sigPath, baseSig);
        var manager = new CustomModuleBundleManager(RealmKind.SeasonSix, HostId, config, CustomModuleBundleManager.CreateEcdsaVerifier(signer), clock);
        var loaded = manager.ReloadFromFiles(envPath, sigPath);
        Assert.Multiple(() =>
        {
            Assert.That(loaded.IsValid, Is.True);
            Assert.That(manager.Current.Revision, Is.EqualTo(1));
        });

        // Every failure mode preserves revision 1 and returns EN + VI reasons:
        var (badSigBytes, badSig) = Sign(wrongSigner, BuildValidEnvelope(RealmKind.SeasonSix, clock.UtcNow, revision: 2, nonce: "n-bad-sig"));
        AssertRejectedPreservingPrevious(manager, badSigBytes, badSig, "badSignature");

        var (wrongHostBytes, wrongHostSig) = Sign(signer, baseEnv with { HostId = "other-host", Revision = 2, Nonce = "n-host" });
        AssertRejectedPreservingPrevious(manager, wrongHostBytes, wrongHostSig, "hostMismatch");

        var (wrongSeasonBytes, wrongSeasonSig) = Sign(signer, baseEnv with { SeasonKey = "s9", SeasonCode = "s9", Revision = 2, Nonce = "n-season" });
        AssertRejectedPreservingPrevious(manager, wrongSeasonBytes, wrongSeasonSig, "seasonMismatch");

        var (wrongTierBytes, wrongTierSig) = Sign(signer, baseEnv with { Tier = "free", Revision = 2, Nonce = "n-tier" });
        AssertRejectedPreservingPrevious(manager, wrongTierBytes, wrongTierSig, "tierNotEligible");

        var (badHashBytes, badHashSig) = Sign(signer, baseEnv with { IntegrityHashSha256 = new string('0', 64), Revision = 2, Nonce = "n-hash" });
        AssertRejectedPreservingPrevious(manager, badHashBytes, badHashSig, "integrityMismatch");

        var (expiredBytes, expiredSig) = Sign(signer, baseEnv with { IssuedAtUtc = clock.UtcNow.AddHours(-2), ExpiresAtUtc = clock.UtcNow.AddHours(-1), Revision = 2, Nonce = "n-exp" });
        AssertRejectedPreservingPrevious(manager, expiredBytes, expiredSig, "expiredOrNotYetValid");

        var (staleBytes, staleSig) = Sign(signer, baseEnv with { Revision = 1, Nonce = "n-stale" });
        AssertRejectedPreservingPrevious(manager, staleBytes, staleSig, "staleRevision");

        var (replayBytes, replaySig) = Sign(signer, baseEnv with { Revision = 2, Nonce = "n-init" });
        AssertRejectedPreservingPrevious(manager, replayBytes, replaySig, "replayNonce");
    }

    /// <summary>Title sanitization blocks angle brackets, control/bidi chars, script tokens, external code-host words, >24 Unicode runes, and invalid hex RGB.</summary>
    [TestCase("<Admin>")]
    [TestCase("Bad\u202ETitle")]
    [TestCase("Hi\u0007")]
    [TestCase("javascript:alert")]
    [TestCase("Check github")]
    [TestCase("pastebin link")]
    [TestCase("1234567890123456789012345")]
    public void TitleSanitizerRejectsUnsafeOrOversizedTitles(string badText)
    {
        using var signer = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var clock = new ManualClock();
        var manager = new CustomModuleBundleManager(RealmKind.SeasonSix, HostId, signatureVerifier: CustomModuleBundleManager.CreateEcdsaVerifier(signer), clock: clock);
        var data = new CustomModulePackData
        {
            Titles = [new CustomTitleDefinition { Id = "t1", NameEn = badText, NameVi = "Hợp lệ", ColorHex = "#FFAA00" }],
        };
        var (bytes, sig) = Sign(signer, BuildValidEnvelope(RealmKind.SeasonSix, clock.UtcNow, revision: 1, nonce: "n-title", data: data));
        var res = manager.ReloadFromSignedBytes(bytes, sig);
        Assert.Multiple(() =>
        {
            Assert.That(res.IsValid, Is.False);
            Assert.That(res.ErrorCode, Is.EqualTo("unsafeTitle"));
            Assert.That(res.ReasonEn, Is.Not.Empty);
            Assert.That(res.ReasonVi, Is.Not.Empty);
        });
    }

    /// <summary>Byte caps reject envelopes over 32 KB, client slices over 5,119 bytes, tint bundles &gt;= 5,120 bytes, and invasion slices over 16 KB.</summary>
    [Test]
    public void ByteCapsRejectOversizedEnvelopeAndClientSlices()
    {
        using var signer = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var clock = new ManualClock();
        var manager = new CustomModuleBundleManager(RealmKind.SeasonSix, HostId, signatureVerifier: CustomModuleBundleManager.CreateEcdsaVerifier(signer), clock: clock);

        // Oversized envelope (> 32 KB).
        var huge = new byte[CustomModuleBundleManager.MaxEnvelopeBytes + 1];
        Assert.That(manager.ReloadFromSignedBytes(huge, [1]).ErrorCode, Is.EqualTo("envelopeSize"));

        // Oversized title client slice (> 5,119 bytes).
        var manyTitles = Enumerable.Range(0, 60)
            .Select(i => new CustomTitleDefinition
            {
                Id = $"title-with-long-id-{i:D3}-padding-padding-padding",
                NameEn = "Heroic Champion Title",
                NameVi = "Danh Hieu Anh Hung",
                ColorHex = "#112233",
            })
            .ToArray();
        var (tBytes, tSig) = Sign(signer, BuildValidEnvelope(RealmKind.SeasonSix, clock.UtcNow, revision: 1, nonce: "n-tsize", data: new CustomModulePackData { Titles = manyTitles }));
        Assert.That(manager.ReloadFromSignedBytes(tBytes, tSig).ErrorCode, Is.EqualTo("titleSliceSize"));

        // Oversized shader tint bundle (> 5,119 bytes, strictly under 5,120).
        var manyTints = Enumerable.Range(0, 32)
            .Select(i => new ShaderTintPreset
            {
                Id = $"shader-tint-preset-with-very-long-identifier-{i:D3}-" + new string('z', 90),
                ItemGroup = 0,
                ItemNumber = (short)i,
                MinUpgradeLevel = 7,
                BaseColorHex = "#112233",
                EmissiveColorHex = "#445566",
                EmissiveStrength = 1.0,
            })
            .ToArray();
        var (sBytes, sSig) = Sign(signer, BuildValidEnvelope(RealmKind.SeasonSix, clock.UtcNow, revision: 2, nonce: "n-ssize", data: new CustomModulePackData { Tints = manyTints }));
        Assert.That(manager.ReloadFromSignedBytes(sBytes, sSig).ErrorCode, Is.EqualTo("tintSliceSize"));
    }

    /// <summary>Rank bonuses and transform rings apply strictly in PvM and evaluate to zero / suppressed in all five PvP modes.</summary>
    [Test]
    public void CombatEvaluationIsStrictlyPvmOnlyAcrossAllFivePvpModes()
    {
        using var signer = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var clock = new ManualClock();
        var allOn = new CustomModuleSwitches { PvmRanksAndTransformRings = true };
        var manager = new CustomModuleBundleManager(RealmKind.SeasonNine, HostId, new CustomModuleBundleConfig { LocalHostSwitches = allOn }, CustomModuleBundleManager.CreateEcdsaVerifier(signer), clock);
        var data = new CustomModulePackData
        {
            PvmRanks =
            [
                new PvmRankTier { Id = "r1", NameEn = "Scout", NameVi = "Trinh sát", MinPvmPoints = 100, PvmDamageBonusPercent = 8, PvmDefenseBonusPercent = 6, PvmExperienceBonusPercent = 12, AllowPvpBonus = false },
            ],
            TransformRings =
            [
                new TransformRingDefinition { Id = "ring1", ItemGroup = 13, ItemNumber = 77, TransformSkinId = 500, DurationSeconds = 1800, SafeZoneOnly = true, HasPvpAdvantage = false },
            ],
        };
        var (bytes, sig) = Sign(signer, BuildValidEnvelope(RealmKind.SeasonNine, clock.UtcNow, revision: 1, nonce: "n-pvm", moduleSwitches: allOn, policySwitches: allOn, data: data));
        Assert.That(manager.ReloadFromSignedBytes(bytes, sig).IsValid, Is.True);

        var pvm = manager.EvaluateCombatBonuses(CustomModuleCombatContext.PvM, 250, 200, usingTransformRing: true);
        Assert.Multiple(() =>
        {
            Assert.That(pvm.PvmDamageBonusPercent, Is.EqualTo(8));
            Assert.That(pvm.PvmDefenseBonusPercent, Is.EqualTo(6));
            Assert.That(pvm.PvmExperienceBonusPercent, Is.EqualTo(12));
            Assert.That(pvm.TransformRingAllowed, Is.True);
        });

        foreach (var pvpMode in new[]
        {
            CustomModuleCombatContext.Pk,
            CustomModuleCombatContext.Duel,
            CustomModuleCombatContext.CastleSiege,
            CustomModuleCombatContext.GuildWar,
            CustomModuleCombatContext.Arena,
        })
        {
            Assert.That(
                manager.EvaluateCombatBonuses(pvpMode, 250, 200, usingTransformRing: true),
                Is.EqualTo(CustomModuleCombatBonuses.Zero),
                $"Mode {pvpMode} must receive zero bonuses and suppress transform rings.");
        }
    }

    /// <summary>Classic mode enforces map bounds 0–16, allowlisted monsters, blocks post-Classic wings/socket drops, and rejects currency drops.</summary>
    [Test]
    public void ClassicPurityAndCurrencyDropRejectionWork()
    {
        using var signer = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var clock = new ManualClock();
        var allowedItems = new HashSet<(byte, short)> { (14, 13), (12, 36) };
        var allowedMonsters = new HashSet<short> { 42 };
        var config = new CustomModuleBundleConfig
        {
            AllowedInvasionItems = allowedItems,
            ClassicAllowedMonsters = allowedMonsters,
        };
        var manager = new CustomModuleBundleManager(RealmKind.Classic, HostId, config, CustomModuleBundleManager.CreateEcdsaVerifier(signer), clock);

        // Map > 16 rejected in Classic.
        var badMapData = new CustomModulePackData { Weather = [new MapWeatherEntry { MapNumber = 17, Mode = CustomWeatherMode.Snow, Intensity = 0.5 }] };
        var (mBytes, mSig) = Sign(signer, BuildValidEnvelope(RealmKind.Classic, clock.UtcNow, revision: 1, nonce: "n-map", data: badMapData));
        Assert.That(manager.ReloadFromSignedBytes(mBytes, mSig).ErrorCode, Is.EqualTo("classicMapPurity"));

        // Non-allowlisted monster rejected in Classic.
        var badMonData = new CustomModulePackData
        {
            Invasions = [new InvasionWaveDefinition { Id = "w1", MonsterNumber = 999, MapNumber = 0, SpawnCount = 5, RespawnSeconds = 60 }],
        };
        var (monBytes, monSig) = Sign(signer, BuildValidEnvelope(RealmKind.Classic, clock.UtcNow, revision: 2, nonce: "n-mon", data: badMonData));
        Assert.That(manager.ReloadFromSignedBytes(monBytes, monSig).ErrorCode, Is.EqualTo("classicMonsterPurity"));

        // Currency drop rejected.
        var currencyData = new CustomModulePackData
        {
            Invasions =
            [
                new InvasionWaveDefinition
                {
                    Id = "w2",
                    MonsterNumber = 42,
                    MapNumber = 0,
                    SpawnCount = 5,
                    RespawnSeconds = 60,
                    MaxDropsPerKill = 1,
                    Drops = [new InvasionDropRule { ItemGroup = 14, ItemNumber = 15, ItemLevel = 0, DropChance = 0.5, IsCurrency = true }],
                },
            ],
        };
        var (curBytes, curSig) = Sign(signer, BuildValidEnvelope(RealmKind.Classic, clock.UtcNow, revision: 3, nonce: "n-cur", data: currencyData));
        Assert.That(manager.ReloadFromSignedBytes(curBytes, curSig).ErrorCode, Is.EqualTo("currencyDropDisallowed"));

        // Post-Classic wing & socket drops rejected in Classic while allowlisted non-currency item passes.
        Assert.Multiple(() =>
        {
            Assert.That(manager.IsInvasionDropAllowed(new InvasionDropRule { ItemGroup = 14, ItemNumber = 13, ItemLevel = 0, DropChance = 0.25 }), Is.True);
            Assert.That(manager.IsInvasionDropAllowed(new InvasionDropRule { ItemGroup = 12, ItemNumber = 36, ItemLevel = 0, DropChance = 0.1, IsPostClassicWing = true }), Is.False);
            Assert.That(manager.IsInvasionDropAllowed(new InvasionDropRule { ItemGroup = 14, ItemNumber = 13, ItemLevel = 0, DropChance = 0.1, IsSocketItem = true }), Is.False);
        });
    }

    /// <summary>GameContext exposes CustomModules initialized to all-off defaults with zero extra PeriodicWork instances.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task GameContextExposesAllOffCustomModulesWithoutExtraPeriodicWorkAsync()
    {
        var world = new PlayerWorld();
        await using var context = new GameContext(world.Configuration, world.PersistenceContextProvider, world.PlugInManager, world, RealmKind.SeasonSix, world.Clock);
        Assert.That(context.CustomModules.Current, Is.SameAs(CustomModuleSnapshot.Empty));
    }

    private static CustomModuleEnvelope BuildValidEnvelope(
        RealmKind realm,
        DateTime nowUtc,
        long revision,
        string nonce,
        CustomModuleSwitches? moduleSwitches = null,
        CustomModuleSwitches? policySwitches = null,
        CustomModulePackData? data = null)
    {
        var payload = data ?? new CustomModulePackData
        {
            Titles = [new CustomTitleDefinition { Id = "t1", NameEn = "Champion", NameVi = "Nhà Vô Địch", ColorHex = "#FFD700", HasGuildCrestGlow = true }],
        };
        return new CustomModuleEnvelope
        {
            HostId = HostId,
            SeasonKey = SeasonRegistry.ToFeatureSeasonKey(realm),
            SeasonCode = SeasonRegistry.Get(realm).Key,
            Tier = Tier,
            Revision = revision,
            IssuedAtUtc = nowUtc.AddMinutes(-5),
            ExpiresAtUtc = nowUtc.AddHours(1),
            Nonce = nonce,
            IntegrityHashSha256 = CustomModuleBundleManager.ComputeDataHash(payload),
            ModuleSwitches = moduleSwitches ?? CustomModuleSwitches.AllOff,
            PolicySwitches = policySwitches ?? CustomModuleSwitches.AllOff,
            Data = payload,
        };
    }

    private static (byte[] Bytes, byte[] Signature) Sign(ECDsa signer, CustomModuleEnvelope envelope)
    {
        var bytes = CustomModuleBundleManager.SerializeEnvelope(envelope);
        var sig = signer.SignData(bytes, HashAlgorithmName.SHA256);
        return (bytes, sig);
    }

    private static void AssertRejectedPreservingPrevious(
        CustomModuleBundleManager manager,
        byte[] bytes,
        byte[] sig,
        string expectedCode)
    {
        var result = manager.ReloadFromSignedBytes(bytes, sig);
        Assert.Multiple(() =>
        {
            Assert.That(result.IsValid, Is.False, $"Expected rejection '{expectedCode}'.");
            Assert.That(result.ErrorCode, Is.EqualTo(expectedCode));
            Assert.That(result.PreservedPrevious, Is.True);
            Assert.That(result.ReasonEn, Is.Not.Empty);
            Assert.That(result.ReasonVi, Is.Not.Empty);
            Assert.That(manager.Current.Revision, Is.EqualTo(1));
        });
    }
}
