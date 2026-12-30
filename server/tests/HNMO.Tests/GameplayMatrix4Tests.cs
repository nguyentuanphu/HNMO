// <copyright file="GameplayMatrix4Tests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.ResetOptions;
using HNMO.GameLogic.Resets;
using HNMO.Persistence.Initialization.Updates.SeasonNine;
using HNMO.Persistence.InMemory;
using Microsoft.Extensions.Logging.Abstractions;

/// <summary>
/// Regression tests for GAME-110-ITEMS-DROPS-MATRIX-4:
/// IOL-006 (Fruit point accounting across Reset and /resetstats),
/// IOL-013 (UseClassicPvp guards on Summoner/RageFighter and AttackSpeed cap),
/// IOL-015 (Season 9 WingTier metadata and 12-266..268 WingsOfConqueror scaling).
/// </summary>
[TestFixture]
public class GameplayMatrix4Tests
{
    /// <summary>
    /// IOL-006: Clearing stats on Reset clears UsedFruitPoints so the player is not locked out of Fruits.
    /// </summary>
    [Test]
    public async Task ResetApplyClearsUsedFruitPointsWhenStatsClearedAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var character = player.SelectedCharacter!;
        var attributes = player.Attributes!;
        character.UsedFruitPoints = 15;
        attributes[Stats.BaseStrength] = 100;

        var plan = new ResetPlan
        {
            ResetsAfter = 1,
            LevelAfter = 1,
            Points = 300,
            PointsMode = ResetPointsMode.Total,
            ClearStats = true,
        };

        ResetApplier.Apply(character, plan, keepBuild: false, player.GameContext.ExperienceTable, a => attributes[a], (a, v) => attributes[a] = v);

