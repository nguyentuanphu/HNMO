// <copyright file="Batch11SeasonRegistryTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.ItemCrafting;
using HNMO.GameLogic.Seasons;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Verifies <see cref="SeasonRegistry"/> capability matrices, alias resolution, delegating rules, and extensibility.</summary>
[TestFixture]
internal class Batch11SeasonRegistryTests
{
    /// <summary>Restores built-in descriptors after each test.</summary>
    [TearDown]
    public void TearDown() => SeasonRegistry.ResetDefaults();

    /// <summary>Verifies all 4 built-in realms are registered with exact capability flags and caps.</summary>
    [Test]
    public void BuiltInCapabilityMatrixIsExact()
    {
        Assert.That(SeasonRegistry.All, Has.Count.EqualTo(4));

        var s63 = SeasonRegistry.Get(RealmKind.SeasonSix);
        Assert.That((s63.Key, s63.MaximumNormalLevel, s63.DefaultMasterLevelCap, s63.MinimumMonsterLevelForMasterExperience), Is.EqualTo(("s63", 400, 200, 95)));
        Assert.That((s63.SupportsMasterSkills, s63.SupportsMuun, s63.SupportsPentagram, s63.SupportsHarmony, s63.SupportsSocketItems, s63.SupportsLevel380, s63.SupportsAncient, s63.SupportsGens, s63.SupportsCashShop, s63.SupportsCastleSiege, s63.SupportsEndgameSystems, s63.IsArena, s63.IsClassic),
            Is.EqualTo((true, false, false, true, true, true, true, true, true, true, true, false, false)));

        var s9 = SeasonRegistry.Get(RealmKind.SeasonNine);
        Assert.That((s9.Key, s9.MaximumNormalLevel, s9.DefaultMasterLevelCap, s9.MinimumMonsterLevelForMasterExperience), Is.EqualTo(("s9", 400, 200, 95)));
        Assert.That((s9.SupportsMasterSkills, s9.SupportsMuun, s9.SupportsPentagram, s9.SupportsHarmony, s9.SupportsSocketItems, s9.SupportsLevel380, s9.SupportsAncient, s9.SupportsGens, s9.SupportsCashShop, s9.SupportsCastleSiege, s9.SupportsEndgameSystems, s9.IsArena, s9.IsClassic),
            Is.EqualTo((true, true, true, true, true, true, true, true, true, true, true, false, false)));

        var arena = SeasonRegistry.Get(RealmKind.Arena);
        Assert.That((arena.Key, arena.MaximumNormalLevel, arena.DefaultMasterLevelCap, arena.MinimumMonsterLevelForMasterExperience), Is.EqualTo(("arena", 400, 200, 95)));
        Assert.That((arena.SupportsMasterSkills, arena.SupportsMuun, arena.SupportsPentagram, arena.SupportsHarmony, arena.SupportsGens, arena.SupportsCashShop, arena.SupportsCastleSiege, arena.SupportsEndgameSystems, arena.IsArena, arena.IsClassic),
            Is.EqualTo((true, false, false, true, true, false, false, false, true, false)));

        var classic = SeasonRegistry.Get(RealmKind.Classic);
        Assert.That((classic.Key, classic.MaximumNormalLevel, classic.DefaultMasterLevelCap, classic.MinimumMonsterLevelForMasterExperience), Is.EqualTo(("classic", 350, 0, 255)));
        Assert.That((classic.SupportsMasterSkills, classic.SupportsMuun, classic.SupportsPentagram, classic.SupportsHarmony, classic.SupportsSocketItems, classic.SupportsLevel380, classic.SupportsAncient, classic.SupportsGens, classic.SupportsCashShop, classic.SupportsCastleSiege, classic.SupportsEndgameSystems, classic.IsArena, classic.IsClassic),
            Is.EqualTo((false, false, false, false, false, false, false, false, true, false, false, false, true)));
    }

    /// <summary>Verifies case-insensitive alias lookup resolves canonical season descriptors.</summary>
    /// <param name="alias">The input alias.</param>
    /// <param name="expected">Expected realm kind.</param>
    [TestCase("s63", RealmKind.SeasonSix)]
    [TestCase("S6.3", RealmKind.SeasonSix)]
    [TestCase("season-six", RealmKind.SeasonSix)]
    [TestCase("s9", RealmKind.SeasonNine)]
    [TestCase("Season9", RealmKind.SeasonNine)]
    [TestCase("arena", RealmKind.Arena)]
    [TestCase("classic", RealmKind.Classic)]
    [TestCase("0.97d", RealmKind.Classic)]
    public void TryGetResolvesAliases(string alias, RealmKind expected)
    {
        Assert.That(SeasonRegistry.TryGet(alias, out var caps), Is.True);
        Assert.That(caps!.RealmKind, Is.EqualTo(expected));
    }

