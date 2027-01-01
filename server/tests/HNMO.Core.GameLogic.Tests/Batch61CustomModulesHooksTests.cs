// <copyright file="Batch61CustomModulesHooksTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using System.Security.Cryptography;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.CustomModules;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.Engagement;
using HNMO.GameLogic.Seasons;
using HNMO.GameLogic.Tests.Players;
using Microsoft.Extensions.Logging;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests for Batch #61 custom-modules live hooks (damage/defense, PvM EXP, invasion drop gate, and engagement JSON loader).</summary>
[TestFixture]
internal sealed class Batch61CustomModulesHooksTests
{
    private const string HostId = "hook-host-01";

    /// <summary>Default all-off CustomModules leaves CombatDamageLimitsPlugIn adjustments, damage, EXP, and invasion drop checks unchanged.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task AllOffDefaultsLeaveCombatExpAndDropsUnchangedAsync()
    {
        var world = new PlayerWorld();
        await using var context = new GameContext(world.Configuration, world.PersistenceContextProvider, world.PlugInManager, world, RealmKind.SeasonSix, world.Clock);
        var (attacker, _) = await world.EnterAsync(world.Character()).ConfigureAwait(false);
        await using var _ = attacker.ConfigureAwait(false);
        var monster = CreateMonster(world);

        var adjustments = CombatDamageLimitsPlugIn.GetAdjustments(context, attacker);
        Assert.That(adjustments.Any(a => a is CustomModuleDamageAdjustment), Is.False);

        var directAdj = new CustomModuleDamageAdjustment(context);
        var attack = new Attack(RealmKind.SeasonSix, attacker, monster);
        Assert.Multiple(() =>
        {
            Assert.That(directAdj.Adjust(1_000, attack), Is.EqualTo(1_000));
            Assert.That(context.CustomModules.IsActiveInvasionMonster(monster.Definition.Number, 0, out var wave), Is.False);
            Assert.That(wave, Is.Null);
        });
    }