        Assert.That(character.UsedFruitPoints, Is.Zero);
        Assert.That(character.LevelUpPoints, Is.EqualTo(300));
    }

    /// <summary>
    /// IOL-006: ClearStats excludes UsedFruitPoints from refunded LevelUpPoints and resets UsedFruitPoints.
    /// </summary>
    [Test]
    public async Task ClearStatsExcludesUsedFruitPointsFromRefundedPointsAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var character = player.SelectedCharacter!;
        var attributes = player.Attributes!;
        var baseStr = (int)character.CharacterClass!.StatAttributes.First(s => s.Attribute == Stats.BaseStrength).BaseValue;

        attributes[Stats.BaseStrength] = baseStr + 50 + 12;
        character.UsedFruitPoints = 12;
        character.LevelUpPoints = 5;

        var refunded = ResetApplier.ClearStats(character, a => attributes[a], (a, v) => attributes[a] = v);

        Assert.That(refunded, Is.EqualTo(50));
        Assert.That(character.LevelUpPoints, Is.EqualTo(55));
        Assert.That(character.UsedFruitPoints, Is.Zero);
        Assert.That(attributes[Stats.BaseStrength], Is.EqualTo(baseStr));
    }

    /// <summary>
    /// IOL-006: /resetstats (ResetStatsAction) excludes UsedFruitPoints from refunded LevelUpPoints and resets UsedFruitPoints.
    /// </summary>
    [Test]
    public async Task ResetStatsActionExcludesUsedFruitPointsFromRefundedPointsAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var character = player.SelectedCharacter!;
        var attributes = player.Attributes!;
        var baseStr = (int)character.CharacterClass!.StatAttributes.First(s => s.Attribute == Stats.BaseStrength).BaseValue;

        var statResetConfig = new StatResetConfiguration
        {
            RequiredLevel = 1,
            RequiredMoney = 0,
            LogOut = false,
            MoveHome = false,
        };
        var feature = new StatResetFeaturePlugIn { Configuration = statResetConfig };
        player.GameContext.FeaturePlugIns.AddPlugIn(feature, true);
        player.CurrentMap!.Terrain.SafezoneMap[player.Position.X, player.Position.Y] = true;
        attributes[Stats.Level] = 100;
        attributes[Stats.BaseStrength] = baseStr + 40 + 10;
        character.UsedFruitPoints = 10;
        character.LevelUpPoints = 3;

        await new ResetStatsAction(player).ResetStatsAsync().ConfigureAwait(false);

        Assert.That(character.LevelUpPoints, Is.EqualTo(43));
        Assert.That(character.UsedFruitPoints, Is.Zero);
        Assert.That(attributes[Stats.BaseStrength], Is.EqualTo(baseStr));
    }

    /// <summary>
    /// IOL-013: Summoner and RageFighter omit SD/PvP attributes when UseClassicPvp is enabled, and include them otherwise.
    /// </summary>
    [TestCase(true)]
    [TestCase(false)]
    public async Task SummonerAndRageFighterRespectUseClassicPvpAsync(bool useClassicPvp)
    {
        var provider = new InMemoryPersistenceContextProvider();
        await new HNMO.Persistence.Initialization.VersionSeasonSix.DataInitialization(provider, new NullLoggerFactory()).CreateInitialDataAsync(1, false).ConfigureAwait(false);
        using var context = provider.CreateNewContext();
        var config = (await context.GetAsync<GameConfiguration>().ConfigureAwait(false)).First();
        config.CharacterClasses.Clear();
        new HNMO.Persistence.Initialization.CharacterClasses.CharacterClassInitialization(context, config, useClassicPvp).Initialize();

        var summoner = config.CharacterClasses.First(c => c.Number == (byte)HNMO.Persistence.Initialization.CharacterClasses.CharacterClassNumber.Summoner);
        var rageFighter = config.CharacterClasses.First(c => c.Number == (byte)HNMO.Persistence.Initialization.CharacterClasses.CharacterClassNumber.RageFighter);

        foreach (var charClass in new[] { summoner, rageFighter })
        {
            Assert.That(charClass.StatAttributes.Any(s => s.Attribute == Stats.CurrentShield), Is.EqualTo(!useClassicPvp), charClass.Name.ValueInNeutralLanguage);
            Assert.That(charClass.AttributeCombinations.Any(a => a.TargetAttribute == Stats.MaximumShield), Is.EqualTo(!useClassicPvp), charClass.Name.ValueInNeutralLanguage);
            Assert.That(charClass.AttributeCombinations.Any(a => a.TargetAttribute == Stats.DefenseRatePvp && a.InputAttribute == Stats.TotalAgility), Is.EqualTo(!useClassicPvp), charClass.Name.ValueInNeutralLanguage);
            Assert.That(charClass.AttributeCombinations.Any(a => a.TargetAttribute == Stats.AttackRatePvp && a.InputAttribute == Stats.TotalAgility), Is.EqualTo(!useClassicPvp), charClass.Name.ValueInNeutralLanguage);
        }

        Assert.That(Stats.AttackSpeed.MaximumValue, Is.EqualTo(200));
    }

    /// <summary>
    /// IOL-015: 12-266..268 WingsOfConqueror are all preserved and 12-266 receives 3rd-tier scaling via WingTier metadata.
    /// </summary>
    [Test]
    public async Task SeasonNineWingsOfConquerorPreserveAllIdsAndApplyThirdTierScalingTo266Async()
    {
        var provider = new InMemoryPersistenceContextProvider();
        await new HNMO.Persistence.Initialization.VersionSeasonSix.DataInitialization(provider, new NullLoggerFactory()).CreateInitialDataAsync(1, false).ConfigureAwait(false);
        using var context = provider.CreateNewContext();
        var config = (await context.GetAsync<GameConfiguration>().ConfigureAwait(false)).First();
        await new SeasonNineOnlyItemsUpdatePlugIn(() => true).ApplyUpdateAsync(context, config).ConfigureAwait(false);

        var wing266 = config.Items.Single(i => i.Group == 12 && i.Number == 266);
        var wing267 = config.Items.Single(i => i.Group == 12 && i.Number == 267);
        var wing268 = config.Items.Single(i => i.Group == 12 && i.Number == 268);

        Assert.That(wing266.Name.ValueInNeutralLanguage, Is.EqualTo("Wings of Conqueror"));
        Assert.That(wing267.Name.ValueInNeutralLanguage, Is.EqualTo("Wings of Angel and Devil"));
        Assert.That(wing268.Name.ValueInNeutralLanguage, Is.EqualTo("Wings of Conqueror"));

        var def266 = wing266.BasePowerUpAttributes.Single(p => p.TargetAttribute == Stats.DefenseBase);
        var dmg266 = wing266.BasePowerUpAttributes.Single(p => p.TargetAttribute == Stats.AttackDamageIncrease);
        var abs266 = wing266.BasePowerUpAttributes.Single(p => p.TargetAttribute == Stats.DamageReceiveDecrement);

        Assert.That(def266.BonusPerLevelTable?.Name.ValueInNeutralLanguage, Is.EqualTo("Defense Bonus (3rd Wings)"));
        Assert.That(dmg266.BaseValue, Is.EqualTo(1.39f).Within(0.0001f));
        Assert.That(abs266.BaseValue, Is.EqualTo(0.61f).Within(0.0001f));
    }
}