    /// <summary>Verifies unknown/empty keys return false.</summary>
    [Test]
    public void TryGetRejectsUnknownOrBlankKeys()
    {
        Assert.That(SeasonRegistry.TryGet(null, out _), Is.False);
        Assert.That(SeasonRegistry.TryGet("   ", out _), Is.False);
        Assert.That(SeasonRegistry.TryGet("season99", out _), Is.False);
    }

    /// <summary>Verifies delegating rule classes preserve exact per-season behavior.</summary>
    [Test]
    public void DelegatingRulesMatchRegistryPredicates()
    {
        // LevelingRules
        var classicLevels = LevelingRules.ForRealm(RealmKind.Classic);
        Assert.That((classicLevels.MaximumLevel, classicLevels.MaximumMasterLevel, classicLevels.MinimumMonsterLevelForMasterExperience), Is.EqualTo((350, 0, 255)));
        var s9Levels = LevelingRules.ForRealm(RealmKind.SeasonNine);
        Assert.That((s9Levels.MaximumLevel, s9Levels.MaximumMasterLevel, s9Levels.MinimumMonsterLevelForMasterExperience), Is.EqualTo((400, 200, 95)));

        // CharacterRules
        var dk = new Model.CharacterClass { Number = 4 };
        var sum = new Model.CharacterClass { Number = 20 };
        Assert.That(CharacterRules.Instance.IsClassAllowed(RealmKind.Classic, dk), Is.True);
        Assert.That(CharacterRules.Instance.IsClassAllowed(RealmKind.Classic, sum), Is.False);
        Assert.That(CharacterRules.Instance.IsClassAllowed(RealmKind.SeasonSix, sum), Is.True);

        var ds1 = new Model.GameMapDefinition { Number = 9, Discriminator = 1 };
        var ds5 = new Model.GameMapDefinition { Number = 9, Discriminator = 5 };
        Assert.That(CharacterRules.Instance.IsMapAllowed(RealmKind.Classic, ds1), Is.True);
        Assert.That(CharacterRules.Instance.IsMapAllowed(RealmKind.Classic, ds5), Is.False);

        // PlayerRestrictions crafting & window
        Assert.That(PlayerRestrictions.Instance.IsCraftingAllowed(RealmKind.Classic, new Model.ItemCrafting { Number = 3 }), Is.True);
        Assert.That(PlayerRestrictions.Instance.IsCraftingAllowed(RealmKind.Classic, new Model.ItemCrafting { Number = 12 }), Is.False);
        Assert.That(PlayerRestrictions.Instance.IsWindowAllowed(RealmKind.Classic, NpcWindow.ElphisRefinery), Is.False);
        Assert.That(PlayerRestrictions.Instance.IsWindowAllowed(RealmKind.SeasonSix, NpcWindow.ElphisRefinery), Is.True);

        // MiniGameRules
        Assert.That(MiniGameRules.Instance.IsMiniGameAllowed(RealmKind.Classic, new Model.MiniGameDefinition { Type = MiniGameType.BloodCastle, GameLevel = 6 }), Is.True);
        Assert.That(MiniGameRules.Instance.IsMiniGameAllowed(RealmKind.Classic, new Model.MiniGameDefinition { Type = MiniGameType.BloodCastle, GameLevel = 7 }), Is.False);

        // PentagramSlotRules
        Assert.That(PentagramSlotRules.Accepts(RealmKind.SeasonNine, 12, 200), Is.True);
        Assert.That(PentagramSlotRules.Accepts(RealmKind.SeasonNine, 12, 199), Is.False);
        Assert.That(PentagramSlotRules.Accepts(RealmKind.SeasonSix, 12, 200), Is.False);
    }

    /// <summary>Verifies custom descriptors can be registered and restored cleanly.</summary>
    [Test]
    public void RegisterAllowsOverridingDescriptorAndResetRestoresDefaults()
    {
        var original = SeasonRegistry.Get(RealmKind.SeasonSix);
        var overrideCaps = original with { SupportsMuun = true, MaximumNormalLevel = 420 };
        var previous = SeasonRegistry.Register(overrideCaps);

        Assert.That(previous, Is.SameAs(original));
        Assert.That(SeasonRegistry.Get(RealmKind.SeasonSix).SupportsMuun, Is.True);
        Assert.That(LevelingRules.ForRealm(RealmKind.SeasonSix).MaximumLevel, Is.EqualTo(420));

        SeasonRegistry.ResetDefaults();
        Assert.That(SeasonRegistry.Get(RealmKind.SeasonSix).SupportsMuun, Is.False);
        Assert.That(LevelingRules.ForRealm(RealmKind.SeasonSix).MaximumLevel, Is.EqualTo(400));
    }
}
