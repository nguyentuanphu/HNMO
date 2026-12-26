// <copyright file="RageFighterDoubleWieldDamageTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.Views;
using HNMO.GameLogic.Attributes;
using HNMO.Persistence.Initialization.CharacterClasses;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;
using Microsoft.Extensions.Logging.Abstractions;

/// <summary>
/// Verifies dual-wield minimum and maximum physical base damage on real Rage Fighter (60% / 65%)
/// and Dark Knight (55% / 55%) players.
/// </summary>
[TestFixture]
public class RageFighterDoubleWieldDamageTests
{
    private GameConfiguration _configuration = null!;

    /// <summary>Creates the Season 6 configuration once.</summary>
    /// <returns>A task.</returns>
    [OneTimeSetUp]
    public async Task SetUpAsync()
    {
        var provider = new InMemoryPersistenceContextProvider();
        await new Persistence.Initialization.VersionSeasonSix.DataInitialization(provider, new NullLoggerFactory()).CreateInitialDataAsync(1, false).ConfigureAwait(false);
        using var context = provider.CreateNewContext();
        this._configuration = (await context.GetAsync<GameConfiguration>().ConfigureAwait(false)).First();
    }

    /// <summary>
    /// Equipping two identical one-handed weapons gives Rage Fighter 60% of combined weapon min damage
    /// and 65% of combined weapon max damage, while Dark Knight gets 55% of both.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task DualWieldMultipliersApplyCorrectlyToRageFighterAndDarkKnightAsync()
    {
        var (rfZeroMin, rfZeroMax) = await this.MeasureBaseDamageAsync(CharacterClassNumber.RageFighter, 32, 0).ConfigureAwait(false);
        var (rfOneMin, rfOneMax) = await this.MeasureBaseDamageAsync(CharacterClassNumber.RageFighter, 32, 1).ConfigureAwait(false);
        var (rfTwoMin, rfTwoMax) = await this.MeasureBaseDamageAsync(CharacterClassNumber.RageFighter, 32, 2).ConfigureAwait(false);

        var rfWeaponMin = rfOneMin - rfZeroMin;
        var rfWeaponMax = rfOneMax - rfZeroMax;
        Assert.That(rfWeaponMin, Is.GreaterThan(0));
        Assert.That(rfWeaponMax, Is.GreaterThan(0));

        // Two identical weapons average to one weapon's damage and scale total min/max base damage
        // by 60%/65% for Rage Fighter and 55%/55% for Dark Knight.
        Assert.That(rfTwoMin, Is.EqualTo(rfOneMin * 0.60f).Within(0.01f), "Rage Fighter dual-wield min damage should be 60%.");
        Assert.That(rfTwoMax, Is.EqualTo(rfOneMax * 0.65f).Within(0.01f), "Rage Fighter dual-wield max damage should be 65%.");

        var (dkZeroMin, dkZeroMax) = await this.MeasureBaseDamageAsync(CharacterClassNumber.DarkKnight, 0, 0).ConfigureAwait(false);
        var (dkOneMin, dkOneMax) = await this.MeasureBaseDamageAsync(CharacterClassNumber.DarkKnight, 0, 1).ConfigureAwait(false);
        var (dkTwoMin, dkTwoMax) = await this.MeasureBaseDamageAsync(CharacterClassNumber.DarkKnight, 0, 2).ConfigureAwait(false);

        var dkWeaponMin = dkOneMin - dkZeroMin;
        var dkWeaponMax = dkOneMax - dkZeroMax;
        Assert.That(dkWeaponMin, Is.GreaterThan(0));
        Assert.That(dkWeaponMax, Is.GreaterThan(0));

        Assert.That(dkTwoMin, Is.EqualTo(dkOneMin * 0.55f).Within(0.01f), "Dark Knight dual-wield min damage should stay 55%.");
        Assert.That(dkTwoMax, Is.EqualTo(dkOneMax * 0.55f).Within(0.01f), "Dark Knight dual-wield max damage should stay 55%.");
    }

    private async Task<(float MinDmg, float MaxDmg)> MeasureBaseDamageAsync(CharacterClassNumber classNumber, short weaponNumber, int weaponCount)
    {
        var provider = new InMemoryPersistenceContextProvider();
        var mapInit = new MapInitializer(this._configuration, new NullLogger<MapInitializer>(), NullDropGenerator.Instance, null);
        var gameContext = new GameContext(this._configuration, provider, mapInit, new NullLoggerFactory(), new PlugInManager(null, new NullLoggerFactory(), null, null), NullDropGenerator.Instance, new ConfigurationChangeMediator());
        mapInit.PlugInManager = gameContext.PlugInManager;
        mapInit.PathFinderPool = gameContext.PathFinderPool;

        var character = PlayerTestHelper.CreateCharacter(gameContext);
        character.CharacterClass = this._configuration.CharacterClasses.Single(c => c.Number == (byte)classNumber);
        character.Attributes.First(a => a.Definition == Stats.BaseStrength).Value = 100;
        character.Attributes.First(a => a.Definition == Stats.BaseAgility).Value = 100;
        character.Attributes.First(a => a.Definition == Stats.BaseVitality).Value = 100;
        character.Attributes.First(a => a.Definition == Stats.BaseEnergy).Value = 100;

        var weaponDef = this._configuration.Items.Single(i => i.Group == 0 && i.Number == weaponNumber);
        for (byte slot = 0; slot < weaponCount; slot++)
        {
            var item = new HNMO.Persistence.BasicModel.Item
            {
                Id = Guid.NewGuid(),
                Definition = weaponDef,
                ItemSlot = slot,
                Durability = weaponDef.Durability,
            };
            character.Inventory!.Items.Add(item);
        }

        var player = new TestPlayer(gameContext);
        await PlayerTestHelper.EnterWorldAsync(player, character).ConfigureAwait(false);
        return (player.Attributes![Stats.MinimumPhysBaseDmg], player.Attributes[Stats.MaximumPhysBaseDmg]);
    }

    private sealed class TestPlayer(IGameContext gameContext) : Player(gameContext)
    {
        protected override ICustomPlugInContainer<IViewPlugIn> CreateViewPlugInContainer()
            => new MockViewPlugInContainer();
    }
}