    /// <summary>Enabled signed PvM rank bundle applies capped bonuses only in PvM and strictly zero across all five PvP modes.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task EnabledPvmBundleAppliesOnlyInPvmAndZeroInAllFivePvpModesAsync()
    {
        using var signer = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var clock = new ManualClock();
        var world = new PlayerWorld();
        world.Configuration.ExperienceRate = 10f;
        world.FirstMap.Definition.ExpMultiplier = 1f;
        var config = new CustomModuleBundleConfig
        {
            LocalHostSwitches = new CustomModuleSwitches { PvmRanksAndTransformRings = true },
        };
        await using var context = new GameContext(world.Configuration, world.PersistenceContextProvider, world.PlugInManager, world, RealmKind.SeasonSix, clock);
        context.CustomModules = CreateConfiguredBundle(signer, clock, RealmKind.SeasonSix, config, new CustomModuleSwitches { PvmRanksAndTransformRings = true }, new CustomModulePackData
        {
            PvmRanks =
            [
                new PvmRankTier
                {
                    Id = "r1",
                    NameEn = "Slayer",
                    NameVi = "Thợ Săn",
                    MinPvmPoints = 50,
                    PvmDamageBonusPercent = 10,
                    PvmDefenseBonusPercent = 10,
                    PvmExperienceBonusPercent = 15,
                    AllowPvpBonus = false,
                },
            ],
        });
        context.CustomModules.PvmPointsProvider = static _ => 100;
        world.StoredValues.Add((Stats.Level, 10));
        world.StoredValues.Add((Stats.TotalLevel, 10));
        world.StoredValues.Add((Stats.MasterLevel, 0f));
        world.StoredValues.Add((Stats.ExperienceRate, 1f));
        world.FirstMap.Definition.ExpMultiplier = 1f;

        var (playerA, _) = await world.EnterAsync(world.Character()).ConfigureAwait(false);
        await using var _ = playerA.ConfigureAwait(false);
        playerA.Attributes![Stats.Level] = 10;
        var (playerB, _) = await world.EnterAsync(world.Character()).ConfigureAwait(false);
        await using var __ = playerB.ConfigureAwait(false);
        playerB.Attributes![Stats.Level] = 10;
        var monster = CreateMonster(world);

        var adjustments = CombatDamageLimitsPlugIn.GetAdjustments(context, playerA);
        Assert.That(adjustments.Any(a => a is CustomModuleDamageAdjustment), Is.True);
        var adj = adjustments.OfType<CustomModuleDamageAdjustment>().Single();

        // PvM offense (+10%) and PvM defense (-10%).
        var pvmOffense = new Attack(RealmKind.SeasonSix, playerA, monster);
        var pvmDefense = new Attack(RealmKind.SeasonSix, monster, playerA);
        Assert.Multiple(() =>
        {
            Assert.That(CustomModuleDamageAdjustment.ClassifyCombatContext(context, pvmOffense), Is.EqualTo(CustomModuleCombatContext.PvM));
            Assert.That(adj.Adjust(1_000, pvmOffense), Is.EqualTo(1_100));
            Assert.That(adj.Adjust(1_000, pvmDefense), Is.EqualTo(900));
        });

        // PK -> strictly zero bonus.
        var pkAttack = new Attack(RealmKind.SeasonSix, playerA, playerB);
        Assert.Multiple(() =>
        {
            Assert.That(CustomModuleDamageAdjustment.ClassifyCombatContext(context, pkAttack), Is.EqualTo(CustomModuleCombatContext.Pk));
            Assert.That(adj.Adjust(1_000, pkAttack), Is.EqualTo(1_000));
        });

        // Duel -> strictly zero bonus.
        var duelAttack = new Attack(RealmKind.SeasonSix, playerA, playerB) { IsDuel = true };
        Assert.Multiple(() =>
        {
            Assert.That(CustomModuleDamageAdjustment.ClassifyCombatContext(context, duelAttack), Is.EqualTo(CustomModuleCombatContext.Duel));
            Assert.That(adj.Adjust(1_000, duelAttack), Is.EqualTo(1_000));
        });

        // Arena realm PvP -> strictly zero bonus.
        await using var arenaContext = new GameContext(world.Configuration, world.PersistenceContextProvider, world.PlugInManager, world, RealmKind.Arena, clock);
        arenaContext.CustomModules = CreateConfiguredBundle(signer, clock, RealmKind.Arena, config, new CustomModuleSwitches { PvmRanksAndTransformRings = true }, context.CustomModules.Current.Data);
        arenaContext.CustomModules.PvmPointsProvider = static _ => 100;
        var arenaAdj = new CustomModuleDamageAdjustment(arenaContext);
        var arenaAttack = new Attack(RealmKind.Arena, playerA, playerB);
        Assert.Multiple(() =>
        {
            Assert.That(CustomModuleDamageAdjustment.ClassifyCombatContext(arenaContext, arenaAttack), Is.EqualTo(CustomModuleCombatContext.Arena));
            Assert.That(arenaAdj.Adjust(1_000, arenaAttack), Is.EqualTo(1_000));
        });

        // CastleSiege and GuildWar enum evaluations -> strictly zero bonus & transform rings suppressed.
        Assert.Multiple(() =>
        {
            Assert.That(context.CustomModules.EvaluateCombatBonuses(CustomModuleCombatContext.CastleSiege, 100, 100, usingTransformRing: true), Is.EqualTo(CustomModuleCombatBonuses.Zero));
            Assert.That(context.CustomModules.EvaluateCombatBonuses(CustomModuleCombatContext.GuildWar, 100, 100, usingTransformRing: true), Is.EqualTo(CustomModuleCombatBonuses.Zero));
        });

        // PvM EXP bonus via KillRewards (+15%).
        world.Configuration.ExperienceRate = 10f;
        world.FirstMap.Definition.ExpMultiplier = 1f;
        var rewardsBase = new KillRewards(new GameContext(world.Configuration, world.PersistenceContextProvider, world.PlugInManager, world, RealmKind.SeasonSix, clock), false, new FixedRandom());
        var rewardsBoosted = new KillRewards(context, false, new FixedRandom());
        var death = new DeathInformation(playerA, new HitInfo(100u, 0u, 0), [new DamageDealt<ICombatant>(playerA, null, 100)], default);
        var baseGained = await rewardsBase.GiveAsync(monster, death).ConfigureAwait(false);
        var boostedGained = await rewardsBoosted.GiveAsync(monster, death).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(baseGained.Single().Experience, Is.GreaterThan(0));
            Assert.That(boostedGained.Single().Experience, Is.GreaterThan(baseGained.Single().Experience));
        });
    }

    /// <summary>Pet/Dark Raven vs player, summoned monster vs player, reflect damage between players, and area skill hits against players all receive strictly zero custom module bonus.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task PetSummonReflectAndAreaSkillAgainstPlayerReceiveStrictlyZeroBonusAsync()
    {
        using var signer = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var clock = new ManualClock();
        var world = new PlayerWorld();
        world.Configuration.ExperienceRate = 10f;
        world.FirstMap.Definition.ExpMultiplier = 1f;
        var config = new CustomModuleBundleConfig
        {
            LocalHostSwitches = new CustomModuleSwitches { PvmRanksAndTransformRings = true },
        };
        await using var context = new GameContext(world.Configuration, world.PersistenceContextProvider, world.PlugInManager, world, RealmKind.SeasonSix, clock);
        context.CustomModules = CreateConfiguredBundle(signer, clock, RealmKind.SeasonSix, config, new CustomModuleSwitches { PvmRanksAndTransformRings = true }, new CustomModulePackData
        {
            PvmRanks =
            [
                new PvmRankTier
                {
                    Id = "r1",
                    NameEn = "Slayer",
                    NameVi = "Thợ Săn",
                    MinPvmPoints = 0,
                    PvmDamageBonusPercent = 10,
                    PvmDefenseBonusPercent = 10,
                    PvmExperienceBonusPercent = 15,
                    AllowPvpBonus = false,
                },
            ],
        });
        context.CustomModules.PvmPointsProvider = static _ => 500;
        world.StoredValues.Add((Stats.Level, 10));
        world.StoredValues.Add((Stats.TotalLevel, 10));
        world.StoredValues.Add((Stats.ExperienceRate, 1f));
        world.FirstMap.Definition.ExpMultiplier = 1f;

        var (playerA, _) = await world.EnterAsync(world.Character()).ConfigureAwait(false);
        await using var _ = playerA.ConfigureAwait(false);
        playerA.Attributes![Stats.Level] = 10;
        var (playerB, _) = await world.EnterAsync(world.Character()).ConfigureAwait(false);
        await using var __ = playerB.ConfigureAwait(false);
        playerB.Attributes![Stats.Level] = 10;
        var wildMonster = CreateMonster(world);
        var summonedDef = new Model.MonsterDefinition { Number = 43, Designation = "Summoned Bali" };
        var summonedArea = new Model.MonsterSpawnArea { X1 = 10, X2 = 10, Y1 = 10, Y2 = 10 };
        var summonedMonster = new Monster(summonedArea, summonedDef, world.FirstMap, RealmKind.SeasonSix) { SummonedBy = playerA };
        var darkRaven = new FakePet(playerA);
        var adj = new CustomModuleDamageAdjustment(context);

        // 1) Pet / Dark Raven vs player -> strictly zero bonus.
        var petVsPlayer = new Attack(RealmKind.SeasonSix, darkRaven, playerB);
        Assert.Multiple(() =>
        {
            Assert.That(CustomModuleDamageAdjustment.ClassifyCombatContext(context, petVsPlayer), Is.EqualTo(CustomModuleCombatContext.Pk));
            Assert.That(adj.Adjust(1_000, petVsPlayer), Is.EqualTo(1_000));
        });

        // 2) Summoned monster vs player (and player vs summoned monster) -> strictly zero bonus.
        var summonVsPlayer = new Attack(RealmKind.SeasonSix, summonedMonster, playerB);
        var playerVsSummon = new Attack(RealmKind.SeasonSix, playerB, summonedMonster);
        Assert.Multiple(() =>
        {
            Assert.That(CustomModuleDamageAdjustment.ClassifyCombatContext(context, summonVsPlayer), Is.EqualTo(CustomModuleCombatContext.Pk));
            Assert.That(adj.Adjust(1_000, summonVsPlayer), Is.EqualTo(1_000));
            Assert.That(CustomModuleDamageAdjustment.ClassifyCombatContext(context, playerVsSummon), Is.EqualTo(CustomModuleCombatContext.Pk));
            Assert.That(adj.Adjust(1_000, playerVsSummon), Is.EqualTo(1_000));
        });

        // 3) Reflect damage computed from a PvP hit carries strictly zero custom module bonus.
        var pvpAdjusted = adj.Adjust(1_000, new Attack(RealmKind.SeasonSix, playerA, playerB));
        var reflected = Reflection.GetStandard(new HitInfo((uint)pvpAdjusted, 0u, 0), new FixedReflectAttributes(0.5f));
        Assert.That(reflected, Is.EqualTo(500));

        // 4) Area skill hitting both a wild monster and a player: monster gets +10%, player gets strictly 0%.
        var areaVsMonster = new Attack(RealmKind.SeasonSix, playerA, wildMonster);
        var areaVsPlayer = new Attack(RealmKind.SeasonSix, playerA, playerB);
        Assert.Multiple(() =>
        {
            Assert.That(adj.Adjust(1_000, areaVsMonster), Is.EqualTo(1_100));
            Assert.That(adj.Adjust(1_000, areaVsPlayer), Is.EqualTo(1_000));
        });
    }

    /// <summary>Custom invasion wave matching and drop gating restrict only active invasion monsters and block currency/disallowed/post-Classic drops.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task InvasionDropGateRestrictsOnlyActiveWaveAndBlocksCurrencyAndClassicViolationsAsync()
    {
        using var signer = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var clock = new ManualClock();
        var world = new PlayerWorld();
        var allowed = new HashSet<(byte, short)> { (14, 13) };
        var config = new CustomModuleBundleConfig
        {
            LocalHostSwitches = new CustomModuleSwitches { CustomInvasions = true },
            AllowedInvasionItems = allowed,
        };
        await using var context = new GameContext(world.Configuration, world.PersistenceContextProvider, world.PlugInManager, world, RealmKind.Classic, clock);
        context.CustomModules = CreateConfiguredBundle(signer, clock, RealmKind.Classic, config, new CustomModuleSwitches { CustomInvasions = true }, new CustomModulePackData
        {
            Invasions =
            [
                new InvasionWaveDefinition
                {
                    Id = "inv1",
                    MonsterNumber = 42,
                    MapNumber = 0,
                    SpawnCount = 3,
                    RespawnSeconds = 60,
                    MaxDropsPerKill = 1,
                    Drops = [new InvasionDropRule { ItemGroup = 14, ItemNumber = 13, ItemLevel = 0, DropChance = 0.5 }],
                },
            ],
        });

        Assert.Multiple(() =>
        {
            Assert.That(context.CustomModules.IsActiveInvasionMonster(42, 0, out var wave), Is.True);
            Assert.That(wave?.MaxDropsPerKill, Is.EqualTo(1));
            Assert.That(context.CustomModules.IsActiveInvasionMonster(99, 0, out _), Is.False);
            Assert.That(context.CustomModules.IsInvasionDropAllowed(new InvasionDropRule { ItemGroup = 14, ItemNumber = 13, ItemLevel = 0, DropChance = 0.5 }), Is.True);
            Assert.That(context.CustomModules.IsInvasionDropAllowed(new InvasionDropRule { ItemGroup = 14, ItemNumber = 15, ItemLevel = 0, DropChance = 0.5, IsCurrency = true }), Is.False);
            Assert.That(context.CustomModules.IsInvasionDropAllowed(new InvasionDropRule { ItemGroup = 12, ItemNumber = 36, ItemLevel = 0, DropChance = 0.1, IsPostClassicWing = true }), Is.False);
            Assert.That(context.CustomModules.IsInvasionDropAllowed(new InvasionDropRule { ItemGroup = 14, ItemNumber = 13, ItemLevel = 0, DropChance = 0.1, IsSocketItem = true }), Is.False);
        });
    }

    /// <summary>EngagementPlugIn.TryApplySettingsJson delegates to EngagementConfigValidator.TryLoadFromJson and falls back safely on malformed JSON.</summary>
    [Test]
    public void EngagementTryApplySettingsJsonLoadsValidAndFallsBackOnMalformed()
    {
        var plugIn = new EngagementPlugIn();
        var logger = new RecordingLogger();

        var loaded = plugIn.TryApplySettingsJson("""{ "DailyQuestsEnabled": true, "WinnerLimit": 5 }""", logger);
        Assert.Multiple(() =>
        {
            Assert.That(loaded, Is.True);
            Assert.That(plugIn.Configuration?.DailyQuestsEnabled, Is.True);
            Assert.That(plugIn.Configuration?.WinnerLimit, Is.EqualTo(5));
            Assert.That(logger.Warnings, Is.Empty);
        });

        var malformed = plugIn.TryApplySettingsJson("{broken-json", logger);
        Assert.Multiple(() =>
        {
            Assert.That(malformed, Is.False);
            Assert.That(plugIn.Configuration?.DailyQuestsEnabled, Is.False);
            Assert.That(logger.Warnings, Has.Count.EqualTo(1));
        });

        var empty = plugIn.TryApplySettingsJson(string.Empty, logger);
        Assert.Multiple(() =>
        {
            Assert.That(empty, Is.False);
            Assert.That(plugIn.Configuration?.DailyQuestsEnabled, Is.False);
            Assert.That(logger.Warnings, Has.Count.EqualTo(1));
        });
    }

    private static CustomModuleBundleManager CreateConfiguredBundle(
        ECDsa signer,
        IClock clock,
        RealmKind realm,
        CustomModuleBundleConfig config,
        CustomModuleSwitches switches,
        CustomModulePackData data)
    {
        var manager = new CustomModuleBundleManager(realm, HostId, config, CustomModuleBundleManager.CreateEcdsaVerifier(signer), clock);
        var env = new CustomModuleEnvelope
        {
            HostId = HostId,
            SeasonKey = SeasonRegistry.ToFeatureSeasonKey(realm),
            SeasonCode = SeasonRegistry.Get(realm).Key,
            Tier = "supporter",
            Revision = 1,
            IssuedAtUtc = clock.UtcNow.AddMinutes(-1),
            ExpiresAtUtc = clock.UtcNow.AddHours(1),
            Nonce = Guid.NewGuid().ToString("N"),
            IntegrityHashSha256 = CustomModuleBundleManager.ComputeDataHash(data),
            ModuleSwitches = switches,
            PolicySwitches = switches,
            Data = data,
        };
        var bytes = CustomModuleBundleManager.SerializeEnvelope(env);
        var sig = signer.SignData(bytes, HashAlgorithmName.SHA256);
        Assert.That(manager.ReloadFromSignedBytes(bytes, sig).IsValid, Is.True);
        return manager;
    }

    private static Monster CreateMonster(PlayerWorld world)
    {
        var def = new Model.MonsterDefinition { Number = 42, Designation = "Test Goblin" };
        def.Attributes.Add(new Model.MonsterAttribute { Id = Guid.NewGuid(), AttributeDefinition = Stats.Level, Value = 20f });
        var area = new Model.MonsterSpawnArea { X1 = 10, X2 = 10, Y1 = 10, Y2 = 10 };
        var monster = new Monster(area, def, world.FirstMap, RealmKind.SeasonSix);
        return monster;
    }

    private sealed class FixedReflectAttributes(float reflection) : ICombatAttributes
    {
        public float this[CombatAttribute attribute] => attribute == CombatAttribute.DamageReflection ? reflection : 0f;
    }

    private sealed class FakePet(Player owner) : ICombatant
    {
        public CombatantKind Kind => CombatantKind.Pet;

        public ICombatAttributes Attributes => ((ICombatant)owner).Attributes;

        public ICombatant? Owner => owner;

        public bool HasEffect(short number) => false;
    }

    private sealed class FixedRandom : IRandomizer
    {
        public double NextDouble() => 0.5;

        public int NextInt(int min, int max) => min;

        public int NextInt(uint min, uint max) => (int)min;

        public uint NextUInt(uint min, uint max) => min;

        public bool NextRandomBool() => false;

        public bool NextRandomBool(int percent) => false;

        public bool NextRandomBool(int chance, int basis) => false;

        public bool NextRandomBool(double chance) => false;
    }

    private sealed class RecordingLogger : ILogger
    {
        public List<string> Warnings { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull
            => null;

        public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Warning;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (logLevel == LogLevel.Warning)
            {
                this.Warnings.Add(formatter(state, exception));
            }
        }
    }
}
